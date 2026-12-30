using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Locus.Core;
using Microsoft.Win32;

namespace Locus.App
{
    /// <summary>
    /// Asks what to do with the time when the timer ran but nobody was there. The question waits in the corner without taking the
    /// keyboard. Without an answer, the time stays.
    /// </summary>
    sealed class IdleQuestion : IDisposable
    {
        /// <summary>After a shorter visit, such as a bump against the desk, both absences are one.</summary>
        private static readonly TimeSpan ShortVisit = TimeSpan.FromMinutes(2);

        private const double Gap = 4; // The window has a shadow around it, too.
        private const string InCorner = "InCorner"; // The tag of the windows in the corner.

        private readonly Tracker tracker;
        private readonly Preferences preferences;
        private readonly IdleWatch watch = new IdleWatch();
        private volatile bool isLocked;
        private string watchedId; // The entry that was running the last time.

        // The open question. The window is null while there is none.
        private Window window;
        private string askedId;
        private Absence asked;

        public IdleQuestion(Tracker tracker, Preferences preferences)
        {
            this.tracker = tracker;
            this.preferences = preferences;
            tracker.Ticked += Look;
            tracker.Changed += OnTimerChanged;
            preferences.Changed += OnPreferencesChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
        }

        public void Dispose()
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            Close();
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock) isLocked = true;
            else if (e.Reason == SessionSwitchReason.SessionUnlock) isLocked = false;
        }

        private void OnPreferencesChanged()
        {
            if (preferences.AsksWhenAway) return;
            watch.Reset();
            Close();
        }

        /// <summary>Once a second while the timer runs.</summary>
        private void Look()
        {
            if (!preferences.AsksWhenAway) return;
            var now = DateTime.UtcNow;
            Look(now, now - Native.TimeSinceInput(), isLocked);
        }

        internal void Look(DateTime now, DateTime lastInput, bool isLocked)
        {
            var running = tracker.Log.Running;
            watchedId = running.Id;
            var absence = watch.Look(now, lastInput, isLocked);
            if (absence != null) Ask(running, absence);
        }

        private void OnTimerChanged()
        {
            var running = tracker.Log.Running;
            if (watchedId != null && (running == null || running.Id != watchedId))
            {
                // It ended before somebody was back, usually because the computer went to sleep.
                var ended = tracker.Log.Find(watchedId);
                var absence = ended == null || ended.End == null ? null : watch.Finish(ended.End.Value);
                watch.Reset();
                if (absence != null) Ask(ended, absence);
            }
            watchedId = running == null ? null : running.Id;

            if (window == null) return;
            // The answer can come from somewhere else: the entry was deleted, or got other times.
            var entry = tracker.Log.Find(askedId);
            if (entry == null || entry.End <= asked.From || entry.Start >= asked.To) Close();
        }

        private void Ask(TimeEntry entry, Absence absence)
        {
            if (window != null && askedId == entry.Id && absence.From - asked.To < ShortVisit) absence.From = asked.From;
            if (absence.From < entry.Start) absence.From = entry.Start;
            if (absence.Length < IdleWatch.LongestLock) return; // Most of it was before the start.
            Close();
            askedId = entry.Id;
            asked = absence;

            window = (Window)Program.LoadXaml("IdleQuestion.xaml");
            var length = TimeText.Short(absence.Length);
            var project = tracker.ProjectOf(entry);
            Find<TextBlock>("Question").Text = "The timer ran for " + length + " while you were away";
            Find<TextBlock>("Entry").Text = tracker.TitleOf(entry) ?? (project == null ? Tracker.NoTitle : project.Name);
            Find<TextBlock>("Since").Text = "since " + absence.From.ToLocalTime().ToString("t");
            Find<Border>("Dot").Child = Ui.Dot(project);
            Find<Button>("Keep").Click += (s, e) => Close();
            Find<Button>("Remove").Content = "Remove " + length;
            Find<Button>("Remove").Click += (s, e) => { Close(); tracker.Cut(entry.Id, absence.From, absence.To); };

            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
            source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly; // As in CaptureWindow.
            source.AddHook(OnMessage);
            window.SizeChanged += (s, e) => Place((Window)s);
            window.Show();
        }

        private T Find<T>(string name) { return (T)window.FindName(name); }

        /// <summary>In the corner with the clock, where Windows shows its own messages. A second message goes above the first.</summary>
        internal static void Place(Window window)
        {
            var area = SystemParameters.WorkArea;
            window.Left = area.Right - window.ActualWidth - Gap;
            window.Tag = InCorner;
            var others = Application.Current.Windows.OfType<Window>().Where(w => w != window && w.IsVisible && Equals(w.Tag, InCorner));
            window.Top = others.Select(w => w.Top).Concat(new[] { area.Bottom }).Min() - window.ActualHeight - Gap;
        }

        private void Close()
        {
            var open = window;
            window = null;
            if (open != null) open.Close();
        }

        internal static IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != Native.WM_MOUSEACTIVATE) return IntPtr.Zero;
            handled = true;
            return (IntPtr)Native.MA_NOACTIVATE; // The app in use keeps the keyboard.
        }
    }
}
