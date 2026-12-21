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

namespace Pinly
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] arguments)
        {
            try { return Run(arguments); }
            catch (Exception error)
            {
                StartupLog.Write("startup_error", error);
                return ShowStartupError("Pinly could not start. See the local startup log for details.");
            }
        }

        private static int Run(string[] arguments)
        {
            string user;
            using (var identity = WindowsIdentity.GetCurrent()) user = identity.User.Value;
            string scope = @"Local\Pinly." + user;
            if (arguments.Length == 1 && arguments[0] == "--prepare-upgrade")
                return StopInstalled(Path.Combine(Path.GetDirectoryName(StateStore.DefaultPath), "Application", "Pinly.exe"));
            if (arguments.Length == 1 && arguments[0] == "--remove-pinly-setup")
            {
                string executable = Application.ExecutablePath;
                int result = StopInstalled(executable);
                if (result != 0) return result;
                try { StateStore.RemoveOwnedStartup(executable); }
                catch (UnauthorizedAccessException) { return 3; }
                catch (System.Security.SecurityException) { return 3; }
                catch (IOException) { return 3; }
                return 0;
            }
            // Older MSIs invoke their legacy actions through the already upgraded
            // executable during RemoveExistingProducts. Explicit uninstall of this
            // release uses --remove-pinly-setup and still cleans up owned startup.
            if (arguments.Length == 1 && (arguments[0] == "--uninstall" || arguments[0] == "--remove-installed" || arguments[0] == "--remove-msi"))
                return StopInstalled(Application.ExecutablePath);
            if (arguments.Length == 1 && arguments[0] == "--exit")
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
                return 0;
            }
            if (Environment.OSVersion.Version.Major < 10 || Environment.OSVersion.Version.Build < 17763)
            {
                MessageBox.Show("Pinly requires Windows 10 version 1809 or later.", "Pinly", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            bool openSettings = arguments.Length == 1 && arguments[0] == "--open";
            bool fromSetup = arguments.Length == 1 && arguments[0] == "--setup-launch";
            using (var instance = new Mutex(false, scope + ".Instance"))
            {
                if (!Acquire(instance, 0))
                {
                    if (!openSettings && !fromSetup)
                    {
                        StartupLog.Write("duplicate_background");
                        return 0;
                    }
                    int result = RouteLaunch(instance, Application.ExecutablePath);
                    if (result >= 0) return result;
                }
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                    using (var process = Process.GetCurrentProcess())
                    using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, scope + ".Exit"))
                    using (var app = new PinlyContext((uint)process.Id, request))
                    {
                        StartupLog.Write(fromSetup ? "tray_initialized_setup" : openSettings ? "tray_initialized_start" : "tray_initialized");
                        if (openSettings || fromSetup) app.ShowSettingsOnStart();
                        Application.Run(app);
                    }
                    return 0;
                }
                finally { instance.ReleaseMutex(); }
            }
        }

        private static bool Acquire(Mutex instance, int milliseconds)
        {
            try { return instance.WaitOne(milliseconds); }
            catch (AbandonedMutexException)
            {
                StartupLog.Write("abandoned_instance_recovered");
                return true;
            }
        }

        // An explicit launch of the installed copy can replace an older portable
        // session. An automatic start never displaces another running copy.
        private static int RouteLaunch(Mutex instance, string executable)
        {
            bool installed = string.Equals(executable, Path.Combine(Path.GetDirectoryName(StateStore.DefaultPath),
                "Application", "Pinly.exe"), StringComparison.OrdinalIgnoreCase);
            using (var self = Process.GetCurrentProcess())
            {
                var startup = Stopwatch.StartNew();
                do
                {
                    foreach (var window in Native.WindowsInOrder())
                    {
                        if (Native.WindowTitle(window) != Tracker.ReceiverCaption) continue;
                        Native.GetWindowThreadProcessId(window, out uint pid);
                        if (pid == 0 || pid == self.Id) continue;
                        try
                        {
                            using (var owner = Process.GetProcessById((int)pid))
                            {
                                if (owner.SessionId != self.SessionId) continue;
                                string path = owner.MainModule?.FileName;
                                if (path == null || !string.Equals(Path.GetFileName(path), "Pinly.exe", StringComparison.OrdinalIgnoreCase) ||
                                    FileVersionInfo.GetVersionInfo(path).ProductName != "Pinly") continue;
                                Native.GetWindowThreadProcessId(window, out uint currentPid);
                                if (currentPid != pid || owner.HasExited) continue;

                                bool replace = installed && !string.Equals(path, executable, StringComparison.OrdinalIgnoreCase);
                                if (replace)
                                {
                                    if (!Native.PostMessage(window, Native.Work + 1, IntPtr.Zero, IntPtr.Zero)) break;
                                    StartupLog.Write("previous_instance_shutdown_requested");
                                    if (Acquire(instance, 4500)) return -1;
                                    break;
                                }
                                Native.AllowSetForegroundWindow(pid);
                                if (Native.SendMessageTimeout(window, Tracker.ActivateMessage, IntPtr.Zero, IntPtr.Zero,
                                    0x22, 500, out IntPtr reply) != IntPtr.Zero && reply == new IntPtr(1))
                                {
                                    StartupLog.Write("existing_instance_activated");
                                    return 0;
                                }
                            }
                        }
                        catch (Exception error) when (error is ArgumentException || error is InvalidOperationException ||
                            error is IOException || error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception)
                        {
                            StartupLog.Write("instance_probe_error", error);
                        }
                    }
                    if (Acquire(instance, 75)) return -1;
                } while (startup.ElapsedMilliseconds < 1500);
            }
            StartupLog.Write("existing_instance_unavailable");
            return ShowStartupError("Another copy of Pinly is running and did not respond. Close it from its tray icon, then open Pinly again.");
        }

        private static int ShowStartupError(string message)
        {
            MessageBox.Show(message, "Pinly", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }

        internal static int StopInstalled(string executable)
        {
            using (var self = Process.GetCurrentProcess())
            {
                var candidates = Process.GetProcessesByName("Pinly");
                try
                {
                    foreach (var process in candidates)
                    {
                        if (process.Id == self.Id) continue;
                        string path;
                        try
                        {
                            if (process.SessionId != self.SessionId || process.HasExited) continue;
                            path = process.MainModule?.FileName;
                        }
                        catch (System.ComponentModel.Win32Exception) { continue; }
                        catch (InvalidOperationException) { continue; }
                        if (!string.Equals(path, executable, StringComparison.OrdinalIgnoreCase)) continue;

                        var receiver = Native.WindowsInOrder().FirstOrDefault(window =>
                        {
                            Native.GetWindowThreadProcessId(window, out uint pid);
                            return pid == process.Id && Native.WindowTitle(window) == Tracker.ReceiverCaption;
                        });
                        if (process.HasExited) continue;
                        if (receiver == IntPtr.Zero || !Native.PostMessage(receiver, Native.Work + 1, IntPtr.Zero, IntPtr.Zero))
                        {
                            // Installer custom actions can share the session without sharing the application desktop.
                            // Use the existing session event only after identifying the running installed executable.
                            if (!RequestInstalledExit(process)) return 2;
                        }
                        if (!process.WaitForExit(4000)) return 2;
                    }
                    return 0;
                }
                finally
                {
                    foreach (var process in candidates) process.Dispose();
                }
            }
        }
        private static bool RequestInstalledExit(Process process)
        {
            string eventName;
            using (var identity = WindowsIdentity.GetCurrent())
                eventName = @"Local\Pinly." + identity.User.Value + ".Exit";

            // The Run entry can start Pinly while the old MSI is being removed.
            // Give that process time to register the exit event.
            var startup = Stopwatch.StartNew();
            do
            {
                try
                {
                    using (var signal = EventWaitHandle.OpenExisting(eventName))
                    {
                        if (!process.HasExited) signal.Set();
                        return true;
                    }
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    if (process.WaitForExit(50)) return true;
                }
                catch (UnauthorizedAccessException) { return false; }
            } while (startup.ElapsedMilliseconds < 2000);
            return false;
        }
    }

    internal sealed class PinlyContext : ApplicationContext
    {
        private readonly StateStore store = new StateStore(StateStore.DefaultPath);
        private readonly NotifyIcon tray;
        private readonly Icon icon;
        private readonly PinlyMenu menu = new PinlyMenu();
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
            tracker.OpenSettings += OpenSettings;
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
            if (KeyboardShortcut.Available && settings.Hotkey && !settings.Paused && !tracker.HotkeyRegistered) HotkeyError();
        }

        internal void ShowSettingsOnStart() =>
            Native.PostMessage(tracker.Handle, Tracker.OpenSettingsMessage, IntPtr.Zero, IntPtr.Zero);

        private string T(string en, string ar) => settings.Text(en, ar);

        private void BuildMenu()
        {
            pins.Reconcile();
            var available = settings.Paused ? Array.Empty<ToolStripMenuItem>() :
                tracker.AvailableWindows().Select(target => PinlyMenu.Item(WindowLabel(target), () => tracker.PinWindow(target))).ToArray();
            var pinned = pins.Managed.Select(window => PinlyMenu.Item(T("Unpin ", "إلغاء تثبيت ") + WindowLabel(window),
                () => tracker.ReleaseWindow(window))).ToArray();
            menu.Rebuild(settings, available, pinned, pins.Busy,
                () => { pins.ReleaseAll(); tracker.RequestRefresh(); }, TogglePause, OpenSettings, OpenAbout, BeginExit);
        }

        private void OpenAbout()
        {
            if (closing || editing) return;
            editing = true;
            try
            {
                using (var dialog = new AboutForm(settings)) dialog.ShowDialog();
            }
            finally { editing = false; }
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

        private void TogglePause()
        {
            settings.Paused = !settings.Paused;
            if (!Save(settings)) settings.Paused = !settings.Paused;
            tracker.ApplySettings();
            if (KeyboardShortcut.Available && settings.Hotkey && !settings.Paused && !tracker.HotkeyRegistered) HotkeyError();
        }

        private void OpenSettings()
        {
            if (closing) return;
            if (editing)
            {
                Application.OpenForms.OfType<SettingsForm>().FirstOrDefault()?.Activate();
                return;
            }
            editing = true;
            try
            {
                string executable = Application.ExecutablePath;
                bool start = StateStore.OwnsStartup(executable, StateStore.ReadStartup());
                SettingsForm form = null;
                bool Commit(Settings desired, bool startWithWindows)
                {
                    if (closing) return false;
                    bool enabled = KeyboardShortcut.Available && desired.Hotkey && !desired.Paused;
                    bool validate = desired.Shortcut != settings.Shortcut || (desired.Hotkey && !settings.Hotkey);
                    if (KeyboardShortcut.Available && (validate || (enabled && tracker.HotkeyRegistered)) &&
                        !tracker.Hotkey.Prepare(desired.Shortcut, true))
                    {
                        form.ShortcutUnavailable(desired.Shortcut);
                        return false;
                    }

                    bool committed = false;
                    try
                    {
                        string previous = StateStore.ReadStartup();
                        bool ownsCurrent = StateStore.OwnsStartup(executable, previous);
                        bool writeStartup = startWithWindows != start && (startWithWindows || ownsCurrent);
                        string command = startWithWindows ? StateStore.StartupCommand(executable) : null;
                        if (writeStartup) StateStore.SetStartupCommand(command);
                        committed = Save(desired);
                        if (!committed && writeStartup && StateStore.ReadStartup() == command)
                            StateStore.SetStartupCommand(previous);
                        return committed;
                    }
                    catch (UnauthorizedAccessException) { PinError("storage"); return false; }
                    catch (System.Security.SecurityException) { PinError("storage"); return false; }
                    catch (IOException) { PinError("storage"); return false; }
                    finally { tracker.Hotkey.Complete(committed, enabled); }
                }

                using (form = new SettingsForm(settings, start, Commit))
                {
                    if (form.ShowDialog() != DialogResult.OK || closing) return;
                    policy.Settings = settings = form.Result;
                    foreach (var window in pins.Managed.ToArray())
                    {
                        var process = policy.Describe(window, true);
                        if (process != null && (settings.Exclusions.Contains(process.Path, StringComparer.OrdinalIgnoreCase) ||
                            settings.Exclusions.Contains(Path.GetFileName(process.Path), StringComparer.OrdinalIgnoreCase)))
                            pins.ReleaseWindow(window);
                    }
                    tracker.ApplySettings();
                    if (KeyboardShortcut.Available && settings.Hotkey && !settings.Paused && !tracker.HotkeyRegistered) HotkeyError();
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
            T(KeyboardShortcut.Display(settings.Shortcut) + " is reserved or already in use.",
                "الاختصار محجوز أو مستخدم بالفعل: " + KeyboardShortcut.Display(settings.Shortcut)), ToolTipIcon.Info);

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

}
