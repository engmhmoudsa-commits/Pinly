using System;
using System.Drawing;
using System.Windows.Forms;

namespace Pinly
{
    internal static class PreviewUi
    {
        [STAThread]
        internal static void Main(string[] args)
        {
            bool smoke = args.Length == 1 && args[0] == "--smoke";
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var draft = new Settings();
            bool startup = false;
            using (var shell = new Form {
                Text = "Pinly — UI preview", ClientSize = new Size(397, 210), StartPosition = FormStartPosition.CenterScreen,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false
            })
            using (var tray = new PinlyMenu())
            {
                var panel = new FlowLayoutPanel {
                    Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown,
                    WrapContents = false, Padding = new Padding(18)
                };
                var title = new Label { AutoSize = true, Margin = new Padding(4, 4, 4, 12) };
                var settings = new Button { AutoSize = true };
                var about = new Button { AutoSize = true };
                var menu = new Button { AutoSize = true };
                void UpdateLabels()
                {
                    title.Text = draft.Text("Preview only · settings are kept in memory", "معاينة فقط · الإعدادات مؤقتة");
                    settings.Text = draft.Text("Open settings / الإعدادات", "الإعدادات / Open settings");
                    about.Text = draft.Text("About Pinly", "حول Pinly");
                    menu.Text = draft.Text("Tray menu", "قائمة الأيقونة");
                    shell.RightToLeft = draft.Arabic ? RightToLeft.Yes : RightToLeft.No;
                    shell.RightToLeftLayout = draft.Arabic;
                    var palette = DesktopPalette.For(draft.Theme);
                    palette.Apply(shell, palette.Canvas);
                    if (shell.IsHandleCreated) palette.UpdateCaption(shell, Form.ActiveForm == shell);
                }

                void ShowSettings()
                {
                    using (var form = new SettingsForm(draft, startup))
                    {
                        if (form.ShowDialog(shell) != DialogResult.OK) return;
                        draft = form.Result;
                        startup = form.StartWithWindows;
                        UpdateLabels();
                    }
                }

                void ShowAbout()
                {
                    using (var form = new AboutForm(draft)) form.ShowDialog(shell);
                }

                settings.Click += (_, __) => ShowSettings();
                about.Click += (_, __) => ShowAbout();
                menu.Click += (_, __) =>
                {
                    Action nothing = () => { };
                    tray.Rebuild(draft, new[] { PinlyMenu.Item(draft.Text("Example editor", "محرر تجريبي"), nothing) },
                        new[] { PinlyMenu.Item(draft.Text("Example player", "مشغل تجريبي"), nothing) },
                        false, nothing, () => { draft.Paused = !draft.Paused; }, ShowSettings, ShowAbout, shell.Close);
                    tray.Show(menu, new Point(0, menu.Height));
                };
                panel.Controls.AddRange(new Control[] { title, settings, about, menu });
                shell.Controls.Add(panel);
                shell.Shown += (_, __) =>
                {
                    UpdateLabels();
                    if (smoke) shell.BeginInvoke((Action)shell.Close);
                };
                UpdateLabels();
                Application.Run(shell);
            }
        }
    }
}
