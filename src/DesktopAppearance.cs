using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Pinly
{
    internal sealed class DesktopPalette
    {
        internal readonly Color Canvas, Surface, Field, Text, Subtle, Border, Accent, AccentInk, Hover;
        internal readonly bool Dark, HighContrast;

        private DesktopPalette(bool dark, bool highContrast)
        {
            Dark = dark;
            HighContrast = highContrast;
            Canvas = dark ? Color.FromArgb(24, 27, 32) : Color.FromArgb(243, 246, 250);
            Surface = dark ? Color.FromArgb(33, 38, 46) : Color.White;
            Field = dark ? Color.FromArgb(26, 31, 38) : Color.FromArgb(249, 251, 253);
            Text = dark ? Color.FromArgb(240, 244, 250) : Color.FromArgb(24, 38, 55);
            Subtle = dark ? Color.FromArgb(172, 185, 204) : Color.FromArgb(75, 94, 116);
            Border = dark ? Color.FromArgb(65, 76, 91) : Color.FromArgb(208, 218, 230);
            Accent = dark ? Color.FromArgb(141, 199, 248) : Color.FromArgb(19, 87, 148);
            AccentInk = dark ? Color.FromArgb(17, 32, 47) : Color.White;
            Hover = dark ? Color.FromArgb(49, 64, 81) : Color.FromArgb(222, 237, 251);
            if (!highContrast) return;
            Canvas = Surface = Field = SystemColors.Window;
            Text = Subtle = SystemColors.WindowText;
            Border = SystemColors.WindowText;
            Accent = Hover = SystemColors.Highlight;
            AccentInk = SystemColors.HighlightText;
        }

        internal static DesktopPalette For(string theme) =>
            new DesktopPalette(SettingsForm.Dark(theme) && !SystemInformation.HighContrast, SystemInformation.HighContrast);

        internal void UpdateCaption(Form window, bool active)
        {
            if (!window.IsHandleCreated) return;
            int enabled = Dark ? 1 : 0;
            if (Native.DwmSetWindowAttribute(window.Handle, Native.ImmersiveDark, ref enabled, 4) < 0)
                Native.DwmSetWindowAttribute(window.Handle, 19, ref enabled, 4);
            if (Environment.OSVersion.Version.Build < 22000) return;

            // Keep the native caption and let Windows choose the inactive frame and high-contrast colors.
            int caption = active && !HighContrast ? ColorTranslator.ToWin32(Surface) : -1;
            int text = active && !HighContrast ? ColorTranslator.ToWin32(Text) : -1;
            Native.DwmSetWindowAttribute(window.Handle, Native.CaptionColor, ref caption, 4);
            Native.DwmSetWindowAttribute(window.Handle, Native.CaptionTextColor, ref text, 4);
        }

        internal void Apply(Control control, Color background)
        {
            control.ForeColor = Text;
            control.BackColor = background;
            if (control is SettingSwitch toggle) toggle.SetPalette(this);
            if (control is CaptionPreview preview) preview.SetPalette(this);
            if (control is SettingsChoice choice) choice.SetPalette(this);
            if (control is SettingsStepField step) step.SetPalette(this);
            if (control is SettingsButton settingsButton) settingsButton.SetPalette(this);
            if (control is ComboBox || control is ListBox || control is NumericUpDown)
                control.BackColor = Field;
            if (control is Button button)
            {
                bool primary = Equals(button.Tag, "primary");
                button.FlatStyle = FlatStyle.Flat;
                button.UseVisualStyleBackColor = false;
                button.BackColor = primary ? Accent : background;
                button.ForeColor = primary ? AccentInk : Text;
                button.FlatAppearance.BorderColor = primary ? Accent : Equals(button.Tag, "nav") ? background : Border;
                button.FlatAppearance.MouseOverBackColor = primary ? Accent : Hover;
                button.FlatAppearance.MouseDownBackColor = primary ? Accent : Border;
            }
            foreach (Control child in control.Controls)
                Apply(child, Equals(child.Tag, "surface") ? Surface : Equals(child.Tag, "field") ? Field : control.BackColor);
        }
    }

    // Native checkbox semantics are retained for Space, focus, and accessibility clients.
    internal sealed class SettingSwitch : CheckBox
    {
        private DesktopPalette palette;
        private bool hovered;

        internal SettingSwitch(string name)
        {
            AccessibleName = name;
            AccessibleRole = AccessibleRole.CheckButton;
            Size = new Size(54, 34);
            Anchor = AnchorStyles.Right;
            Margin = new Padding(2);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        internal void SetPalette(DesktopPalette value) { palette = value; Invalidate(); }
        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (palette == null) { base.OnPaint(e); return; }
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int h = WindowPolicy.Scale(22, (uint)DeviceDpi);
            int w = WindowPolicy.Scale(42, (uint)DeviceDpi);
            var track = new Rectangle((Width - w) / 2, (Height - h) / 2, w, h);
            using (var path = Round(track, h / 2))
            using (var fill = new SolidBrush(Checked ? palette.Accent : hovered ? palette.Hover : palette.Field))
            using (var pen = new Pen(Checked ? palette.Accent : palette.Subtle))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(pen, path);
            }
            int inset = Math.Max(3, h / 5), thumb = h - inset * 2;
            bool right = Checked ^ RightToLeft == RightToLeft.Yes;
            int x = right ? track.Right - inset - thumb : track.Left + inset;
            using (var fill = new SolidBrush(Checked ? palette.AccentInk : palette.Subtle))
                e.Graphics.FillEllipse(fill, x, track.Y + inset, thumb, thumb);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(track, 4, 4), palette.Text, BackColor);
        }

        internal static GraphicsPath Round(Rectangle area, int radius)
        {
            var path = new GraphicsPath();
            int diameter = Math.Max(2, radius * 2);
            path.AddArc(area.Left, area.Top, diameter, diameter, 180, 90);
            path.AddArc(area.Right - diameter, area.Top, diameter, diameter, 270, 90);
            path.AddArc(area.Right - diameter, area.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(area.Left, area.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    internal sealed class CaptionPreview : Button
    {
        private DesktopPalette palette;
        private readonly bool arabic;
        private int width = 38, gap = 2;
        private bool pinned, hover;
        internal Rectangle PinBounds { get; private set; }
        internal bool Pinned => pinned;

        internal CaptionPreview(bool arabic)
        {
            this.arabic = arabic;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleDescription = arabic ? "معاينة محلية لتغيير شكل الدبوس" : "Local preview of the title-bar pin";
            Cursor = Cursors.Hand;
            Height = 110;
            Dock = DockStyle.Fill;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            RefreshName();
        }

        private void RefreshName() => AccessibleName = arabic
            ? pinned ? "معاينة الدبوس، مثبّت" : "معاينة الدبوس، غير مثبّت"
            : pinned ? "Pin preview, pinned" : "Pin preview, unpinned";

        internal void SetPalette(DesktopPalette value) { palette = value; Invalidate(); }
        internal void UpdateGeometry(int size, int offset) { width = size; gap = offset; Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }

        protected override void OnClick(EventArgs e)
        {
            pinned = !pinned;
            RefreshName();
            Invalidate();
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (palette == null) { base.OnPaint(e); return; }
            int S(int n) => WindowPolicy.Scale(n, (uint)DeviceDpi);
            var canvas = new Rectangle(0, 0, Width - 1, Height - 1);
            if (canvas.Width < S(220) || canvas.Height < S(50)) return;
            e.Graphics.Clear(palette.Field);
            using (var border = new Pen(palette.Border))
            using (var bar = new SolidBrush(palette.Surface))
            {
                e.Graphics.FillRectangle(bar, 1, 1, canvas.Width - 1, S(36));
                e.Graphics.DrawRectangle(border, canvas);
                e.Graphics.DrawLine(border, 1, S(37), canvas.Right - 1, S(37));
            }
            int cell = S(29), controls = cell * 3, buttonWidth = S(width);
            int strip = arabic ? S(5) : Width - controls - S(5);
            int x = arabic ? strip + controls + S(gap) : strip - S(gap) - buttonWidth;
            PinBounds = new Rectangle(x, S(5), buttonWidth, S(27));
            using (var pen = new Pen(palette.Text, Math.Max(1, S(1))))
            {
                for (int i = 0; i < 3; ++i)
                {
                    int cx = strip + cell * i + cell / 2, cy = S(18), r = S(4);
                    int glyph = arabic ? 2 - i : i;
                    if (glyph == 0) e.Graphics.DrawLine(pen, cx - r, cy + 1, cx + r, cy + 1);
                    if (glyph == 1) e.Graphics.DrawRectangle(pen, cx - r, cy - r, r * 2, r * 2);
                    if (glyph == 2)
                    {
                        e.Graphics.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                        e.Graphics.DrawLine(pen, cx + r, cy - r, cx - r, cy + r);
                    }
                }
            }
            if (hover)
            {
                using (var fill = new SolidBrush(palette.Hover)) e.Graphics.FillRectangle(fill, PinBounds);
            }
            PinButton.DrawGlyph(e.Graphics, PinBounds, (uint)DeviceDpi,
                new ButtonPalette { Ink = palette.Text, Accent = palette.Accent, HighContrast = palette.HighContrast }, pinned, pinned, false);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            if (arabic) flags |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;
            var title = arabic ? Rectangle.FromLTRB(PinBounds.Right + S(8), 1, Width - S(13), S(36))
                : Rectangle.FromLTRB(S(13), 1, PinBounds.Left - S(8), S(36));
            TextRenderer.DrawText(e.Graphics, arabic ? "نافذة معاينة" : "Preview window", Font, title, palette.Text, flags);
            string message = arabic ? pinned ? "مثبّت · اضغط للتجربة" : "غير مثبّت · اضغط للتجربة"
                : pinned ? "Pinned · Click to try" : "Unpinned · Click to try";
            var body = Rectangle.FromLTRB(S(15), S(39), Width - S(15), Height - S(4));
            TextRenderer.DrawText(e.Graphics, message, Font, body, palette.Subtle, flags);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(canvas, -3, -3), palette.Text, palette.Field);
        }
    }

    internal sealed class TrayRenderer : ToolStripProfessionalRenderer
    {
        private readonly DesktopPalette palette;
        internal TrayRenderer(DesktopPalette value) : base(new TrayColors(value))
        {
            palette = value;
            RoundedEdges = false;
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected && !e.Item.Pressed) return;
            if (palette.HighContrast) { base.OnRenderMenuItemBackground(e); return; }
            var area = new Rectangle(3, 1, e.Item.Width - 7, e.Item.Height - 3);
            if (area.Width <= 12 || area.Height <= 12) return;
            using (var path = SettingSwitch.Round(area, 5))
            using (var brush = new SolidBrush(palette.Hover))
                e.Graphics.FillPath(brush, path);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item.Enabled ? palette.Text : palette.Subtle;
            base.OnRenderArrow(e);
        }

        private sealed class TrayColors : ProfessionalColorTable
        {
            private readonly DesktopPalette palette;
            internal TrayColors(DesktopPalette value) { palette = value; UseSystemColors = value.HighContrast; }
            public override Color ToolStripDropDownBackground => palette.Surface;
            public override Color ImageMarginGradientBegin => palette.Surface;
            public override Color ImageMarginGradientMiddle => palette.Surface;
            public override Color ImageMarginGradientEnd => palette.Surface;
            public override Color MenuItemSelected => palette.Hover;
            public override Color MenuBorder => palette.Border;
            public override Color SeparatorDark => palette.Border;
            public override Color SeparatorLight => palette.Surface;
        }
    }
}
