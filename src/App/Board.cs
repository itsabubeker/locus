using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Locus.Core;

namespace Locus.App
{
    /// <summary>The rows of cards: one lane per project, with a cell for each column.</summary>
    sealed class Board
    {
        public static readonly Status[] AllColumns = { Status.Todo, Status.Doing, Status.Done };

        private const double ScrollEdge = 48;

        private readonly Workspace workspace;
        private readonly StackPanel panel;
        private readonly ScrollViewer scroller;
        private readonly Canvas layer;
        private readonly Border marker = new Border { IsHitTestVisible = false, CornerRadius = new CornerRadius(1) };
        private readonly DispatcherTimer scrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        private readonly TextBox composer = new TextBox { Tag = "Task name  @tag" }.Styled("ComposerInput").Named("New task");

        /// <summary>The rows on screen, from top to bottom.</summary>
        private readonly List<Lane> lanes = new List<Lane>();

        // Making rows and cards is slow, so they are kept and only the differences are applied.
        private readonly List<Lane> knownLanes = new List<Lane>();

        private Status[] columns = AllColumns;
        private bool isComposing;
        private bool isRebuilding;
        private Project composeProject;
        private Status composeStatus;
        private Point dragPoint;
        private DropTarget target;

        public Action<TaskItem> OpenTask;
        public Action<TaskItem> DeleteTask;
        public Action<Project> OpenProject;
        public Func<Project, ContextMenu> ProjectMenu;

        /// <summary>The sidebar row under a point, so that cards can be dropped on a project there.</summary>
        public Func<Point, Tile> SidebarProjectAt;

        private sealed class Lane
        {
            public Project Project;
            public Status[] Columns;
            public bool HasHeader;
            public bool IsOpen;
            public StackPanel Root = new StackPanel { Background = Brushes.Transparent };
            public UniformGrid Grid = new UniformGrid { Rows = 1 };
            public Dictionary<Status, StackPanel> Cells = new Dictionary<Status, StackPanel>();
            public Dictionary<TaskItem, Tile> Tiles = new Dictionary<TaskItem, Tile>();

            public List<Tile> Cards(Status status)
            {
                return IsOpen && Cells.ContainsKey(status)
                    ? Cells[status].Children.OfType<Tile>().Where(t => t.DataContext is Card).ToList()
                    : new List<Tile>();
            }
        }

        private sealed class DropTarget
        {
            public Project Project;
            public Status Status;
            public TaskItem Before;
        }

        /// <summary>What a card shows. A card that no longer looks like its task is replaced.</summary>
        public sealed class Card
        {
            public TaskItem Task { get; private set; }
            public string Title { get; private set; }
            public string Tags { get; private set; }
            public bool HasNotes { get; private set; }
            public bool IsDone { get; private set; }

            public Card(TaskItem task)
            {
                Task = task;
                Title = task.Title;
                Tags = string.Join("  ", task.Tags.Select(tag => "@" + tag));
                HasNotes = task.Notes != null;
                IsDone = task.Status == Status.Done;
            }

            public bool LooksLike(Card other)
            {
                return Title == other.Title && Tags == other.Tags && HasNotes == other.HasNotes && IsDone == other.IsDone;
            }
        }

        public Board(Workspace workspace, StackPanel panel, ScrollViewer scroller, Canvas layer)
        {
            this.workspace = workspace;
            this.panel = panel;
            this.scroller = scroller;
            this.layer = layer;

            marker.SetResourceReference(Border.BorderBrushProperty, "Accent");
            composer.PreviewKeyDown += OnComposerKeyDown;
            composer.LostKeyboardFocus += (s, e) =>
            {
                // NewFocus is null when the user switches to another app.
                if (!isRebuilding && e.NewFocus != null && composer.Text.Trim() == "") StopComposing();
            };
            scrollTimer.Tick += (s, e) => ScrollWhileDragging();
        }

        // ---- Drawing ----

        /// <summary>Brings the rows up to date. Keeps the focused card and a half-typed new task.</summary>
        public Dictionary<Status, int> Show(IEnumerable<Project> projects, Status[] shownColumns, bool withHeaders, string tag)
        {
            var focused = FocusedTask;
            var composerHadFocus = composer.IsKeyboardFocused;
            isRebuilding = true;

            columns = shownColumns;
            lanes.Clear();
            knownLanes.RemoveAll(l => l.Project != null && !workspace.Document.Projects.Contains(l.Project));

            var counts = columns.ToDictionary(c => c, c => 0);
            foreach (var project in projects)
            {
                var tasks = columns.ToDictionary(c => c, c => workspace.Column(project, c)
                    .Where(t => tag == null || t.Tags.Contains(tag)).ToList());
                foreach (var column in columns) counts[column] += tasks[column].Count;

                // An empty row is useful for a project, but not for a filter or a list of what's in progress.
                var composingHere = isComposing && composeProject == project;
                var isEmpty = tasks.Values.All(t => t.Count == 0);
                if (withHeaders && isEmpty && !composingHere
                    && (project == null || tag != null || columns.Length == 1)) continue;

                var alwaysOpen = !withHeaders || project == null || tag != null || columns.Length == 1 || composingHere;
                var lane = FindLane(project, withHeaders);
                UpdateLane(lane, tasks, alwaysOpen);
                lanes.Add(lane);
            }
            Update(panel, lanes.Select(l => l.Root));

            isRebuilding = false;
            if (composerHadFocus && isComposing) composer.Focus();
            else if (focused != null && FocusedTask != focused) Focus(focused);
            return counts;
        }

        public bool IsEmpty { get { return lanes.Count == 0; } }

        private Lane FindLane(Project project, bool withHeader)
        {
            var lane = knownLanes.FirstOrDefault(l => l.Project == project && l.HasHeader == withHeader && l.Columns.SequenceEqual(columns));
            if (lane != null) return lane;

            lane = new Lane { Project = project, HasHeader = withHeader, Columns = columns };
            lane.Grid.Margin = new Thickness(-10, 0, -10, withHeader ? 14 : 0);
            foreach (var column in columns)
            {
                lane.Cells[column] = new StackPanel { Margin = new Thickness(10, 0, 10, 0), MinHeight = 12 };
                lane.Grid.Children.Add(lane.Cells[column]);
            }
            knownLanes.Add(lane);
            return lane;
        }

        private void UpdateLane(Lane lane, Dictionary<Status, List<TaskItem>> tasks, bool alwaysOpen)
        {
            lane.IsOpen = alwaysOpen || !lane.Project.Collapsed;
            var parts = new List<UIElement>();
            if (lane.HasHeader) parts.Add(LaneHeader(lane, tasks, alwaysOpen));
            if (lane.IsOpen) parts.Add(lane.Grid);
            Update(lane.Root, parts);
            if (!lane.IsOpen) return;

            var oldTiles = lane.Tiles;
            lane.Tiles = new Dictionary<TaskItem, Tile>();
            foreach (var column in columns)
            {
                var content = new List<UIElement>();
                foreach (var task in tasks[column])
                {
                    Tile tile;
                    var card = new Card(task);
                    if (!oldTiles.TryGetValue(task, out tile) || !card.LooksLike((Card)tile.DataContext)) tile = CardTile(task, card);
                    lane.Tiles[task] = tile;
                    content.Add(tile);
                }
                var end = CellEnd(lane, column, content.Count == 0);
                if (end != null) content.Add(end);
                Update(lane.Cells[column], content);
            }
        }

        /// <summary>Makes a panel hold exactly these elements, without touching the ones already in place.</summary>
        private static void Update(Panel parent, IEnumerable<UIElement> elements)
        {
            var wanted = elements.ToList();
            var keep = new HashSet<UIElement>(wanted);
            for (var i = parent.Children.Count - 1; i >= 0; i--)
                if (!keep.Contains(parent.Children[i])) parent.Children.RemoveAt(i);

            for (var i = 0; i < wanted.Count; i++)
            {
                if (i < parent.Children.Count && parent.Children[i] == wanted[i]) continue;
                var oldParent = VisualTreeHelper.GetParent(wanted[i]) as Panel;
                if (oldParent != null) oldParent.Children.Remove(wanted[i]);
                parent.Children.Insert(i, wanted[i]);
            }
        }

        private UIElement CellEnd(Lane lane, Status column, bool isEmpty)
        {
            if (isComposing && composeProject == lane.Project && composeStatus == column) return composer;
            if (lane.HasHeader) return null;
            if (column == Status.Done) return isEmpty ? Ui.Text("Nothing finished this week", "Muted") : null;

            var add = new Tile { Content = "+  Add task" }.Styled("AddTile").Named("Add task to " + Ui.NameOf(column));
            add.Click += () => Compose(lane.Project, column);
            return add;
        }

        private FrameworkElement LaneHeader(Lane lane, Dictionary<Status, List<TaskItem>> tasks, bool alwaysOpen)
        {
            var project = lane.Project;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 32, Background = Brushes.Transparent };
            if (alwaysOpen) row.Children.Add(new Border { Width = columns.Length == 1 ? 2 : 22 });
            else
                row.Children.Add(Ui.Button(lane.IsOpen ? "\uE70D" : "\uE76C", "Chevron",
                    (lane.IsOpen ? "Collapse " : "Expand ") + project.Name,
                    () => workspace.SetCollapsed(project, !project.Collapsed)));

            row.Children.Add(Ui.Dot(project, 9));
            row.Children.Add(Ui.Button(Ui.NameOf(project), "LaneName", "Open " + Ui.NameOf(project), () => OpenProject(project)));

            var summary = lane.IsOpen
                ? columns.Length == 1 ? "" : tasks.Where(t => t.Key != Status.Done).Sum(t => t.Value.Count) + " open"
                : string.Join("   ", columns.Select(c => tasks[c].Count + " " + Ui.NameOf(c).ToLowerInvariant()));
            row.Children.Add(Ui.Text(summary, "Muted"));

            var add = Ui.Button("\uE710", "HoverIcon", "Add task to " + Ui.NameOf(project), () => Compose(project, columns[0]));
            add.ToolTip = "Add task";
            row.Children.Add(add);
            if (project != null)
            {
                var menu = ProjectMenu(project);
                row.ContextMenu = menu;
                var more = Ui.Button("\uE712", "HoverIcon", "More for " + project.Name, () => menu.IsOpen = true);
                more.ToolTip = "More";
                row.Children.Add(more);
            }
            return row;
        }

        private Tile CardTile(TaskItem task, Card card)
        {
            var text = new StackPanel { Margin = new Thickness(0, 0, 28, 0) };
            text.Children.Add(new TextBlock { Text = card.Title, TextWrapping = TextWrapping.Wrap });
            if (card.IsDone) ((TextBlock)text.Children[0]).SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
            if (card.HasNotes || card.Tags != "")
            {
                var details = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
                if (card.HasNotes) details.Children.Add(Ui.Text("\uE8A4", "NotesSymbol"));
                if (card.Tags != "") details.Children.Add(Ui.Text(card.Tags, "SmallMuted"));
                text.Children.Add(details);
            }

            var content = new Grid();
            content.Children.Add(text);
            var tile = new Tile { DataContext = card, Content = content }.Styled("CardTile").Named(task.Title);

            // The check button appears on hover, so most cards never need one.
            Action addCheck = () =>
            {
                if (content.Children.Count > 1) return;
                var name = card.IsDone ? "Move back to To do" : "Mark as done";
                var check = Ui.Button(null, card.IsDone ? "CheckedButton" : "CheckButton", name, () =>
                    workspace.MoveTask(task, workspace.ProjectOf(task), card.IsDone ? Status.Todo : Status.Done, null));
                check.ToolTip = name;
                content.Children.Add(check);
            };
            if (card.IsDone) addCheck();
            else
            {
                tile.MouseEnter += (s, e) => addCheck();
                tile.MouseLeave += (s, e) => content.Children.RemoveAt(1);
            }
            tile.Click += () => OpenTask(task);
            tile.PreviewKeyDown += (s, e) => { if (tile.IsKeyboardFocused) e.Handled = OnCardKey(LaneOf(task), tile, task, e.Key, Keyboard.Modifiers); };
            tile.Drag = new DragActions
            {
                Layer = layer,
                Move = point => { dragPoint = point; scrollTimer.Start(); FindTarget(task); },
                Drop = () => DropOn(task),
                End = () => { scrollTimer.Stop(); layer.Children.Remove(marker); target = null; }
            };
            return tile;
        }

        private Lane LaneOf(TaskItem task)
        {
            return lanes.First(l => l.Project == workspace.ProjectOf(task));
        }

        // ---- New tasks ----

        public void Compose(Project project, Status status)
        {
            isComposing = true;
            composeProject = project;
            composeStatus = status;
            Redraw();
            composer.Focus();
            composer.BringIntoView();
        }

        /// <summary>Starts a new task in the row the user is working in.</summary>
        public void ComposeHere(Project project)
        {
            var lane = lanes.FirstOrDefault(l => columns.Any(c => l.Cards(c).Any(t => t.IsKeyboardFocused)));
            Compose(lane == null ? project : lane.Project, columns[0]);
        }

        private void StopComposing()
        {
            isComposing = false;
            composer.Clear();
            Redraw();
        }

        private void OnComposerKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) StopComposing();
            else if (e.Key == Key.Enter)
            {
                // Stay open, so that several tasks can be added in a row.
                var capture = workspace.Parse(composer.Text);
                if (capture.Title == "") return;
                composer.Clear();
                workspace.Add(capture, composeProject, composeStatus);
                composer.BringIntoView();
            }
            else return;
            e.Handled = true;
        }

        /// <summary>Raised when the board has to be drawn again without a change in the data.</summary>
        public Action Redraw;

        // ---- Keyboard ----

        private TaskItem FocusedTask
        {
            get
            {
                var tile = Keyboard.FocusedElement as Tile;
                var card = tile == null ? null : tile.DataContext as Card;
                return card == null ? null : card.Task;
            }
        }

        public void Focus(TaskItem task)
        {
            var tile = lanes.SelectMany(l => columns.SelectMany(l.Cards))
                .FirstOrDefault(t => ((Card)t.DataContext).Task == task);
            if (tile != null) tile.Focus();
        }

        private bool OnCardKey(Lane lane, Tile tile, TaskItem task, Key key, ModifierKeys modifiers)
        {
            var move = modifiers == ModifierKeys.Control;
            if (!move && modifiers != ModifierKeys.None) return false;

            var column = Array.IndexOf(columns, task.Status);
            switch (key)
            {
                case Key.Delete:
                    if (move) return false;
                    var cards = lane.Cards(task.Status);
                    var index = cards.IndexOf(tile);
                    var next = cards.ElementAtOrDefault(index + 1) ?? cards.ElementAtOrDefault(index - 1);
                    if (next != null) next.Focus();
                    DeleteTask(task);
                    return true;
                case Key.Up:
                case Key.Down:
                    var step = key == Key.Up ? -1 : 1;
                    if (move) MoveInCell(lane, tile, task, step);
                    else
                    {
                        var all = lanes.SelectMany(l => l.Cards(task.Status)).ToList();
                        FocusTile(all.ElementAtOrDefault(all.IndexOf(tile) + step));
                    }
                    return true;
                case Key.Left:
                case Key.Right:
                    var direction = key == Key.Left ? -1 : 1;
                    if (move)
                    {
                        if (columns.Length > 1 && column + direction >= 0 && column + direction < columns.Length)
                            workspace.MoveTask(task, lane.Project, columns[column + direction], null);
                        return true;
                    }
                    for (var c = column + direction; c >= 0 && c < columns.Length; c += direction)
                    {
                        var top = Top(tile);
                        var nearest = lanes.SelectMany(l => l.Cards(columns[c])).OrderBy(t => Math.Abs(Top(t) - top)).FirstOrDefault();
                        if (nearest == null) continue;
                        FocusTile(nearest);
                        break;
                    }
                    return true;
                default:
                    return false;
            }
        }

        private void MoveInCell(Lane lane, Tile tile, TaskItem task, int step)
        {
            if (task.Status == Status.Done) return; // Done is sorted by time.
            var tasks = lane.Cards(task.Status).Select(t => ((Card)t.DataContext).Task).ToList();
            var index = tasks.IndexOf(task) + step;
            if (index < 0 || index >= tasks.Count) return;
            workspace.MoveTask(task, lane.Project, task.Status, step < 0 ? tasks[index] : tasks.ElementAtOrDefault(index + 1));
        }

        private static void FocusTile(Tile tile)
        {
            if (tile != null) tile.Focus();
        }

        private double Top(FrameworkElement element)
        {
            return element.TranslatePoint(new Point(0, 0), panel).Y;
        }

        // ---- Dragging ----

        private Rect Bounds(FrameworkElement element)
        {
            return new Rect(element.TranslatePoint(new Point(0, 0), layer), element.RenderSize);
        }

        private void FindTarget(TaskItem dragged)
        {
            target = null;
            layer.Children.Remove(marker);

            var row = SidebarProjectAt(dragPoint);
            if (row != null)
            {
                target = new DropTarget { Project = row.DataContext as Project, Status = dragged.Status };
                ShowMarker(Bounds(row), true);
                return;
            }

            var view = Bounds(scroller);
            if (!view.Contains(dragPoint) || lanes.Count == 0) return;
            var lane = lanes.FirstOrDefault(l => dragPoint.Y < Bounds(l.Root).Bottom) ?? lanes[lanes.Count - 1];
            var area = Bounds(lane.Root);
            var index = (int)((dragPoint.X - area.Left) / (area.Width / columns.Length));
            var status = columns[Math.Max(0, Math.Min(columns.Length - 1, index))];
            target = new DropTarget { Project = lane.Project, Status = status };

            if (!lane.IsOpen)
            {
                ShowMarker(area, true);
                return;
            }

            // Done sorts itself, so the card always lands at the top there.
            var cell = Bounds(lane.Cells[status]);
            var y = cell.Top;
            if (status != Status.Done)
                foreach (var tile in lane.Cards(status))
                {
                    var bounds = Bounds(tile);
                    if (dragPoint.Y < bounds.Top + bounds.Height / 2)
                    {
                        var task = ((Card)tile.DataContext).Task;
                        // Above itself means "stay here", which is above whatever follows it.
                        target.Before = task == dragged ? After(lane, dragged) : task;
                        y = bounds.Top;
                        break;
                    }
                    y = bounds.Bottom + tile.Margin.Bottom;
                }
            y = Math.Max(view.Top + 2, Math.Min(view.Bottom - 2, y - 4));
            ShowMarker(new Rect(cell.Left, y - 1, cell.Width, 2), false);
        }

        private static TaskItem After(Lane lane, TaskItem task)
        {
            return lane.Cards(task.Status).Select(t => ((Card)t.DataContext).Task)
                .SkipWhile(t => t != task).Skip(1).FirstOrDefault();
        }

        private void ShowMarker(Rect bounds, bool outline)
        {
            marker.Width = bounds.Width;
            marker.Height = bounds.Height;
            marker.CornerRadius = new CornerRadius(outline ? 6 : 1);
            marker.BorderThickness = new Thickness(outline ? 1.5 : 1);
            Canvas.SetLeft(marker, bounds.Left);
            Canvas.SetTop(marker, bounds.Top);
            layer.Children.Add(marker);
        }

        private void DropOn(TaskItem task)
        {
            if (target == null) return;
            var sameCell = workspace.ProjectOf(task) == target.Project && task.Status == target.Status;
            if (sameCell && task.Status == Status.Done) return;
            workspace.MoveTask(task, target.Project, target.Status, target.Before);
        }

        private void ScrollWhileDragging()
        {
            var view = Bounds(scroller);
            if (dragPoint.X < view.Left) return;
            var over = dragPoint.Y < view.Top + ScrollEdge ? dragPoint.Y - view.Top - ScrollEdge
                : dragPoint.Y > view.Bottom - ScrollEdge ? dragPoint.Y - view.Bottom + ScrollEdge : 0;
            if (over == 0) return;
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + Math.Max(-16, Math.Min(16, over / 3)));
            var tile = Mouse.Captured as Tile;
            if (tile != null) tile.Drag.Move(dragPoint);
        }
    }
}
