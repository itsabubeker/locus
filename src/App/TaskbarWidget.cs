using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Locus.Core;
using Microsoft.Win32;

namespace Locus.App
{
    /// <summary>The timer in the taskbar: what it shows and what its clicks do. <see cref="TaskbarWindow"/> draws it.</summary>
    sealed class TaskbarWidget : IDisposable
    {
        private const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const int MaxChoices = 10;

        private readonly Tracker tracker;
        private readonly AlarmClock alarmClock;
        private readonly Workspace workspace;
        private readonly Preferences preferences;
        private readonly Action<ContextMenu> openMenu;
        private readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer midnight = new DispatcherTimer(); // The total of today starts again.
        private TaskbarWindow window; // Null while it is turned off.
        private TaskbarWindow.Look look; // Null until the time of today was read once.

        /// <summary>Opens the history. With true, it also opens the entry that is running.</summary>
        public Action<bool> OpenHistory;

        public Action OpenCountdown;

        public TaskbarWidget(Tracker tracker, AlarmClock alarmClock, Workspace workspace, Preferences preferences, Action<ContextMenu> openMenu)
        {
            this.tracker = tracker;
            this.alarmClock = alarmClock;
            this.workspace = workspace;
            this.preferences = preferences;
            this.openMenu = openMenu;
            tracker.Changed += Refresh;
            tracker.Ticked += Refresh;
            alarmClock.Changed += ShowCountdown;
            alarmClock.Ticked += ShowCountdown;
            workspace.Changed += (s, e) => Refresh();
            preferences.Changed += Refresh;
            midnight.Tick += (s, e) => Refresh();
            SystemEvents.UserPreferenceChanged += OnWindowsSettingChanged;
            Refresh();
        }

        public void Dispose()
        {
            SystemEvents.UserPreferenceChanged -= OnWindowsSettingChanged;
            midnight.Stop();
            Close();
        }

        /// <summary>Explorer started again, with a new taskbar. The widget was lost with the old one.</summary>
        public void Reopen()
        {
            Close();
            Refresh();
        }

        private void Close()
        {
            if (window != null) window.Dispose();
            window = null;
        }

        private void OnWindowsSettingChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General) dispatcher.BeginInvoke(new Action(Refresh));
        }

        private void Refresh()
        {
            midnight.IsEnabled = preferences.ShowsTaskbarTimer && !tracker.IsRunning;
            if (!preferences.ShowsTaskbarTimer)
            {
                Close();
                return;
            }
            midnight.Interval = DateTime.Today.AddDays(1).AddSeconds(1) - DateTime.Now;
            if (window == null)
                window = new TaskbarWindow
                {
                    ButtonClicked = OnDispatcher(() => tracker.Toggle()),
                    Clicked = OnDispatcher(() => OpenHistory(true)),
                    CountdownClicked = OnDispatcher(() => OpenCountdown()),
                    RightClicked = OnDispatcher(OpenMenu)
                };

            var entry = tracker.Log.Running;
            var project = entry == null ? null : tracker.ProjectOf(entry);
            look = new TaskbarWindow.Look
            {
                IsRunning = entry != null,
                Time = entry != null ? TimeText.Clock(tracker.Log.Elapsed) : TimeText.Short(tracker.Log.Days(DateTime.Today, 1)[0].Total),
                Tip = entry == null ? "Recorded today" : (tracker.TitleOf(entry) ?? Tracker.NoTitle) + (project == null ? "" : "\n" + project.Name),
                Color = Ui.ColorOf(project),
                // The taskbar has its own theme, and an accent color is always dark enough for white text.
                IsDark = !1.Equals(Registry.GetValue(ThemeKey, "SystemUsesLightTheme", 0)) || 1.Equals(Registry.GetValue(ThemeKey, "ColorPrevalence", 0))
            };
            ShowCountdown();
        }

        /// <summary>Without looking up the time of today again.</summary>
        private void ShowCountdown()
        {
            if (window == null || look == null) return;
            look = look.With(!alarmClock.IsActive ? null : alarmClock.TimeLeft, alarmClock.State == CountdownState.Ringing ? "Time\u2019s up"
                : alarmClock.State == CountdownState.Paused ? "Countdown, paused" : "Countdown, ends at " + alarmClock.End.ToString("t"));
            window.Show(look);
        }

        private Action OnDispatcher(Action action) { return () => dispatcher.BeginInvoke(action); }

        private void OpenMenu()
        {
            if (window == null) return;
            var menu = new ContextMenu { Placement = PlacementMode.Top, PlacementRectangle = window.Bounds, VerticalOffset = -4 };
            menu.AddItem(tracker.IsRunning ? "Stop timer" : "Start timer", () => tracker.Toggle());

            // What the time went to lately, and then the other tasks in progress.
            var recent = tracker.Log.Recent(MaxChoices).Where(r => { var t = tracker.TaskOf(r); return t == null ? r.Title != null : t.Status != Status.Done; }).ToList();
            var doing = workspace.ActiveProjects.Concat(new Project[] { null }).SelectMany(p => workspace.Column(p, Status.Doing))
                .Where(t => recent.All(r => r.TaskId != t.Id)).Select(t => new TimeEntry { TaskId = t.Id, ProjectId = t.ProjectId });
            var choices = recent.Concat(doing).Take(MaxChoices).ToList();
            if (choices.Count > 0) menu.AddLine();
            foreach (var choice in choices)
            {
                var next = choice;
                var label = new DockPanel { MaxWidth = 260 };
                label.Children.Add(Ui.Dot(tracker.ProjectOf(next)));
                label.Children.Add(new TextBlock { Text = tracker.TitleOf(next), Margin = new Thickness(9, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
                menu.AddItem(label, () => tracker.Continue(next));
            }
            menu.AddLine();
            menu.AddItem("History", () => OpenHistory(false));
            menu.AddItem("Countdown", () => OpenCountdown());
            menu.AddItem("Hide from taskbar", () => SettingsPanel.Try(() => preferences.ShowsTaskbarTimer = false));
            openMenu(menu);
        }
    }
}
