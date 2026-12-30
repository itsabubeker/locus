using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Locus.Core;

namespace Locus.App
{
    /// <summary>The part of Locus that is always there: the tray icon and the global shortcut.</summary>
    sealed class Background : IDisposable
    {
        private const int TrayMessage = Native.WM_APP + 1;
        private const int IconId = 1;

        private readonly HwndSource source;
        private readonly int taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        private readonly IntPtr icon = Native.LoadTrayIcon();
        private readonly ContextMenu menu = new ContextMenu();
        private readonly Action openBoard;
        private readonly Action toggleCapture;
        private readonly Action quit;
        private readonly MenuItem addTask;
        private readonly MenuItem timer;
        private readonly Tracker tracker;

        public Action OpenCountdown;
        private string tip;
        private int hotKeyId = 1;

        /// <summary>Explorer started again, with a new taskbar.</summary>
        public Action TaskbarCreated;

        public Background(Action openBoard, Action toggleCapture, Action quit, Preferences preferences, Tracker tracker)
        {
            this.tracker = tracker;
            this.openBoard = openBoard;
            this.toggleCapture = toggleCapture;
            this.quit = quit;
            menu.AddItem("Add task", toggleCapture, preferences.Shortcut.ToString());
            menu.AddItem("Start timer", () => tracker.Toggle());
            menu.AddItem("Countdown", () => OpenCountdown());
            menu.AddItem("Open Locus", openBoard);
            menu.AddItem("Quit", quit);
            addTask = (MenuItem)menu.Items[0];
            timer = (MenuItem)menu.Items[1];
            preferences.Changed += () => addTask.InputGestureText = preferences.Shortcut.ToString();

            // A real but never shown window: message-only windows don't hear when Explorer restarts. Setup finds it by its name.
            source = new HwndSource(new HwndSourceParameters("Locus background") { WindowStyle = 0 });
            source.AddHook(OnMessage);
            AddIcon();

            if (!Native.RegisterHotKey(source.Handle, hotKeyId, preferences.Shortcut.Modifiers | Native.MOD_NOREPEAT, preferences.Shortcut.VirtualKey))
                Notify(preferences.Shortcut + " is taken", "Another app uses this shortcut. Choose a different one in the Locus settings.");
            preferences.Register = ChangeHotKey;
            tracker.Changed += UpdateTip;
            tracker.Ticked += UpdateTip;
        }

        public void Dispose()
        {
            var data = NewData(0);
            Native.Shell_NotifyIcon(Native.NIM_DELETE, ref data);
            Native.UnregisterHotKey(source.Handle, hotKeyId);
            source.Dispose();
        }

        /// <summary>Keeps the old shortcut unless the new one is free.</summary>
        private bool ChangeHotKey(Shortcut shortcut)
        {
            if (!Native.RegisterHotKey(source.Handle, hotKeyId + 1, shortcut.Modifiers | Native.MOD_NOREPEAT, shortcut.VirtualKey))
                return false;
            Native.UnregisterHotKey(source.Handle, hotKeyId);
            hotKeyId++;
            return true;
        }

        private string TipText()
        {
            if (!tracker.IsRunning) return "Locus";
            var title = tracker.TitleOf(tracker.Log.Running) ?? Tracker.NoTitle;
            if (title.Length > 80) title = title.Substring(0, 79) + "\u2026"; // Windows would cut off the time after it.
            return title + "\n" + TimeText.Short(TimeSpan.FromMinutes((int)tracker.Log.Elapsed.TotalMinutes));
        }

        private void UpdateTip()
        {
            if (tip == TipText()) return;
            var data = NewData(Native.NIF_TIP | Native.NIF_SHOWTIP);
            data.Tip = tip = TipText();
            Native.Shell_NotifyIcon(Native.NIM_MODIFY, ref data);
        }

        private void AddIcon()
        {
            var data = NewData(Native.NIF_MESSAGE | Native.NIF_ICON | Native.NIF_TIP | Native.NIF_SHOWTIP);
            data.CallbackMessage = TrayMessage;
            data.Icon = icon;
            data.Tip = tip = TipText();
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
            else if (message == taskbarCreated)
            {
                AddIcon();
                if (TaskbarCreated != null) TaskbarCreated();
            }
            else if (message == Native.WM_CLOSE) // Setup asks Locus to quit before an update.
            {
                handled = true;
                quit();
            }
            else if (message == TrayMessage)
            {
                var action = (int)((long)lParam & 0xFFFF);
                if (action == Native.NIN_SELECT || action == Native.NIN_KEYSELECT) openBoard();
                else if (action == Native.WM_CONTEXTMENU)
                {
                    timer.Header = tracker.IsRunning ? "Stop timer" : "Start timer";
                    OpenMenu(menu);
                }
            }
            return IntPtr.Zero;
        }

        public void OpenMenu(ContextMenu menu)
        {
            // Take the focus before opening. Without it the menu ignores the keyboard and stays open after
            // a click elsewhere, and taking it later would close the menu again.
            Native.SetForegroundWindow(source.Handle);
            menu.IsOpen = true;
            menu.Focus();
        }
    }
}
