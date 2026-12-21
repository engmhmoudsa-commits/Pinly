using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Pinly
{
    internal static partial class Tests
    {
        private static IEnumerable<Control> Descendants(Control container) =>
            container.Controls.Cast<Control>().SelectMany(control => new[] { control }.Concat(Descendants(control)));

        private static Settings ReviewSettings(string language, string theme) => new Settings
        {
            Language = language, Theme = theme, ButtonSize = 38, Offset = 8, Hotkey = true,
            ShortcutCode = KeyboardShortcut.Code(KeyboardShortcut.Ctrl | KeyboardShortcut.Shift, Keys.K),
            Exclusions = new List<string> { "ExampleEditor.exe", "ExamplePlayer.exe" }
        };

        private static void CheckSettingsUi()
        {
            bool languages = true, keyboard = true, previewFits = true, previewChanges = true, draft = true, shortcut = true;
            foreach (string language in new[] { "en", "ar" })
            foreach (string theme in new[] { "light", "dark" })
            {
                var settings = ReviewSettings(language, theme);
                using (var form = new SettingsForm(settings, true))
                {
                    form.Show();
                    Application.DoEvents();
                    languages &= form.RightToLeftLayout == settings.Arabic;
                    var toggles = Descendants(form).OfType<SettingSwitch>().ToArray();
                    keyboard &= toggles.Length == 2 && toggles.All(control => control.TabStop &&
                        !string.IsNullOrWhiteSpace(control.AccessibleName) && control.AccessibleRole == AccessibleRole.CheckButton);
                    keyboard &= form.AcceptButton != null && form.CancelButton != null;
                    var actions = Descendants(form).OfType<SettingsButton>().ToArray();
                    var change = actions.Single(button => button.Text == settings.Text("Change shortcut…", "تغيير الاختصار…"));
                    var restore = actions.Single(button => button.Text == settings.Text("Restore default", "استعادة الافتراضي"));
                    if (KeyboardShortcut.Available)
                    {
                        shortcut &= change.TabStop && restore.TabStop &&
                            Descendants(form).OfType<Label>().Any(label => label.Text == "Ctrl + Shift + K");
                        restore.PerformClick();
                        shortcut &= Descendants(form).OfType<Label>().Any(label => label.Text == "Ctrl + Alt + P");
                    }
                    else
                    {
                        shortcut &= !change.Enabled && !restore.Enabled && !toggles.Single(control =>
                            control.AccessibleName == settings.Text("Enable keyboard shortcut", "تفعيل اختصار لوحة المفاتيح")).Enabled &&
                            Descendants(form).OfType<Label>().Any(label =>
                                label.Text == settings.Text("Available in a future release", "ستتوفر في إصدار قادم"));
                    }
                    form.SelectPage(1);
                    Application.DoEvents();
                    var preview = Descendants(form).OfType<CaptionPreview>().Single();
                    using (var bmp = new Bitmap(preview.Width, preview.Height))
                        preview.DrawToBitmap(bmp, preview.ClientRectangle);
                    var initialPin = preview.PinBounds;
                    var controls = Descendants(form).OfType<NumericUpDown>().ToArray();
                    previewFits &= initialPin.Width > 0 && initialPin.Left > 0 && initialPin.Right < preview.Width;
                    controls.Single(control => control.Minimum == 24).Value = 48;
                    controls.Single(control => control.Minimum == 0).Value = 18;
                    preview.PerformClick();
                    using (var bmp = new Bitmap(preview.Width, preview.Height))
                        preview.DrawToBitmap(bmp, preview.ClientRectangle);
                    previewChanges &= preview.Pinned && preview.PinBounds.Width > initialPin.Width &&
                        (settings.Arabic ? preview.PinBounds.Left > initialPin.Left : preview.PinBounds.Right < initialPin.Right);

                    form.SelectPage(2);
                    Application.DoEvents();
                    draft &= Descendants(form).OfType<ListBox>().Single().Items.Count == 2 &&
                        settings.ButtonSize == 38 && settings.Offset == 8 && form.Result == null;
                    form.AcceptButton.PerformClick();
                    draft &= form.Result?.ButtonSize == 48 && form.Result.Offset == 18 && form.Result.Hotkey &&
                        form.Result.Language == language && form.Result.Theme == theme && form.StartWithWindows &&
                        form.Result.Exclusions.SequenceEqual(settings.Exclusions);
                    shortcut &= form.Result?.Shortcut == (KeyboardShortcut.Available ? KeyboardShortcut.Default : settings.Shortcut);
                }
            }
            Check(KeyboardShortcut.Available ? "shortcut controls and restore work in both languages and themes" :
                "shortcut controls are disabled in both languages and themes and saved values are preserved", shortcut);
            Check("settings layout mirrors for Arabic and preserves English layout", languages);
            Check("settings toggles keep native access names, tab stops and keyboard actions", keyboard);
            Check("caption preview fits both languages and color modes", previewFits);
            Check("caption preview reacts to size, spacing and toggle without pinning another window", previewChanges);
            Check("settings page navigation preserves draft and save preserves all edited values", draft);

            using (var about = new AboutForm(ReviewSettings("ar", "dark")))
            {
                Check("about uses the product build version and accessible close controls",
                    about.RightToLeftLayout && about.AcceptButton != null && about.CancelButton != null &&
                    Descendants(about).OfType<Label>().Any(label => label.Text.Contains(Application.ProductVersion)));
            }

            using (var menu = new PinlyMenu())
            {
                var settings = ReviewSettings("en", "light");
                bool resumed = false, info = false, closed = false;
                Action nothing = () => { };
                menu.Rebuild(settings, Array.Empty<ToolStripMenuItem>(), Array.Empty<ToolStripMenuItem>(),
                    false, nothing, () => resumed = true, nothing, () => info = true, () => closed = true);
                var items = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                items.Single(item => item.Text == "Pause Pinly").PerformClick();
                items.Single(item => item.Text == "About Pinly").PerformClick();
                items.Single(item => item.Text == "Exit").PerformClick();
                Check("tray routes pause, about and exit and disables unrelated unpin", resumed && info && closed &&
                    !items.Single(item => item.Text == "Unpin all").Enabled);
                settings.Paused = true;
                menu.Rebuild(settings, Array.Empty<ToolStripMenuItem>(), Array.Empty<ToolStripMenuItem>(),
                    false, nothing, nothing, nothing, nothing, nothing);
                items = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                Check("paused tray shows resume and disables the window picker",
                    items.Single(item => item.Text == "Resume Pinly").Checked &&
                    !items.Single(item => item.Text == "Pin a window").Enabled);
            }
        }

        private static void Capture(Control control, string file)
        {
            control.Update();
            using (var image = new Bitmap(control.Width, control.Height))
            {
                control.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(file, ImageFormat.Png);
            }
        }

        private static int CaptureUi(string output, bool generalOnly = false)
        {
            Directory.CreateDirectory(output);
            foreach (string language in new[] { "en", "ar" })
            foreach (string theme in new[] { "light", "dark" })
            {
                string suffix = language + "-" + theme + ".png";
                var settings = ReviewSettings(language, theme);
                using (var form = new SettingsForm(settings, true))
                {
                    form.Show();
                    for (int index = 0; index < (generalOnly ? 1 : 3); index++)
                    {
                        form.SelectPage(index);
                        Application.DoEvents();
                        Capture(form, Path.Combine(output, "settings-" + new[] { "general", "appearance", "exclusions" }[index] + "-" + suffix));
                    }
                    if (!generalOnly && language == "en" && theme == "dark")
                    {
                        form.SelectPage(1);
                        var preview = Descendants(form).OfType<CaptionPreview>().Single();
                        Application.DoEvents();
                        for (int frame = 0; frame < 3; frame++)
                        {
                            Capture(preview, Path.Combine(output, "preview-frame-" + frame + ".png"));
                            preview.PerformClick();
                            Application.DoEvents();
                        }
                    }
                }
                if (generalOnly) continue;
                var inactive = ReviewSettings(language, theme);
                inactive.Hotkey = false;
                using (var off = new SettingsForm(inactive, false))
                {
                    off.Show();
                    Application.DoEvents();
                    Capture(off, Path.Combine(output, "settings-switches-off-" + suffix));
                }
                using (var about = new AboutForm(settings))
                {
                    about.Show();
                    Application.DoEvents();
                    Capture(about, Path.Combine(output, "about-" + suffix));
                }
                using (var menu = new PinlyMenu())
                {
                    Action nothing = () => { };
                    menu.Rebuild(settings, new[] { PinlyMenu.Item(settings.Text("Example editor", "محرر تجريبي"), nothing) },
                        new[] { PinlyMenu.Item(settings.Text("Example player", "مشغل تجريبي"), nothing) },
                        false, nothing, nothing, nothing, nothing, nothing);
                    menu.Show(new Point(45, 50));
                    Application.DoEvents();
                    Capture(menu, Path.Combine(output, "tray-" + suffix));
                }
            }
            Console.WriteLine(generalOnly ? "Captured General settings in both languages and themes." :
                "Captured all English/Arabic and light/dark settings, about and tray views at the host DPI.");
            return 0;
        }

        private static int CaptureActiveTitle(string output)
        {
            Directory.CreateDirectory(output);
            int active = 0;
            foreach (string language in new[] { "en", "ar" })
            foreach (string theme in new[] { "light", "dark" })
            using (var form = new SettingsForm(ReviewSettings(language, theme), true))
            {
                form.SelectPage(1);
                form.Show();
                SetForegroundWindow(form.Handle);
                bool focused = Wait(() => Native.GetForegroundWindow() == form.Handle, timeout: 750);
                Console.WriteLine((focused ? "ACTIVE " : "NOT TESTED active caption ") + language + "-" + theme);
                if (!focused) continue;
                Capture(form, Path.Combine(output, "title-active-" + language + "-" + theme + ".png"));
                active++;
            }
            return active == 4 ? 0 : 2;
        }

        private static int CheckNotepad() => CheckApplication(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe"),
            "Notepad", false);

        private static int CheckBrowser(string executable, string name) => CheckApplication(executable, name, true);

        private static int CheckApplication(string exe, string name, bool browser)
        {
            if (!File.Exists(exe)) { Console.WriteLine("NOT TESTED " + name + " executable unavailable"); return 2; }
            state = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "compat-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(state);
            string arguments = browser ? "--user-data-dir=\"" + Path.Combine(state, "BrowserProfile") +
                "\" --no-first-run --no-default-browser-check --disable-background-networking --disable-sync --window-size=1024,700 --window-position=80,80 about:blank" : string.Empty;
            using (var app = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false }))
            {
                try
                {
                    var options = new Settings();
                    var policy = new WindowPolicy((uint)Process.GetCurrentProcess().Id, options);
                    IntPtr window = IntPtr.Zero;
                    if (!Wait(() =>
                    {
                        app.Refresh();
                        if (app.HasExited) return false;
                        if (!browser)
                        {
                            window = app.MainWindowHandle;
                            return window != IntPtr.Zero;
                        }
                        window = Native.WindowsInOrder().FirstOrDefault(candidate =>
                        {
                            Native.GetWindowThreadProcessId(candidate, out uint pid);
                            return pid == app.Id && !Native.IsTopmost(candidate) &&
                                Native.WindowClass(candidate).StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) &&
                                policy.Eligible(candidate, true);
                        });
                        return window != IntPtr.Zero;
                    }, timeout: 6000))
                    {
                        Console.WriteLine("NOT TESTED no eligible main " + name + " window in this desktop");
                        foreach (var hwnd in Native.WindowsInOrder())
                        {
                            Native.GetWindowThreadProcessId(hwnd, out uint pid);
                            if (pid != app.Id || !Native.IsWindowVisible(hwnd)) continue;
                            Console.WriteLine("Fixture class=" + Native.WindowClass(hwnd) + " topmost=" + Native.IsTopmost(hwnd) +
                                " owned=" + (Native.GetWindow(hwnd, Native.Owner) != IntPtr.Zero) +
                                " standard=" + (policy.Describe(hwnd, true)?.Standard == true) +
                                " fullscreen=" + Native.IsFullscreen(hwnd));
                        }
                        return 2;
                    }
                    var pins = new PinManager(new StateStore(state));
                    using (var tracker = new Tracker(policy, pins))
                    {
                        bool caption = Wait(() => tracker.ButtonFor(window) != IntPtr.Zero, tracker.Refresh);
                        if (browser && !caption) Console.WriteLine("PARTIAL " + name + " caption pin not observed at this geometry");
                        else Check(name + " exposes a safe caption pin", caption);
                        IntPtr foreground = Native.GetForegroundWindow();
                        tracker.PinWindow(window);
                        Check(name + " can be pinned without altering focus",
                            Wait(() => Native.IsTopmost(window) && pins.HasConfirmedPin(window), tracker.Refresh) &&
                            Native.GetForegroundWindow() == foreground);
                        tracker.ReleaseWindow(window);
                        Check(name + " can be unpinned", Wait(() => !Native.IsTopmost(window), tracker.Refresh));
                    }
                    return failures == 0 ? 0 : 1;
                }
                finally
                {
                    if (!app.HasExited)
                    {
                        app.CloseMainWindow();
                        if (!app.WaitForExit(1500)) { app.Kill(); app.WaitForExit(); }
                    }
                    if (browser) Wait(() =>
                    {
                        try { Directory.Delete(state, true); return true; }
                        catch (IOException) { return false; }
                        catch (UnauthorizedAccessException) { return false; }
                    }, timeout: 4000);
                    else Directory.Delete(state, true);
                }
            }
        }
    }
}
