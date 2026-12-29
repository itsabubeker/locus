using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Locus.Core;

namespace Locus.App
{
    /// <summary>
    /// The panel for one time entry. Closing it keeps the changes, except for a new entry, which has a button to add it.
    /// </summary>
    sealed class EntryEditor
    {
        private const int MaxChoices = 7;

        private readonly Workspace workspace;
        private readonly Tracker tracker;
        private readonly Window window;
        private readonly TextBox title, date, start, end, search;
        private readonly TextBlock length, error;
        private readonly Button projectButton, taskButton, clearTask, delete, done;
        private readonly FrameworkElement taskChoice;
        private readonly ListBox results;
        private readonly Action close;

        private TimeEntry entry; // Null while the panel is closed.
        private bool isNew;
        private Project project;
        private TaskItem task;
        private string shownDate, shownStart, shownEnd; // What the user didn't change keeps its seconds.

        private sealed class Choice
        {
            public string Symbol { get; set; }
            public string Color { get; set; }
            public string Name { get; set; }
            public string Detail { get; set; }
            public TaskItem Task;
        }

        /// <summary>The times that the text boxes stand for, in local time.</summary>
        private sealed class Times
        {
            public DateTime Start;
            public DateTime? End;
            public string Problem;
        }

        public EntryEditor(Workspace workspace, Tracker tracker, Window window, Action close, Action<TimeEntry> deleteEntry)
        {
            this.workspace = workspace;
            this.tracker = tracker;
            this.window = window;
            this.close = close;
            title = Find<TextBox>("EntryTitle");
            date = Find<TextBox>("EntryDate");
            start = Find<TextBox>("EntryStart");
            end = Find<TextBox>("EntryEnd");
            length = Find<TextBlock>("EntryLength");
            error = Find<TextBlock>("EntryError");
            projectButton = Find<Button>("EntryProject");
            taskButton = Find<Button>("EntryTask");
            clearTask = Find<Button>("EntryClearTask");
            taskChoice = Find<FrameworkElement>("EntryTaskChoice");
            search = Find<TextBox>("EntryTaskSearch");
            results = Find<ListBox>("EntryTaskResults");
            delete = Find<Button>("EntryDelete");
            done = Find<Button>("EntryDone");

            foreach (var box in new[] { title, date, start, end })
                box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { Finish(); e.Handled = true; } };
            foreach (var box in new[] { date, start, end })
            {
                var input = box;
                input.TextChanged += (s, e) => ShowTimes();
                input.GotKeyboardFocus += (s, e) => input.SelectAll();
            }
            Find<Button>("EntryDayBefore").Click += (s, e) => MoveDate(-1);
            Find<Button>("EntryDayAfter").Click += (s, e) => MoveDate(1);
            projectButton.Click += (s, e) => ChooseProject();
            taskButton.Click += (s, e) => ChooseTask();
            clearTask.Click += (s, e) => { SetTask(null); taskButton.Focus(); };
            search.TextChanged += (s, e) => ShowChoices();
            search.PreviewKeyDown += OnSearchKeyDown;
            results.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(results, (DependencyObject)e.OriginalSource) as ListBoxItem;
                if (item != null) Choose((Choice)item.Content);
            };
            Find<Button>("EntryClose").Click += (s, e) => close();
            done.Click += (s, e) =>
            {
                Finish(); // Saves first, so that a new title counts when a very short entry stops.
                if (!isNew) tracker.Stop();
            };
            delete.Click += (s, e) =>
            {
                var deleted = entry;
                entry = null;
                close();
                deleteEntry(tracker.Log.Find(deleted.Id) ?? deleted);
            };
        }

        private T Find<T>(string name) { return (T)window.FindName(name); }

        /// <summary>While true, Esc closes the list of tasks and not the whole panel.</summary>
        public bool IsChoosing { get { return entry != null && taskChoice.Visibility == Visibility.Visible; } }

        public void OpenNew(DateTime day)
        {
            // The last hour is only a start: the times are what the user came to fill in.
            var now = DateTime.Now;
            var until = day.Date + new TimeSpan(now.Hour, now.Minute / 5 * 5, 0);
            var from = until.AddHours(-1) < day.Date ? day.Date : until.AddHours(-1);
            Open(new TimeEntry { Start = from.ToUniversalTime(), End = until.ToUniversalTime() });
        }

        public void Open(TimeEntry item)
        {
            entry = item;
            isNew = item.Id == null;
            Find<TextBlock>("EntryHeading").Text = isNew ? "Add time" : "Time entry";
            title.Text = item.Title ?? "";
            SetTask(tracker.TaskOf(item));
            SetProject(tracker.ProjectOf(item));
            var from = item.Start.ToLocalTime();
            date.Text = shownDate = TimeText.Date(from);
            start.Text = shownStart = from.ToString("t");
            end.Text = shownEnd = item.End == null ? "" : item.End.Value.ToLocalTime().ToString("t");
            ShowState();
            StopChoosing();
            ShowTimes();
            title.Focus();
            title.CaretIndex = title.Text.Length;
        }

        private void ShowState()
        {
            var isRunning = entry.End == null;
            end.Tag = isRunning ? "now" : "";
            delete.Visibility = Ui.ShowIf(!isNew);
            done.Visibility = Ui.ShowIf(isNew || isRunning);
            done.Content = isNew ? "Add" : "Stop timer";
        }

        /// <summary>The timer stopped or started, maybe from the taskbar, or the time away was taken out.</summary>
        public void Refresh()
        {
            if (entry == null || isNew) return;
            var saved = tracker.Log.Find(entry.Id);
            if (saved == null) // It was a wrong click, or nobody was there at all.
            {
                entry = null;
                close();
                return;
            }
            if (saved.Start == entry.Start && saved.End == entry.End) return;
            entry = saved;
            var from = saved.Start.ToLocalTime();
            Update(date, ref shownDate, TimeText.Date(from));
            Update(start, ref shownStart, from.ToString("t"));
            Update(end, ref shownEnd, saved.End == null ? "" : saved.End.Value.ToLocalTime().ToString("t"));
            ShowState();
            ShowTimes();
        }

        /// <summary>What the user typed stays.</summary>
        private static void Update(TextBox box, ref string shown, string text)
        {
            var isTyped = box.Text != shown;
            shown = text;
            if (!isTyped) box.Text = text;
        }

        /// <summary>The clock goes on while the timer runs.</summary>
        public void Tick()
        {
            if (entry != null && entry.End == null) ShowTimes();
        }

        private void Finish()
        {
            if (isNew)
            {
                if (ReadTimes().Problem != null) return; // The message is there already.
                var added = Fields(new TimeEntry());
                entry = null;
                close();
                tracker.Save(added);
            }
            else close();
        }

        /// <summary>Saves what changed. Times that make no sense keep the old ones. Returns the entry, or null when there is none.</summary>
        public TimeEntry Commit()
        {
            if (entry == null) return null;
            // It can be gone when the timer was stopped right after the start.
            var saved = isNew ? null : tracker.Log.Find(entry.Id);
            var changed = saved == null ? null : Fields(tracker.Log.Find(entry.Id));
            entry = null;
            if (changed != null && (changed.Title != saved.Title || changed.ProjectId != saved.ProjectId || changed.TaskId != saved.TaskId
                || changed.Start != saved.Start || changed.End != saved.End)) tracker.Save(changed);
            return saved;
        }

        /// <summary>Puts what is on screen in an entry.</summary>
        private TimeEntry Fields(TimeEntry target)
        {
            target.Title = title.Text.Trim() == "" ? null : title.Text.Trim();
            // An entry can have the id of a task that was deleted. It stays, for undo.
            if (task != null || tracker.TaskOf(entry) != null) target.TaskId = task == null ? null : task.Id;
            target.ProjectId = project == null ? null : project.Id;
            var times = ReadTimes();
            if (times.Problem != null || (!isNew && !AreTimesChanged)) return target;
            target.Start = times.Start.ToUniversalTime();
            target.End = times.End == null ? (DateTime?)null : times.End.Value.ToUniversalTime();
            return target;
        }

        // ---- Date and times ----

        private bool AreTimesChanged { get { return date.Text != shownDate || start.Text != shownStart || end.Text != shownEnd; } }

        private Times ReadTimes()
        {
            var oldStart = entry.Start.ToLocalTime();
            var day = date.Text == shownDate ? oldStart.Date : TimeText.ParseDate(date.Text, DateTime.Today);
            if (day == null) return new Times { Problem = "Enter a day, for example " + DateTime.Today.ToString("MMM d") + "." };
            var from = start.Text == shownStart ? oldStart.TimeOfDay : TimeText.ParseTime(start.Text);
            if (from == null) return new Times { Problem = "Enter a start time, for example " + DateTime.Today.AddHours(9.5).ToString("t") + "." };

            var times = new Times { Start = day.Value + from.Value };
            if (end.Text != shownEnd)
            {
                var until = TimeText.ParseTime(end.Text);
                if (until == null) return new Times { Problem = "Enter an end time, for example " + DateTime.Today.AddHours(17).ToString("t") + "." };
                times.End = TimeText.EndAfter(times.Start, until.Value);
            }
            else if (entry.End != null) times.End = entry.End.Value.ToLocalTime() + (day.Value - oldStart.Date);
            times.Problem = TimeText.Problem(times.Start, times.End, DateTime.Now);
            return times;
        }

        private void ShowTimes()
        {
            if (entry == null) return;
            var times = ReadTimes();
            var isBad = times.Problem != null;
            error.Text = times.Problem + (isBad && !isNew ? " The old times are kept." : "");
            error.Visibility = Ui.ShowIf(isBad);
            done.IsEnabled = !isNew || !isBad;
            if (isBad)
            {
                length.Text = "";
                return;
            }
            var span = (times.End ?? DateTime.Now) - times.Start;
            length.Text = (times.End == null ? TimeText.Clock(span) : TimeText.Short(span))
                + (times.End != null && times.End.Value.Date > times.Start.Date ? ", ends " + times.End.Value.ToString("ddd") : "");
        }

        private void MoveDate(int step)
        {
            var day = TimeText.ParseDate(date.Text, DateTime.Today) ?? DateTime.Today;
            if (day.AddDays(step) <= DateTime.Today) date.Text = TimeText.Date(day.AddDays(step));
        }

        // ---- Project ----

        private void SetProject(Project value)
        {
            project = value;
            projectButton.Content = Ui.ProjectLabel(value);
        }

        private void ChooseProject()
        {
            var menu = new ContextMenu { PlacementTarget = projectButton, Placement = PlacementMode.Bottom };
            foreach (var choice in workspace.ActiveProjects.Concat(new Project[] { null }))
            {
                var value = choice;
                menu.AddItem(Ui.ProjectLabel(value), () => SetProject(value));
            }
            menu.IsOpen = true;
        }

        // ---- Task ----

        private void SetTask(TaskItem value)
        {
            task = value;
            taskButton.Content = new TextBlock { Text = value == null ? "Choose a task" : value.Title, TextTrimming = TextTrimming.CharacterEllipsis };
            taskButton.SetResourceReference(Control.ForegroundProperty, value == null ? "TextMuted" : "Text");
            clearTask.Visibility = Ui.ShowIf(value != null);
            title.Tag = value == null ? "What did you work on?" : value.Title; // Shown as long as the entry has no title of its own.
        }

        private void ChooseTask()
        {
            taskChoice.Visibility = Visibility.Visible;
            search.Clear();
            ShowChoices();
            search.Focus();
        }

        public void StopChoosing()
        {
            var hadFocus = search.IsKeyboardFocused;
            taskChoice.Visibility = Visibility.Collapsed;
            if (hadFocus) taskButton.Focus();
        }

        private void ShowChoices()
        {
            // Without a search, the tasks in progress are the best guess. After them, what the time went to lately.
            var typed = search.Text.Trim();
            var tasks = typed != "" ? workspace.Search(typed)
                : workspace.ActiveProjects.Concat(new Project[] { null }).SelectMany(p => workspace.Column(p, Status.Doing))
                    .Concat(tracker.Log.Recent(20).Select(tracker.TaskOf).Where(t => t != null)).Distinct();
            var found = tasks.Take(MaxChoices).Select(t =>
            {
                var owner = workspace.ProjectOf(t);
                return new Choice { Symbol = "\u2022", Color = owner == null ? "Gray" : owner.Color, Name = t.Title, Detail = Ui.NameOf(t.Status), Task = t };
            }).ToList();
            results.ItemsSource = found;
            results.SelectedIndex = found.Count > 0 ? 0 : -1;
            var empty = Find<TextBlock>("EntryTaskEmpty");
            empty.Visibility = Ui.ShowIf(found.Count == 0);
            empty.Text = typed == "" ? "Type to find a task" : "Nothing found";
        }

        private void OnSearchKeyDown(object sender, KeyEventArgs e)
        {
            var count = results.Items.Count;
            if (e.Key == Key.Enter) Choose((Choice)results.SelectedItem);
            else if ((e.Key == Key.Down || e.Key == Key.Up) && count > 0)
                results.SelectedIndex = (results.SelectedIndex + (e.Key == Key.Down ? 1 : count - 1)) % count;
            else return;
            e.Handled = true;
        }

        private void Choose(Choice choice)
        {
            if (choice == null) return;
            SetTask(choice.Task);
            SetProject(workspace.ProjectOf(choice.Task));
            StopChoosing();
        }
    }
}
