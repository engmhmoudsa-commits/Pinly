using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("Pinly")]
[assembly: System.Reflection.AssemblyProduct("Pinly")]
[assembly: System.Reflection.AssemblyDescription("Windows window pinning utility")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.6")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.0-beta.6")]

namespace Pinly
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] arguments)
        {
            string user;
            using (var identity = WindowsIdentity.GetCurrent()) user = identity.User.Value;
            string scope = @"Local\Pinly." + user;
            if (arguments.Length == 1 && (arguments[0] == "--exit" || arguments[0] == "--uninstall"))
            {
                try
                {
                    using (var request = EventWaitHandle.OpenExisting(scope + ".Exit")) request.Set();
                    using (var active = Mutex.OpenExisting(scope + ".Instance"))
                    {
                        if (!active.WaitOne(3500)) return 2;
                        active.ReleaseMutex();
                    }
                }
                catch (WaitHandleCannotBeOpenedException) { }
                catch (AbandonedMutexException) { }
                if (arguments[0] == "--uninstall")
                {
                    try { StateStore.SetStartup(false); }
                    catch (UnauthorizedAccessException) { return 3; }
                    catch (System.Security.SecurityException) { return 3; }
                    catch (IOException) { return 3; }
                }
                return 0;
            }
            if (Environment.OSVersion.Version.Major < 10 || Environment.OSVersion.Version.Build < 17763)
            {
                MessageBox.Show("Pinly requires Windows 10 version 1809 or later.", "Pinly", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            using (var instance = new Mutex(false, scope + ".Instance"))
            {
                bool acquired;
                try { acquired = instance.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return 0;
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var process = Process.GetCurrentProcess())
                    using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, scope + ".Exit"))
                    using (var app = new PinlyContext((uint)process.Id, request))
                        Application.Run(app);
                    return 0;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is System.Security.SecurityException || error is System.ComponentModel.Win32Exception)
                {
                    MessageBox.Show(error.Message, "Pinly", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                finally { instance.ReleaseMutex(); }
            }
        }
    }

    internal sealed class PinlyContext : ApplicationContext
    {
        private readonly StateStore store = new StateStore(StateStore.DefaultPath);
        private readonly NotifyIcon tray;
        private readonly Icon icon;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly PinManager pins;
        private readonly Tracker tracker;
        private readonly WindowPolicy policy;
        private readonly RegisteredWaitHandle quitRequest;
        private readonly System.Windows.Forms.Timer shutdown = new System.Windows.Forms.Timer { Interval = 50 };
        private readonly Stopwatch shutdownTime = new Stopwatch();
        private Settings settings;
        private bool closing, editing, previousError;

        internal PinlyContext(uint process, EventWaitHandle request)
        {
            settings = store.Read<Settings>("settings.json") ?? new Settings();
            settings.Normalize();
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray = new NotifyIcon { Icon = icon, Text = "Pinly", ContextMenuStrip = menu, Visible = true };
            pins = new PinManager(store);
            pins.Error += PinError;
            pins.Recover();
            policy = new WindowPolicy(process, settings);
            tracker = new Tracker(policy, pins);
            tracker.Shutdown += BeginExit;
            IntPtr receiver = tracker.Handle;
            quitRequest = ThreadPool.RegisterWaitForSingleObject(request,
                (_, timedOut) => Native.PostMessage(receiver, Native.Work + 1, IntPtr.Zero, IntPtr.Zero), null, -1, false);
            BuildMenu();
            menu.Opening += (_, args) => { BuildMenu(); args.Cancel = false; };
            tray.DoubleClick += delegate { OpenSettings(); };
            shutdown.Tick += delegate
            {
                pins.Reconcile();
                if (!pins.Busy || shutdownTime.ElapsedMilliseconds > 1800) ExitThread();
            };
            if (settings.Hotkey && !settings.Paused && !tracker.HotkeyRegistered) HotkeyError();
        }

        private string T(string en, string ar) => settings.Text(en, ar);

        private void BuildMenu()
        {
            pins.Reconcile();
            while (menu.Items.Count > 0) menu.Items[0].Dispose();
            menu.RightToLeft = settings.Arabic ? RightToLeft.Yes : RightToLeft.No;
            bool dark = !SystemInformation.HighContrast && SettingsForm.Dark(settings.Theme);
            menu.Renderer = dark ? (ToolStripRenderer)new ToolStripProfessionalRenderer(new DarkMenuColors()) : new ToolStripSystemRenderer();
            menu.BackColor = dark ? Color.FromArgb(32, 32, 32) : SystemColors.Menu;
            menu.ForeColor = dark ? Color.WhiteSmoke : SystemColors.MenuText;
            menu.Items.Add(Item(settings.Paused ? T("Resume Pinly", "استئناف Pinly") : T("Pause Pinly", "إيقاف Pinly مؤقتًا"), TogglePause));
            var available = WindowMenu(T("Pin a window", "تثبيت نافذة"));
            available.Enabled = !settings.Paused;
            if (available.Enabled)
            {
                foreach (var target in tracker.AvailableWindows())
                    available.DropDownItems.Add(WindowItem(WindowLabel(target), () => tracker.PinWindow(target)));
                if (available.DropDownItems.Count == 0)
                    available.DropDownItems.Add(new ToolStripMenuItem(T("No available windows", "لا توجد نوافذ متاحة")) { Enabled = false });
            }
            menu.Items.Add(available);
            var pinned = WindowMenu(T("Pinned by Pinly", "النوافذ المثبتة بواسطة Pinly"));
            var windows = pins.Managed.ToArray();
            foreach (var window in windows)
            {
                var label = T("Unpin ", "إلغاء تثبيت ") + WindowLabel(window);
                pinned.DropDownItems.Add(WindowItem(label, () => tracker.ReleaseWindow(window)));
            }
            if (windows.Length == 0)
                pinned.DropDownItems.Add(new ToolStripMenuItem(T("No managed pins", "لا توجد نوافذ مثبتة")) { Enabled = false });
            menu.Items.Add(pinned);
            var release = Item(T("Unpin all", "إلغاء جميع التثبيتات"), () => { pins.ReleaseAll(); tracker.RequestRefresh(); });
            release.Enabled = windows.Length > 0 || pins.Busy;
            menu.Items.Add(release);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item(T("Settings…", "الإعدادات…"), OpenSettings));
            menu.Items.Add(Item(T("Exit", "خروج"), BeginExit));
        }

        private ToolStripMenuItem WindowMenu(string title)
        {
            var item = Item(title, null);
            item.DropDown.Renderer = menu.Renderer;
            item.DropDown.ForeColor = menu.ForeColor;
            return item;
        }

        private ToolStripMenuItem WindowItem(string title, Action action)
        {
            var item = Item(title, action);
            item.ForeColor = menu.ForeColor;
            return item;
        }

        private string WindowLabel(IntPtr window)
        {
            string title = Native.WindowTitle(window).Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (title.Length == 0)
            {
                var identity = policy.Describe(window);
                title = identity == null ? T("Untitled window", "نافذة بلا عنوان") : Path.GetFileNameWithoutExtension(identity.Path);
            }
            if (title.Length > 76) title = title.Substring(0, 75) + "…";
            return title.Replace("&", "&&");
        }

        private static ToolStripMenuItem Item(string label, Action click)
        {
            var item = new ToolStripMenuItem(label);
            if (click != null) item.Click += delegate { click(); };
            return item;
        }

        private void TogglePause()
        {
            settings.Paused = !settings.Paused;
            if (!Save(settings)) settings.Paused = !settings.Paused;
            tracker.ApplySettings();
            if (settings.Hotkey && !settings.Paused && !tracker.HotkeyRegistered) HotkeyError();
        }

        private void OpenSettings()
        {
            if (editing || closing) return;
            editing = true;
            try
            {
                bool start = StateStore.IsStartupEnabled();
                using (var form = new SettingsForm(settings, start))
                {
                    if (form.ShowDialog() != DialogResult.OK || closing) return;
                    if (form.StartWithWindows != start) StateStore.SetStartup(form.StartWithWindows);
                    if (!Save(form.Result))
                    {
                        if (form.StartWithWindows != start) StateStore.SetStartup(start);
                        return;
                    }
                    policy.Settings = settings = form.Result;
                    foreach (var window in pins.Managed.ToArray())
                    {
                        var process = policy.Describe(window, true);
                        if (process != null && (settings.Exclusions.Contains(process.Path, StringComparer.OrdinalIgnoreCase) ||
                            settings.Exclusions.Contains(Path.GetFileName(process.Path), StringComparer.OrdinalIgnoreCase)))
                            pins.ReleaseWindow(window);
                    }
                    tracker.ApplySettings();
                    if (settings.Hotkey && !settings.Paused && !tracker.HotkeyRegistered) HotkeyError();
                }
            }
            catch (UnauthorizedAccessException) { PinError("storage"); }
            catch (System.Security.SecurityException) { PinError("storage"); }
            catch (IOException) { PinError("storage"); }
            finally { editing = false; }
        }

        private bool Save(Settings value)
        {
            try { store.Write("settings.json", value); return true; }
            catch (IOException) { PinError("storage"); }
            catch (UnauthorizedAccessException) { PinError("storage"); }
            return false;
        }

        private void PinError(string reason)
        {
            if (previousError) return;
            previousError = true;
            tray.ShowBalloonTip(3500, "Pinly", reason == "release"
                ? T("Windows could not release a pin.", "تعذّر على Windows إلغاء تثبيت نافذة.")
                : T("Pinly could not save local settings or pin state.", "تعذّر على Pinly حفظ الإعدادات أو حالة التثبيت محليًا."),
                ToolTipIcon.Warning);
        }

        private void HotkeyError() => tray.ShowBalloonTip(3500, "Pinly",
            T("Ctrl + Alt + P is already in use.", "الاختصار Ctrl + Alt + P مستخدم بالفعل."), ToolTipIcon.Info);

        private void BeginExit()
        {
            if (closing) return;
            closing = true;
            tray.Visible = false;
            tracker.Dispose();
            pins.ReleaseAll();
            if (pins.Busy)
            {
                shutdownTime.Start();
                shutdown.Start();
            }
            else ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                quitRequest.Unregister(null);
                if (!closing) { tracker.Dispose(); pins.ReleaseAll(); }
                shutdown.Dispose();
                tray.Dispose();
                menu.Dispose();
                icon?.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class DarkMenuColors : ProfessionalColorTable
    {
        private static readonly Color Surface = Color.FromArgb(32, 32, 32);
        private static readonly Color Divider = Color.FromArgb(80, 80, 80);
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuItemSelected => Color.FromArgb(65, 65, 65);
        public override Color MenuItemSelectedGradientBegin => MenuItemSelected;
        public override Color MenuItemSelectedGradientEnd => MenuItemSelected;
        public override Color MenuItemPressedGradientBegin => MenuItemSelected;
        public override Color MenuItemPressedGradientEnd => MenuItemSelected;
        public override Color MenuItemBorder => Divider;
        public override Color MenuBorder => Divider;
        public override Color SeparatorDark => Divider;
        public override Color SeparatorLight => Surface;
    }
}
