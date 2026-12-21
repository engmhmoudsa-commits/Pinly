using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Registry = Microsoft.Win32.Registry;

namespace Pinly
{
    internal sealed class SettingsForm : Form
    {
        private readonly Settings original;
        private readonly Font bodyFont = new Font("Segoe UI", 10), headingFont = new Font("Segoe UI", 22, FontStyle.Bold);
        private readonly Font sectionFont = new Font("Segoe UI", 12, FontStyle.Bold);
        private readonly Bitmap logo;
        private readonly SettingsChoice language = new SettingsChoice(), theme = new SettingsChoice();
        private readonly SettingsStepField size, offset;
        private readonly SettingSwitch startup, hotkey;
        private readonly Label shortcutLabel;
        private readonly Func<Settings, bool, bool> commit;
        private int shortcut;
        private readonly CaptionPreview preview;
        private readonly ListBox exclusions = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
        private readonly Panel content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(17, 4, 17, 7) };
        private readonly Label pageTitle = new Label { Dock = DockStyle.Fill };
        private readonly Label subtitle = new Label { Dock = DockStyle.Fill };
        private readonly Button[] navigation = new Button[3];
        private readonly Panel[] pages = new Panel[3];
        private readonly string[] names, descriptions;
        private readonly Button removeExclusion;
        private DesktopPalette palette;
        private int selected;
        internal Settings Result;
        internal bool StartWithWindows => startup.Checked;

        internal SettingsForm(Settings current, bool start, Func<Settings, bool, bool> commit = null)
        {
            original = current;
            this.commit = commit;
            names = new[] { T("General", "عام"), T("Pin appearance", "مظهر الدبوس"), T("Exclusions", "الاستثناءات") };
            descriptions = new[] {
                T("Language and how Pinly starts and responds.", "لغة Pinly وخيارات تشغيله والتحكم فيه."),
                T("Choose a theme and try the pin before saving.", "اختر المظهر وجرّب الدبوس قبل الحفظ."),
                T("Choose applications where Pinly stays out of the way.", "حدّد التطبيقات التي تريد استثناءها من Pinly.")
            };
            Font = bodyFont;
            Text = T("Pinly Settings", "إعدادات Pinly");
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            logo = Icon?.ToBitmap();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(760, 525);
            MinimumSize = new Size(490, 385);
            MinimizeBox = false;
            MaximizeBox = false;
            RightToLeft = current.Arabic ? RightToLeft.Yes : RightToLeft.No;
            RightToLeftLayout = current.Arabic;

            startup = new SettingSwitch(T("Start Pinly when I sign in", "تشغيل Pinly عند تسجيل الدخول"));
            hotkey = new SettingSwitch(T("Enable keyboard shortcut", "تفعيل اختصار لوحة المفاتيح")) { Enabled = KeyboardShortcut.Available };
            if (KeyboardShortcut.Available)
            {
                shortcutLabel = LabelFor("", bodyFont, "subtle");
                shortcutLabel.RightToLeft = RightToLeft.No;
                shortcutLabel.TextAlign = current.Arabic ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            }
            var shortcutActions = Actions();
            shortcutActions.Enabled = KeyboardShortcut.Available;
            shortcutActions.Controls.Add(ButtonFor(T("Change shortcut…", "تغيير الاختصار…"), ChangeShortcut));
            shortcutActions.Controls.Add(ButtonFor(T("Restore default", "استعادة الافتراضي"),
                () => ShowShortcut(KeyboardShortcut.Default)));
            preview = new CaptionPreview(current.Arabic);
            language.AccessibleName = T("Language", "اللغة");
            theme.AccessibleName = T("Color mode", "وضع الألوان");
            size = new SettingsStepField(24, 48, T("Pin width", "عرض الدبوس"), current.Arabic);
            offset = new SettingsStepField(0, 32, T("Gap from window controls", "المسافة عن أزرار النافذة"), current.Arabic);
            exclusions.AccessibleName = T("Excluded applications", "التطبيقات المستثناة");
            language.Items.AddRange(new object[] { "English", "العربية" });
            theme.Items.AddRange(new object[] { T("Follow Windows", "حسب Windows"), T("Light", "فاتح"), T("Dark", "داكن") });
            theme.DrawItem += DrawChoice;
            language.DrawItem += DrawChoice;

            var general = CreatePage(
                Card(T("Language", "اللغة"), T("Interface language", "لغة الواجهة"), language),
                Card(T("Startup and shortcut", "بدء التشغيل والاختصار"),
                    Setting(T("Start at sign-in", "تشغيل عند تسجيل الدخول"),
                        T("Load the tray icon when you sign in to Windows.", "اعرض الأيقونة بجانب الساعة عند تسجيل الدخول."), startup),
                    Setting(T("Keyboard shortcut", "اختصار لوحة المفاتيح"),
                        KeyboardShortcut.Available
                            ? T("Toggle the pin for the active window.", "بدّل تثبيت النافذة النشطة.")
                            : T("Available in a future release", "ستتوفر في إصدار قادم"), hotkey),
                    shortcutLabel, shortcutActions));

            var appearance = CreatePage(
                Card(T("Theme", "المظهر"), T("Color mode", "وضع الألوان"), theme),
                PreviewCard(),
                Card(T("Dimensions", "الأبعاد"),
                    Setting(T("Pin width", "عرض الدبوس"), T("24–48 px at standard scale", "من 24 إلى 48 بكسل بالمقياس القياسي"), size),
                    Setting(T("Gap from window controls", "المسافة عن أزرار النافذة"),
                        T("0–32 px at standard scale", "من 0 إلى 32 بكسل بالمقياس القياسي"), offset)));

            removeExclusion = ButtonFor(T("Remove", "حذف المحدد"), () =>
            {
                if (exclusions.SelectedIndex >= 0) exclusions.Items.RemoveAt(exclusions.SelectedIndex);
            });
            removeExclusion.Enabled = false;
            exclusions.SelectedIndexChanged += (_, __) => removeExclusion.Enabled = exclusions.SelectedIndex >= 0;
            var exclusionButtons = Actions();
            exclusionButtons.Controls.Add(ButtonFor(T("Add app…", "إضافة تطبيق…"), AddExclusion));
            exclusionButtons.Controls.Add(removeExclusion);
            var exclusionCard = Card(T("Excluded applications", "التطبيقات المستثناة"),
                LabelFor(T("Choose an executable to hide its pin and exclude it from the tray list.",
                    "اختر ملف تشغيل لإخفاء دبوس تطبيقه واستثنائه من قائمة الأيقونة."), bodyFont, "subtle"),
                exclusions, exclusionButtons);
            exclusionCard.RowStyles[2].Height = 152;
            pages[0] = general;
            pages[1] = appearance;
            pages[2] = CreatePage(exclusionCard);

            pageTitle.Font = headingFont;
            pageTitle.TextAlign = ContentAlignment.BottomLeft;
            pageTitle.AccessibleRole = AccessibleRole.StaticText;
            subtitle.TextAlign = ContentAlignment.MiddleLeft;
            subtitle.Tag = "subtle";
            var heading = Grid(new Padding(17, 7, 17, 6));
            heading.Dock = DockStyle.Fill;
            Row(heading, pageTitle, 44);
            Row(heading, subtitle, 27);

            var main = Grid(Padding.Empty);
            main.Dock = DockStyle.Fill;
            Row(main, heading, 82);
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.Controls.Add(content, 0, 1);

            var rail = Grid(new Padding(10, 13, 10, 0));
            rail.Tag = "surface";
            rail.Dock = DockStyle.Fill;
            var brand = new PictureBox { Image = logo, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(46, 46), Anchor = AnchorStyles.None, TabStop = false };
            Row(rail, brand, 48);
            var name = LabelFor("Pinly", sectionFont);
            name.TextAlign = ContentAlignment.MiddleCenter;
            Row(rail, name, 29);
            for (int index = 0; index < navigation.Length; index++)
            {
                int page = index;
                var item = ButtonFor(index == 1 ? T("Appearance", "المظهر") : names[index], () => SelectPage(page));
                item.SectionIcon = index;
                item.Dock = DockStyle.Fill;
                item.TextAlign = ContentAlignment.MiddleLeft;
                item.Padding = new Padding(8, 0, 8, 0);
                item.AccessibleName = names[index];
                navigation[index] = item;
                Row(rail, item, 40);
            }

            rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            rail.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, rail.RowStyles.Count - 1);

            var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 151));
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            columns.Controls.Add(rail, 0, 0);
            columns.Controls.Add(main, 1, 0);

            var save = ButtonFor(T("Save", "حفظ"), Save, true);
            var cancel = ButtonFor(T("Cancel", "إلغاء"), () => DialogResult = DialogResult.Cancel);
            var reset = ButtonFor(T("Reset", "إعادة ضبط"), () => Populate(new Settings(), false));
            reset.AccessibleName = T("Reset defaults", "استعادة الافتراضيات");
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Tag = "surface", Padding = new Padding(14, 8, 14, 8) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            var secondary = Actions();
            secondary.Controls.Add(reset);
            var primary = Actions();
            primary.FlowDirection = FlowDirection.RightToLeft;
            primary.Controls.Add(save);
            primary.Controls.Add(cancel);
            footer.Controls.Add(secondary, 0, 0);
            footer.Controls.Add(primary, 1, 0);

            var shell = Grid(Padding.Empty);
            shell.Dock = DockStyle.Fill;
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.Controls.Add(columns, 0, 0);
            Row(shell, footer, 53);
            Controls.Add(shell);
            AcceptButton = save;
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            Populate(current, start);
            size.ValueChanged += (_, __) => UpdatePreview();
            offset.ValueChanged += (_, __) => UpdatePreview();
            theme.SelectedIndexChanged += (_, __) => ApplyPalette();
            SelectPage(0);
            Shown += (_, __) => FitToMonitor();
            Activated += (_, __) => palette.UpdateCaption(this, true);
            Deactivate += (_, __) => palette.UpdateCaption(this, false);
            DpiChanged += (_, __) => BeginInvoke((Action)FitToMonitor);
        }

        private void FitToMonitor()
        {
            var work = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(WindowPolicy.Scale(490, (uint)DeviceDpi), work.Width),
                Math.Min(WindowPolicy.Scale(385, (uint)DeviceDpi), work.Height));
            if (Width > work.Width || Height > work.Height)
                Bounds = new Rectangle(work.X, work.Y, Math.Min(Width, work.Width), Math.Min(Height, work.Height));
            palette.UpdateCaption(this, ActiveForm == this);
        }

        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if (message.Msg == 0x001A && palette != null && Theme == "system")
            {
                bool contrast = SystemInformation.HighContrast;
                if (palette.HighContrast != contrast || palette.Dark != (!contrast && Dark("system"))) ApplyPalette();
            }
        }

        private string T(string en, string ar) => original.Text(en, ar);
        private string Theme => new[] { "system", "light", "dark" }[Math.Max(theme.SelectedIndex, 0)];
        private FlowLayoutPanel Actions() => new FlowLayoutPanel {
            Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty,
            FlowDirection = FlowDirection.LeftToRight
        };

        private Label LabelFor(string text, Font font, string tag = null) => new Label {
            Text = text, Font = font, Tag = tag, Dock = DockStyle.Fill, Margin = Padding.Empty, AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft
        };

        private static SettingsButton ButtonFor(string text, Action click, bool primary = false)
        {
            var button = new SettingsButton { Text = text, AutoSize = true, MinimumSize = new Size(88, 32), Tag = primary ? "primary" : null };
            button.Click += (_, __) => click();
            return button;
        }

        private static TableLayoutPanel Grid(Padding padding)
        {
            var table = new TableLayoutPanel { ColumnCount = 1, Padding = padding, Margin = Padding.Empty };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        private static void Row(TableLayoutPanel grid, Control control, int height)
        {
            int row = grid.RowStyles.Count;
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            grid.Controls.Add(control, 0, row);
        }

        private Panel CreatePage(params TableLayoutPanel[] cards)
        {
            var stack = Grid(Padding.Empty);
            stack.Dock = DockStyle.Top;
            stack.AutoSize = true;
            stack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            foreach (var card in cards)
                Row(stack, card, (int)card.RowStyles.Cast<RowStyle>().Sum(row => row.Height) + 21);
            var page = new Panel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            page.Controls.Add(stack);
            return page;
        }

        private TableLayoutPanel Card(string title, params Control[] rows)
        {
            var card = Grid(new Padding(12, 5, 12, 7));
            card.Tag = "surface";
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(0, 0, 0, 8);
            Row(card, LabelFor(title, sectionFont), 28);
            foreach (var row in rows)
                if (row != null) Row(card, row, row is Label ? 25 : row is FlowLayoutPanel ? 39 : 45);
            return card;
        }

        private TableLayoutPanel Card(string title, string text, Control input) =>
            Card(title, Setting(text, null, input));

        private TableLayoutPanel PreviewCard()
        {
            var card = Card(T("Live preview", "معاينة مباشرة"), preview);
            card.RowStyles[1].Height = 82;
            return card;
        }

        private TableLayoutPanel Setting(string heading, string detail, Control input)
        {
            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, input is SettingSwitch ? 62 : 147));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var text = Grid(Padding.Empty);
            text.Dock = DockStyle.Fill;
            Row(text, LabelFor(heading, bodyFont), detail == null ? 43 : 22);
            if (detail != null) Row(text, LabelFor(detail, bodyFont, "subtle"), 21);
            input.Anchor = AnchorStyles.Right;
            if (input is ComboBox) input.Width = 142;
            row.Controls.Add(text, 0, 0);
            row.Controls.Add(input, 1, 0);
            return row;
        }

        internal void SelectPage(int page)
        {
            selected = page;
            content.SuspendLayout();
            content.Controls.Clear();
            content.Controls.Add(pages[page]);
            content.AutoScrollPosition = Point.Empty;
            pageTitle.Text = names[page];
            subtitle.Text = descriptions[page];
            ApplyPalette();
            content.ResumeLayout();
        }

        private void ApplyPalette()
        {
            palette = DesktopPalette.For(Theme);
            for (int index = 0; index < navigation.Length; index++)
            {
                navigation[index].Tag = index == selected ? "primary" : "nav";
                navigation[index].AccessibleDescription = index == selected ? T("Current section", "القسم الحالي") : null;
            }
            palette.Apply(this, palette.Canvas);
            ApplySubtle(this);
            if (IsHandleCreated) palette.UpdateCaption(this, ActiveForm == this);
            UpdatePreview();
        }

        private void ApplySubtle(Control control)
        {
            if (Equals(control.Tag, "subtle")) control.ForeColor = palette.Subtle;
            foreach (Control child in control.Controls) ApplySubtle(child);
        }

        private void UpdatePreview() => preview.UpdateGeometry((int)size.Value, (int)offset.Value);

        private void Populate(Settings value, bool start)
        {
            language.SelectedIndex = value.Arabic ? 1 : 0;
            theme.SelectedIndex = value.Theme == "light" ? 1 : value.Theme == "dark" ? 2 : 0;
            size.Value = value.ButtonSize;
            offset.Value = value.Offset;
            startup.Checked = start;
            hotkey.Checked = KeyboardShortcut.Available && value.Hotkey;
            ShowShortcut(value.Shortcut);
            exclusions.Items.Clear();
            exclusions.Items.AddRange(value.Exclusions.ToArray());
        }

        private void ShowShortcut(int code)
        {
            shortcut = code;
            if (shortcutLabel == null) return;
            shortcutLabel.Text = KeyboardShortcut.Display(code);
            shortcutLabel.AccessibleName = T("Current shortcut: ", "الاختصار الحالي: ") + shortcutLabel.Text;
        }

        private void ChangeShortcut()
        {
            using (var capture = new ShortcutCapture(original, Theme))
                if (capture.ShowDialog(this) == DialogResult.OK) ShowShortcut(capture.SelectedCode);
        }

        internal void ShortcutUnavailable(int code)
        {
            SelectPage(0);
            string keys = KeyboardShortcut.Display(code);
            var message = T(keys + " is reserved by Windows or already in use. The previous shortcut was kept.",
                "هذا الاختصار محجوز لـ Windows أو مستخدم بالفعل. تم الاحتفاظ بالاختصار السابق.\n" + keys);
            MessageBox.Show(this, message, T("Keyboard shortcut unavailable", "الاختصار غير متاح"),
                MessageBoxButtons.OK, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button1, original.Arabic ? MessageBoxOptions.RtlReading : 0);
        }

        private void AddExclusion()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = T("Select an application", "اختر تطبيقًا"),
                Filter = T("Applications", "التطبيقات") + " (*.exe)|*.exe",
                CheckFileExists = true, RestoreDirectory = true
            })
                if (dialog.ShowDialog(this) == DialogResult.OK &&
                    !exclusions.Items.Cast<string>().Contains(dialog.FileName, StringComparer.OrdinalIgnoreCase))
                {
                    exclusions.SelectedIndex = exclusions.Items.Add(dialog.FileName);
                }
        }

        private void Save()
        {
            Result = new Settings
            {
                Language = language.SelectedIndex == 1 ? "ar" : "en", Theme = Theme,
                ButtonSize = (int)size.Value, Offset = (int)offset.Value,
                Hotkey = KeyboardShortcut.Available ? hotkey.Checked : original.Hotkey, Paused = original.Paused,
                ShortcutCode = KeyboardShortcut.Available ? shortcut : original.ShortcutCode,
                Exclusions = new List<string>(exclusions.Items.Cast<string>())
            };
            if (commit == null || commit(Result, StartWithWindows)) DialogResult = DialogResult.OK;
        }

        internal static bool Dark(string value)
        {
            if (value != "system") return value == "dark";
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }

        private void DrawChoice(object sender, DrawItemEventArgs item)
        {
            if (item.Index < 0 || palette == null) return;
            var combo = (ComboBox)sender;
            bool active = (item.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(active ? palette.Hover : palette.Field))
                item.Graphics.FillRectangle(fill, item.Bounds);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            if (combo.RightToLeft == RightToLeft.Yes) flags |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;
            var ink = active && palette.HighContrast ? palette.AccentInk : palette.Text;
            TextRenderer.DrawText(item.Graphics, combo.GetItemText(combo.Items[item.Index]), combo.Font,
                Rectangle.Inflate(item.Bounds, -4, 0), ink, flags);
            item.DrawFocusRectangle();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var page in pages) page?.Dispose();
                logo?.Dispose();
                Icon?.Dispose();
                bodyFont.Dispose();
                headingFont.Dispose();
                sectionFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
