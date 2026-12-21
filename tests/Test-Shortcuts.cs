using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Windows.Forms;

namespace Pinly
{
    internal static partial class Tests
    {
        [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
        [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);

        private static bool CaptureModifiedKey()
        {
            var saved = new byte[256];
            if (!GetKeyboardState(saved)) return false;
            using (var capture = new ShortcutCapture(new Settings { Language = "en" }, "dark"))
            {
                capture.Show();
                Application.DoEvents();
                var button = Descendants(capture).OfType<SettingsButton>().Single();
                var keys = new byte[256];
                keys[(int)Keys.ControlKey] = 0x80;
                keys[(int)Keys.ShiftKey] = 0x80;
                try
                {
                    if (!SetKeyboardState(keys)) return false;
                    var reserved = Message.Create(button.Handle, 0x100, (IntPtr)Keys.F12, IntPtr.Zero);
                    if (!button.PreProcessMessage(ref reserved) || capture.SelectedCode != 0) return false;
                    var change = Message.Create(button.Handle, 0x100, (IntPtr)Keys.K, IntPtr.Zero);
                    return button.PreProcessMessage(ref change) &&
                        capture.SelectedCode == KeyboardShortcut.Code(KeyboardShortcut.Ctrl | KeyboardShortcut.Shift, Keys.K);
                }
                finally { SetKeyboardState(saved); }
            }
        }

        private static void TestDeferredShortcut()
        {
            var settings = new Settings { Hotkey = true };
            var policy = new WindowPolicy((uint)System.Diagnostics.Process.GetCurrentProcess().Id, settings);
            var pins = new PinManager(new StateStore(state));
            using (var tracker = new Tracker(policy, pins))
            {
                bool defaultDisabled = !tracker.HotkeyRegistered;
                settings.ShortcutCode = KeyboardShortcut.Code(KeyboardShortcut.Ctrl | KeyboardShortcut.Shift, Keys.K);
                tracker.ApplySettings();
                bool customDisabled = !tracker.HotkeyRegistered;
                settings.Paused = true;
                tracker.ApplySettings();
                settings.Paused = false;
                tracker.ApplySettings();
                Check("beta.7 registers neither saved default nor custom shortcut, including after resume",
                    defaultDisabled && customDisabled && !tracker.HotkeyRegistered);
            }
        }

        private static void TestShortcuts()
        {
            const int modifiers = KeyboardShortcut.Ctrl | KeyboardShortcut.Alt | KeyboardShortcut.Shift;
            int first = KeyboardShortcut.Code(modifiers, Keys.F9);
            int second = KeyboardShortcut.Code(modifiers, Keys.F10);
            var store = new StateStore(state);
            File.WriteAllText(Path.Combine(state, "legacy-shortcut.json"), "{\"Hotkey\":true}");
            var legacy = store.Read<Settings>("legacy-shortcut.json");
            Check("legacy enabled shortcut resolves to Ctrl + Alt + P", legacy.Hotkey &&
                legacy.Shortcut == KeyboardShortcut.Default && KeyboardShortcut.Display(legacy.Shortcut) == "Ctrl + Alt + P");
            legacy.ShortcutCode = second;
            legacy.Hotkey = false;
            store.Write("custom-shortcut.json", legacy);
            var reload = new StateStore(state).Read<Settings>("custom-shortcut.json");
            Check("custom shortcut and disabled state survive settings reload", reload.Shortcut == second && !reload.Hotkey);
            reload.ShortcutCode = int.MaxValue;
            Check("invalid persisted shortcut falls back to the legacy default", reload.Shortcut == KeyboardShortcut.Default);
            Check("letter, digit, numpad, function and Windows modifier are supported",
                KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Alt, Keys.Z)) &&
                KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Shift, Keys.D0)) &&
                KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Ctrl, Keys.NumPad2)) &&
                KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Win | KeyboardShortcut.Ctrl | KeyboardShortcut.Alt, Keys.F24)));
            Check("bare keys, unsafe shortcuts and the reserved debugger key are rejected",
                !KeyboardShortcut.IsValid((int)Keys.P) &&
                !KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Ctrl | KeyboardShortcut.Alt, Keys.Delete)) &&
                !KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Alt, Keys.F4)) &&
                !KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Ctrl, Keys.F12)) &&
                !KeyboardShortcut.IsValid(KeyboardShortcut.Code(KeyboardShortcut.Win, Keys.E)));
            Check("WinForms captures a modified key and refuses debugger-reserved F12", CaptureModifiedKey());
            using (var receiver = new Form())
            using (var rival = new Form())
            {
                var shortcut = new ShortcutRegistration(receiver.Handle);
                try
                {
                    Check("Win32 registers the first shortcut", shortcut.Prepare(first, true));
                    shortcut.Complete(true, true);
                    bool conflict = Native.RegisterHotKey(rival.Handle, 9, modifiers, (uint)Keys.F10);
                    Check("Win32 conflict fixture registers independently", conflict);
                    Check("conflicting registration leaves the previous shortcut owned", conflict &&
                        !shortcut.Prepare(second, true) && shortcut.Matches(1, ((int)Keys.F9 << 16) | modifiers) &&
                        !Native.RegisterHotKey(rival.Handle, 10, modifiers, (uint)Keys.F9));
                    if (conflict) Native.UnregisterHotKey(rival.Handle, 9);
                    Check("available shortcut is staged while previous one remains active", shortcut.Prepare(second, true) &&
                        shortcut.Matches(1, ((int)Keys.F9 << 16) | modifiers) &&
                        !shortcut.Matches(2, ((int)Keys.F10 << 16) | modifiers));
                    shortcut.Complete(false, true);
                    Check("failed settings save releases staged shortcut and preserves old shortcut",
                        shortcut.Matches(1, ((int)Keys.F9 << 16) | modifiers) &&
                        Native.RegisterHotKey(rival.Handle, 9, modifiers, (uint)Keys.F10));
                    Native.UnregisterHotKey(rival.Handle, 9);
                    Check("replacement can be staged again", shortcut.Prepare(second, true));
                    shortcut.Complete(true, true);
                    Check("committing changes registration immediately and rejects stale messages",
                        shortcut.Matches(2, ((int)Keys.F10 << 16) | modifiers) &&
                        !shortcut.Matches(1, ((int)Keys.F9 << 16) | modifiers) &&
                        !shortcut.Matches(2, ((int)Keys.F9 << 16) | modifiers) &&
                        Native.RegisterHotKey(rival.Handle, 9, modifiers, (uint)Keys.F9));
                    Native.UnregisterHotKey(rival.Handle, 9);
                    shortcut.Complete(true, false);
                    Check("disabling releases the chord for another app", !shortcut.Registered &&
                        Native.RegisterHotKey(rival.Handle, 9, modifiers, (uint)Keys.F10));
                    Native.UnregisterHotKey(rival.Handle, 9);
                }
                finally { shortcut.Complete(true, false); }
            }
        }
    }
}
