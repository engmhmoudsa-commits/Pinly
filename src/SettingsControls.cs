using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Pinly
{
    internal sealed class SettingsButton : Button
    {
        private DesktopPalette palette;
        private bool hovered, pressed;
        internal int SectionIcon { get; set; } = -1;

        internal SettingsButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        internal void SetPalette(DesktopPalette value) { palette = value; Invalidate(); }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var preferred = base.GetPreferredSize(proposedSize);
            var measured = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            preferred.Width = Math.Max(preferred.Width, measured.Width + WindowPolicy.Scale(22, (uint)DeviceDpi));
            return preferred;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovered = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovered = pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (palette == null || palette.HighContrast || Width < 14 || Height < 14) { base.OnPaint(e); return; }
            int Scale(int n) => WindowPolicy.Scale(n, (uint)DeviceDpi);
            bool selected = Equals(Tag, "primary");
            bool nav = SectionIcon >= 0;
            Color background = Enabled ? selected ? palette.Accent : pressed ? palette.Border : hovered ? palette.Hover : BackColor : palette.Field;
            Color ink = Enabled ? selected ? palette.AccentInk : palette.Text : palette.Subtle;
            Color border = selected && Enabled ? palette.Accent : nav && !hovered ? background : palette.Border;
            var area = new Rectangle(1, 1, Width - 3, Height - 3);
            e.Graphics.Clear(Parent?.BackColor ?? BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = SettingSwitch.Round(area, Scale(5)))
            using (var fill = new SolidBrush(background))
            using (var stroke = new Pen(border))
            {
                e.Graphics.FillPath(fill, shape);
                e.Graphics.DrawPath(stroke, shape);
            }
            var text = Rectangle.Inflate(area, -Scale(6), 0);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            bool rtl = RightToLeft == RightToLeft.Yes;
            if (rtl) flags |= TextFormatFlags.RightToLeft;
            if (nav)
            {
                int edge = Scale(21), icon = Scale(14), top = (Height - icon) / 2;
                var glyph = new Rectangle(rtl ? text.Right - icon : text.Left, top, icon, icon);
                DrawSection(e.Graphics, glyph, ink, SectionIcon);
                if (rtl) { text.Width -= edge; flags |= TextFormatFlags.Right; }
                else { text.X += edge; text.Width -= edge; }
            }
            else flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(e.Graphics, Text, Font, text, ink, flags);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(area, -Scale(3), -Scale(3)), ink, background);
        }

        private static void DrawSection(Graphics graphics, Rectangle bounds, Color ink, int section)
        {
            int x = bounds.Left, y = bounds.Top, w = bounds.Width, h = bounds.Height;
            if (section == 1)
            {
                PinButton.DrawGlyph(graphics, bounds, 96, new ButtonPalette { Ink = ink, HighContrast = true }, false, false, false);
                return;
            }
            using (var pen = new Pen(ink, Math.Max(1, w / 12f)))
            {
                if (section == 0)
                {
                    for (int i = 0; i < 3; ++i)
                    {
                        int row = y + h * (i + 1) / 4;
                        int knob = x + w * (i % 2 == 0 ? 2 : 1) / 3;
                        graphics.DrawLine(pen, x, row, x + w, row);
                        graphics.DrawLine(pen, knob, row - 2, knob, row + 2);
                    }
                }
                else
                {
                    graphics.DrawRectangle(pen, x, y + 1, w, h - 2);
                    graphics.DrawLine(pen, x + w / 4, y + h / 2, x + w * 3 / 4, y + h / 2);
                }
            }
        }
    }

    internal sealed class SettingsChoice : ComboBox
    {
        private DesktopPalette palette;
        internal SettingsChoice()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            MinimumSize = new Size(108, 0);
        }

        internal void SetPalette(DesktopPalette value) { palette = value; Invalidate(); }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (palette == null || !palette.Dark || !IsHandleCreated) return;
            if (message.Msg == 0x000F)
            {
                using (var graphics = Graphics.FromHwnd(Handle)) PaintChrome(graphics);
            }
            else if ((message.Msg == 0x0317 || message.Msg == 0x0318) && message.WParam != IntPtr.Zero)
            {
                using (var graphics = Graphics.FromHdc(message.WParam)) PaintChrome(graphics);
            }
        }

        private void PaintChrome(Graphics graphics)
        {
            int width = WindowPolicy.Scale(20, (uint)DeviceDpi);
            if (Width <= width + 4 || Height < 6) return;
            bool rtl = RightToLeft == RightToLeft.Yes;
            int x = rtl ? 1 : Width - width - 1;
            int cx = x + width / 2, cy = Height / 2;
            using (var fill = new SolidBrush(palette.Field))
            using (var border = new Pen(Focused ? palette.Accent : palette.Border))
            using (var arrow = new Pen(Enabled ? palette.Text : palette.Subtle))
            {
                graphics.FillRectangle(fill, x, 1, width, Height - 2);
                graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
                graphics.DrawLines(arrow, new[] { new Point(cx - 3, cy - 1), new Point(cx, cy + 2), new Point(cx + 3, cy - 1) });
            }
        }
    }

    internal sealed class SettingsStepField : TableLayoutPanel
    {
        private readonly Panel viewport = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Tag = "field" };
        private readonly NumericUpDown input;
        internal decimal Value { get => input.Value; set => input.Value = value; }
        internal event EventHandler ValueChanged;

        internal SettingsStepField(int min, int max, string name, bool arabic)
        {
            ColumnCount = 3;
            RowCount = 1;
            Width = 126;
            Height = 31;
            Margin = Padding.Empty;
            Anchor = AnchorStyles.Right;
            RightToLeft = RightToLeft.No;
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            input = new NumericUpDown {
                Minimum = min, Maximum = max, BorderStyle = BorderStyle.None, AccessibleName = name,
                TextAlign = HorizontalAlignment.Center, RightToLeft = RightToLeft.No
            };
            viewport.Controls.Add(input);
            viewport.Resize += (_, __) => PositionInput();
            input.FontChanged += (_, __) => PositionInput();
            input.ValueChanged += (_, e) => ValueChanged?.Invoke(this, e);
            Controls.Add(Step("−", arabic ? "إنقاص " + name : "Decrease " + name, input.DownButton), 0, 0);
            Controls.Add(viewport, 1, 0);
            Controls.Add(Step("+", arabic ? "زيادة " + name : "Increase " + name, input.UpButton), 2, 0);
        }

        private void PositionInput()
        {
            var spinner = input.Controls.Cast<Control>().FirstOrDefault(control => !(control is TextBox));
            int extra = spinner?.Width ?? SystemInformation.VerticalScrollBarWidth;
            input.SetBounds(0, Math.Max(0, (viewport.Height - input.PreferredHeight) / 2),
                Math.Max(10, viewport.Width) + extra, input.PreferredHeight);
        }

        internal void SetPalette(DesktopPalette palette)
        {
            viewport.BackColor = palette.Field;
            PositionInput();
        }

        private static SettingsButton Step(string symbol, string name, Action action)
        {
            var button = new SettingsButton { Text = symbol, AccessibleName = name, Dock = DockStyle.Fill, Margin = Padding.Empty };
            button.Click += (_, __) => action();
            return button;
        }
    }
}
