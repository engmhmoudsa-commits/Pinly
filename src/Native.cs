using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Pinly
{
    internal static class Native
    {
        internal static readonly IntPtr Topmost = new IntPtr(-1), NotTopmost = new IntPtr(-2);
        internal const int Style = -16, ExStyle = -20;
        internal const uint Caption = 0x00C00000, SysMenu = 0x80000, ThickFrame = 0x40000, Maximize = 0x01000000, Child = 0x40000000, Popup = 0x80000000;
        internal const uint TopmostBit = 8, Tool = 0x80, AppWindow = 0x40000, Layered = 0x80000, NoActivate = 0x08000000,
            LayoutRtl = 0x00400000, Transparent = 0x20;
        internal const uint NoSize = 1, NoMove = 2, NoZOrder = 4, StayInactive = 0x10, Show = 0x40,
            Hide = 0x80, NoOwnerZOrder = 0x200, NoChanging = 0x400, DeferErase = 0x2000, Async = 0x4000;
        internal const uint Place = NoSize | NoMove | StayInactive | NoOwnerZOrder | NoChanging;
        internal const uint Previous = 3, Next = 2, Owner = 4, Root = 2;
        internal const int CaptionButtons = 5, FrameBounds = 9, Cloaked = 14, ImmersiveDark = 20,
            CaptionColor = 35, CaptionTextColor = 36;
        internal const int RawInput = 0x00FF, MouseActivate = 0x21, MouseMove = 0x200, LeftDown = 0x201, LeftUp = 0x202,
            MouseLeave = 0x2A3, CancelMode = 0x1F, NcHitTest = 0x84, Hotkey = 0x312, Work = 0x8001;
        internal const uint Foreground = 3, MoveStart = 0xA, MoveEnd = 0xB, MinimizeStart = 0x16,
            MinimizeEnd = 0x17, Create = 0x8000, Destroy = 0x8001, ObjectShow = 0x8002,
            ObjectHide = 0x8003, Reorder = 0x8004, State = 0x800A, Location = 0x800B, Name = 0x800C,
            ObjectCloaked = 0x8017, ObjectUncloaked = 0x8018;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left, Top, Right, Bottom;
            public Rectangle Area => Rectangle.FromLTRB(Left, Top, Right, Bottom);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct PointL
        {
            public int X, Y;
            public PointL(int x, int y) { X = x; Y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WindowInfo
        {
            public uint Size;
            public Rect Window, Client;
            public uint Style, ExStyle, Status, BorderX, BorderY;
            public ushort Type, Version;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct TitleInfo
        {
            public uint Size;
            public Rect Bounds;
            public uint TitleState, SystemMenu, Minimize, Maximize, Help, Close;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MonitorInfo
        {
            public int Size;
            public Rect Monitor, Work;
            public uint Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseTracking
        {
            public int Size;
            public uint Flags;
            public IntPtr Window;
            public uint HoverTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RawInputDevice
        {
            public ushort UsagePage, Usage;
            public uint Flags;
            public IntPtr Target;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RawInputHeader
        {
            public uint Type, Size;
            public IntPtr Device, Param;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RawMouse
        {
            public RawInputHeader Header;
            public ushort Flags, Padding, Buttons, ButtonData;
            public uint RawButtons;
            public int X, Y;
            public uint ExtraInformation;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        internal struct Blend { public byte Op, Flags, Alpha, Format; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BitmapInfo
        {
            public uint Size;
            public int Width, Height;
            public ushort Planes, BitCount;
            public uint Compression, ImageSize;
            public int XResolution, YResolution;
            public uint Colors, Important, Color;
        }

        internal delegate bool EnumCallback(IntPtr hwnd, IntPtr data);
        internal delegate void EventCallback(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);

        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumCallback callback, IntPtr data);
        [DllImport("user32.dll")] internal static extern IntPtr GetTopWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool AllowSetForegroundWindow(uint process);
        [DllImport("user32.dll")] internal static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out Rect bounds);
        [DllImport("user32.dll")] internal static extern bool GetWindowInfo(IntPtr hwnd, ref WindowInfo info);
        [DllImport("user32.dll")] internal static extern bool GetTitleBarInfo(IntPtr hwnd, ref TitleInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder buffer, int capacity);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder buffer, int capacity);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromRect(ref Rect bounds, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, EventCallback callback, uint process, uint thread, uint flags);
        [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr SendMessageTimeout(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern bool SetProp(IntPtr hwnd, string name, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetProp(IntPtr hwnd, string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr RemoveProp(IntPtr hwnd, string name);
        [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool RegisterRawInputDevices(ref RawInputDevice device, uint count, uint size);
        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint GetRawInputData(IntPtr input, uint command, out RawMouse data, ref uint size, uint headerSize);
        [DllImport("user32.dll")] internal static extern uint GetMessagePos();
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out PointL point);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(PointL point);
        [DllImport("user32.dll")] internal static extern bool TrackMouseEvent(ref MouseTracking info);
        [DllImport("user32.dll")] internal static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dest, ref PointL position,
            ref PointL size, IntPtr source, ref PointL origin, uint key, ref Blend blend, uint flags);
        [DllImport("gdi32.dll")] internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] internal static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage,
            out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out uint value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")] internal static extern int DwmGetColorizationColor(out uint color, [MarshalAs(UnmanagedType.Bool)] out bool opaque);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern ProcessHandle OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool MoveFileEx(string existing, string destination, uint flags);
        [DllImport("kernel32.dll")] internal static extern bool GetProcessTimes(ProcessHandle process, out long born, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern bool QueryFullProcessImageName(ProcessHandle process, int flags, StringBuilder path, ref int size);
        [DllImport("advapi32.dll")] internal static extern bool OpenProcessToken(ProcessHandle process, uint access, out ProcessHandle token);
        [DllImport("advapi32.dll")] internal static extern bool GetTokenInformation(ProcessHandle token, int kind, IntPtr data, int size, out int required);
        [DllImport("advapi32.dll")] internal static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
        [DllImport("advapi32.dll")] internal static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);

        internal sealed class ProcessHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private ProcessHandle() : base(true) { }
            protected override bool ReleaseHandle() => CloseHandle(handle);
        }

        internal static uint Bits(IntPtr hwnd, int index) => unchecked((uint)GetWindowLongPtr(hwnd, index).ToInt64());
        internal const int HitTestUnavailable = int.MinValue;
        internal static int HitTest(IntPtr hwnd, int x, int y)
        {
            if (x < short.MinValue || x > short.MaxValue || y < short.MinValue || y > short.MaxValue) return HitTestUnavailable;
            var packed = new IntPtr(unchecked((int)(((uint)y & 0xFFFF) << 16 | ((uint)x & 0xFFFF))));
            return SendMessageTimeout(hwnd, NcHitTest, IntPtr.Zero, packed, 0x23, 12, out var result) != IntPtr.Zero
                ? result.ToInt32() : HitTestUnavailable; // BLOCK | ABORTIFHUNG | ERRORONEXIT
        }
        internal static bool PassesMouseThrough(IntPtr hwnd)
        {
            // WS_EX_TRANSPARENT is click-through for layered windows. It can mean paint order alone otherwise.
            const uint passThrough = Layered | Transparent;
            return (Bits(hwnd, ExStyle) & passThrough) == passThrough;
        }
        internal static bool IsTopmost(IntPtr hwnd) => (Bits(hwnd, ExStyle) & TopmostBit) != 0;
        internal static bool IsCloaked(IntPtr hwnd) => DwmGetWindowAttribute(hwnd, Cloaked, out uint value, 4) >= 0 && value != 0;
        internal static string WindowTitle(IntPtr hwnd)
        {
            var buffer = new StringBuilder(1024);
            GetWindowText(hwnd, buffer, buffer.Capacity);
            return buffer.ToString();
        }
        internal static string WindowClass(IntPtr hwnd)
        {
            var buffer = new StringBuilder(256);
            GetClassName(hwnd, buffer, buffer.Capacity);
            return buffer.ToString();
        }
        internal static Rectangle VisibleBounds(IntPtr hwnd)
        {
            if (DwmGetWindowAttribute(hwnd, FrameBounds, out Rect bounds, 16) >= 0 && bounds.Right > bounds.Left)
                return bounds.Area;
            return GetWindowRect(hwnd, out bounds) ? bounds.Area : Rectangle.Empty;
        }
        internal static IntPtr VisibleNeighbour(IntPtr hwnd, uint direction)
        {
            // Hidden and cloaked HWNDs do not affect what the user sees, even if they move in z order.
            for (int count = 0; count < 256; ++count)
            {
                hwnd = GetWindow(hwnd, direction);
                if (hwnd == IntPtr.Zero || (IsWindowVisible(hwnd) && !IsIconic(hwnd) && !IsCloaked(hwnd))) return hwnd;
            }
            return IntPtr.Zero;
        }

        internal static List<IntPtr> WindowsInOrder()
        {
            var windows = new List<IntPtr>();
            var seen = new HashSet<IntPtr>();
            for (var hwnd = GetTopWindow(IntPtr.Zero); hwnd != IntPtr.Zero && seen.Add(hwnd); hwnd = GetWindow(hwnd, Next))
                windows.Add(hwnd);
            return windows;
        }
        internal static bool IsFullscreen(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() || IsIconic(hwnd)) return false;
            IntPtr monitor = MonitorFromWindow(hwnd, 0);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return false;
            // A maximized frame retains its caption. A fullscreen surface covers the monitor with its client area.
            var window = new WindowInfo { Size = (uint)Marshal.SizeOf(typeof(WindowInfo)) };
            return GetWindowInfo(hwnd, ref window) && window.Client.Area.Contains(info.Monitor.Area);
        }
    }
}
