using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Locus.Core;

namespace Locus.App
{
    /// <summary>What the timer recorded: seven days at a time, as bars above and as entries below.</summary>
    sealed class History
    {
        private const int DayCount = 7;
        private const int MaxProjects = 4;
        private const double BarHeight = 64, BarWidth = 26, BarGap = 2;

        private static readonly TimeSpan SmallestScale = TimeSpan.FromHours(1); // So that a few minutes don't fill the chart.

        private readonly Tracker tracker;
        private readonly Panel rows;
        private readonly ScrollViewer scroller;
        private readonly TextBlock period, total;
        private readonly Panel chart, projects;
        private readonly Button newer, older;

        private int page; // How many times seven days ago.
        private List<TimeDay> days;
        private TextBlock runningLength, runningTotal;

        public Action<TimeEntry> OpenEntry;
        public Action<TimeEntry> DeleteEntry;

        public History(Tracker tracker, Window window)
        {
            this.tracker = tracker;
            rows = (Panel)window.FindName("HistoryRows");
            scroller = (ScrollViewer)window.FindName("HistoryScroller");
            period = (TextBlock)window.FindName("HistoryPeriod");
            total = (TextBlock)window.FindName("HistoryTotal");
            chart = (Panel)window.FindName("HistoryChart");
            projects = (Panel)window.FindName("HistoryProjects");
            newer = (Button)window.FindName("HistoryNewer");
            older = (Button)window.FindName("HistoryOlder");
            newer.Click += (s, e) => Turn(-1);
            older.Click += (s, e) => Turn(1);
        }

        /// <summary>Nothing was ever recorded.</summary>
        public bool IsEmpty { get { return page == 0 && !older.IsEnabled && days.All(d => d.Slices.Count == 0); } }

        public void ShowLatest()
        {
            page = 0;
            scroller.ScrollToTop();
        }

        private void Turn(int step)
        {
            page += step;
            Show();
            scroller.ScrollToTop();
            rows.Appear();
        }

        /// <summary>The day for an entry that is added by hand: the last one on screen.</summary>
        public DateTime DayToAdd { get { return LastDay; } }

        private DateTime LastDay { get { return DateTime.Today.AddDays(-DayCount * page); } }

        public void Show()
        {
            var focused = Keyboard.FocusedElement as Tile;
            var focusedEntry = focused == null ? null : focused.DataContext as TimeEntry;

            days = tracker.Log.Days(LastDay, DayCount);
            var first = days[DayCount - 1].Date;
            period.Text = page == 0 ? "Last 7 days" : Ui.DateRange(first, LastDay);
            newer.IsEnabled = page > 0;
            older.IsEnabled = tracker.Log.HasBefore(first);
            ShowSummary();

            rows.Children.Clear();
            runningLength = runningTotal = null;
            foreach (var day in days.Where(d => d.Slices.Count > 0)) AddDay(day);
            if (rows.Children.Count == 0)
            {
                var nothing = Ui.Text("Nothing was recorded in these days.", "Muted");
                nothing.HorizontalAlignment = HorizontalAlignment.Center;
                nothing.Margin = new Thickness(0, 48, 0, 48);
                rows.Children.Add(nothing);
            }

            if (focusedEntry != null) Focus(focusedEntry);
        }

        public void Focus(TimeEntry entry)
        {
            var row = rows.Children.OfType<Border>().SelectMany(b => ((Panel)b.Child).Children.OfType<Tile>())
                .FirstOrDefault(t => ((TimeEntry)t.DataContext).Id == entry.Id);
            if (row != null) row.Focus();
        }

        /// <summary>Only updates what moves. The bars follow once a minute.</summary>
        public void Tick()
        {
            if (runningLength == null) return;
            if (days[0].Date != DateTime.Today) // It is after midnight.
            {
                Show();
                return;
            }
            var before = (int)days[0].Total.TotalMinutes;
            days[0] = tracker.Log.Days(DateTime.Today, 1)[0];
            var running = days[0].Slices.FirstOrDefault(s => s.Entry.End == null);
            if (running != null) runningLength.Text = TimeText.Clock(running.Length);
            runningTotal.Text = TimeText.Short(days[0].Total);
            if (before != (int)days[0].Total.TotalMinutes) ShowSummary();
        }

        // ---- The bars ----

        /// <summary>The time of one project. "No project" is one too.</summary>
        internal sealed class Share
        {
            public Project Project;
            public TimeSpan Length;
        }

        /// <summary>The projects with the most time first.</summary>
        internal static List<Share> SharesOf(Tracker tracker, IEnumerable<TimeSlice> slices)
        {
            return slices.Where(s => s.Length > TimeSpan.Zero).GroupBy(s => tracker.ProjectOf(s.Entry))
                .Select(g => new Share { Project = g.Key, Length = new TimeSpan(g.Sum(s => s.Length.Ticks)) })
                .OrderByDescending(s => s.Length).ToList();
        }

        private void ShowSummary()
        {
            total.Text = TimeText.Short(new TimeSpan(days.Sum(d => d.Total.Ticks)));
            var shares = SharesOf(tracker, days.SelectMany(d => d.Slices));

            projects.Children.Clear();
            var shown = shares.Count <= MaxProjects ? shares : shares.Take(MaxProjects - 1).ToList();
            foreach (var share in shown) projects.Children.Add(ShareLine(share.Project, share.Length));
            var others = shares.Skip(shown.Count).ToList();
            if (others.Count > 0)
            {
                var more = Line(others.Count + " more", new TimeSpan(others.Sum(s => s.Length.Ticks)));
                ((FrameworkElement)more.Children[1]).Margin = new Thickness(18, 0, 0, 0); // Below the names, not the dots.
                more.Background = Brushes.Transparent;
                more.ToolTip = Lines(others);
                projects.Children.Add(more);
            }

            chart.Children.Clear();
            var longest = Math.Max(SmallestScale.Ticks, days.Max(d => d.Total.Ticks));
            foreach (var day in days.AsEnumerable().Reverse()) chart.Children.Add(Bar(day, shares, longest));
        }

        /// <summary>One day. The projects are in the same order on every day.</summary>
        private FrameworkElement Bar(TimeDay day, List<Share> order, long longest)
        {
            var parts = SharesOf(tracker, day.Slices);
            var bar = new StackPanel { Width = BarWidth, VerticalAlignment = VerticalAlignment.Bottom };
            foreach (var share in order.AsEnumerable().Reverse())
            {
                var part = parts.FirstOrDefault(p => p.Project == share.Project);
                if (part == null) continue;
                var isTop = bar.Children.Count == 0;
                bar.Children.Add(new Border
                {
                    Height = Math.Max(2, Math.Round(BarHeight * part.Length.Ticks / longest) - (isTop ? 0 : BarGap)),
                    Margin = new Thickness(0, isTop ? 0 : BarGap, 0, 0),
                    CornerRadius = isTop ? new CornerRadius(3, 3, 0, 0) : new CornerRadius(0),
                    Background = Palette.Solid(Ui.ColorOf(part.Project))
                });
            }

            var baseline = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 5) };
            baseline.SetResourceReference(Border.BackgroundProperty, "Line");
            var isToday = day.Date == DateTime.Today;
            var label = Ui.Text(isToday ? "Today" : day.Date.ToString("ddd"), "SmallMuted");
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.TextWrapping = TextWrapping.NoWrap;
            if (isToday) label.SetResourceReference(TextBlock.ForegroundProperty, "Text");

            var content = new DockPanel();
            DockPanel.SetDock(label, Dock.Bottom);
            DockPanel.SetDock(baseline, Dock.Bottom);
            content.Children.Add(label);
            content.Children.Add(baseline);
            content.Children.Add(bar);

            // The whole column reacts, because a short bar would be hard to hit.
            var column = new Border { Child = content, Padding = new Thickness(0, 4, 0, 2), ToolTip = Tip(NameOf(day.Date), day.Total, parts) }.Styled("HistoryDay")
                .Named(NameOf(day.Date) + ", " + TimeText.Short(day.Total));
            ToolTipService.SetInitialShowDelay(column, 150);
            return column;
        }

        /// <summary>For the tooltip of a bar: its total, and the projects below.</summary>
        internal static StackPanel Tip(string name, TimeSpan total, List<Share> parts)
        {
            var tip = Lines(parts);
            var head = Line(name, total, "Title");
            head.Margin = new Thickness(0, 0, 0, parts.Count == 0 ? 0 : 4);
            tip.Children.Insert(0, head);
            return tip;
        }

        private static StackPanel Lines(IEnumerable<Share> shares)
        {
            var lines = new StackPanel { MinWidth = 150, Margin = new Thickness(2, 1, 2, 2) };
            foreach (var share in shares) lines.Children.Add(ShareLine(share.Project, share.Length));
            return lines;
        }

        private static DockPanel ShareLine(Project project, TimeSpan length)
        {
            var line = Line(Ui.NameOf(project), length);
            var dot = Ui.Dot(project, 8);
            dot.Margin = new Thickness(1, 0, 9, 0);
            line.Children.Insert(1, dot);
            return line;
        }

        private static DockPanel Line(string name, TimeSpan length, string style = "SmallMuted")
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            var time = Ui.Text(length == TimeSpan.Zero ? "\u2013" : TimeText.Short(length), style);
            time.Margin = new Thickness(16, 0, 0, 0);
            time.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            DockPanel.SetDock(time, Dock.Right);
            line.Children.Add(time);
            var text = Ui.Text(name, style);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(text);
            return line;
        }

        // ---- The entries ----

        private void AddDay(TimeDay day)
        {
            var sum = Ui.Text(TimeText.Short(day.Total), "Title");
            DockPanel.SetDock(sum, Dock.Right);
            var head = new DockPanel { Margin = new Thickness(15, rows.Children.Count == 0 ? 2 : 18, 48, 7) }; // In line with the columns below.
            head.Children.Add(sum);
            head.Children.Add(Ui.Text(NameOf(day.Date), "Title"));
            rows.Children.Add(head);

            var list = new StackPanel();
            foreach (var slice in day.Slices) list.Children.Add(Row(slice, day, sum));
            rows.Children.Add(new Border { Child = list }.Styled("HistoryCard"));
        }

        private Tile Row(TimeSlice slice, TimeDay day, TextBlock sum)
        {
            var entry = slice.Entry;
            var project = tracker.ProjectOf(entry);
            var title = tracker.TitleOf(entry);
            var isRunning = entry.End == null && day.Date == DateTime.Today;

            var content = new DockPanel { Height = 28 };
            var dot = Ui.Dot(project);
            dot.Margin = new Thickness(0, 0, 11, 0);
            content.Children.Add(dot);

            Button action;
            if (isRunning)
            {
                action = Ui.Button(Ui.Icon("Stop"), "Icon", "Stop the timer", tracker.Stop);
                action.ToolTip = "Stop (Ctrl+T)";
                action.SetResourceReference(Control.ForegroundProperty, "Accent");
            }
            else
            {
                action = Ui.Button(Ui.Icon("Play"), "RowButton", "Continue", () => tracker.Continue(entry));
                action.ToolTip = "Continue with this";
            }
            action.Margin = new Thickness(8, 0, 0, 0);
            AddRight(content, action);

            var length = new TextBlock
            {
                Text = isRunning ? TimeText.Clock(slice.Length) : TimeText.Short(slice.Length), Width = 72, TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(length, FontNumeralAlignment.Tabular);
            AddRight(content, length);

            var hours = Ui.Text(slice.Start.ToLocalTime().ToString("t") + " \u2013 " + (isRunning ? "now" : slice.End.ToLocalTime().ToString("t")), "SmallMuted");
            hours.Margin = new Thickness(16, 0, 0, 0);
            hours.TextWrapping = TextWrapping.NoWrap;
            AddRight(content, hours);

            // The project comes after the title, so that a long title pushes it out instead of the other way around.
            var text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var name = new Run(title ?? Tracker.NoTitle);
            if (title == null) name.SetResourceReference(TextElement.ForegroundProperty, "TextMuted");
            text.Inlines.Add(name);
            if (project != null)
            {
                var projectName = new Run("    " + project.Name) { FontSize = 12.5 };
                projectName.SetResourceReference(TextElement.ForegroundProperty, "TextMuted");
                text.Inlines.Add(projectName);
            }
            content.Children.Add(text);

            if (isRunning)
            {
                length.FontWeight = FontWeights.SemiBold;
                length.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                runningLength = length;
                runningTotal = sum;
            }

            var row = new Tile { Content = content, DataContext = entry }.Styled("HistoryTile")
                .Named((title ?? Tracker.NoTitle) + ", " + Ui.NameOf(project) + ", " + hours.Text + ", " + length.Text);
            row.Click += () => OpenEntry(entry);
            var menu = new ContextMenu();
            menu.AddItem("Edit", () => OpenEntry(entry), "Enter");
            if (isRunning) menu.AddItem("Stop", tracker.Stop, "Ctrl+T");
            else menu.AddItem("Continue", () => tracker.Continue(entry));
            menu.AddItem("Delete", () => DeleteEntry(entry), "Del");
            row.ContextMenu = menu;
            row.PreviewKeyDown += (s, e) => e.Handled = OnRowKey(row, entry, e.Key);
            return row;
        }

        private bool OnRowKey(Tile row, TimeEntry entry, Key key)
        {
            if (Keyboard.Modifiers != ModifierKeys.None || (key != Key.Delete && key != Key.Up && key != Key.Down)) return false;
            var all = rows.Children.OfType<Border>().SelectMany(b => ((Panel)b.Child).Children.OfType<Tile>()).ToList();
            var index = all.IndexOf(row);
            var next = key == Key.Up ? all.ElementAtOrDefault(index - 1) : all.ElementAtOrDefault(index + 1);
            if (key == Key.Delete && next == null) next = all.ElementAtOrDefault(index - 1);
            if (next != null) next.Focus();
            if (key == Key.Delete) DeleteEntry(entry);
            return true;
        }

        private static void AddRight(DockPanel panel, FrameworkElement element)
        {
            DockPanel.SetDock(element, Dock.Right);
            panel.Children.Add(element);
        }

        internal static string NameOf(DateTime date)
        {
            var ago = (DateTime.Today - date).Days;
            return ago == 0 ? "Today" : ago == 1 ? "Yesterday" : date.ToString(date.Year == DateTime.Today.Year ? "dddd, MMM d" : "dddd, MMM d, yyyy");
        }
    }
}
