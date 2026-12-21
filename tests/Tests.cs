using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Pinly
{
    internal static partial class Tests
    {
        private static int failures;
        private static string state;

        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);

        [STAThread]
        internal static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length > 0 && args[0] == "inspect") return Inspect();
            if (args.Length > 0 && args[0] == "measure-refresh") return MeasureRefresh();
            if (args.Length == 2 && args[0] == "capture-ui") return CaptureUi(args[1]);
            if (args.Length == 2 && args[0] == "capture-general") return CaptureUi(args[1], true);
            if (args.Length == 1 && args[0] == "compat-notepad") return CheckNotepad();
            if (args.Length == 3 && args[0] == "compat-browser") return CheckBrowser(args[1], args[2]);
            if (args.Length == 2 && args[0] == "capture-active-title") return CaptureActiveTitle(args[1]);
            if (args.Length > 1 && args[0] == "settings")
            {
                using (var form = new SettingsForm(new Settings { Language = args[1], Theme = args.Length > 2 ? args[2] : "system" }, false))
                    form.ShowDialog();
                return 0;
            }
            if (args.Length >= 2 && args[0] == "fixture") return RunFixture(args);
            if (args.Length == 2 && args[0] == "maintenance-fixture")
            {
                using (var receiver = new MaintenanceReceiver())
                {
                    PublishFixture(args[1], receiver.Handle);
                    Application.Run();
                }
                return 0;
            }
            if (args.Length == 3 && args[0] == "crash-pin")
            {
                var hwnd = new IntPtr(long.Parse(args[1]));
                var pin = new PinManager(new StateStore(args[2]));
                Native.GetWindowThreadProcessId(hwnd, out uint pid);
                if (!pin.Toggle(hwnd, ProcessIdentity.Read(pid)) || !Wait(() => pin.Managed.Contains(hwnd), pin.Reconcile)) return 1;
                Process.GetCurrentProcess().Kill(); // The parent verifies the window survives an abrupt pin controller exit.
                return 1;
            }
            state = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-" + Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(state);
            try
            {
                bool releaseSmoke = args.Length == 1 && args[0] == "release-smoke";
                TestState();
                if (KeyboardShortcut.Available && !releaseSmoke) TestShortcuts();
                if (!KeyboardShortcut.Available) TestDeferredShortcut();
                if (!releaseSmoke) TestCustomCaption();
                TestWindows();
                if (!releaseSmoke)
                {
                    TestRecoveryBoundaries();
                    TestNewWindowIdentity();
                    TestMaintenanceTargets();
                }
                CheckSettingsUi();
            }
            catch (Exception exception) { Console.WriteLine("ERROR " + exception); failures++; }
            finally { Directory.Delete(state, true); }
            Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED");
            return failures == 0 ? 0 : 1;
        }

        private static void TestState()
        {
            var store = new StateStore(state);
            Check("missing settings return default", store.Read<Settings>("settings.json") == null);
            store.Write("settings.json", new Settings { Language = "ar", ButtonSize = 999, Offset = -10, Theme = "custom" });
            var settings = store.Read<Settings>("settings.json");
            settings.Normalize();
            Check("local settings round-trip, bounds, and Arabic", settings.Arabic && settings.ButtonSize == 48 &&
                settings.Offset == 0 && settings.Theme == "system");
            settings.Exclusions.Add("example.exe");
            store.Write("settings.json", settings);
            Check("atomic settings replacement", store.Read<Settings>("settings.json").Exclusions.SequenceEqual(new[] { "example.exe" }) &&
                !File.Exists(Path.Combine(state, "settings.json.tmp")));
            string stale = Path.Combine(state, "settings.json.tmp");
            File.WriteAllText(stale, "another writer");
            store.Write("settings.json", settings);
            Check("atomic write leaves existing temporary files owned by another writer alone",
                File.ReadAllText(stale) == "another writer" &&
                Directory.GetFiles(state, "settings.json.*.tmp").Length == 0);
            File.Delete(stale);
            const string installed = @"C:\Test\Installed\Pinly.exe";
            const string portable = @"C:\Test\Portable\Pinly.exe";
            Check("startup ownership requires the exact quoted executable and ignores Windows path case",
                StateStore.OwnsStartup(installed, StateStore.StartupCommand(installed.ToUpperInvariant())) &&
                !StateStore.OwnsStartup(installed, StateStore.StartupCommand(portable)) &&
                !StateStore.OwnsStartup(installed, StateStore.StartupCommand(installed) + " --exit"));
        }

        private static void TestRecoveryBoundaries()
        {
            string journal = Path.Combine(state, "pins.json");
            File.Delete(journal);
            var store = new StateStore(state);
            using (var fixture = Open("classic"))
            {
                IntPtr hwnd = fixture.Window;
                uint thread = Native.GetWindowThreadProcessId(hwnd, out uint pid);
                var identity = ProcessIdentity.Read(pid);
                if (hwnd == IntPtr.Zero || identity == null) throw new InvalidOperationException("Recovery fixture unavailable");
                var record = new PinRecord
                {
                    Handle = hwnd.ToInt64(), Process = pid, Thread = thread, Born = identity.Born,
                    Class = Native.WindowClass(hwnd), Token = 491
                };
                void SetTopmost(bool topmost)
                {
                    Native.SetWindowPos(hwnd, topmost ? Native.Topmost : Native.NotTopmost, 0, 0, 0, 0, Native.Place | Native.Async);
                    if (!Wait(() => Native.IsTopmost(hwnd) == topmost)) throw new InvalidOperationException("Cannot arrange recovery fixture");
                }

                Directory.CreateDirectory(journal);
                try
                {
                    var blocked = new PinManager(store);
                    string failure = null;
                    blocked.Error += reason => failure = reason;
                    Check("failed pending journal write prevents the pin request",
                        !blocked.Toggle(hwnd, identity) && failure == "storage" && !blocked.Busy &&
                        !Native.IsTopmost(hwnd) && Native.GetProp(hwnd, PinRecord.Marker) == IntPtr.Zero);
                }
                finally { Directory.Delete(journal); }

                store.Write("pins.json", new[] { record }.ToList());
                new PinManager(store).Recover();
                Check("crash before installing a window marker leaves the window untouched",
                    !Native.IsTopmost(hwnd) && Native.GetProp(hwnd, PinRecord.Marker) == IntPtr.Zero);

                Native.SetProp(hwnd, PinRecord.Marker, new IntPtr(record.Token));
                store.Write("pins.json", new[] { record }.ToList());
                new PinManager(store).Recover();
                Check("prepared marker with no applied request is discarded",
                    !Native.IsTopmost(hwnd) && Native.GetProp(hwnd, PinRecord.Marker) == IntPtr.Zero);

                SetTopmost(true);
                Native.SetProp(hwnd, PinRecord.Marker, new IntPtr(record.Token));
                store.Write("pins.json", new[] { record }.ToList());
                new PinManager(store).Recover();
                Check("unconfirmed topmost without a receipt is left in place",
                    Native.IsTopmost(hwnd) && Native.GetProp(hwnd, PinRecord.Marker) == IntPtr.Zero);
                SetTopmost(false);

                SetTopmost(true);
                Native.SetProp(hwnd, PinRecord.Marker, new IntPtr(record.Token));
                Native.SetProp(hwnd, PinRecord.ConfirmationMarker, new IntPtr(record.Token + 1));
                store.Write("pins.json", new[] { record }.ToList());
                new PinManager(store).Recover();
                Check("a different confirmation token never demotes a window", Native.IsTopmost(hwnd));
                Native.RemoveProp(hwnd, PinRecord.ConfirmationMarker);
                SetTopmost(false);

                SetTopmost(true);
                Native.SetProp(hwnd, PinRecord.Marker, new IntPtr(record.Token));
                Native.SetProp(hwnd, PinRecord.ConfirmationMarker, new IntPtr(record.Token));
                store.Write("pins.json", new[] { record }.ToList());
                bool writeDenied = false;
                using (File.Open(journal, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    record.Confirmed = true;
                    try { store.Write("pins.json", new[] { record }.ToList()); }
                    catch (IOException) { writeDenied = true; }
                    finally { record.Confirmed = false; }
                }
                Check("confirmation write failure leaves the pending journal readable",
                    writeDenied && store.Read<System.Collections.Generic.List<PinRecord>>("pins.json")?.Single().Confirmed == false);
                var restored = new PinManager(store);
                restored.Recover();
                Check("receipt restores an applied pin when saving confirmation failed",
                    Wait(() => !Native.IsTopmost(hwnd) && !restored.Busy, restored.Reconcile) &&
                    Native.GetProp(hwnd, PinRecord.Marker) == IntPtr.Zero &&
                    Native.GetProp(hwnd, PinRecord.ConfirmationMarker) == IntPtr.Zero);

                SetTopmost(true);
                Native.SetProp(hwnd, PinRecord.Marker, new IntPtr(record.Token));
                Native.SetProp(hwnd, PinRecord.ConfirmationMarker, new IntPtr(record.Token));
                record.Confirmed = true;
                record.Born--;
                store.Write("pins.json", new[] { record }.ToList());
                new PinManager(store).Recover();
                Check("both markers still require an exact process creation time", Native.IsTopmost(hwnd));
                record.Born++;
                store.Write("pins.json", new[] { record }.ToList());
                restored = new PinManager(store);
                restored.Recover();
                Check("retry with the matching durable identity recovers and clears both markers",
                    Wait(() => !Native.IsTopmost(hwnd) && !restored.Busy, restored.Reconcile) &&
                    Native.GetProp(hwnd, PinRecord.ConfirmationMarker) == IntPtr.Zero);

                var pinned = new PinManager(store);
                Check("normal confirmation writes a matching window receipt",
                    pinned.Toggle(hwnd, identity) && Wait(() => pinned.HasConfirmedPin(hwnd), pinned.Reconcile) &&
                    Native.GetProp(hwnd, PinRecord.ConfirmationMarker) == Native.GetProp(hwnd, PinRecord.Marker) &&
                    Native.GetProp(hwnd, PinRecord.ConfirmationMarker) != IntPtr.Zero);
                pinned.ReleaseAll();
                Wait(() => !pinned.Busy, pinned.Reconcile);
            }
        }

        private static void TestNewWindowIdentity()
        {
            var settings = new Settings();
            var policy = new WindowPolicy((uint)Process.GetCurrentProcess().Id, settings);
            var pins = new PinManager(new StateStore(state));
            using (var tracker = new Tracker(policy, pins))
            {
                bool eligible = true, clean = true, rejected = true;
                for (int index = 0; index < 4; ++index)
                {
                    IntPtr closed;
                    using (var replacement = Open("classic"))
                    {
                        closed = replacement.Window;
                        var cached = policy.Describe(closed);
                        policy.WindowCreated(closed);
                        var refreshed = policy.Describe(closed);
                        eligible &= cached != null && refreshed != null && !ReferenceEquals(cached, refreshed) &&
                            cached.Born == refreshed.Born && policy.Eligible(closed);
                        tracker.Refresh();
                    }
                    clean &= Wait(() => tracker.ButtonFor(closed) == IntPtr.Zero, tracker.Refresh);
                    using (var next = Open("fullscreen"))
                    {
                        tracker.PinWindow(next.Window);
                        rejected &= next.Window != IntPtr.Zero && !policy.Eligible(next.Window, true) &&
                            !Native.IsTopmost(next.Window) && tracker.ButtonFor(next.Window) == IntPtr.Zero;
                    }
                }
                Check("creation invalidates cached process identity and reacquires its live birth time", eligible);
                Check("rapid close and recreation removes stale overlay handles", clean);
                Check("recreated fullscreen targets cannot be pinned or receive a caption pin", rejected);
            }
        }

        private sealed class MaintenanceReceiver : NativeWindow, IDisposable
        {
            internal MaintenanceReceiver() => CreateHandle(new CreateParams { Caption = Tracker.ReceiverCaption });
            protected override void WndProc(ref Message message)
            {
                if (message.Msg == Native.Work + 1) Application.ExitThread();
                else base.WndProc(ref message);
            }
            public void Dispose() => DestroyHandle();
        }

        private static void TestMaintenanceTargets()
        {
            Process StartTarget(string kind, out string executable)
            {
                var folder = Directory.CreateDirectory(Path.Combine(state, kind));
                executable = Path.Combine(folder.FullName, "Pinly.exe");
                File.Copy(Application.ExecutablePath, executable);
                string ready = Path.Combine(folder.FullName, "receiver.hwnd");
                var process = Process.Start(new ProcessStartInfo(executable, "maintenance-fixture \"" + ready + "\"")
                    { UseShellExecute = false, CreateNoWindow = true });
                if (Wait(() => File.Exists(ready) || process.HasExited) && !process.HasExited) return process;
                if (!process.HasExited) process.Kill();
                process.Dispose();
                throw new InvalidOperationException("Maintenance fixture did not start");
            }

            using (var install = StartTarget("Installed", out string installed))
            using (var portable = StartTarget("Portable", out string portablePath))
            {
                try
                {
                    Check("installer maintenance closes the intended executable without closing Portable",
                        Program.StopInstalled(installed) == 0 && install.HasExited && !portable.HasExited);
                    Check("maintenance can be retried with no matching process",
                        Program.StopInstalled(installed) == 0 && !portable.HasExited);
                }
                finally
                {
                    Program.StopInstalled(portablePath);
                    foreach (var process in new[] { install, portable })
                    {
                        if (!process.HasExited) process.Kill();
                        process.WaitForExit();
                    }
                }
            }
        }

        private static void TestCustomCaption()
        {
            var frame = new Rectangle(50, 20, 650, 400);
            int Hits(int x, int y, bool right, int dragStart, int dragEnd)
            {
                int delta = right ? frame.Right - x : x - frame.Left;
                if (y < 28 || y >= 50) return 12;
                if (delta < 45) return 20;
                if (delta < 91) return 9;
                if (delta < 137) return 8;
                return delta >= dragStart && delta <= dragEnd ? 2 : 1;
            }
            var rightSlot = CustomCaption.Find(frame, 96, 38, 2, false, false, (x, y) => Hits(x, y, true, 144, 240));
            Check("custom caption right-side slot stays outside native controls", rightSlot.Width == 38 &&
                rightSlot.Right < frame.Right - 137);
            var leftSlot = CustomCaption.Find(frame, 96, 38, 2, false, false, (x, y) => Hits(x, y, false, 165, 193));
            Check("mirrored custom caption discovers the opposite edge and narrows to a verified gap",
                leftSlot.Width == 24 && leftSlot.Left >= frame.Left + 165 && leftSlot.Right <= frame.Left + 194);
            var busySlot = CustomCaption.Find(frame, 96, 38, 2, true, false, (x, y) => Hits(x, y, false, 165, 179));
            Check("custom caption with no minimum-width drag strip stays clear", busySlot.IsEmpty);
            var interrupted = CustomCaption.Find(frame, 96, 38, 2, true, false,
                (x, y) => y == 34 && x - frame.Left >= 145 ? 1 : Hits(x, y, false, 144, 370));
            Check("a client control in a sampled row prevents an overlay", interrupted.IsEmpty);
            var systemButtons = new Rectangle(frame.Right - 148, frame.Top, 148, 32);
            var usingSystemBounds = CustomCaption.Find(frame, 96, 38, 2, false, false,
                (x, y) => x < systemButtons.Left && y >= frame.Top + 8 && y < frame.Top + 32 ? 2 : 1, systemButtons);
            Check("DWM geometry can anchor a custom drag strip without hit-test button codes",
                !usingSystemBounds.IsEmpty && !usingSystemBounds.IntersectsWith(systemButtons));
            var clientDrawn = CustomCaption.Find(frame, 96, 38, 2, false, true,
                (x, y) => x >= frame.Left + 76 && x < frame.Left + 220 && y >= frame.Top + 8 && y < frame.Top + 31 ? 2 : 1,
                allowDragStrip: true);
            Check("client-drawn controls can use a separately verified drag strip", !clientDrawn.IsEmpty &&
                clientDrawn.Left >= frame.Left + 78 && clientDrawn.Right <= frame.Left + 218);
            var deepDragStrip = CustomCaption.Find(frame, 96, 38, 2, false, false,
                (x, y) => x > frame.Right - 240 && y >= frame.Top + 34 && y < frame.Top + 54 ? 2 : 1,
                systemButtons, allowDragStrip: true);
            Check("a verified lower title-band strip can sit below custom controls",
                !deepDragStrip.IsEmpty && deepDragStrip.Top >= systemButtons.Bottom);
            var narrowHeader = CustomCaption.Find(frame, 96, 38, 2, false, false,
                (x, y) => x > frame.Right - 240 && x < systemButtons.Left &&
                    y >= frame.Top + 8 && y < frame.Top + 24 ? 2 : 1,
                systemButtons, allowDragStrip: true);
            Check("a compact pin fits a shallow drag strip without crossing its lower boundary",
                !narrowHeader.IsEmpty && narrowHeader.Height == 14 && narrowHeader.Top >= frame.Top + 8 && narrowHeader.Bottom <= frame.Top + 24);
            Color lightOutline = ButtonPalette.GlyphOutline(Color.FromArgb(28, 28, 28));
            Color darkOutline = ButtonPalette.GlyphOutline(Color.White);
            Check("caption glyph has a contrasting edge on light and dark backgrounds", lightOutline.R == 255 &&
                darkOutline.R == 0 && lightOutline.A >= 200 && darkOutline.A >= 200);
            var timeout = CustomCaption.Find(frame, 96, 38, 2, false, false, (x, y) => Native.HitTestUnavailable);
            Check("custom caption omits overlays when hit tests time out", timeout.IsEmpty);
        }

        private static void TestWindows()
        {
            var store = new StateStore(state);
            var settings = new Settings();
            var pins = new PinManager(store);
            var policy = new WindowPolicy((uint)Process.GetCurrentProcess().Id, settings);
            Console.WriteLine("Environment Windows " + Environment.OSVersion.Version + ", screen(s) " +
                string.Join(", ", Screen.AllScreens.Select(screen => screen.Bounds.ToString())));
            using (var first = Open("classic"))
            using (var second = Open("second"))
            using (var external = Open("prepin"))
            {
                if (first.Window == IntPtr.Zero || second.Window == IntPtr.Zero || external.Window == IntPtr.Zero)
                    throw new InvalidOperationException("Unable to observe the fixture windows on this desktop.");
                var firstWindow = first.Window;
                var secondWindow = second.Window;
                var foreignWindow = external.Window;
                Native.SetWindowPos(foreignWindow, Native.Topmost, 0, 0, 0, 0, Native.Place | Native.Async);
                Check("external fixture topmost state is established", Wait(() => Native.IsTopmost(foreignWindow)));
                Check("standard process identity and eligibility", policy.Describe(firstWindow)?.Standard == true && policy.Eligible(firstWindow));
                Check("classic non-client slot", policy.TrySlot(firstWindow, out var position, out uint dpi));
                Console.WriteLine("Classic slot " + position + ", dpi " + dpi);
                if (position.IsEmpty) Describe(firstWindow);
                var before = Native.VisibleBounds(firstWindow);
                var foreground = Native.GetForegroundWindow();
                Check("initial native topmost bit off", !Native.IsTopmost(firstWindow));
                Check("pin independent windows", pins.Toggle(firstWindow, policy.Describe(firstWindow)) &&
                    pins.Toggle(secondWindow, policy.Describe(secondWindow)) &&
                    Wait(() => pins.Managed.Count() == 2, pins.Reconcile));
                Check("pinning leaves geometry and foreground intact", before == Native.VisibleBounds(firstWindow) &&
                    foreground == Native.GetForegroundWindow());
                Check("preexisting topmost belongs to the other application", Native.IsTopmost(foreignWindow) &&
                    !pins.Toggle(foreignWindow, policy.Describe(foreignWindow)));
                Check("single-window unpin leaves the second pinned", pins.Toggle(firstWindow, policy.Describe(firstWindow)) &&
                    Wait(() => !Native.IsTopmost(firstWindow) && Native.IsTopmost(secondWindow), pins.Reconcile));
                pins.ReleaseAll();
                Check("release all only reverts managed pins", Wait(() => !Native.IsTopmost(secondWindow) && !pins.Busy, pins.Reconcile) &&
                    Native.IsTopmost(foreignWindow));

                TestUnpinOrder(policy, pins, firstWindow, secondWindow, foreignWindow);
                TestKeepFrontUntilSelection(policy, pins, store, firstWindow, secondWindow);

                var started = Stopwatch.StartNew();
                using (var crashed = Start("crash-pin", firstWindow.ToInt64().ToString(), state))
                {
                    Check("abrupt child exit after confirmed pin", Wait(() => crashed.HasExited, timeout: 7000) &&
                        Native.IsTopmost(firstWindow));
                }
                var recovery = new PinManager(store);
                recovery.Recover();
                Check("crash journal restores the matching window", Wait(() => !Native.IsTopmost(firstWindow) && !recovery.Busy, recovery.Reconcile) &&
                    Native.IsTopmost(foreignWindow));
                Console.WriteLine("Crash and recovery elapsed " + started.ElapsedMilliseconds + " ms");

                var fake = new PinRecord
                {
                    Handle = foreignWindow.ToInt64(), Token = 1, Class = Native.WindowClass(foreignWindow),
                    Thread = Native.GetWindowThreadProcessId(foreignWindow, out uint pid), Process = pid,
                    Born = ProcessIdentity.Read(pid).Born, Confirmed = true
                };
                store.Write("pins.json", new[] { fake }.ToList());
                new PinManager(store).Recover();
                Check("stale handle record cannot unpin another application", Native.IsTopmost(foreignWindow));

                using (var tracker = new Tracker(policy, pins))
                {
                    Check("all six WinEvent hooks registered", tracker.HookCount == 6);
                    tracker.Refresh();
                    Check("button placed directly above the classic window", tracker.ButtonFor(firstWindow) != IntPtr.Zero &&
                        Native.VisibleNeighbour(tracker.ButtonFor(firstWindow), Native.Next) == firstWindow);
                    IntPtr captionButton = tracker.ButtonFor(firstWindow);
                    Check("overlay uses non-activating tool-window styles", captionButton != IntPtr.Zero &&
                        (Native.Bits(captionButton, Native.ExStyle) & (Native.NoActivate | Native.Tool)) ==
                        (Native.NoActivate | Native.Tool) &&
                        Native.SendMessageTimeout(captionButton, Native.MouseActivate, firstWindow, IntPtr.Zero, 2, 100, out var result) != IntPtr.Zero &&
                        result == new IntPtr(3));
                    Check("layered surface receives hit testing inside the pin slot only", !position.IsEmpty &&
                        Native.WindowFromPoint(new Native.PointL(position.Left + position.Width / 2, position.Top + position.Height / 2)) == captionButton &&
                        Native.WindowFromPoint(new Native.PointL(position.Right + 10, position.Top + position.Height / 2)) == firstWindow);
                    using (var hidden = new HiddenWindow())
                    {
                        Native.SetWindowPos(hidden.Handle, captionButton, 0, 0, 0, 0, Native.Place);
                        bool inserted = Native.GetWindow(captionButton, Native.Next) == hidden.Handle;
                        tracker.Refresh();
                        Check("hidden window reorders do not move or hide the displayed pin", inserted &&
                            tracker.ButtonFor(firstWindow) == captionButton &&
                            Native.GetWindow(captionButton, Native.Next) == hidden.Handle &&
                            Native.VisibleNeighbour(captionButton, Native.Next) == firstWindow);
                    }
                    using (var passive = new ClickThroughWindow())
                    {
                        Native.SetWindowPos(passive.Handle, Native.Topmost, position.X - 30, position.Y - 10,
                            position.Width + 60, position.Height + 30, Native.StayInactive | Native.Show);
                        tracker.Refresh();
                        var point = new Native.PointL(position.Left + position.Width / 2, position.Top + position.Height / 2);
                        Check("a click-through overlay does not hide the pin or receive its clicks",
                            Native.IsWindowVisible(passive.Handle) && Native.PassesMouseThrough(passive.Handle) &&
                            tracker.ButtonFor(firstWindow) == captionButton && Native.WindowFromPoint(point) == captionButton);
                        Check("pin stays visually below the transparent topmost overlay",
                            IsAbove(passive.Handle, captionButton));
                    }
                    ShowWindow(firstWindow, 6);
                    Check("minimize hides the button from WinEvent", Wait(() => tracker.ButtonFor(firstWindow) == IntPtr.Zero));
                    ShowWindow(firstWindow, 9);
                    Check("restore reschedules the button", Wait(() => tracker.ButtonFor(firstWindow) != IntPtr.Zero));
                    Native.SetWindowPos(firstWindow, IntPtr.Zero, 160, 175, 498, 305, Native.StayInactive | Native.NoZOrder);
                    Check("move and resize update button geometry via events", Wait(() => policy.TrySlot(firstWindow, out var current, out _) &&
                        Native.GetWindowRect(tracker.ButtonFor(firstWindow), out var actual) && current == actual.Area &&
                        current.Location != position.Location));
                    MeasureMotion(tracker, policy, firstWindow);
                    ShowWindow(firstWindow, 3);
                    Check("maximize updates button geometry", Wait(() => policy.TrySlot(firstWindow, out var current, out _) &&
                        Native.GetWindowRect(tracker.ButtonFor(firstWindow), out var actual) && current == actual.Area));
                    ShowWindow(firstWindow, 9);
                    Wait(() => tracker.ButtonFor(firstWindow) != IntPtr.Zero);

                    if (policy.TrySlot(firstWindow, out var currentSlot, out _))
                    {
                        Native.SetWindowPos(foreignWindow, Native.Topmost, currentSlot.X - 20, currentSlot.Y - 20, 300, 180, Native.StayInactive);
                        Check("foreign window overlapping the slot hides the overlay", Wait(() => tracker.ButtonFor(firstWindow) == IntPtr.Zero));
                        Native.SetWindowPos(foreignWindow, Native.Topmost, 20, 550, 300, 170, Native.StayInactive);
                        Check("uncover restores the overlay", Wait(() => tracker.ButtonFor(firstWindow) != IntPtr.Zero));
                    }
                    settings.Exclusions.Add(Path.GetFileName(Application.ExecutablePath));
                    tracker.ApplySettings();
                    Check("application exclusion hides the button", Wait(() => tracker.ButtonFor(firstWindow) == IntPtr.Zero));
                    settings.Exclusions.Clear();
                    tracker.ApplySettings();
                    Check("removing exclusion restores overlays", Wait(() => tracker.ButtonFor(firstWindow) != IntPtr.Zero));

                    using (var custom = Open("custom"))
                        Check("client-extended custom caption stays untouched", custom.Window != IntPtr.Zero &&
                            !policy.TrySlot(custom.Window, out _, out _) && tracker.ButtonFor(custom.Window) == IntPtr.Zero);
                    using (var layered = Open("layered"))
                    {
                        bool supported = layered.Window != IntPtr.Zero &&
                            (Native.Bits(layered.Window, Native.ExStyle) & Native.Layered) != 0 &&
                            Wait(() => tracker.ButtonFor(layered.Window) != IntPtr.Zero);
                        Check("an unlisted layered app exposes a safe custom caption button", supported);
                        if (!supported && layered.Window != IntPtr.Zero)
                        {
                            Describe(layered.Window);
                            var clock = Stopwatch.StartNew();
                            bool fresh = policy.TrySlot(layered.Window, out var slot, out _, fresh: true);
                            Console.WriteLine("Layered fresh=" + fresh + " " + slot + " at " + clock.ElapsedMilliseconds + "ms");
                            for (int i = 50; i <= 240; i += 8)
                                Console.Write(Native.HitTest(layered.Window, 655 - i, 154) + " ");
                            Console.WriteLine();
                        }
                    }
                    using (var borderless = Open("borderless"))
                    {
                        bool candidate = borderless.Window != IntPtr.Zero && tracker.AvailableWindows().Contains(borderless.Window);
                        Check("an unlisted borderless app is offered in the window menu without an unsafe overlay", candidate &&
                            !policy.TrySlot(borderless.Window, out _, out _) && tracker.ButtonFor(borderless.Window) == IntPtr.Zero);
                        tracker.PinWindow(borderless.Window);
                        Check("the universal menu action pins an unlisted window", candidate &&
                            Wait(() => pins.Managed.Contains(borderless.Window), pins.Reconcile) &&
                            !tracker.AvailableWindows().Contains(borderless.Window));
                        tracker.ReleaseWindow(borderless.Window);
                        Check("the universal menu action releases the unlisted window", candidate &&
                            Wait(() => !Native.IsTopmost(borderless.Window), pins.Reconcile));
                    }
                    using (var rtl = Open("rtl"))
                    {
                        bool safe = policy.TrySlot(rtl.Window, out var mirrored, out _);
                        Check("mirrored classic window uses left-side placement", safe &&
                            mirrored.Left < Native.VisibleBounds(rtl.Window).Left + Native.VisibleBounds(rtl.Window).Width / 2);
                        if (!safe) Describe(rtl.Window);
                    }
                    using (var full = Open("fullscreen"))
                        Check("fullscreen window is ineligible", Native.IsFullscreen(full.Window) && !policy.Eligible(full.Window));
                    using (var wpf = Open("wpf"))
                    {
                        bool supported = wpf.Window != IntPtr.Zero && Wait(() => tracker.ButtonFor(wpf.Window) != IntPtr.Zero);
                        Check("WPF window with a native caption gets a safe slot", supported);
                        if (!supported && wpf.Window != IntPtr.Zero)
                        {
                            Describe(wpf.Window);
                            bool found = policy.TrySlot(wpf.Window, out var candidate, out _);
                            Console.WriteLine("WPF eligible " + policy.Eligible(wpf.Window) + " slot " + found + " " + candidate);
                            foreach (var window in Native.WindowsInOrder())
                            {
                                var title = Native.WindowTitle(window);
                                if (!title.StartsWith("Pinly", StringComparison.Ordinal) && window != wpf.Window) continue;
                                Console.WriteLine(window + " " + title + " visible " + Native.IsWindowVisible(window) +
                                    " topmost " + Native.IsTopmost(window) + " bounds " + Native.VisibleBounds(window) +
                                    " prev " + Native.VisibleNeighbour(window, Native.Previous) + " next " + Native.VisibleNeighbour(window, Native.Next));
                            }
                        }
                    }
                    first.Dispose();
                    Check("closing target destroys its button", Wait(() => tracker.ButtonFor(firstWindow) == IntPtr.Zero));
                }
            }
        }

        private static void TestUnpinOrder(WindowPolicy policy, PinManager pins, IntPtr target, IntPtr foreground, IntPtr external)
        {
            Check("unpin insertion point keeps a normal active window above the recovered pin",
                PinManager.UnpinOrder(target, foreground) == foreground &&
                PinManager.UnpinOrder(target, target) == Native.NotTopmost &&
                PinManager.UnpinOrder(target, external) == Native.NotTopmost);

            if (!pins.Toggle(target, policy.Describe(target)) || !Wait(() => pins.Managed.Contains(target), pins.Reconcile))
            {
                Check("second-window unpin integration setup", false);
                return;
            }

            // The fixture itself requests focus, as a user click in its client area would do.
            Native.PostMessage(foreground, Native.Work + 5, IntPtr.Zero, IntPtr.Zero);
            if (Wait(() => Native.GetForegroundWindow() == foreground, timeout: 400))
            {
                pins.ReleaseWindow(target);
                Check("active page comes forward immediately after another window is unpinned", Wait(() =>
                    !Native.IsTopmost(target) && Native.WindowsInOrder().IndexOf(foreground) < Native.WindowsInOrder().IndexOf(target),
                    pins.Reconcile, 400) && Native.GetForegroundWindow() == foreground);
            }
            else
            {
                // An isolated desktop may deny activation. Verify Win32's demotion and placement against real HWNDs there.
                Native.SetWindowPos(target, PinManager.UnpinOrder(target, foreground), 0, 0, 0, 0, Native.Place | Native.Async);
                Check("real window demotes below an existing normal page in a single request", Wait(() =>
                    !Native.IsTopmost(target) && Native.WindowsInOrder().IndexOf(foreground) < Native.WindowsInOrder().IndexOf(target),
                    pins.Reconcile, 400));
            }
            pins.Reconcile();
        }

        private static void TestKeepFrontUntilSelection(WindowPolicy policy, PinManager pins, StateStore store,
            IntPtr pinned, IntPtr page)
        {
            Native.GetWindowRect(page, out var original);
            try
            {
                Native.SetWindowPos(page, IntPtr.Zero, 430, 220, 475, 310, Native.StayInactive | Native.NoZOrder);
                using (var tracker = new Tracker(policy, pins))
                {
                    bool setup = pins.Toggle(pinned, policy.Describe(pinned)) &&
                        Wait(() => pins.Managed.Contains(pinned), pins.Reconcile);
                    Check("overlapping windows are ready for the unpin click regression", setup);
                    if (!setup) return;

                    var foreground = Native.GetForegroundWindow();
                    if (foreground == pinned)
                    {
                        Native.PostMessage(page, Native.Work + 5, IntPtr.Zero, IntPtr.Zero);
                        Wait(() => Native.GetForegroundWindow() != pinned, timeout: 400);
                        foreground = Native.GetForegroundWindow();
                    }
                    tracker.ReleaseWindow(pinned);
                    Check("manual unpin clears topmost while keeping the released window in front",
                        Wait(() => !Native.IsTopmost(pinned) && !pins.Busy, tracker.Refresh) &&
                        pins.WaitingForSelection && IsAbove(pinned, page) && Native.GetForegroundWindow() == foreground);
                    Check("temporary selection order is omitted from the crash journal",
                        store.Read<System.Collections.Generic.List<PinRecord>>("pins.json")?.All(item => item.Window != pinned) == true);

                    var same = Native.VisibleBounds(pinned);
                    tracker.SelectAt(new Native.PointL(same.Left + 20, same.Top + 70));
                    Check("click on the released window itself preserves the front order", IsAbove(pinned, page));

                    var behind = Native.VisibleBounds(page);
                    var exposed = new Native.PointL(behind.Right - 30, behind.Top + 70);
                    Check("an exposed point resolves to the page behind the released window",
                        Native.GetAncestor(Native.WindowFromPoint(exposed), Native.Root) == page);
                    tracker.SelectAt(exposed);
                    Check("first selection raises the page even with no foreground transition",
                        Wait(() => IsAbove(page, pinned) && !pins.WaitingForSelection, tracker.Refresh) &&
                        Native.GetForegroundWindow() == foreground && !Native.IsTopmost(pinned));
                    Check("the same target can be pinned again after the watcher finishes",
                        pins.Toggle(pinned, policy.Describe(pinned)) && Wait(() => pins.Managed.Contains(pinned), pins.Reconcile));
                    pins.ReleaseAll();
                    Wait(() => !Native.IsTopmost(pinned) && !pins.Busy, pins.Reconcile);
                }
            }
            finally
            {
                var bounds = original.Area;
                Native.SetWindowPos(page, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, Native.StayInactive | Native.NoZOrder);
            }
        }

        private static bool IsAbove(IntPtr first, IntPtr second)
        {
            var order = Native.WindowsInOrder();
            int position = order.IndexOf(first);
            return position >= 0 && position < order.IndexOf(second);
        }

        private static void MeasureMotion(Tracker tracker, WindowPolicy policy, IntPtr window)
        {
            var times = new double[30];
            for (int i = 0; i < times.Length; i++)
            {
                var watch = Stopwatch.StartNew();
                Native.SetWindowPos(window, IntPtr.Zero, 160 + i * 2, 175 + i, 498, 305, Native.StayInactive | Native.NoZOrder);
                bool aligned = Wait(() => policy.TrySlot(window, out var slot, out _) &&
                    Native.GetWindowRect(tracker.ButtonFor(window), out var real) && slot == real.Area, timeout: 500);
                if (!aligned) { Check("30 successive window move updates", false); return; }
                times[i] = watch.Elapsed.TotalMilliseconds;
            }
            Array.Sort(times);
            Console.WriteLine("Move alignment: 30 samples; median " + times[14].ToString("F2") +
                " ms; p95 " + times[28].ToString("F2") + " ms; maximum " + times[29].ToString("F2") + " ms");
            Check("30 successive window move updates", true);
        }

        private static void Describe(IntPtr hwnd)
        {
            var window = new Native.WindowInfo { Size = (uint)Marshal.SizeOf(typeof(Native.WindowInfo)) };
            var title = new Native.TitleInfo { Size = (uint)Marshal.SizeOf(typeof(Native.TitleInfo)) };
            Native.GetWindowInfo(hwnd, ref window);
            Native.GetTitleBarInfo(hwnd, ref title);
            int buttons = Native.DwmGetWindowAttribute(hwnd, Native.CaptionButtons, out Native.Rect raw, 16);
            Console.WriteLine("Geometry window " + window.Window.Area + ", client " + window.Client.Area +
                ", title " + title.Bounds.Area + " / " + title.TitleState.ToString("X") +
                ", buttons " + raw.Area + " / " + buttons.ToString("X") + ", frame " + Native.VisibleBounds(hwnd) +
                ", styles " + window.Style.ToString("X") + "/" + window.ExStyle.ToString("X"));
        }

        private static int Inspect()
        {
            var settings = new Settings();
            var policy = new WindowPolicy((uint)Process.GetCurrentProcess().Id, settings);
            var known = new[] { "explorer.exe", "notepad.exe", "chrome.exe", "msedge.exe", "winword.exe", "excel.exe",
                "code.exe", "chatgpt.exe", "applicationframehost.exe", "brave.exe", "telegram.exe", "powertoys.exe",
                "powershell_ise.exe", "snippingtool.exe", "screenclippinghost.exe" };
            foreach (IntPtr hwnd in Native.WindowsInOrder())
            {
                if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd) || Native.IsCloaked(hwnd)) continue;
                var process = policy.Describe(hwnd);
                if (process == null || Native.WindowTitle(hwnd).Length == 0 ||
                    !known.Contains(Path.GetFileName(process.Path), StringComparer.OrdinalIgnoreCase)) continue;
                bool eligible = policy.Eligible(hwnd);
                bool slot = policy.TrySlot(hwnd, out var bounds, out uint dpi);
                Console.WriteLine(Path.GetFileName(process.Path) + " / " + Native.WindowClass(hwnd) +
                    " / eligible=" + eligible + " / safeSlot=" + slot + " / dpi=" + dpi +
                    (slot ? " / slot=" + bounds : ""));
            }
            return 0;
        }

        private static int RunFixture(string[] args)
        {
            string mode = args[1];
            if (mode == "wpf")
            {
                var application = new System.Windows.Application();
                System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
                var window = new System.Windows.Window
                {
                    Title = "Pinly WPF test", Width = 500, Height = 310,
                    Left = 710, Top = 145, Content = new System.Windows.Controls.TextBlock { Text = "Pinly WPF fixture" }
                };
                window.ContentRendered += delegate
                {
                    PublishFixture(args[2], new System.Windows.Interop.WindowInteropHelper(window).Handle);
                };
                return application.Run(window);
            }
            bool rtl = mode == "rtl";
            var form = new FixtureForm(mode)
            {
                Text = rtl ? "نافذة مثال Pinly" : "Pinly test " + mode,
                StartPosition = FormStartPosition.Manual, ShowInTaskbar = true,
                Bounds = mode == "second" ? new Rectangle(660, 220, 475, 310) :
                    mode == "prepin" ? new Rectangle(20, 550, 300, 170) : new Rectangle(135, 135, 520, 325),
                TopMost = mode == "prepin",
                RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No, RightToLeftLayout = rtl
            };
            if (mode == "fullscreen" || mode == "borderless") form.FormBorderStyle = FormBorderStyle.None;
            if (mode == "fullscreen") form.Bounds = Screen.PrimaryScreen.Bounds;
            if (mode.StartsWith("slow-", StringComparison.Ordinal))
            {
                int index = int.Parse(mode.Substring(5));
                form.Bounds = new Rectangle(80 + index % 2 * 420, 55 + index / 2 * 220, 390, 185);
            }
            form.Shown += delegate
            {
                if (mode == "layered") SetLayeredWindowAttributes(form.Handle, 0, 255, 2);
                PublishFixture(args[2], form.Handle);
            };
            Application.Run(form);
            return 0;
        }

        private static void PublishFixture(string destination, IntPtr hwnd)
        {
            string temporary = destination + ".tmp";
            File.WriteAllText(temporary, hwnd.ToInt64().ToString());
            File.Move(temporary, destination);
        }

        private static Fixture Open(string mode)
        {
            string file = Path.Combine(state, mode + "-" + Guid.NewGuid().ToString("N") + ".hwnd");
            var process = Start("fixture", mode, file);
            IntPtr hwnd = IntPtr.Zero;
            Wait(() =>
            {
                if (process.HasExited) return true;
                try { return File.Exists(file) && long.TryParse(File.ReadAllText(file), out long parsed) && Native.IsWindow(hwnd = new IntPtr(parsed)); }
                catch (IOException) { return false; }
            }, timeout: 7000);
            return new Fixture { Process = process, Window = hwnd };
        }

        private static Process Start(params string[] args) => Process.Start(new ProcessStartInfo
        {
            FileName = Application.ExecutablePath, Arguments = string.Join(" ", args.Select(arg => "\"" + arg + "\"")),
            UseShellExecute = false, CreateNoWindow = true
        });

        private static bool Wait(Func<bool> condition, Action tick = null, int timeout = 2200)
        {
            var elapsed = Stopwatch.StartNew();
            do
            {
                Application.DoEvents();
                tick?.Invoke();
                if (condition()) return true;
                Thread.Sleep(15);
            } while (elapsed.ElapsedMilliseconds < timeout);
            return false;
        }

        private static void Check(string name, bool success)
        {
            Console.WriteLine((success ? "PASS " : "FAIL ") + name);
            if (!success) failures++;
        }

        private sealed class Fixture : IDisposable
        {
            internal Process Process;
            internal IntPtr Window;
            public void Dispose()
            {
                if (Process == null) return;
                if (!Process.HasExited)
                {
                    Native.PostMessage(Window, 0x10, IntPtr.Zero, IntPtr.Zero);
                    if (!Process.WaitForExit(2500)) { Process.Kill(); Process.WaitForExit(); }
                }
                Process.Dispose();
                Process = null;
            }
        }

        private sealed class ClickThroughWindow : NativeWindow, IDisposable
        {
            internal ClickThroughWindow()
            {
                CreateHandle(new CreateParams
                {
                    Caption = "Pinly click-through fixture", Style = unchecked((int)Native.Popup),
                    ExStyle = (int)(Native.Tool | Native.NoActivate | Native.Layered | Native.Transparent)
                });
                SetLayeredWindowAttributes(Handle, 0, 12, 2);
            }
            public void Dispose() => DestroyHandle();
        }

        private sealed class HiddenWindow : NativeWindow, IDisposable
        {
            internal HiddenWindow()
            {
                CreateHandle(new CreateParams { Caption = "Pinly hidden fixture", Style = unchecked((int)Native.Popup) });
            }
            public void Dispose() => DestroyHandle();
        }

        private sealed class FixtureForm : Form
        {
            private readonly string mode;
            internal FixtureForm(string mode) { this.mode = mode; }
            protected override CreateParams CreateParams
            {
                get
                {
                    var options = base.CreateParams;
                    if (mode == "layered") options.ExStyle |= (int)Native.Layered;
                    return options;
                }
            }

            protected override void WndProc(ref Message message)
            {
                if (message.Msg == Native.Work + 5) { SetForegroundWindow(Handle); return; }
                if (mode.StartsWith("slow-", StringComparison.Ordinal))
                {
                    if (message.Msg == 0x83) { message.Result = IntPtr.Zero; return; }
                    if (message.Msg == Native.NcHitTest)
                    {
                        Thread.Sleep(35);
                        message.Result = new IntPtr(1);
                        return;
                    }
                }
                if (mode == "custom" || mode == "layered")
                {
                    if (message.Msg == 0x83) { message.Result = IntPtr.Zero; return; }
                    if (message.Msg == Native.NcHitTest)
                    {
                        if (mode == "custom") message.Result = new IntPtr(1);
                        else if (Native.GetWindowRect(Handle, out var bounds))
                        {
                            int x = unchecked((short)message.LParam.ToInt64());
                            int y = unchecked((short)(message.LParam.ToInt64() >> 16));
                            int distance = bounds.Right - x;
                            int row = y - bounds.Top;
                            int hit = 1;
                            if (row >= 8 && row < 39)
                            {
                                if (distance <= 48) hit = 20;
                                else if (distance <= 95) hit = 9;
                                else if (distance <= 140) hit = 8;
                                else if (distance <= 255) hit = 2;
                            }
                            message.Result = new IntPtr(hit);
                        }
                        return;
                    }
                }
                base.WndProc(ref message);
            }
        }
    }
}
