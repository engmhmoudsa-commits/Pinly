using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Pinly
{
    internal struct ButtonPalette : IEquatable<ButtonPalette>
    {
        internal Color Ink, Accent;
        internal bool HighContrast;
        public bool Equals(ButtonPalette other) => Ink == other.Ink && Accent == other.Accent && HighContrast == other.HighContrast;

        internal static ButtonPalette For(IntPtr target, string theme, bool active)
        {
            if (SystemInformation.HighContrast)
                return new ButtonPalette { Ink = SystemColors.WindowText, Accent = SystemColors.HotTrack, HighContrast = true };

            bool dark = theme == "dark";
            if (theme == "system")
            {
                int result = Native.DwmGetWindowAttribute(target, Native.ImmersiveDark, out uint immersive, 4);
                if (result < 0)
                    result = Native.DwmGetWindowAttribute(target, 19, out immersive, 4);
                dark = result >= 0 && immersive != 0;
            }
            Color accent = Color.FromArgb(0, 103, 192);
            if (Native.DwmGetColorizationColor(out uint argb, out _) >= 0)
                accent = Color.FromArgb(255, (int)(argb >> 16 & 255), (int)(argb >> 8 & 255), (int)(argb & 255));
            Color background = dark ? Color.FromArgb(32, 32, 32) : Color.FromArgb(249, 249, 249);
            if (theme == "system" && Native.DwmGetWindowAttribute(target, Native.CaptionColor, out uint frame, 4) >= 0 &&
                frame <= 0xFFFFFF)
                background = FromColorRef(frame);
            else if (theme == "system" && active && CaptionUsesAccent())
                background = accent;

            Color ink = Luminance(background) > 0.37 ? Color.FromArgb(28, 28, 28) : Color.White;
            if (theme == "system" && Native.DwmGetWindowAttribute(target, Native.CaptionTextColor, out uint text, 4) >= 0 &&
                text <= 0xFFFFFF && Contrast(FromColorRef(text), background) >= 4.5)
                ink = FromColorRef(text);
            for (int i = 0; i < 6 && Contrast(accent, background) < 4.5; i++) accent = Mix(accent, ink);
            return new ButtonPalette { Ink = ink, Accent = accent };
        }

        private static bool CaptionUsesAccent()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM"))
                return key?.GetValue("ColorPrevalence") is int value && value != 0;
        }

        private static Color FromColorRef(uint color) => Color.FromArgb((int)(color & 255), (int)(color >> 8 & 255), (int)(color >> 16 & 255));
        private static Color Mix(Color a, Color b) => Color.FromArgb((a.R + b.R) / 2, (a.G + b.G) / 2, (a.B + b.B) / 2);
        private static double Contrast(Color a, Color b) => (Math.Max(Luminance(a), Luminance(b)) + 0.05) /
            (Math.Min(Luminance(a), Luminance(b)) + 0.05);
        internal static Color GlyphOutline(Color ink)
            => Color.FromArgb(225, Luminance(ink) < 0.38 ? Color.White : Color.Black);

        private static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        private static double Linear(byte component)
        {
            double value = component / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }

    internal sealed class PinButton : NativeWindow, IDisposable
    {
        private readonly Action<IntPtr> clicked;
        private readonly IntPtr target;
        private Rectangle bounds;
        private ButtonPalette palette;
        private bool hover, pressed, visible, pinned, managed, drawn;
        private uint dpi;
        internal bool Visible => visible;

        internal PinButton(IntPtr target, Action<IntPtr> clicked)
        {
            this.target = target;
            this.clicked = clicked;
            CreateHandle(new CreateParams
            {
                Caption = "Pinly caption button", Style = unchecked((int)Native.Popup),
                ExStyle = (int)(Native.Tool | Native.NoActivate | Native.Layered)
            });
        }

        internal void Present(Rectangle rectangle, uint dpi, ButtonPalette palette, bool pinned, bool managed)
        {
            bool redraw = !drawn || bounds.Size != rectangle.Size || this.dpi != dpi || this.pinned != pinned ||
                this.managed != managed || !this.palette.Equals(palette);
            bool move = bounds.Location != rectangle.Location;
            bounds = rectangle;
            this.dpi = dpi;
            this.palette = palette;
            this.pinned = pinned;
            this.managed = managed;
            if (redraw) drawn = PaintSurface();
            if (!drawn) { Hide(); return; }

            visible = visible && Native.IsWindowVisible(Handle);
            bool topmost = Native.IsTopmost(target);
            bool sameBand = Native.IsTopmost(Handle) == topmost;
            bool inPlace = sameBand && Native.VisibleNeighbour(target, Native.Previous) == Handle;
            if (inPlace && visible && (!move || redraw)) return;

            // Use the actual Win32 neighbour when inserting. Use visible neighbours only to skip redundant moves.
            IntPtr previous = Native.GetWindow(target, Native.Previous);
            if (previous == Handle)
            {
                if (sameBand) inPlace = true;
                else previous = Native.GetWindow(Handle, Native.Previous);
            }
            if (previous == IntPtr.Zero || Native.IsTopmost(previous) != topmost)
                previous = topmost ? Native.Topmost : sameBand ? IntPtr.Zero : Native.NotTopmost;

            uint flags = Native.NoSize | Native.StayInactive | Native.NoOwnerZOrder | Native.NoChanging | Native.DeferErase;
            if (!move || redraw) flags |= Native.NoMove;
            if (inPlace) flags |= Native.NoZOrder;
            if (!visible) flags |= Native.Show;
            if (!Native.SetWindowPos(Handle, previous, bounds.X, bounds.Y, 0, 0, flags))
            {
                if (move && !redraw) drawn = false;
                Hide();
                return;
            }
            visible = true;
            if (Native.VisibleNeighbour(Handle, Native.Next) != target) Hide();
        }

        internal void Hide()
        {
            if (visible || Native.IsWindowVisible(Handle))
                Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                    Native.Place | Native.NoZOrder | Native.DeferErase | Native.Hide);
            if (hover || pressed) drawn = false;
            hover = pressed = visible = false;
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.MouseActivate: m.Result = new IntPtr(3); return; // MA_NOACTIVATE
                case Native.NcHitTest: m.Result = new IntPtr(1); return; // HTCLIENT
                case Native.MouseMove:
                    if (!hover)
                    {
                        hover = true;
                        var tracking = new Native.MouseTracking
                        {
                            Size = Marshal.SizeOf(typeof(Native.MouseTracking)), Flags = 2, Window = Handle
                        };
                        Native.TrackMouseEvent(ref tracking);
                        drawn = PaintSurface();
                    }
                    return;
                case Native.CancelMode:
                case Native.MouseLeave:
                    bool changed = hover || pressed;
                    hover = pressed = false;
                    if (visible && changed) drawn = PaintSurface();
                    return;
                case Native.LeftDown:
                    if (visible && !pressed) { pressed = true; drawn = PaintSurface(); }
                    return;
                case Native.LeftUp:
                    if (pressed)
                    {
                        pressed = false;
                        drawn = PaintSurface();
                        if (visible && Native.GetCursorPos(out var point) && bounds.Contains(point.X, point.Y))
                            clicked(target);
                    }
                    return;
                case 0x02E0: return; // Geometry is supplied in physical pixels by the target layout.
            }
            base.WndProc(ref m);
        }

        private bool PaintSurface()
        {
            if (bounds.IsEmpty || Handle == IntPtr.Zero) return false;
            IntPtr dc = Native.CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return false;
            IntPtr dib = IntPtr.Zero, previous = IntPtr.Zero;
            try
            {
                var info = new Native.BitmapInfo
                {
                    Size = 40, Width = bounds.Width, // BITMAPINFOHEADER size, excluding the trailing color entry.
                    Height = -bounds.Height, Planes = 1, BitCount = 32
                };
                dib = Native.CreateDIBSection(dc, ref info, 0, out var pixels, IntPtr.Zero, 0);
                if (dib == IntPtr.Zero) return false;
                previous = Native.SelectObject(dc, dib);
                if (previous == IntPtr.Zero || previous == new IntPtr(-1)) return false;
                using (var bitmap = new Bitmap(bounds.Width, bounds.Height, bounds.Width * 4, PixelFormat.Format32bppPArgb, pixels))
                using (var graphics = Graphics.FromImage(bitmap))
                    Draw(graphics);
                var position = new Native.PointL(bounds.X, bounds.Y);
                var size = new Native.PointL(bounds.Width, bounds.Height);
                var origin = new Native.PointL();
                var blend = new Native.Blend { Alpha = 255, Format = 1 };
                return Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref position, ref size, dc, ref origin, 0, ref blend, 2);
            }
            finally
            {
                if (previous != IntPtr.Zero && previous != new IntPtr(-1)) Native.SelectObject(dc, previous);
                if (dib != IntPtr.Zero) Native.DeleteObject(dib);
                Native.DeleteDC(dc);
            }
        }

        private void Draw(Graphics graphics)
        {
            // A 1/255 alpha fill keeps the native-sized hit rectangle while preserving the caption beneath.
            Color background = Color.FromArgb(pressed ? 48 : hover ? 29 : 1, palette.Ink);
            if (palette.HighContrast && hover) background = SystemColors.Highlight;
            graphics.Clear(background);
            DrawGlyph(graphics, new Rectangle(Point.Empty, bounds.Size), dpi, palette, pinned, managed, hover);
        }

        internal static void DrawGlyph(Graphics graphics, Rectangle bounds, uint dpi, ButtonPalette palette,
            bool pinned, bool managed, bool hover)
        {
            var state = graphics.Save();
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.TranslateTransform(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
            float physical = Math.Min(WindowPolicy.Scale(17, dpi), bounds.Height - 4);
            graphics.ScaleTransform(physical / 16, physical / 16);
            graphics.RotateTransform(pinned ? 0 : 38);
            Color ink = pinned ? palette.Accent : palette.Ink;
            if (palette.HighContrast && hover) ink = SystemColors.HighlightText;
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(ink))
            using (var pen = new Pen(ink, 1.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                path.AddLines(new[]
                {
                    new PointF(-3.7f, -6), new PointF(3.7f, -6), new PointF(2.6f, -4.7f),
                    new PointF(2.6f, -1.2f), new PointF(4.6f, 1.2f), new PointF(4.6f, 2.1f),
                    new PointF(-4.6f, 2.1f), new PointF(-4.6f, 1.2f), new PointF(-2.6f, -1.2f),
                    new PointF(-2.6f, -4.7f)
                });
                path.CloseFigure();
                if (!palette.HighContrast)
                {
                    // An application can draw a dark title bar even when Windows reports a light caption palette.
                    using (var outline = new Pen(ButtonPalette.GlyphOutline(ink), 3.0f)
                    {
                        StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
                    })
                    {
                        graphics.DrawPath(outline, path);
                        graphics.DrawLine(outline, 0, 2.4f, 0, 7);
                    }
                }
                if (managed) graphics.FillPath(brush, path);
                graphics.DrawPath(pen, path);
                graphics.DrawLine(pen, 0, 2.4f, 0, 7);
            }
            graphics.Restore(state);
        }

        public void Dispose() { if (Handle != IntPtr.Zero) DestroyHandle(); }
    }
}
