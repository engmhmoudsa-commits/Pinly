using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace Pinly
{
    [DataContract]
    internal sealed class PinRecord
    {
        [DataMember] public long Handle, Born, Token;
        [DataMember] public uint Process, Thread;
        [DataMember] public string Class;
        [DataMember] public bool Confirmed;
        internal bool Releasing, CancelPending;
        internal long TryPlainUnpinAfter;
        internal IntPtr Window => new IntPtr(Handle);
        internal const string Marker = "Pinly.Window.32CA7E54-B209-4A8D-ACB1-9BF9D512AC09";
        internal const string ConfirmationMarker = Marker + ".Confirmed";

        internal bool HasConfirmationMarker() =>
            Native.GetProp(Window, ConfirmationMarker) == new IntPtr(Token);

        internal bool MatchesMarker() => Token != 0 && Native.GetProp(Window, Marker) == new IntPtr(Token) &&
            Native.GetWindowThreadProcessId(Window, out uint pid) == Thread && pid == Process &&
            string.Equals(Native.WindowClass(Window), Class, StringComparison.Ordinal);

        internal bool CanRestore()
        {
            if (!MatchesMarker()) return false;
            var identity = ProcessIdentity.Read(Process);
            return identity != null && identity.Standard && identity.Born == Born &&
                Native.GetWindow(Window, Native.Owner) == IntPtr.Zero && MatchesMarker();
        }
    }

    internal sealed class PinManager
    {
        private const string Journal = "pins.json";
        private readonly StateStore store;
        private readonly Dictionary<IntPtr, PinRecord> records = new Dictionary<IntPtr, PinRecord>();
        private readonly Dictionary<IntPtr, PinRecord> waitingForSelection = new Dictionary<IntPtr, PinRecord>();
        internal bool WaitingForSelection => waitingForSelection.Count != 0;
        internal bool HasConfirmedPin(IntPtr hwnd) => records.TryGetValue(hwnd, out var record) && record.Confirmed && !record.Releasing;
        internal bool Busy => records.Values.Any(record => !record.Confirmed || record.Releasing || record.CancelPending);
        internal IEnumerable<IntPtr> Managed => records.Values.Where(record => record.Confirmed && Native.IsTopmost(record.Window))
            .Select(record => record.Window);
        internal event Action<string> Error;

        internal PinManager(StateStore store) { this.store = store; }

        internal void Recover()
        {
            var previous = store.Read<List<PinRecord>>(Journal);
            if (previous == null || previous.Count == 0) return;
            foreach (var record in previous)
            {
                if (record == null || !record.CanRestore()) continue;
                if ((!record.Confirmed && !record.HasConfirmationMarker()) || !Native.IsTopmost(record.Window))
                {
                    ClearMarkers(record);
                    continue;
                }
                record.Confirmed = true;
                records[record.Window] = record;
                Release(record);
            }
            Save();
        }

        internal bool Toggle(IntPtr hwnd, ProcessIdentity identity, bool keepInFront = false)
        {
            if (records.TryGetValue(hwnd, out var current))
            {
                Release(current, keepInFront);
                return true;
            }
            StopWaiting(hwnd);
            if (identity == null || !identity.Standard || Native.IsTopmost(hwnd) ||
                Native.GetProp(hwnd, PinRecord.Marker) != IntPtr.Zero) return false;
            uint thread = Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (thread == 0 || pid != identity.Id) return false;
            var record = new PinRecord
            {
                Handle = hwnd.ToInt64(), Process = pid, Thread = thread, Born = identity.Born,
                Class = Native.WindowClass(hwnd), Token = BitConverter.ToInt64(Guid.NewGuid().ToByteArray(), 0) | 1
            };
            records.Add(hwnd, record);
            if (!Save())
            {
                records.Remove(hwnd);
                return false;
            }
            if (!Native.IsTopmost(hwnd) && Native.GetProp(hwnd, PinRecord.Marker) == IntPtr.Zero &&
                Native.SetProp(hwnd, PinRecord.Marker, new IntPtr(record.Token)) && record.CanRestore() &&
                !Native.IsTopmost(hwnd) && MoveToBand(hwnd, Native.Topmost))
            {
                Reconcile();
                return true;
            }
            Forget(record);
            Save();
            return false;
        }

        internal void Reconcile()
        {
            bool changed = false;
            foreach (var record in records.Values.ToArray())
            {
                if (!record.MatchesMarker())
                {
                    records.Remove(record.Window);
                    changed = true;
                    continue;
                }
                bool topmost = Native.IsTopmost(record.Window);
                if (record.Confirmed && !topmost)
                {
                    if (waitingForSelection.ContainsKey(record.Window)) records.Remove(record.Window);
                    else Forget(record);
                    changed = true;
                }
                else if (record.Releasing && record.TryPlainUnpinAfter != 0 &&
                    Stopwatch.GetTimestamp() >= record.TryPlainUnpinAfter)
                {
                    record.TryPlainUnpinAfter = 0;
                    // The foreground window may have disappeared while the async request was queued.
                    if (record.CanRestore() && !MoveToBand(record.Window, Native.NotTopmost))
                        Error?.Invoke("release");
                }
                else if (!record.Confirmed && topmost)
                {
                    if (!record.CanRestore()) continue;
                    // A matching in-window receipt survives an interrupted or failed journal write.
                    Native.SetProp(record.Window, PinRecord.ConfirmationMarker, new IntPtr(record.Token));
                    record.Confirmed = true;
                    changed = true;
                    if (record.CancelPending) Release(record);
                }
            }
            foreach (var released in waitingForSelection.Values.ToArray())
            {
                if (!released.MatchesMarker() || !CanSelect(released.Window) ||
                    (!records.ContainsKey(released.Window) && Native.IsTopmost(released.Window)))
                    StopWaiting(released.Window);
            }
            if (changed) Save();
        }

        internal void ReleaseAll()
        {
            CancelSelection();
            Reconcile();
            foreach (var record in records.Values.ToArray()) Release(record);
        }

        internal void ReleaseWindow(IntPtr hwnd, bool keepInFront = false)
        {
            if (records.TryGetValue(hwnd, out var record)) Release(record, keepInFront);
        }

        internal void CancelSelection()
        {
            foreach (var window in waitingForSelection.Keys.ToArray()) StopWaiting(window);
        }

        internal void Selected(IntPtr selected, bool alreadyRaisedOnly = false)
        {
            if (!WaitingForSelection || !CanSelect(selected)) return;
            string clickedClass = Native.WindowClass(selected);
            if (clickedClass == "Shell_TrayWnd" || clickedClass == "Shell_SecondaryTrayWnd" ||
                clickedClass == "WorkerW" || clickedClass == "Progman") return;
            var order = Native.WindowsInOrder();
            int selectedIndex = order.IndexOf(selected);
            if (selectedIndex < 0) return;
            bool selectedTopmost = Native.IsTopmost(selected);

            // Insert in reverse z-order so several released windows retain their order relative to one another.
            foreach (var released in waitingForSelection.Values.OrderByDescending(record => order.IndexOf(record.Window)).ToArray())
            {
                if (released.Window == selected)
                {
                    if (Native.GetForegroundWindow() == selected) StopWaiting(released.Window);
                    continue;
                }
                if (!released.CanRestore() || (!records.ContainsKey(released.Window) && Native.IsTopmost(released.Window)))
                {
                    StopWaiting(released.Window);
                    continue;
                }
                if (!Native.IsTopmost(released.Window) && (selectedTopmost || selectedIndex < order.IndexOf(released.Window)))
                {
                    StopWaiting(released.Window);
                    continue;
                }
                if (!alreadyRaisedOnly && !selectedTopmost && MoveToBand(released.Window, selected))
                    StopWaiting(released.Window);
            }
        }

        private void StopWaiting(IntPtr hwnd)
        {
            if (!waitingForSelection.TryGetValue(hwnd, out var released)) return;
            waitingForSelection.Remove(hwnd);
            if (!records.ContainsKey(hwnd)) ClearMarkers(released);
        }

        private static bool CanSelect(IntPtr hwnd) => hwnd != IntPtr.Zero && hwnd != Native.GetShellWindow() &&
            Native.IsWindowVisible(hwnd) && Native.IsWindowEnabled(hwnd) && !Native.IsIconic(hwnd) && !Native.IsCloaked(hwnd) &&
            (Native.Bits(hwnd, Native.ExStyle) & (Native.Tool | Native.NoActivate)) == 0;

        private void Release(PinRecord record, bool keepInFront = false)
        {
            if (record.Releasing) return;
            if (!record.Confirmed)
            {
                record.CancelPending = true;
                return;
            }
            if (!record.CanRestore() || !Native.IsTopmost(record.Window))
            {
                Forget(record);
                Save();
                return;
            }
            if (keepInFront && CanSelect(record.Window) && MoveToBand(record.Window, Native.NotTopmost))
            {
                waitingForSelection[record.Window] = record;
                record.Releasing = true;
                return;
            }

            IntPtr after = UnpinOrder(record.Window, Native.GetForegroundWindow());
            if (after != Native.NotTopmost && MoveToBand(record.Window, after))
            {
                record.Releasing = true;
                record.TryPlainUnpinAfter = Stopwatch.GetTimestamp() + Stopwatch.Frequency;
                return;
            }
            record.Releasing = MoveToBand(record.Window, Native.NotTopmost);
            if (!record.Releasing) Error?.Invoke("release");
        }

        internal static IntPtr UnpinOrder(IntPtr target, IntPtr foreground)
        {
            if (foreground == IntPtr.Zero || foreground == target || foreground == Native.GetShellWindow() ||
                !Native.IsWindowVisible(foreground) || Native.IsIconic(foreground) || Native.IsCloaked(foreground))
                return Native.NotTopmost;
            uint flags = Native.Bits(foreground, Native.ExStyle);
            if ((flags & (Native.TopmostBit | Native.Tool | Native.NoActivate)) != 0)
                return Native.NotTopmost;

            // Inserting after a normal window demotes the pin and keeps the active page above it in one operation.
            return foreground;
        }

        private static bool MoveToBand(IntPtr hwnd, IntPtr after)
            => Native.SetWindowPos(hwnd, after, 0, 0, 0, 0, Native.Place | Native.Async);

        private void Forget(PinRecord record)
        {
            ClearMarkers(record);
            records.Remove(record.Window);
        }

        private static void ClearMarkers(PinRecord record)
        {
            if (!record.MatchesMarker()) return;
            if (record.HasConfirmationMarker()) Native.RemoveProp(record.Window, PinRecord.ConfirmationMarker);
            Native.RemoveProp(record.Window, PinRecord.Marker);
        }

        private bool Save()
        {
            try
            {
                store.Write(Journal, records.Values.ToList());
                return true;
            }
            catch (IOException) { Error?.Invoke("storage"); }
            catch (UnauthorizedAccessException) { Error?.Invoke("storage"); }
            return false;
        }
    }
}
