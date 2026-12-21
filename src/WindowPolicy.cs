using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Pinly
{
    internal sealed class ProcessIdentity
    {
        internal uint Id;
        internal long Born;
        internal string Path;
        internal bool Standard;

        internal static ProcessIdentity Read(uint pid)
        {
            using (var process = Native.OpenProcess(0x1000, false, pid))
            {
                var path = new StringBuilder(32768);
                int size = path.Capacity;
                if (process.IsInvalid || !Native.GetProcessTimes(process, out long born, out _, out _, out _) ||
                    !Native.QueryFullProcessImageName(process, 0, path, ref size)) return null;
                return new ProcessIdentity { Id = pid, Born = born, Path = path.ToString(), Standard = StandardToken(process) };
            }
        }

        private static bool StandardToken(Native.ProcessHandle process)
        {
            if (!Native.OpenProcessToken(process, 8, out var token)) return false;
            using (token)
            {
                IntPtr buffer = Marshal.AllocHGlobal(128);
                try
                {
                    const int tokenUiAccess = 26, tokenIntegrityLevel = 25;
                    if (!Native.GetTokenInformation(token, tokenUiAccess, buffer, 4, out _) || Marshal.ReadInt32(buffer) != 0 ||
                        !Native.GetTokenInformation(token, tokenIntegrityLevel, buffer, 128, out _)) return false;
                    var sid = Marshal.ReadIntPtr(buffer);
                    byte count = Marshal.ReadByte(Native.GetSidSubAuthorityCount(sid));
                    int level = Marshal.ReadInt32(Native.GetSidSubAuthority(sid, (uint)(count - 1)));
                    return level == 0x2000 || level == 0x2100;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
    }

    internal sealed class WindowPolicy
    {
        private static readonly HashSet<string> SystemClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "#32770",
            "Windows.UI.Core.CoreWindow", "MultitaskingViewFrame", "TaskManagerWindow",
            "Credential Dialog Xaml Host", "XamlExplorerHostIslandWindow", "ApplicationManager_ImmersiveShellWindow"
        };
        private static readonly HashSet<string> SystemImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "taskmgr.exe", "consent.exe", "credentialuibroker.exe", "logonui.exe", "winlogon.exe",
            "shellexperiencehost.exe", "startmenuexperiencehost.exe", "searchui.exe", "searchhost.exe",
            "systemsettings.exe", "textinputhost.exe", "securityhealthsystray.exe", "securityhealthhost.exe",
            "lockapp.exe", "dwm.exe", "gamebar.exe", "gamebarftserver.exe", "magnify.exe", "narrator.exe",
            "osk.exe", "msiexec.exe", "wermgr.exe"
        };
        private readonly uint self;
        private readonly Dictionary<uint, ProcessIdentity> processes = new Dictionary<uint, ProcessIdentity>();
        private readonly Dictionary<IntPtr, SlotCheck> checkedSlots = new Dictionary<IntPtr, SlotCheck>();
        private sealed class SlotCheck
        {
            internal Rectangle RelativeSlot;
            internal string Title;
            internal uint Dpi;
            internal int FrameWidth;
        }
        private readonly Dictionary<IntPtr, CustomSlotCheck> customSlots = new Dictionary<IntPtr, CustomSlotCheck>();
        private sealed class CustomSlotCheck
        {
            internal Rectangle RelativeSlot;
            internal Size Frame;
            internal uint Dpi, Style, Direction;
            internal int Width, Offset;
            internal long ReviewedAt;
            internal bool Dirty;
        }
        internal Settings Settings;

        internal WindowPolicy(uint self, Settings settings) { this.self = self; Settings = settings; }
        internal void ClearCache() { processes.Clear(); checkedSlots.Clear(); customSlots.Clear(); }
        internal void ClearProcessCache() => processes.Clear();
        internal void Remove(IntPtr hwnd) { checkedSlots.Remove(hwnd); customSlots.Remove(hwnd); }

        internal void WindowCreated(IntPtr hwnd)
        {
            Remove(hwnd);
            if (Native.GetWindowThreadProcessId(hwnd, out uint pid) != 0) processes.Remove(pid);
        }

        internal bool MarkCaptionChanged(IntPtr hwnd)
        {
            if (!customSlots.TryGetValue(hwnd, out var slot) || slot.Dirty) return false;
            slot.Dirty = true;
            return true;
        }

        internal ProcessIdentity Describe(IntPtr hwnd, bool fresh = false)
        {
            if (Native.GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid == self) return null;
            if (!fresh && processes.TryGetValue(pid, out var saved)) return saved;
            var identity = ProcessIdentity.Read(pid);
            processes[pid] = identity;
            return identity;
        }

        internal bool Eligible(IntPtr hwnd, bool fresh = false)
        {
            if (hwnd == IntPtr.Zero || hwnd == Native.GetShellWindow() || !Native.IsWindowVisible(hwnd) ||
                !Native.IsWindowEnabled(hwnd) || Native.IsIconic(hwnd) || Native.IsCloaked(hwnd) ||
                Native.GetWindow(hwnd, Native.Owner) != IntPtr.Zero ||
                (Native.Bits(hwnd, Native.ExStyle) & (Native.Tool | Native.NoActivate | Native.Transparent)) != 0)
                return false;

            uint style = Native.Bits(hwnd, Native.Style);
            if ((style & Native.Child) != 0) return false;
            string windowClass = Native.WindowClass(hwnd);
            if (SystemClasses.Contains(windowClass)) return false;
            var process = Describe(hwnd, fresh);
            if (process == null || !process.Standard || Native.IsHungAppWindow(hwnd)) return false;
            uint exStyle = Native.Bits(hwnd, Native.ExStyle);
            const uint frameSignals = Native.SysMenu | Native.ThickFrame;
            if ((style & frameSignals) == 0 && (exStyle & Native.AppWindow) == 0)
            {
                // A borderless main window can still be a normal application window.
                Rectangle bounds = Native.VisibleBounds(hwnd);
                uint dpi = Native.GetDpiForWindow(hwnd);
                if (dpi == 0 || bounds.Width < Scale(160, dpi) || bounds.Height < Scale(90, dpi) ||
                    string.IsNullOrWhiteSpace(Native.WindowTitle(hwnd))) return false;
            }
            string image = Path.GetFileName(process.Path);
            return !SystemImages.Contains(image) && !Settings.Exclusions.Contains(image, StringComparer.OrdinalIgnoreCase) &&
                !Settings.Exclusions.Contains(process.Path, StringComparer.OrdinalIgnoreCase) && !Native.IsFullscreen(hwnd);
        }

        internal bool TrySlot(IntPtr hwnd, out Rectangle slot, out uint dpi, bool fresh = false)
        {
            slot = Rectangle.Empty;
            dpi = Native.GetDpiForWindow(hwnd);
            if (dpi == 0) return false;
            var window = new Native.WindowInfo { Size = (uint)Marshal.SizeOf(typeof(Native.WindowInfo)) };
            var title = new Native.TitleInfo { Size = (uint)Marshal.SizeOf(typeof(Native.TitleInfo)) };
            if (!Native.GetWindowInfo(hwnd, ref window)) return false;
            Rectangle frame = Native.VisibleBounds(hwnd);
            bool hasTitle = Native.GetTitleBarInfo(hwnd, ref title) && (title.TitleState & 0x18000) == 0;
            bool hasButtons = Native.DwmGetWindowAttribute(hwnd, Native.CaptionButtons, out Native.Rect bounds, 16) >= 0;
            bool rtl = (window.ExStyle & Native.LayoutRtl) != 0;
            Rectangle systemButtons = Rectangle.Empty;
            if (hasButtons && bounds.Right > bounds.Left)
            {
                systemButtons = bounds.Area;
                systemButtons.Offset(window.Window.Left, window.Window.Top);
                if (rtl && systemButtons.Left + systemButtons.Width / 2 > frame.Left + frame.Width / 2)
                    systemButtons.X = window.Window.Right - bounds.Right;
            }

            if (hasTitle && TryNativeSlot(hwnd, window, title, systemButtons, frame, dpi, fresh, out slot)) return true;
            if (hasTitle && window.Client.Top >= title.Bounds.Bottom) return false;

            const uint nativeFrame = Native.Caption | Native.SysMenu;
            if ((window.Style & nativeFrame) != nativeFrame) systemButtons = Rectangle.Empty;
            return TryCustomSlot(hwnd, window, systemButtons, frame, dpi, hasTitle, fresh, out slot);
        }

        private bool TryNativeSlot(IntPtr hwnd, Native.WindowInfo window, Native.TitleInfo title,
            Rectangle buttons, Rectangle frame, uint dpi, bool fresh, out Rectangle slot)
        {
            slot = Rectangle.Empty;
            bool rtl = (window.ExStyle & Native.LayoutRtl) != 0;
            bool right = buttons.Left + buttons.Width / 2 > frame.Left + frame.Width / 2;
            int top = Math.Max(buttons.Top, Math.Max(frame.Top, title.Bounds.Top));
            int bottom = Math.Min(Math.Min(buttons.Bottom, title.Bounds.Bottom), window.Client.Top);
            int height = bottom - top;
            if (buttons.Width < Scale(20, dpi) || height < Scale(16, dpi) || height > Scale(54, dpi)) return false;

            int width = Scale(Settings.ButtonSize, dpi);
            int offset = Scale(Settings.Offset, dpi);
            int edge = right ? buttons.Left - offset : buttons.Right + offset;
            var candidate = new Rectangle(right ? edge - width : edge, top, width, height);
            if (!frame.Contains(candidate) || candidate.IntersectsWith(window.Client.Area) ||
                candidate.IntersectsWith(buttons)) return false;
            if (!FitsMonitor(candidate)) return false;

            // Reserve the icon, native text and spacious margins. A long title can consume the entire gap.
            string caption = Native.WindowTitle(hwnd);
            if (caption.Length >= 1023) return false;
            Rectangle relativeSlot = candidate;
            relativeSlot.Offset(-frame.Left, -frame.Top);
            if (!fresh && checkedSlots.TryGetValue(hwnd, out var checkedSlot) && checkedSlot.Dpi == dpi &&
                checkedSlot.FrameWidth == frame.Width && checkedSlot.RelativeSlot == relativeSlot && checkedSlot.Title == caption)
            {
                slot = candidate;
                return true;
            }
            using (var font = new Font(SystemFonts.CaptionFont.FontFamily, Scale(14, dpi), FontStyle.Bold, GraphicsUnit.Pixel))
            {
                int reserved = Scale(52, dpi) + TextRenderer.MeasureText(caption, font, new Size(32000, 1000),
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
                if (right == rtl || (right ? candidate.Left - frame.Left : frame.Right - candidate.Right) < reserved)
                    return false;
            }
            int y = candidate.Top + candidate.Height / 2;
            bool safe = Native.HitTest(hwnd, candidate.Left + 2, y) == 2 &&
                Native.HitTest(hwnd, candidate.Right - 3, y) == 2;
            if (safe)
            {
                checkedSlots[hwnd] = new SlotCheck { RelativeSlot = relativeSlot, Title = caption, Dpi = dpi, FrameWidth = frame.Width };
                slot = candidate;
            }
            else checkedSlots.Remove(hwnd);
            return safe;
        }

        private bool TryCustomSlot(IntPtr hwnd, Native.WindowInfo window, Rectangle systemButtons,
            Rectangle frame, uint dpi, bool hasTitle, bool fresh, out Rectangle slot)
        {
            slot = Rectangle.Empty;
            uint style = window.Style & Native.Maximize;
            uint direction = window.ExStyle & Native.LayoutRtl;
            long now = Stopwatch.GetTimestamp();
            int width = Scale(Settings.ButtonSize, dpi), offset = Scale(Settings.Offset, dpi);
            if (customSlots.TryGetValue(hwnd, out var cached) && cached.Dpi == dpi && cached.Style == style &&
                cached.Direction == direction && cached.Width == width && cached.Offset == offset)
            {
                long elapsed = now - cached.ReviewedAt;
                bool resized = cached.Frame != frame.Size;
                if (cached.RelativeSlot.IsEmpty)
                {
                    if (!fresh && !resized && elapsed < Stopwatch.Frequency * 8 &&
                        (!cached.Dirty || elapsed < Stopwatch.Frequency / 6)) return false;
                }
                else
                {
                    var candidate = cached.RelativeSlot;
                    if (candidate.Left + candidate.Width / 2 > cached.Frame.Width / 2)
                        candidate.Offset(frame.Width - cached.Frame.Width, 0);
                    candidate.Offset(frame.Location);
                    bool due = fresh || resized || elapsed >= Stopwatch.Frequency * 3 ||
                        (cached.Dirty && elapsed >= Stopwatch.Frequency / 6);
                    bool fits = frame.Contains(candidate) && !candidate.IntersectsWith(systemButtons) && FitsMonitor(candidate);
                    if (fits && !due)
                    {
                        slot = candidate;
                        return true;
                    }

                    // Recheck the known drag strip without hitting the app's minimize, maximize or close buttons.
                    bool timedOut = false;
                    if (fits && CustomCaption.IsDraggable(candidate, Scale(4, dpi),
                        (x, y) => Native.HitTest(hwnd, x, y), out timedOut))
                    {
                        StoreCustomSlot(hwnd, candidate, frame, dpi, style, direction, width, offset, now);
                        slot = candidate;
                        return true;
                    }
                    if (fresh || timedOut)
                    {
                        StoreCustomSlot(hwnd, Rectangle.Empty, frame, dpi, style, direction, width, offset, now);
                        customSlots[hwnd].Dirty = true;
                        return false;
                    }
                }
            }

            bool interrupted = false;
            var found = CustomCaption.Find(frame, dpi, width, offset, direction != 0,
                systemButtons.IsEmpty, (x, y) => Native.HitTest(hwnd, x, y), systemButtons, allowDragStrip: hasTitle,
                onInterrupted: () => interrupted = true);
            if (!found.IsEmpty && (!FitsMonitor(found) || found.IntersectsWith(systemButtons))) found = Rectangle.Empty;
            StoreCustomSlot(hwnd, found, frame, dpi, style, direction, width, offset, now);
            if (interrupted) customSlots[hwnd].Dirty = true;
            slot = found;
            return !found.IsEmpty;
        }

        private void StoreCustomSlot(IntPtr hwnd, Rectangle slot, Rectangle frame, uint dpi, uint style, uint direction,
            int width, int offset, long reviewedAt)
        {
            if (!slot.IsEmpty) slot.Offset(-frame.X, -frame.Y);
            customSlots[hwnd] = new CustomSlotCheck
            {
                RelativeSlot = slot, Frame = frame.Size, Dpi = dpi, Style = style, Direction = direction,
                Width = width, Offset = offset, ReviewedAt = reviewedAt
            };
        }

        private static bool FitsMonitor(Rectangle area)
        {
            var raw = new Native.Rect { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
            var monitor = Native.MonitorFromRect(ref raw, 0);
            var info = new Native.MonitorInfo { Size = Marshal.SizeOf(typeof(Native.MonitorInfo)) };
            return monitor != IntPtr.Zero && Native.GetMonitorInfo(monitor, ref info) && info.Monitor.Area.Contains(area);
        }

        internal static int Scale(int pixels, uint dpi) => (int)((pixels * dpi + 48) / 96);
    }

    internal static class StringList
    {
        internal static bool Contains(this List<string> values, string value, StringComparer comparer)
            => values.Exists(item => comparer.Equals(item, value));
    }
}
