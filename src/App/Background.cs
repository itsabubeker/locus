using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Locus.App
{
    /// <summary>The part of Locus that is always there: the tray icon and the global shortcut.</summary>
    sealed class Background : IDisposable
    {
        private const int TrayMessage = Native.WM_APP + 1;
        private const int IconId = 1;
        private const int HotKeyId = 1;

        private readonly HwndSource source;
        private readonly int taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        private readonly IntPtr icon = Native.LoadTrayIcon();
        private readonly ContextMenu menu = new ContextMenu();
        private readonly Action openBoard;
        private readonly Action toggleCapture;

        public Background(Action openBoard, Action toggleCapture, Action quit)
        {
            this.openBoard = openBoard;
            this.toggleCapture = toggleCapture;
            AddMenuItem("Add task", "Ctrl+Alt+Space", toggleCapture);
            AddMenuItem("Open Locus", null, openBoard);
            AddMenuItem("Quit", null, quit);

            // A real but never shown window: message-only windows don't hear when Explorer restarts.
            source = new HwndSource(new HwndSourceParameters("Locus background") { WindowStyle = 0 });
            source.AddHook(OnMessage);
            AddIcon();

            if (!Native.RegisterHotKey(source.Handle, HotKeyId,
                Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, Native.VK_SPACE))
                Notify("Ctrl+Alt+Space is taken", "Another app uses this shortcut. You can still add tasks from this icon.");
        }

        public void Dispose()
        {
            var data = NewData(0);
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
            Native.UnregisterHotKey(source.Handle, HotKeyId);
            source.Dispose();
        }

        private void AddMenuItem(string text, string shortcut, Action action)
        {
            var item = new MenuItem { Header = text, InputGestureText = shortcut ?? "" };
            item.Click += (s, e) => action();
            menu.Items.Add(item);
        }

        private void AddIcon()
        {
            var data = NewData(Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP);
            data.CallbackMessage = TrayMessage;
            data.Icon = icon;
            data.Tip = "Locus";
            Native.Shell_NotifyIcon(Native.NIM_ADD, ref data);
            data.Version = 4;
            Native.Shell_NotifyIcon(Native.NIM_SETVERSION, ref data);
        }

        private void Notify(string title, string text)
        {
            var data = NewData(Native.NIF_INFO);
            data.InfoTitle = title;
            data.Info = text;
            Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
        }

        private Native.NotifyIconData NewData(int flags)
        {
            return new Native.NotifyIconData
            {
                Size = Marshal.SizeOf(typeof(Native.NotifyIconData)),
                Window = source.Handle,
                Id = IconId,
                Flags = flags
            };
        }

        private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == Native.WM_HOTKEY) toggleCapture();
            else if (message == taskbarCreated) AddIcon();
            else if (message == TrayMessage)
            {
                var action = (int)((long)lParam & 0xFFFF);
                if (action == Native.NIN_SELECT || action == Native.NIN_KEYSELECT) openBoard();
                else if (action == Native.WM_CONTEXTMENU) OpenMenu();
            }
            return IntPtr.Zero;
        }

        private void OpenMenu()
        {
            // Take the focus before opening. Without it the menu ignores the keyboard and stays open after
            // a click elsewhere, and taking it later would close the menu again.
            Native.SetForegroundWindow(source.Handle);
            menu.IsOpen = true;
            menu.Focus();
        }
    }
}
