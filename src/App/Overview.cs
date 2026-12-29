using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Locus.Core;

namespace Locus.App
{
    /// <summary>
    /// Where the time and the work went: a few numbers, a chart of the time and one of the tasks, and a row per project. The row
    /// also shows which projects were forgotten.
    /// </summary>
    sealed class Overview
    {
        private const int ForgottenDays = 14, MaxTopics = 6;
        private const double MeterWidth = 60;
        private static readonly double[] Widths = { 84, 56, 56, 56, 68, 104 };
        private static readonly string[] Titles = { "Time", "Done", "To do", "Doing", "Backlog", "Last change" };

        private sealed class Choice
        {
            public string Name, Days, PerBar;
            public int Bars, DaysPerBar, LabelStep;
        }

        private static readonly Choice[] Choices =
        {
            new Choice { Name = "7 days", Days = "7 days", PerBar = "day", Bars = 7, DaysPerBar = 1, LabelStep = 1 },
            new Choice { Name = "30 days", Days = "30 days", PerBar = "day", Bars = 30, DaysPerBar = 1, LabelStep = 7 },
            new Choice { Name = "12 weeks", Days = "12 weeks", PerBar = "week", Bars = 12, DaysPerBar = 7, LabelStep = 3 }
        };

        private readonly Workspace workspace;
        private readonly Tracker tracker;
        private readonly Panel numbers, charts, rows, topics;
        private readonly Border heading;
        private readonly UIElement topicCard;
        private readonly TextBlock dates;

        private Choice choice = Choices[0];
        private Stats stats;
        private int shownMinute; // Of the running entry.

        public Action<Project> OpenProject;
        public Action<TaskItem> OpenTask;
        public Action OpenHistory;
        public Func<Project, ContextMenu> ProjectMenu;

        public Overview(Workspace workspace, Tracker tracker, Window window)
        {
            this.workspace = workspace;
            this.tracker = tracker;
            numbers = (Panel)window.FindName("OverviewNumbers");
            charts = (Panel)window.FindName("OverviewCharts");
            rows = (Panel)window.FindName("OverviewRows");
            topics = (Panel)window.FindName("OverviewTopics");
            topicCard = (UIElement)window.FindName("OverviewTopicCard");
            dates = (TextBlock)window.FindName("OverviewDates");
            heading = (Border)window.FindName("OverviewHeading");

            var periods = (Panel)window.FindName("OverviewPeriods");
            foreach (var item in Choices)
            {
                var next = item;
                var button = new RadioButton { Content = item.Name, IsChecked = item == choice }.Styled("Segment").Named("Last " + item.Days);
                button.Checked += (s, e) => { choice = next; Show(); };
                periods.Children.Add(button);
            }
        }

        public void Show()
        {
            var focused = Keyboard.FocusedElement as Tile;
            var focusedKey = focused == null ? null : focused.DataContext as string;

            stats = new Stats(workspace.Document, tracker.Log, DateTime.Today, choice.Bars, choice.DaysPerBar);
            shownMinute = (int)tracker.Log.Elapsed.TotalMinutes;
            dates.Text = Ui.DateRange(stats.Periods[0].First, DateTime.Today);
            ShowNumbers();
            ShowCharts();
            ShowProjects();
            ShowTopics();

            var again = focusedKey == null ? null : rows.Children.OfType<Tile>().Concat(topics.Children.OfType<Tile>())
                .FirstOrDefault(t => focusedKey.Equals(t.DataContext));
            if (again != null) again.Focus();
        }

        /// <summary>There was never anything to count. When only these days are empty, the page stays, to choose others.</summary>
        public bool IsEmpty
        {
            get { return rows.Children.Count == 0 && workspace.Document.Tasks.Count == 0 && !tracker.Log.HasBefore(DateTime.Today.AddDays(1)); }
        }

        /// <summary>The page has no seconds, so it follows the timer once a minute.</summary>
        public void Tick()
        {
            if ((int)tracker.Log.Elapsed.TotalMinutes != shownMinute) Show();
        }

        // ---- The numbers ----

        private void ShowNumbers()
        {
            var open = CountOf(Status.Todo) + CountOf(Status.Doing);
            numbers.Children.Clear();
            AddNumber("Time tracked", TimeText.Short(stats.Time),
                Compare(stats.Time.TotalMinutes, stats.TimeBefore.TotalMinutes, m => TimeText.Short(TimeSpan.FromMinutes(m)), "less"),
                Before(TimeText.Short(stats.TimeBefore)));
            AddNumber("Tasks finished", stats.Finished.ToString(), Compare(stats.Finished, stats.FinishedBefore, n => n.ToString(), "fewer"),
                Before(stats.FinishedBefore.ToString()));
            AddNumber("Open tasks", open.ToString(), CountOf(Status.Doing) + " doing, " + CountOf(Status.Backlog) + " in backlog", null);
            AddNumber("Time to finish", stats.TypicalAge == null ? "\u2013" : TimeText.Rough(stats.TypicalAge.Value), "typical, since it was added",
                "From adding a task to finishing it. Half of the finished tasks took less time, and half took more.");
        }

        private int CountOf(Status status)
        {
            return workspace.ActiveProjects.Concat(new Project[] { null }).Sum(p => workspace.Column(p, status).Count);
        }

        private string Before(string value) { return "The " + choice.Days + " before: " + value; }

        private string Compare(double now, double before, Func<double, string> format, string less)
        {
            if (before == 0) return "none in the " + choice.Days + " before";
            var difference = Math.Abs(now - before);
            return difference < 1 ? "same as before" : format(difference) + " " + (now > before ? "more" : less) + " than before";
        }

        private void AddNumber(string name, string value, string note, string tip)
        {
            var lines = new StackPanel();
            lines.Children.Add(Ui.Text(name, "SmallMuted"));
            lines.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(-1, 1, 0, 2) });
            lines.Children.Add(Ui.Text(note, "SmallMuted"));
            var card = Card(lines).Named(name + ": " + value + ", " + note);
            card.ToolTip = tip;
            numbers.Children.Add(card);
        }

        private static Border Card(UIElement content)
        {
            var card = new Border { Child = content, Margin = new Thickness(4, 0, 4, 0) }.Styled("HistoryCard");
            card.Padding = new Thickness(14, 10, 14, 11);
            return card;
        }

        // ---- The charts ----

        private void ShowCharts()
        {
            charts.Children.Clear();
            var time = stats.Periods.Select(p => new BarChart.Bar
            {
                Label = LabelOf(p), Name = NameOf(p) + ", " + TimeText.Short(p.Time), Values = new[] { p.Time.TotalHours },
                ToolTip = History.Tip(NameOf(p), p.Time, History.SharesOf(tracker, p.Slices))
            }).ToList();
            AddChart("Time per " + choice.PerBar, null,
                BarChart.Create(time, new[] { new BarChart.Series { Color = "Accent" } }, choice.LabelStep, h => h == 0 ? "0" : h + "h"));

            var tasks = stats.Periods.Select(p => new BarChart.Bar
            {
                Label = LabelOf(p), Name = NameOf(p) + ", " + p.Added + " added, " + p.Finished + " finished", Values = new double[] { p.Added, p.Finished },
                ToolTip = TasksTip(p)
            }).ToList();
            var legend = new StackPanel { Orientation = Orientation.Horizontal };
            legend.Children.Add(LegendItem(Added, stats.Added + " added"));
            legend.Children.Add(LegendItem(Finished, stats.Finished + " finished"));
            AddChart("Tasks per " + choice.PerBar, legend, BarChart.Create(tasks, new[] { Added, Finished }, choice.LabelStep, n => n.ToString()));
        }

        // Finishing is the point, so adding stays in the background.
        private static readonly BarChart.Series Added = new BarChart.Series { Color = "TextMuted", Opacity = 0.45 };
        private static readonly BarChart.Series Finished = new BarChart.Series { Color = "Accent" };

        private void AddChart(string name, UIElement legend, Grid chart)
        {
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            if (legend != null)
            {
                DockPanel.SetDock(legend, Dock.Right);
                head.Children.Add(legend);
            }
            head.Children.Add(Ui.Text(name, "Title"));
            var content = new StackPanel();
            content.Children.Add(head);
            content.Children.Add(chart);
            charts.Children.Add(Card(content));
        }

        private static StackPanel LegendItem(BarChart.Series series, string text)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0) };
            var key = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Opacity = series.Opacity, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            key.SetResourceReference(Border.BackgroundProperty, series.Color);
            item.Children.Add(key);
            item.Children.Add(Ui.Text(text, "SmallMuted"));
            return item;
        }

        private static StackPanel TasksTip(StatsPeriod period)
        {
            var tip = new StackPanel { Margin = new Thickness(2, 1, 2, 2) };
            tip.Children.Add(Ui.Text(NameOf(period), "Title"));
            tip.Children.Add(Ui.Text(period.Added + " added", "SmallMuted"));
            tip.Children.Add(Ui.Text(period.Finished + " finished", "SmallMuted"));
            return tip;
        }

        private string LabelOf(StatsPeriod period)
        {
            return period.First == DateTime.Today ? "Today" : period.First.ToString(choice.LabelStep == 1 ? "ddd" : "MMM d");
        }

        private static string NameOf(StatsPeriod period)
        {
            return period.First == period.Last ? History.NameOf(period.First) : Ui.DateRange(period.First, period.Last);
        }

        // ---- The projects ----

        private void ShowProjects()
        {
            rows.Children.Clear();
            var active = workspace.ActiveProjects.ToList();
            // An archived project is only here for what happened in these days. Without it, the rows wouldn't add up to the totals.
            var archived = workspace.Document.Projects.Where(p => p.Archived && (stats.TimeOf(p) > TimeSpan.Zero || stats.FinishedOf(p) > 0)).ToList();
            var hasLoose = Board.AllColumns.Any(s => workspace.Column(null, s).Count > 0) || stats.TimeOf(null) > TimeSpan.Zero || stats.FinishedOf(null) > 0;
            var shown = active.Concat(hasLoose ? new Project[] { null } : new Project[0]).Concat(archived).ToList();

            var longest = shown.Count == 0 ? TimeSpan.Zero : shown.Max(p => stats.TimeOf(p));
            foreach (var project in shown) rows.Children.Add(ProjectRow(project, longest));
            heading.Child = Row(Ui.Text("Projects", "Title"), Titles.Select(t => Ui.Text(t, "SmallMuted")));
        }

        private Tile ProjectRow(Project project, TimeSpan longest)
        {
            var tasks = Board.AllColumns.ToDictionary(s => s, s => workspace.Column(project, s));
            var doing = tasks[Status.Doing];

            var name = new DockPanel();
            var dot = Ui.Dot(project);
            dot.Margin = new Thickness(0, 0, 10, 0);
            name.Children.Add(dot);
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            var title = Ui.Text(Ui.NameOf(project), "Title");
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            lines.Children.Add(title);
            var isArchived = project != null && project.Archived;
            if (isArchived) lines.Children.Add(Ui.Text("Archived", "NotesLine"));
            else if (doing.Count > 0) lines.Children.Add(Ui.Text(string.Join(", ", doing.Select(t => t.Title)), "NotesLine"));
            name.Children.Add(lines);

            var time = stats.TimeOf(project);
            var counts = new[] { stats.FinishedOf(project), tasks[Status.Todo].Count, doing.Count, tasks[Status.Backlog].Count };
            var cells = new List<FrameworkElement> { TimeCell(project, time, longest) };
            cells.AddRange(counts.Select(Count));
            var lastChange = LastChange(project, !isArchived && tasks[Status.Todo].Count + doing.Count > 0);
            cells.Add(lastChange);

            var row = new Tile { Content = Row(name, cells), DataContext = "project:" + (project == null ? "" : project.Id) }
                .Styled("OverviewTile").Named(Ui.NameOf(project));
            var values = new[] { TimeText.Short(time) }.Concat(counts.Select(c => c.ToString())).Concat(new[] { lastChange.Text });
            AutomationProperties.SetHelpText(row, string.Join(", ", Titles.Zip(values, (t, v) => t + " " + v)));
            row.Click += () => OpenProject(project);
            if (project != null) row.ContextMenu = ProjectMenu(project);
            return row;
        }

        /// <summary>The time, with a bar below that compares it with the longest one in the list.</summary>
        private static FrameworkElement TimeCell(Project project, TimeSpan time, TimeSpan longest)
        {
            var cell = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            cell.Children.Add(Dimmed(time > TimeSpan.Zero ? TimeText.Short(time) : "\u2013", time == TimeSpan.Zero));
            if (time > TimeSpan.Zero) cell.Children.Add(Meter(project, time, longest));
            return cell;
        }

        private static Border Meter(Project project, TimeSpan time, TimeSpan longest)
        {
            return new Border
            {
                Height = 4, Width = Math.Max(4, Math.Round(MeterWidth * time.Ticks / longest.Ticks)), HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 3, 0, 1), Background = Palette.Solid(Ui.ColorOf(project))
            };
        }

        private static TextBlock Count(int count) { return Dimmed(count.ToString(), count == 0); }

        private static TextBlock Dimmed(string text, bool isDimmed)
        {
            var block = Ui.Text(text, "Muted");
            Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
            if (isDimmed) block.Opacity = 0.6;
            else block.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            return block;
        }

        private static TextBlock LastChange(Project project, bool hasOpenTasks)
        {
            if (project == null) return Ui.Text("", "Muted");
            var days = (DateTime.Now.Date - project.LastUsedAt.ToLocalTime().Date).Days;
            var text = Ui.Text(Ui.Ago(project.LastUsedAt), "Muted");
            text.ToolTip = project.LastUsedAt.ToLocalTime().ToString("f");
            if (days < ForgottenDays || !hasOpenTasks) return text;
            text.SetResourceReference(TextBlock.ForegroundProperty, "Doing");
            text.ToolTip = "Has open tasks, but nothing changed since " + project.LastUsedAt.ToLocalTime().ToString("D");
            return text;
        }

        private static Grid Row(FrameworkElement name, IEnumerable<FrameworkElement> cells)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var width in Widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            grid.Children.Add(name);
            var column = 1;
            foreach (var cell in cells)
            {
                // The bars below the times need the same start.
                cell.HorizontalAlignment = column == 1 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                Grid.SetColumn(cell, column++);
                grid.Children.Add(cell);
            }
            return grid;
        }

        // ---- What took the most time ----

        private void ShowTopics()
        {
            topics.Children.Clear();
            foreach (var topic in stats.Topics.Take(MaxTopics)) topics.Children.Add(TopicRow(topic, stats.Topics[0].Time));
            topicCard.Visibility = Ui.ShowIf(stats.Topics.Count > 0);
        }

        private Tile TopicRow(StatsTopic topic, TimeSpan longest)
        {
            var project = topic.ProjectId == null ? null : workspace.Document.Projects.FirstOrDefault(p => p.Id == topic.ProjectId);
            var content = new DockPanel { Height = 26 };
            var dot = Ui.Dot(project);
            dot.Margin = new Thickness(1, 0, 10, 0);
            content.Children.Add(dot);

            var time = new TextBlock { Text = TimeText.Short(topic.Time), Width = 72, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
            DockPanel.SetDock(time, Dock.Right);
            content.Children.Add(time);
            var meter = Meter(project, topic.Time, longest);
            meter.Margin = new Thickness(0);
            var track = new Border { Child = meter, Width = MeterWidth, Margin = new Thickness(16, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(track, Dock.Right);
            content.Children.Add(track);

            var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var title = new Run(topic.Title ?? Tracker.NoTitle);
            if (topic.Title == null) title.SetResourceReference(TextElement.ForegroundProperty, "TextMuted");
            text.Inlines.Add(title);
            if (project != null)
            {
                var projectName = new Run("    " + project.Name) { FontSize = 12.5 };
                projectName.SetResourceReference(TextElement.ForegroundProperty, "TextMuted");
                text.Inlines.Add(projectName);
            }
            content.Children.Add(text);

            var row = new Tile { Content = content, DataContext = "topic:" + (topic.Task != null ? topic.Task.Id : topic.Title + "\n" + topic.ProjectId) }
                .Styled("HistoryTile").Named((topic.Title ?? Tracker.NoTitle) + ", " + Ui.NameOf(project) + ", " + time.Text);
            row.Click += () => { if (topic.Task != null) OpenTask(topic.Task); else OpenHistory(); };
            row.ToolTip = topic.Task != null ? "Open the task" : "Open the History";
            return row;
        }
    }
}
