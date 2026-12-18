using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;

namespace Pinly
{
    internal static class CustomCaption
    {
        internal static Rectangle Find(Rectangle frame, uint dpi, int width, int offset, bool rtl,
            bool tryOtherEdge, Func<int, int, int> hitTest, Rectangle systemButtons = default, bool allowDragStrip = false,
            Action onInterrupted = null)
        {
            if (frame.Width < WindowPolicy.Scale(300, dpi) || frame.Height < WindowPolicy.Scale(75, dpi))
                return Rectangle.Empty;

            int step = WindowPolicy.Scale(4, dpi);
            int gap = Math.Max(offset, step);
            var probes = new Dictionary<long, int>();
            long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 20;

            int Probe(int x, int y)
            {
                long key = (long)x << 32 | (uint)y;
                if (probes.TryGetValue(key, out int hit)) return hit;
                hit = Stopwatch.GetTimestamp() >= deadline ? Native.HitTestUnavailable : hitTest(x, y);
                if (hit == Native.HitTestUnavailable) onInterrupted?.Invoke();
                return probes[key] = hit;
            }

            // Several frameworks use taller custom title bars while preserving the same Win32 hit-test contract.
            foreach (int centre in new[] { 19, 29, 37 })
            {
                int y = frame.Top + WindowPolicy.Scale(centre, dpi);
                int height = WindowPolicy.Scale(centre == 19 ? 18 : 16, dpi);
                int top = y - height / 2;
                foreach (bool right in new[] { !rtl, rtl })
                {
                    int buttonEdge = FindButtons(frame, y, right, dpi, Probe);
                    if (buttonEdge < 0) return Rectangle.Empty;
                    if (buttonEdge == 0) continue;
                    int first = buttonEdge + gap;
                    var slot = FindStrip(frame, right, first, first + WindowPolicy.Scale(92, dpi), top, height, width, step, dpi,
                        Probe, out bool unavailable, systemButtons);
                    if (!slot.IsEmpty || unavailable) return slot;

                    // A verified app-drawn title bar can reserve one edge for controls and leave a drag strip on the other.
                    if (tryOtherEdge)
                    {
                        int opposite = WindowPolicy.Scale(12, dpi) + offset;
                        slot = FindStrip(frame, !right, opposite, opposite + WindowPolicy.Scale(150, dpi), top, height,
                            width, step, dpi, Probe, out unavailable, systemButtons);
                        if (!slot.IsEmpty || unavailable) return slot;
                    }
                    break;
                }
            }

            // Some frames let DWM define their buttons but return HTCLIENT over the controls themselves.
            // DWM geometry is an anchor only. The entire candidate still has to report a draggable area.
            bool hasSystemButtons = systemButtons.Width >= WindowPolicy.Scale(24, dpi) && frame.IntersectsWith(systemButtons);
            bool systemButtonsOnRight = hasSystemButtons && systemButtons.Left + systemButtons.Width / 2 > frame.Left + frame.Width / 2;
            if (hasSystemButtons)
            {
                int edge = systemButtonsOnRight ? frame.Right - systemButtons.Left : systemButtons.Right - frame.Left;
                int top = Math.Max(frame.Top + WindowPolicy.Scale(10, dpi), systemButtons.Top);
                int height = Math.Min(WindowPolicy.Scale(14, dpi), systemButtons.Bottom - top);
                if (height >= WindowPolicy.Scale(14, dpi))
                {
                    var slot = FindStrip(frame, systemButtonsOnRight, edge + gap, edge + gap + WindowPolicy.Scale(60, dpi),
                        top, height, width, step, dpi, Probe, out bool unavailable, systemButtons);
                    if (!slot.IsEmpty || unavailable) return slot;
                }
            }
            if (!allowDragStrip) return Rectangle.Empty;

            // Some applications draw all their controls in the client area but still expose an explicit drag strip.
            // Restrict fallback to the perimeter of a recognized title bar and keep a clear gutter around the pin.
            bool preferredSide = hasSystemButtons ? systemButtonsOnRight : !rtl;
            foreach (int centre in new[] { 19, 16, 28, 44 })
            {
                int height = WindowPolicy.Scale(centre == 16 ? 14 : 16, dpi);
                int top = frame.Top + WindowPolicy.Scale(centre, dpi) - height / 2;
                foreach (bool right in new[] { preferredSide, !preferredSide })
                {
                    int first = WindowPolicy.Scale(12, dpi) + offset;
                    int maximum = Math.Min(frame.Width / 3, WindowPolicy.Scale(190, dpi));
                    var slot = FindStrip(frame, right, first, maximum, top, height, width, step, dpi, Probe,
                        out bool unavailable, systemButtons, requireGutter: true);
                    if (!slot.IsEmpty || unavailable) return slot;
                }
            }
            return Rectangle.Empty;
        }

        private static Rectangle FindStrip(Rectangle frame, bool right, int first, int limit, int top, int height,
            int width, int step, uint dpi, Func<int, int, int> probe, out bool unavailable,
            Rectangle avoid = default, bool requireGutter = false)
        {
            unavailable = false;
            int compactWidth = WindowPolicy.Scale(24, dpi);
            Rectangle compact = Rectangle.Empty;
            int horizontalGutter = requireGutter ? WindowPolicy.Scale(2, dpi) : 0;
            int verticalGutter = requireGutter ? WindowPolicy.Scale(1, dpi) : 0;
            bool IsClear(Rectangle candidate, out bool failed)
            {
                Rectangle area = Rectangle.Inflate(candidate, horizontalGutter, verticalGutter);
                failed = false;
                return frame.Contains(area) && !area.IntersectsWith(avoid) && IsDraggable(area, step, probe, out failed);
            }

            for (int start = first; start <= limit; start += step)
            {
                var candidate = AtDistance(frame, right, start, top, width, height);
                if (!frame.Contains(candidate)) break;
                if (IsClear(candidate, out unavailable)) return candidate;
                if (unavailable) return Rectangle.Empty;
                if (width <= compactWidth || !compact.IsEmpty) continue;
                candidate = AtDistance(frame, right, start, top, compactWidth, height);
                if (IsClear(candidate, out unavailable)) compact = candidate;
                if (unavailable) return Rectangle.Empty;
            }
            return compact;
        }

        private static int FindButtons(Rectangle frame, int y, bool right, uint dpi, Func<int, int, int> hitTest)
        {
            bool close = false, standardButton = false;
            int last = 0;
            int step = WindowPolicy.Scale(6, dpi);
            int outerBand = WindowPolicy.Scale(72, dpi);
            int limit = Math.Min(frame.Width / 2, WindowPolicy.Scale(220, dpi));
            for (int distance = step; distance <= limit; distance += step)
            {
                int hit = hitTest(right ? frame.Right - distance : frame.Left + distance, y);
                if (hit == Native.HitTestUnavailable) return -1;
                if (hit == 20 || hit == 8 || hit == 9)
                {
                    close |= hit == 20;
                    standardButton |= hit == 8 || hit == 9;
                    last = distance;
                }
                else if (last == 0 ? distance >= outerBand : distance - last >= step * 2) break;
            }
            return close && standardButton ? last + step : 0;
        }

        private static Rectangle AtDistance(Rectangle frame, bool right, int start, int top, int width, int height)
            => new Rectangle(right ? frame.Right - start - width : frame.Left + start, top, width, height);

        internal static bool IsDraggable(Rectangle area, int step, Func<int, int, int> hitTest, out bool probeFailed)
        {
            int right = area.Right - 1, bottom = area.Bottom - 1;
            // A short title strip usually fails at a corner. Reject it before walking the full grid.
            int first = hitTest(area.Left, area.Top);
            if (first == 2) first = hitTest(area.Left, bottom);
            if (first == 2) first = hitTest(right, bottom);
            if (first == 2) first = hitTest(right, area.Top);
            probeFailed = first == Native.HitTestUnavailable;
            if (first != 2) return false;

            for (int y = area.Top; ; y = Math.Min(bottom, y + step))
            {
                for (int x = area.Left; ; x = Math.Min(right, x + step))
                {
                    bool corner = (x == area.Left || x == right) && (y == area.Top || y == bottom);
                    int hit = corner ? 2 : hitTest(x, y);
                    if (hit != 2)
                    {
                        probeFailed = hit == Native.HitTestUnavailable;
                        return false;
                    }
                    if (x == area.Right - 1) break;
                }
                if (y == area.Bottom - 1) return true;
            }
        }
    }
}
