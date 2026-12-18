using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Registry = Microsoft.Win32.Registry;

namespace Pinly
{
    internal sealed class SettingsForm : Form
    {
        private readonly Settings original;
        private readonly ComboBox language = DropDown(), theme = DropDown();
        private readonly NumericUpDown size = new NumericUpDown { Minimum = 24, Maximum = 48 };
        private readonly NumericUpDown offset = new NumericUpDown { Minimum = 0, Maximum = 32 };
        private readonly CheckBox startup = new CheckBox { AutoSize = true };
        private readonly CheckBox hotkey = new CheckBox { AutoSize = true };
        private readonly ListBox exclusions = new ListBox { HorizontalScrollbar = true, IntegralHeight = false, Dock = DockStyle.Fill };
        internal Settings Result;
        internal bool StartWithWindows => startup.Checked;

        internal SettingsForm(Settings current, bool start)
        {
            original = current;
            Font = new Font("Segoe UI", 9.5f);
            Text = T("Pinly Settings", "إعدادات Pinly");
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(530, 435);
            RightToLeft = current.Arabic ? RightToLeft.Yes : RightToLeft.No;
            RightToLeftLayout = current.Arabic;

            var outer = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 17, 22, 17), ColumnCount = 2, RowCount = 10 };
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            for (int row = 0; row < 7; row++) outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
            outer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
            outer.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

            language.Items.AddRange(new object[] { "English", "العربية" });
            theme.Items.AddRange(new object[] { T("Follow Windows", "حسب Windows"), T("Light", "فاتح"), T("Dark", "داكن") });
            startup.Text = T("Start Pinly when I sign in", "تشغيل Pinly عند تسجيل الدخول");
            hotkey.Text = T("Enable Ctrl + Alt + P", "تفعيل الاختصار Ctrl + Alt + P");
            AddRow(outer, 0, T("Language", "اللغة"), language);
            AddRow(outer, 1, T("Appearance", "المظهر"), theme);
            AddRow(outer, 2, T("Button width", "عرض الزر"), size);
            AddRow(outer, 3, T("Gap from caption buttons", "المسافة عن أزرار النافذة"), offset);
            AddRow(outer, 4, T("Windows startup", "بدء التشغيل"), startup);
            AddRow(outer, 5, T("Keyboard shortcut", "اختصار لوحة المفاتيح"), hotkey);

            Span(outer, LabelFor(T("Excluded applications", "التطبيقات المستثناة")), 6);
            Span(outer, exclusions, 7);
            var exclusionActions = Row();
            var add = MakeButton(T("Exclude an app…", "استثناء تطبيق…"), AddExclusion);
            var remove = MakeButton(T("Remove exclusion", "حذف الاستثناء"), delegate
            {
                if (exclusions.SelectedIndex >= 0) exclusions.Items.RemoveAt(exclusions.SelectedIndex);
            });
            exclusionActions.Controls.AddRange(new Control[] { add, remove });
            Span(outer, exclusionActions, 8);

            var actions = Row();
            var save = MakeButton(T("Save", "حفظ"), Save);
            var cancel = MakeButton(T("Cancel", "إلغاء"), () => DialogResult = DialogResult.Cancel);
            var reset = MakeButton(T("Reset defaults", "استعادة الافتراضيات"), () => Populate(new Settings(), false));
            actions.Controls.AddRange(new Control[] { save, cancel, reset });
            Span(outer, actions, 9);
            Controls.Add(outer);
            AcceptButton = save;
            CancelButton = cancel;
            Populate(current, start);
            if (!SystemInformation.HighContrast && Dark(current.Theme))
            {
                ApplyDark(this);
                Shown += delegate
                {
                    int enabled = 1;
                    if (Native.DwmSetWindowAttribute(Handle, Native.ImmersiveDark, ref enabled, 4) < 0)
                        Native.DwmSetWindowAttribute(Handle, 19, ref enabled, 4);
                };
            }
        }

        private string T(string en, string ar) => original.Text(en, ar);
        private static ComboBox DropDown() => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private static FlowLayoutPanel Row() => new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Dock = DockStyle.Fill };
        private static Label LabelFor(string value) => new Label { Text = value, AutoSize = true, Anchor = AnchorStyles.Left };
        private static Button MakeButton(string label, Action click)
        {
            var button = new Button { Text = label, AutoSize = true, MinimumSize = new Size(75, 28) };
            button.Click += delegate { click(); };
            return button;
        }

        private static void AddRow(TableLayoutPanel panel, int row, string label, Control field)
        {
            panel.Controls.Add(LabelFor(label), 0, row);
            field.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            if (field is NumericUpDown) field.Anchor = AnchorStyles.Left;
            panel.Controls.Add(field, 1, row);
        }

        private static void Span(TableLayoutPanel panel, Control control, int row)
        {
            panel.Controls.Add(control, 0, row);
            panel.SetColumnSpan(control, 2);
        }

        private void Populate(Settings value, bool start)
        {
            language.SelectedIndex = value.Arabic ? 1 : 0;
            theme.SelectedIndex = value.Theme == "light" ? 1 : value.Theme == "dark" ? 2 : 0;
            size.Value = value.ButtonSize;
            offset.Value = value.Offset;
            startup.Checked = start;
            hotkey.Checked = value.Hotkey;
            exclusions.Items.Clear();
            exclusions.Items.AddRange(value.Exclusions.ToArray());
        }

        private void AddExclusion()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = T("Select an application", "اختر تطبيقًا"),
                Filter = T("Applications", "التطبيقات") + " (*.exe)|*.exe",
                CheckFileExists = true,
                RestoreDirectory = true
            })
                if (dialog.ShowDialog(this) == DialogResult.OK &&
                    !exclusions.Items.Cast<string>().Contains(dialog.FileName, StringComparer.OrdinalIgnoreCase))
                    exclusions.Items.Add(dialog.FileName);
        }

        private void Save()
        {
            Result = new Settings
            {
                Language = language.SelectedIndex == 1 ? "ar" : "en", Theme = new[] { "system", "light", "dark" }[theme.SelectedIndex],
                ButtonSize = (int)size.Value, Offset = (int)offset.Value, Hotkey = hotkey.Checked, Paused = original.Paused,
                Exclusions = new List<string>(exclusions.Items.Cast<string>())
            };
            DialogResult = DialogResult.OK;
        }

        internal static bool Dark(string value)
        {
            if (value == "system")
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
            }
            return value == "dark";
        }

        private static void ApplyDark(Control control)
        {
            control.BackColor = control is ListBox || control is ComboBox || control is NumericUpDown
                ? Color.FromArgb(49, 49, 49) : Color.FromArgb(32, 32, 32);
            control.ForeColor = Color.FromArgb(245, 245, 245);
            if (control is Button button) { button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderColor = Color.DimGray; }
            if (control is ComboBox combo)
            {
                combo.FlatStyle = FlatStyle.Flat;
                combo.DrawMode = DrawMode.OwnerDrawFixed;
                combo.DrawItem += DrawDarkChoice;
            }
            foreach (Control child in control.Controls) ApplyDark(child);
        }

        private static void DrawDarkChoice(object sender, DrawItemEventArgs item)
        {
            if (item.Index < 0) return;
            var combo = (ComboBox)sender;
            bool selected = (item.State & DrawItemState.Selected) != 0;
            using (var brush = new SolidBrush(selected ? Color.FromArgb(65, 65, 65) : combo.BackColor))
                item.Graphics.FillRectangle(brush, item.Bounds);
            var bounds = Rectangle.Inflate(item.Bounds, -3, 0);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (combo.RightToLeft == RightToLeft.Yes) flags |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;
            TextRenderer.DrawText(item.Graphics, combo.GetItemText(combo.Items[item.Index]), combo.Font, bounds, combo.ForeColor, flags);
            item.DrawFocusRectangle();
        }
    }
}
