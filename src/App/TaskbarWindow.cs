using System;
using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Locus.App
{
    /// <summary>
    /// A small window inside the taskbar, left of the tray icons. A window on top of the taskbar would disappear behind it when
    /// the Start menu opens. Windows ties the input of a window to the one it is in, so this has a thread of its own:
    /// whatever Locus is busy with, the taskbar keeps working.
    /// </summary>
    sealed class TaskbarWindow : IDisposable
    {
        /// <summary>Everything it shows. Made on one thread and drawn on the other, so it never changes.</summary>
        public sealed class Look
        {
            public bool IsRunning, IsDark;
            public string Time, Tip;
            public string Countdown, CountdownTip; // Null while there is none.
            public Color Color;

            public Look With(string countdown, string tip)
            {
                var copy = (Look)MemberwiseClone();
                copy.Countdown = countdown;
                copy.CountdownTip = tip;
                return copy;
            }
        }

        private static readonly Brush AlmostClear = Ui.Tint(Colors.Gray, 0.01); // Clicks go through what is fully clear.

        private readonly Geometry play = Ui.Icon("Play"), stop = Ui.Icon("Stop"), hourglass = Ui.Icon("Hourglass");
        private readonly Dispatcher dispatcher;
        private readonly Thread thread;

        // The rest belongs to that thread.
        private DockPanel root;
        private Ellipse circle;
        private Path glyph;
        private TextBlock time, timeLeft;
        private Border countdown;
        private Path hourglassLines;
        private HwndSource source;
        private Look look;
        private IntPtr taskbar, tray, tasks, hook;
        private Native.WinEventHandler onWinEvent; // Kept here, so that it isn't collected while Windows uses it.

        /// <summary>These are called on the thread of the widget.</summary>
        public Action ButtonClicked, Clicked, CountdownClicked, RightClicked;

        public TaskbarWindow()
        {
            Dispatcher started = null;
            using (var ready = new ManualResetEventSlim())
            {
                thread = new Thread(() =>
                {
                    started = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                }) { IsBackground = true, Name = "Taskbar" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();
            }
            dispatcher = started;
            dispatcher.BeginInvoke(new Action(Create));
        }

        /// <summary>Where it is on the screen, in pixels.</summary>
        public Rect Bounds { get; private set; }

        public void Show(Look newLook) { dispatcher.BeginInvoke(new Action(() => Draw(newLook))); }

        public void Dispose()
        {
            dispatcher.BeginInvoke(new Action(() =>
            {
                if (hook != IntPtr.Zero) Native.UnhookWinEvent(hook);
                if (source != null) source.Dispose();
                dispatcher.InvokeShutdown();
            }));
            thread.Join(1000);
        }

        private void Create()
        {
            circle = new Ellipse { Width = 22, Height = 22, StrokeThickness = 1.5 };
            glyph = new Path { Width = 16, Height = 16 };
            var face = new Grid();
            face.Children.Add(circle);
            face.Children.Add(glyph);
            var button = new Border { Background = AlmostClear, Padding = new Thickness(7, 0, 7, 0), Child = face };
            button.MouseEnter += (s, e) => circle.Opacity = 0.8;
            button.MouseLeave += (s, e) => circle.Opacity = 1;
            button.MouseLeftButtonUp += (s, e) => { e.Handled = true; ButtonClicked(); };

            time = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 1) };
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular); // So that the width stays the same.

            hourglassLines = new Path { Data = hourglass, Width = 16, Height = 16, StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center };
            timeLeft = new TextBlock { FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 1) };
            Typography.SetNumeralAlignment(timeLeft, FontNumeralAlignment.Tabular);
            var countdownParts = new StackPanel { Orientation = Orientation.Horizontal };
            countdownParts.Children.Add(hourglassLines);
            countdownParts.Children.Add(timeLeft);
            countdown = new Border { Background = AlmostClear, Padding = new Thickness(8, 0, 6, 0), Child = countdownParts, Visibility = Visibility.Collapsed };
            countdown.MouseLeftButtonUp += (s, e) => { e.Handled = true; CountdownClicked(); };
            ToolTipService.SetPlacement(countdown, PlacementMode.Top);
            ToolTipService.SetVerticalOffset(countdown, -6);

            root = new DockPanel { UseLayoutRounding = true };
            TextElement.SetFontFamily(root, new FontFamily("Segoe UI"));
            root.Children.Add(countdown);
            root.Children.Add(button);
            root.Children.Add(time);
            root.MouseEnter += (s, e) => ShowHover();
            root.MouseLeave += (s, e) => ShowHover();
            root.MouseLeftButtonUp += (s, e) => Clicked();
            root.MouseRightButtonUp += (s, e) => { e.Handled = true; RightClicked(); }; // Otherwise the taskbar opens its own menu.
            ToolTipService.SetPlacement(root, PlacementMode.Top);
            ToolTipService.SetVerticalOffset(root, -6);

            // Explorer can be busy or restarting, and then it doesn't take the window.
            var retry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2), IsEnabled = !Attach() };
            retry.Tick += (s, e) => { if (Attach()) retry.Stop(); };
        }

        /// <summary>Puts the widget in the taskbar. Returns false when that isn't possible now.</summary>
        private bool Attach()
        {
            taskbar = Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
            if (taskbar == IntPtr.Zero) return false;
            tray = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            tasks = Native.FindWindowEx(Native.FindWindowEx(taskbar, IntPtr.Zero, "ReBarWindow32", null), IntPtr.Zero, "MSTaskSwWClass", null);
            try
            {
                // Windows doesn't let a program create a window in the taskbar, but it can move one there.
                using (var nursery = new HwndSource(new HwndSourceParameters("Locus nursery", 1, 1) { WindowStyle = 0 }))
                {
                    source = new HwndSource(new HwndSourceParameters("Locus timer", 1, 1)
                    {
                        ParentWindow = nursery.Handle,
                        WindowStyle = Native.WS_CHILD | Native.WS_CLIPSIBLINGS,
                        UsesPerPixelTransparency = true
                    }) { SizeToContent = SizeToContent.Manual };
                    if (Native.SetParent(source.Handle, taskbar) == IntPtr.Zero) throw new Win32Exception();
                }
            }
            catch (Win32Exception)
            {
                if (source != null) source.Dispose();
                source = null;
                return false;
            }
            source.RootVisual = root;
            source.AddHook(OnMessage);

            // The taskbar changes size, or makes room for a tray icon.
            int process;
            var owner = Native.GetWindowThreadProcessId(taskbar, out process);
            onWinEvent = (h, message, window, item, child, t, at) =>
            {
                if (item == 0 && (window == taskbar || window == tray || window == tasks)) Place();
            };
            hook = Native.SetWinEventHook(Native.EVENT_OBJECT_LOCATIONCHANGE, Native.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, onWinEvent, process, owner, 0);
            Place();
            return true;
        }

        private void Draw(Look newLook)
        {
            look = newLook;
            var text = look.IsDark ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A);
            time.Text = look.Time;
            time.Foreground = Palette.Solid(text);
            countdown.Visibility = Ui.ShowIf(look.Countdown != null);
            if (look.Countdown != null)
            {
                timeLeft.Text = look.Countdown;
                timeLeft.Foreground = hourglassLines.Stroke = Palette.Solid(text);
                if (!Equals(countdown.ToolTip, look.CountdownTip)) countdown.ToolTip = look.CountdownTip;
                AutomationProperties.SetName(countdown, look.CountdownTip);
            }
            circle.Fill = look.IsRunning ? Palette.Solid(look.Color) : Ui.Tint(text, 0.08);
            circle.Stroke = look.IsRunning ? null : Ui.Tint(text, 0.35);
            glyph.Data = look.IsRunning ? stop : play;
            glyph.Fill = Palette.Solid(!look.IsRunning ? text : Palette.NeedsDarkText(look.Color) ? Colors.Black : Colors.White);
            if (!Equals(root.ToolTip, look.Tip)) root.ToolTip = look.Tip;
            AutomationProperties.SetName(root, (look.IsRunning ? "Timer running: " : "Timer: ") + look.Tip);
            ShowHover();
            Place();
        }

        private void ShowHover()
        {
            root.Background = root.IsMouseOver && look != null ? Ui.Tint(look.IsDark ? Colors.White : Colors.Black, 0.1) : AlmostClear;
        }

        private void Place()
        {
            Native.Rect bar, end, apps;
            if (source == null || source.IsDisposed || look == null || !Native.GetWindowRect(taskbar, out bar) || !Native.GetWindowRect(tray, out end)) return;
            var height = bar.Bottom - bar.Top;
            if (height > bar.Right - bar.Left) // At the side of the screen there is no room for it.
            {
                Native.ShowWindow(source.Handle, Native.SW_HIDE);
                return;
            }

            var scale = source.CompositionTarget.TransformToDevice.M11;
            root.UpdateLayout(); // Otherwise it can miss that a text inside changed.
            root.Measure(new Size(double.PositiveInfinity, height / scale));
            var width = (int)Math.Ceiling(root.DesiredSize.Width * scale);
            // Other toolbars can be between the app buttons and the tray.
            var right = Native.GetWindowRect(tasks, out apps) && apps.Right > bar.Left ? Math.Min(apps.Right, end.Left) : end.Left;

            var left = right - width;
            Bounds = new Rect(left, bar.Top, width, height);
            // Also when nothing moved: this keeps it above the other parts of the taskbar.
            Native.SetWindowPos(source.Handle, IntPtr.Zero, left - bar.Left, 0, width, height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        private static IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != Native.WM_MOUSEACTIVATE) return IntPtr.Zero;
            handled = true;
            return (IntPtr)Native.MA_NOACTIVATE; // The app in use keeps the keyboard.
        }
    }
}
