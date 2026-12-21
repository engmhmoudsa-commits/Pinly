using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Pinly
{
    internal sealed class AboutForm : Form
    {
        private readonly Bitmap logo;
        private readonly Font titleFont = new Font("Segoe UI", 23, FontStyle.Bold);
        private readonly Font bodyFont = new Font("Segoe UI", 10);

        internal AboutForm(Settings settings)
        {
            string T(string en, string ar) => settings.Text(en, ar);
            Text = T("About Pinly", "حول Pinly");
            Font = bodyFont;
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            logo = Icon?.ToBitmap();
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(420, 300);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            RightToLeft = settings.Arabic ? RightToLeft.Yes : RightToLeft.No;
            RightToLeftLayout = settings.Arabic;

            var palette = DesktopPalette.For(settings.Theme);
            var table = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(24, 15, 24, 15)
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            int[] heights = { 67, 45, 28, 65, 16, 45 };
            foreach (int height in heights) table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            var mark = new PictureBox {
                Image = logo, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(62, 62), Anchor = AnchorStyles.None, TabStop = false
            };
            table.Controls.Add(mark, 0, 0);
            table.Controls.Add(new Label { Text = "Pinly", Font = titleFont, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill }, 0, 1);
            string version = Application.ProductVersion;
            table.Controls.Add(new Label {
                Text = "v" + version + "  ·  Windows x64",
                AccessibleName = T("Version ", "الإصدار ") + version,
                RightToLeft = RightToLeft.No, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill
            }, 0, 2);
            table.Controls.Add(new Label {
                Text = T("Freeware · Source-available\r\nMaintained by engmhmoudsa-commits",
                    "مجاني للاستخدام · المصدر متاح للاطلاع\r\nإدارة المشروع: engmhmoudsa-commits"),
                TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill
            }, 0, 3);
            var copyStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AccessibleRole = AccessibleRole.StaticText };
            table.Controls.Add(copyStatus, 0, 4);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            var copy = new Button { Text = T("Copy version", "نسخ الإصدار"), AutoSize = true, MinimumSize = new Size(115, 33) };
            copy.Click += (_, __) =>
            {
                try { Clipboard.SetText("Pinly " + version); copyStatus.Text = T("Version copied", "نُسخ الإصدار"); }
                catch (System.Runtime.InteropServices.ExternalException) { copyStatus.Text = T("Clipboard is busy", "الحافظة مشغولة"); }
            };
            var close = new Button {
                Text = T("Close", "إغلاق"), AutoSize = true, MinimumSize = new Size(84, 33), DialogResult = DialogResult.OK, Tag = "primary"
            };
            actions.Controls.Add(close);
            actions.Controls.Add(copy);
            table.Controls.Add(actions, 0, 5);
            Controls.Add(table);
            AcceptButton = close;
            CancelButton = close;
            palette.Apply(this, palette.Canvas);
            copyStatus.ForeColor = palette.Subtle;
            Shown += (_, __) => palette.UpdateCaption(this, ActiveForm == this);
            Activated += (_, __) => palette.UpdateCaption(this, true);
            Deactivate += (_, __) => palette.UpdateCaption(this, false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                logo?.Dispose();
                Icon?.Dispose();
                titleFont.Dispose();
                bodyFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class PinlyMenu : ContextMenuStrip
    {
        internal PinlyMenu()
        {
            ShowImageMargin = false;
            ShowCheckMargin = true;
        }

        internal void Rebuild(Settings settings, IReadOnlyList<ToolStripMenuItem> availableItems,
            IReadOnlyList<ToolStripMenuItem> pinnedItems, bool busy, Action unpinAll, Action pause,
            Action openSettings, Action about, Action exit)
        {
            string T(string en, string ar) => settings.Text(en, ar);
            while (Items.Count > 0) Items[0].Dispose();
            var palette = DesktopPalette.For(settings.Theme);
            RightToLeft = settings.Arabic ? RightToLeft.Yes : RightToLeft.No;
            Renderer = palette.HighContrast ? (ToolStripRenderer)new ToolStripSystemRenderer() : new TrayRenderer(palette);
            BackColor = palette.Surface;
            ForeColor = palette.Text;

            var available = WindowMenu(T("Pin a window", "تثبيت نافذة"), availableItems,
                T("No available windows", "لا توجد نوافذ متاحة"));
            available.Enabled = !settings.Paused;
            Items.Add(available);
            string pinnedLabel = T("Pinned windows", "النوافذ المثبّتة");
            if (pinnedItems.Count > 0) pinnedLabel += " (" + pinnedItems.Count + ")";
            Items.Add(WindowMenu(pinnedLabel, pinnedItems, T("No pinned windows", "لا توجد نوافذ مثبتة")));
            var release = Item(T("Unpin all", "فك كل التثبيتات"), unpinAll);
            release.Enabled = pinnedItems.Count > 0 || busy;
            Items.Add(release);
            Items.Add(new ToolStripSeparator());

            var pauseItem = Item(settings.Paused ? T("Resume Pinly", "استئناف Pinly") : T("Pause Pinly", "إيقاف Pinly مؤقتًا"), pause);
            pauseItem.Checked = settings.Paused;
            Items.Add(pauseItem);
            Items.Add(Item(T("Settings…", "الإعدادات…"), openSettings));
            Items.Add(Item(T("About Pinly", "حول Pinly"), about));
            Items.Add(new ToolStripSeparator());
            Items.Add(Item(T("Exit", "خروج"), exit));
        }

        private ToolStripMenuItem WindowMenu(string title, IReadOnlyList<ToolStripMenuItem> actions, string empty)
        {
            var item = Item(title, null);
            item.DropDown.Renderer = Renderer;
            item.DropDown.ForeColor = ForeColor;
            item.DropDown.BackColor = BackColor;
            foreach (var action in actions)
            {
                action.ForeColor = ForeColor;
                item.DropDownItems.Add(action);
            }
            if (actions.Count == 0) item.DropDownItems.Add(new ToolStripMenuItem(empty) { Enabled = false });
            return item;
        }

        internal static ToolStripMenuItem Item(string text, Action action)
        {
            var item = new ToolStripMenuItem(text) { Padding = new Padding(4, 4, 10, 4) };
            if (action != null) item.Click += (_, __) => action();
            return item;
        }
    }
}
