using System;
using System.Runtime.InteropServices;

namespace Locus.App
{
    /// <summary>Windows functions that WPF doesn't offer.</summary>
    static class Native
    {
        public const int WM_CLOSE = 0x10, WM_CONTEXTMENU = 0x7B, WM_HOTKEY = 0x312, WM_APP = 0x8000;
        public const int NIN_SELECT = 0x400, NIN_KEYSELECT = 0x401;
        public const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
        public const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;
        public const uint MOD_NOREPEAT = 0x4000;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct NotifyIconData
        {
            public int Size;
            public IntPtr Window;
            public int Id;
            public int Flags;
            public int CallbackMessage;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
            public int State;
            public int StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
            public int Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
            public int InfoFlags;
            public Guid Guid;
            public IntPtr BalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Point { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor, Work;
            public int Flags;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int RegisterWindowMessage(string name);

        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int processId);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, int flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);

        /// <summary>Whether Windows sees a file type, such as ".exe", as one that can run code.</summary>
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        public static extern bool AssocIsDangerous(string extension);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadImage(IntPtr module, IntPtr name, int type, int width, int height, int flags);

        /// <summary>The icon in the exe, at the size the notification area uses.</summary>
        public static IntPtr LoadTrayIcon()
        {
            const int applicationIcon = 32512, image = 1, smallWidth = 49, smallHeight = 50;
            return LoadImage(GetModuleHandle(null), (IntPtr)applicationIcon, image,
                GetSystemMetrics(smallWidth), GetSystemMetrics(smallHeight), 0);
        }

        /// <summary>Centres a window near the top of the screen that has the mouse pointer.</summary>
        public static void PlaceOnActiveScreen(IntPtr window, double width)
        {
            const int nearest = 2, keepSizeAndOrder = 0x1 | 0x4 | 0x10;
            Point pointer;
            GetCursorPos(out pointer);
            var monitor = MonitorFromPoint(pointer, nearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            uint dpi, ignored;
            if (!GetMonitorInfo(monitor, ref info) || GetDpiForMonitor(monitor, 0, out dpi, out ignored) != 0) return;

            var work = info.Work;
            var left = work.Left + (int)((work.Right - work.Left - width * dpi / 96) / 2);
            var top = work.Top + (work.Bottom - work.Top) / 4;
            SetWindowPos(window, IntPtr.Zero, left, top, 0, 0, keepSizeAndOrder);
        }
    }
}
