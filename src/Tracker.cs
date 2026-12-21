using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Pinly
{
    internal sealed class Tracker : NativeWindow, IDisposable
    {
        internal const string ReceiverCaption = "Pinly event receiver";
        internal const int ActivateMessage = Native.Work + 2;
        internal const int OpenSettingsMessage = Native.Work + 3;
        private readonly Native.EventCallback callback;
        private readonly List<IntPtr> hooks = new List<IntPtr>();
        private readonly Dictionary<IntPtr, PinButton> buttons = new Dictionary<IntPtr, PinButton>();
        private readonly WindowPolicy policy;
        private readonly PinManager pins;
        private readonly uint ownProcess;
        private static readonly uint RawDeviceSize = (uint)Marshal.SizeOf(typeof(Native.RawInputDevice));
        private static readonly uint RawHeaderSize = (uint)Marshal.SizeOf(typeof(Native.RawInputHeader));
        private static readonly uint RawMouseSize = (uint)Marshal.SizeOf(typeof(Native.RawMouse));
        private readonly Timer fallback = new Timer { Interval = 1800 };
        private readonly Timer captionUpdate = new Timer { Interval = 180 };
        private int sweeps;
        private bool queued, listeningForMouse, stopped;
        internal readonly ShortcutRegistration Hotkey;
        internal bool HotkeyRegistered => Hotkey.Registered;
        internal int HookCount => hooks.Count;
        internal event Action Shutdown;
        internal event Action OpenSettings;

        internal Tracker(WindowPolicy policy, PinManager pins)
        {
            this.policy = policy;
            this.pins = pins;
            CreateHandle(new CreateParams { Caption = ReceiverCaption, ExStyle = (int)Native.Tool });
            Hotkey = new ShortcutRegistration(Handle);
            Native.GetWindowThreadProcessId(Handle, out ownProcess);
            callback = WinEvent;
            Hook(Native.Foreground, Native.Foreground);
            Hook(Native.MoveStart, Native.MoveEnd);
            Hook(Native.MinimizeStart, Native.MinimizeEnd);
            Hook(Native.Create, Native.Reorder);
            Hook(Native.State, Native.Name);
            Hook(Native.ObjectCloaked, Native.ObjectUncloaked);
            fallback.Tick += delegate
            {
                if (++sweeps % 16 == 0) policy.ClearProcessCache();
                Refresh();
            };
            captionUpdate.Tick += delegate
            {
                captionUpdate.Stop();
                RequestRefresh();
            };
            fallback.Start();
            ApplySettings();
        }

        internal void ApplySettings()
        {
            bool enabled = KeyboardShortcut.Available && !policy.Settings.Paused && policy.Settings.Hotkey;
            if (Hotkey.Prepare(policy.Settings.Shortcut, enabled)) Hotkey.Complete(true, enabled);
            if (policy.Settings.Paused) pins.CancelSelection();
            SetMouseListening(pins.WaitingForSelection);
            RequestRefresh();
        }

        internal IntPtr ButtonFor(IntPtr hwnd) => buttons.TryGetValue(hwnd, out var button) && button.Visible
            ? button.Handle : IntPtr.Zero;

        internal void RequestRefresh()
        {
            if (!stopped && !queued)
                queued = Native.PostMessage(Handle, Native.Work, IntPtr.Zero, IntPtr.Zero);
        }

        private void Hook(uint first, uint last)
        {
            var hook = Native.SetWinEventHook(first, last, IntPtr.Zero, callback, 0, 0, 2); // OUTOFCONTEXT | SKIPOWNPROCESS
            if (hook != IntPtr.Zero) hooks.Add(hook);
        }

        private void WinEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (stopped || child != 0 || hwnd == IntPtr.Zero) return;
            if (obj != 0)
            {
                // Merge toolbar and tab events that belong to the same layout change.
                if (obj == -4 && evt == Native.Reorder && policy.MarkCaptionChanged(hwnd))
                    captionUpdate.Start();
                return;
            }
            if (evt == Native.Destroy)
            {
                policy.Remove(hwnd);
                Remove(hwnd);
            }
            else if (Native.GetAncestor(hwnd, Native.Root) != hwnd) return;
            else if (evt == Native.Create)
            {
                policy.WindowCreated(hwnd);
                Remove(hwnd);
            }
            if ((evt == Native.State || evt == Native.ObjectShow || evt == Native.ObjectUncloaked) &&
                policy.MarkCaptionChanged(hwnd))
                captionUpdate.Start();
            if ((evt == Native.MinimizeStart || evt == Native.ObjectHide || evt == Native.ObjectCloaked) &&
                (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd) || Native.IsCloaked(hwnd)))
                if (buttons.TryGetValue(hwnd, out var button)) button.Hide();
            if (evt == Native.Foreground && pins.WaitingForSelection && Native.GetForegroundWindow() == hwnd)
            {
                pins.Selected(hwnd, alreadyRaisedOnly: true);
                SetMouseListening(pins.WaitingForSelection);
            }
            RequestRefresh();
        }

        protected override void WndProc(ref Message message)
        {
            switch (message.Msg)
            {
                case Native.Work:
                    queued = false;
                    Refresh();
                    return;
                case Native.RawInput:
                    HandleRawMouse(message.LParam);
                    break;
                case Native.Hotkey:
                    if (KeyboardShortcut.Available && Hotkey.Matches(message.WParam.ToInt32(), message.LParam.ToInt32()) &&
                        !policy.Settings.Paused &&
                        !Application.OpenForms.OfType<ShortcutCapture>().Any()) Toggle(Native.GetForegroundWindow(), false);
                    return;
                case Native.Work + 1:
                    Shutdown?.Invoke();
                    return;
                case ActivateMessage:
                    if (!stopped && Native.PostMessage(Handle, OpenSettingsMessage, IntPtr.Zero, IntPtr.Zero))
                        message.Result = new IntPtr(1);
                    return;
                case OpenSettingsMessage:
                    OpenSettings?.Invoke();
                    return;
                case 0x0016: // WM_ENDSESSION
                    if (message.WParam != IntPtr.Zero) pins.ReleaseAll();
                    break;
                case 0x007E: // WM_DISPLAYCHANGE
                case 0x001A: // WM_SETTINGCHANGE
                case 0x031A: // WM_THEMECHANGED
                case 0x0320: // WM_DWMCOLORIZATIONCOLORCHANGED
                    policy.ClearCache();
                    RequestRefresh();
                    break;
            }
            base.WndProc(ref message);
        }

        internal void Refresh()
        {
            if (stopped) return;
            pins.Reconcile();
            SetMouseListening(pins.WaitingForSelection);
            if (policy.Settings.Paused)
            {
                foreach (var window in buttons.Keys.ToArray()) Remove(window);
                return;
            }
            var foreground = Native.GetForegroundWindow();
            Rectangle fullscreen = Native.IsFullscreen(foreground) ? Native.VisibleBounds(foreground) : Rectangle.Empty;
            var present = new HashSet<IntPtr>();
            var managed = new HashSet<IntPtr>(pins.Managed);
            var ownButtons = new HashSet<IntPtr>(buttons.Values.Select(button => button.Handle));
            var occluders = new List<Rectangle>();
            foreach (var window in Native.WindowsInOrder())
            {
                if (ownButtons.Contains(window) || window == Native.GetShellWindow() ||
                    !Native.IsWindowVisible(window) || Native.IsIconic(window) || Native.IsCloaked(window) || Native.PassesMouseThrough(window)) continue;
                var frame = Native.VisibleBounds(window);
                if (frame.Width <= 0 || frame.Height <= 0) continue;
                var titleArea = new Rectangle(frame.X, frame.Y, frame.Width,
                    Math.Min(frame.Height, WindowPolicy.Scale(54, Native.GetDpiForWindow(window))));
                if (!fullscreen.IntersectsWith(frame) && !occluders.Exists(area => area.Contains(titleArea)) &&
                    policy.Eligible(window) &&
                    policy.TrySlot(window, out var slot, out uint dpi) &&
                    !occluders.Exists(area => area.IntersectsWith(slot)))
                {
                    present.Add(window);
                    if (!buttons.TryGetValue(window, out var button))
                        buttons[window] = button = new PinButton(window, target => Toggle(target, true));
                    button.Present(slot, dpi, ButtonPalette.For(window, policy.Settings.Theme, window == foreground),
                        Native.IsTopmost(window), managed.Contains(window));
                }
                occluders.Add(frame);
            }
            // Keep occluded windows' button handles only while the target remains open and eligible.
            foreach (var window in buttons.Keys.ToArray())
            {
                if (present.Contains(window)) continue;
                if (Native.IsWindow(window) && policy.Eligible(window)) buttons[window].Hide();
                else Remove(window);
            }
        }

        private void Toggle(IntPtr target, bool fromButton)
        {
            if (stopped || policy.Settings.Paused || !policy.Eligible(target, true)) return;
            if (fromButton && !StillClickable(target)) { RequestRefresh(); return; }
            pins.Reconcile();
            if (pins.Toggle(target, policy.Describe(target), KeepInFront(target)))
            {
                Refresh();
                RequestRefresh();
            }
        }

        internal IEnumerable<IntPtr> AvailableWindows()
            => Native.WindowsInOrder().Where(window => !Native.IsTopmost(window) && policy.Eligible(window));

        internal void PinWindow(IntPtr target)
        {
            if (!Native.IsTopmost(target)) Toggle(target, false);
        }

        internal void ReleaseWindow(IntPtr target)
        {
            pins.Reconcile();
            pins.ReleaseWindow(target, KeepInFront(target));
            SetMouseListening(pins.WaitingForSelection);
            RequestRefresh();
        }

        private bool KeepInFront(IntPtr target)
            => pins.HasConfirmedPin(target) && Native.GetForegroundWindow() != target && SetMouseListening(true);

        private bool SetMouseListening(bool enabled)
        {
            if (listeningForMouse == enabled) return true;
            var device = new Native.RawInputDevice
            {
                UsagePage = 1, Usage = 2, // Generic Desktop / Mouse
                Flags = enabled ? 0x100u : 1u, // RIDEV_INPUTSINK / RIDEV_REMOVE
                Target = enabled ? Handle : IntPtr.Zero
            };
            if (!Native.RegisterRawInputDevices(ref device, 1, RawDeviceSize)) return false;
            listeningForMouse = enabled;
            return true;
        }

        private void HandleRawMouse(IntPtr input)
        {
            if (!pins.WaitingForSelection) return;
            uint location = Native.GetMessagePos();
            uint size = RawMouseSize;
            uint read = Native.GetRawInputData(input, 0x10000003, out var data, ref size, RawHeaderSize); // RID_INPUT
            if (read != RawMouseSize || data.Header.Type != 0 || (data.Buttons & 0x0005) == 0) return;
            SelectAt(new Native.PointL(unchecked((short)location), unchecked((short)(location >> 16))));
        }

        internal void SelectAt(Native.PointL point)
        {
            if (!pins.WaitingForSelection) return;
            IntPtr target = Native.GetAncestor(Native.WindowFromPoint(point), Native.Root);
            if (Native.GetWindowThreadProcessId(target, out uint process) == 0 || process == ownProcess) return;
            pins.Selected(target);
            SetMouseListening(pins.WaitingForSelection);
            RequestRefresh();
        }

        private bool StillClickable(IntPtr target)
        {
            IntPtr button = ButtonFor(target);
            if (button == IntPtr.Zero || !Native.GetCursorPos(out var cursor) || Native.WindowFromPoint(cursor) != button ||
                !policy.TrySlot(target, out var slot, out _, fresh: true) || !slot.Contains(cursor.X, cursor.Y)) return false;
            var knownButtons = new HashSet<IntPtr>(buttons.Values.Select(item => item.Handle));
            foreach (var ahead in Native.WindowsInOrder())
            {
                if (ahead == target) return true;
                if (!knownButtons.Contains(ahead) && Native.IsWindowVisible(ahead) && !Native.IsIconic(ahead) &&
                    !Native.IsCloaked(ahead) && !Native.PassesMouseThrough(ahead) && Native.VisibleBounds(ahead).IntersectsWith(slot)) return false;
            }
            return false;
        }

        private void Remove(IntPtr target)
        {
            if (!buttons.TryGetValue(target, out var button)) return;
            buttons.Remove(target);
            button.Dispose();
        }

        public void Dispose()
        {
            stopped = true;
            pins.CancelSelection();
            SetMouseListening(false);
            fallback.Dispose();
            captionUpdate.Dispose();
            Hotkey.Complete(true, false);
            foreach (IntPtr hook in hooks) Native.UnhookWinEvent(hook);
            foreach (var target in buttons.Keys.ToArray()) Remove(target);
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
