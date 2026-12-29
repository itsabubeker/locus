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
    /// <summary>One column per status. Inside a column, the cards are grouped by project.</summary>
    sealed class Board
    {
        public static readonly Status[] AllColumns = { Status.Backlog, Status.Todo, Status.Doing, Status.Done };

        /// <summary>The space between columns. A multiple of 4 is a whole number of pixels at every usual scale, so no border gets cut off.</summary>
        public const double Gap = 8;

        private const double ScrollEdge = 48;
        private const double RailWidth = 40;
        private const double ThumbnailHeight = 40;
        private const int MaxThumbnails = 3;

        private readonly Workspace workspace;
        private readonly Grid panel;
        private readonly Canvas layer;
        private readonly ImageStore images;
        private readonly Dictionary<Status, Shelf> shelves = new Dictionary<Status, Shelf>();
        private readonly Border marker = new Border { IsHitTestVisible = false };
        private readonly DispatcherTimer scrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        private readonly TextBox composer = new TextBox().Styled("ComposerInput").Named("New task");

        /// <summary>The groups on screen, column by column and from top to bottom.</summary>
        private readonly List<Group> groups = new List<Group>();

        // Making cards is slow, so they are kept and only the differences are applied.
        private readonly List<Group> knownGroups = new List<Group>();
        private readonly Dictionary<TaskItem, Tile> tiles = new Dictionary<TaskItem, Tile>();
        private readonly List<Tile> newCards = new List<Tile>();

        private Status[] columns = AllColumns;
        private bool isEmpty;
        private bool isGrouped;
        private bool isComposing;
        private bool isRebuilding;
        private Project composeProject;
        private Status composeStatus;
        private Point dragPoint;
        private DropTarget target;

        public Action<TaskItem> OpenTask;
        public Action<TaskItem> DeleteTask;
        public Action<TaskItem> StartTimer;
        public Action StopTimer;
        public Func<TaskItem, bool> HasTimer;
        public Action<Project> OpenProject;
        public Action<Status> NewTask;
        public Func<Project, ContextMenu> ProjectMenu;

        /// <summary>The backlog is a narrow strip until it is opened. Cards can be dropped on it either way.</summary>
        public bool IsBacklogOpen;
        public Action ToggleBacklog;

        /// <summary>The sidebar row under a point, so that cards can be dropped on a project there.</summary>
        public Func<Point, Tile> SidebarProjectAt;

        /// <summary>The parts of one column that stay in place.</summary>
        private sealed class Shelf
        {
            public Border Frame;
            public TextBlock Count;
            public TextBlock RailCount; // The strip, and its count, are null for the columns that are always open.
            public Tile Rail;
            public FrameworkElement Layout;
            public ScrollViewer Scroller;
            public StackPanel Content;
        }

        /// <summary>The cards of one project in one column.</summary>
        private sealed class Group
        {
            public Project Project;
            public Status Status;
            public bool IsOpen;
            public FrameworkElement Header; // Null when the board shows a single project.
            public readonly StackPanel Root = new StackPanel();
            public readonly StackPanel Cell = new StackPanel();

            public List<Tile> Cards
            {
                get
                {
                    return IsOpen ? Cell.Children.OfType<Tile>().Where(t => t.DataContext is Card).ToList() : new List<Tile>();
                }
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
            public string Tags { get; private set; } // Joined, to compare them easily.
            public string Notes { get; private set; } // The first line.
            public string Created { get; private set; }
            public Priority Priority { get; private set; }
            public string Steps { get; private set; } // For example "2/5", or empty.
            public string Images { get; private set; }
            public bool HasTimer { get; private set; }
            public bool IsDone { get { return Status == Status.Done; } }
            private Status Status { get; set; }
            private string ProjectId { get; set; } // Decides the colour.

            public Card(TaskItem task, bool hasTimer)
            {
                HasTimer = hasTimer;
                Task = task;
                Title = task.Title;
                Tags = string.Join(" ", task.Tags);
                Notes = (task.Notes ?? "").Trim().Split('\r', '\n')[0];
                Created = Ui.ShortDate(task.CreatedAt);
                Priority = task.Priority;
                Steps = task.Steps == null ? "" : task.Steps.Count(s => s.IsDone) + "/" + task.Steps.Count;
                Images = task.Images == null ? "" : string.Join(" ", task.Images);
                Status = task.Status;
                ProjectId = task.ProjectId;
            }

            public bool LooksLike(Card other)
            {
                return Title == other.Title && Tags == other.Tags && Notes == other.Notes
                    && Priority == other.Priority && Steps == other.Steps && Images == other.Images
                    && HasTimer == other.HasTimer && Created == other.Created && Status == other.Status && ProjectId == other.ProjectId;
            }
        }

        public Board(Workspace workspace, Grid panel, Canvas layer, ImageStore images)
        {
            this.workspace = workspace;
            this.panel = panel;
            this.layer = layer;
            this.images = images;
            foreach (var status in AllColumns)
            {
                shelves[status] = NewShelf(status);
                Grid.SetColumn(shelves[status].Frame, panel.ColumnDefinitions.Count);
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                panel.Children.Add(shelves[status].Frame);
            }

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

        /// <summary>Brings the columns up to date. Keeps the focused card and a half-typed new task.</summary>
        public Dictionary<Status, int> Show(IEnumerable<Project> projects, Status[] shownColumns, bool groupByProject, string tag)
        {
            var focused = FocusedTask;
            var composerHadFocus = composer.IsKeyboardFocused;
            isRebuilding = true;
            newCards.Clear();

            columns = shownColumns;
            isGrouped = groupByProject;
            groups.Clear();
            knownGroups.RemoveAll(g => g.Project != null && !workspace.Document.Projects.Contains(g.Project));
            var tasksLeft = new HashSet<TaskItem>(workspace.Document.Tasks);
            foreach (var task in tiles.Keys.Where(t => !tasksLeft.Contains(t)).ToList()) tiles.Remove(task);

            var shownProjects = projects.ToList();
            var counts = new Dictionary<Status, int>();
            ShowShelves();
            foreach (var column in columns)
            {
                counts[column] = 0;
                if (IsRail(column))
                {
                    counts[column] = shownProjects.Sum(p => TasksIn(p, column, tag).Count);
                    shelves[column].RailCount.Text = counts[column].ToString();
                    shelves[column].RailCount.Visibility = Ui.ShowIf(counts[column] > 0);
                    continue;
                }
                var content = new List<UIElement>();
                foreach (var project in shownProjects)
                {
                    var tasks = TasksIn(project, column, tag);
                    counts[column] += tasks.Count;
                    if (isGrouped && tasks.Count == 0 && !IsComposingIn(project, column)) continue;

                    var group = FindGroup(project, column);
                    var alwaysOpen = !isGrouped || project == null || tag != null || columns.Length == 1 || IsComposingIn(project, column);
                    group.IsOpen = alwaysOpen || !project.Collapsed;
                    UpdateGroup(group, tasks, !alwaysOpen);
                    groups.Add(group);
                    content.Add(group.Root);
                }
                if (content.Count == 0) content.Add(EmptyNote(column));
                Update(shelves[column].Content, content);
                shelves[column].Count.Text = counts[column].ToString();
            }
            isEmpty = groups.Count == 0 && counts.Values.Sum() == 0;
            if (newCards.Count == 1) newCards[0].Appear(); // Just added or moved here, not a whole new view.

            isRebuilding = false;
            if (composerHadFocus && isComposing) composer.Focus();
            else if (focused != null) Focus(focused); // Its card may be a new one now.
            return counts;
        }

        public bool IsEmpty { get { return isEmpty; } }

        private bool IsRail(Status column) { return column == Status.Backlog && !IsBacklogOpen; }

        private List<TaskItem> TasksIn(Project project, Status column, string tag)
        {
            return workspace.Column(project, column).Where(t => tag == null || t.Tags.Contains(tag)).ToList();
        }

        private void ShowShelves()
        {
            foreach (var shelf in shelves)
            {
                var isShown = columns.Contains(shelf.Key);
                var isRail = IsRail(shelf.Key);
                shelf.Value.Frame.Visibility = Ui.ShowIf(isShown);
                shelf.Value.Layout.Visibility = Ui.ShowIf(!isRail);
                if (shelf.Value.Rail != null) shelf.Value.Rail.Visibility = Ui.ShowIf(isRail);
                panel.ColumnDefinitions[Grid.GetColumn(shelf.Value.Frame)].Width =
                    !isShown ? new GridLength(0) : isRail ? new GridLength(RailWidth + Gap) : new GridLength(1, GridUnitType.Star);
            }
        }

        /// <summary>Starts a new view: back to the top, with a short animation.</summary>
        public void Appear()
        {
            foreach (var column in columns)
            {
                shelves[column].Scroller.ScrollToTop();
                shelves[column].Content.Appear();
            }
        }

        private Shelf NewShelf(Status status)
        {
            var head = new DockPanel { Height = 40, Margin = new Thickness(20, 0, 7, 0), };
            head.Children.Add(new StatusIcon(status) { VerticalAlignment = VerticalAlignment.Center });
            var name = Ui.Text(Ui.NameOf(status), "ColumnTitle");
            name.Margin = new Thickness(8, 0, 8, 1); // Lines the name up with the titles on the cards.
            head.Children.Add(name);
            var count = Ui.Text("", "Muted");
            head.Children.Add(count);
            // One line high: in a narrow column, a button that doesn't fit wraps out of sight.
            var buttons = new WrapPanel { Height = 28, HorizontalAlignment = HorizontalAlignment.Right, ClipToBounds = true };
            if (status == Status.Backlog)
            {
                var hide = Ui.Button(Ui.Icon("ChevronLeft"), "Icon", "Hide backlog", () => ToggleBacklog());
                hide.ToolTip = "Hide (Ctrl+B)";
                buttons.Children.Add(hide);
            }
            if (status != Status.Done)
            {
                var add = Ui.Button(Ui.Icon("Plus"), "Icon", "Add task to " + Ui.NameOf(status), () => NewTask(status));
                add.ToolTip = "Add task";
                buttons.Children.Add(add);
            }
            head.Children.Add(buttons);

            var top = new Border { Child = head }.Styled("ShelfHeadPanel");
            DockPanel.SetDock(top, Dock.Top);
            // Always leaves room for the scroll bar, so that cards don't change width.
            var content = new StackPanel { Margin = new Thickness(8, 8, 0, 4) };
            content.SetResourceReference(Panel.BackgroundProperty, "ShelfFill"); // For sharp text. See MainWindow.xaml.
            RenderOptions.SetClearTypeHint(content, ClearTypeHint.Enabled);
            var scroller = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, Focusable = false };
            var layout = new DockPanel();
            layout.Children.Add(top);
            layout.Children.Add(new Border { Child = scroller }.Styled("ShelfBodyPanel"));
            var parts = new Grid();
            parts.Children.Add(layout);
            var shelf = new Shelf
            {
                Frame = new Border { Child = parts, Margin = new Thickness(Gap / 2, 0, Gap / 2, 0) }.Styled("ShelfPanel"),
                Layout = layout, Count = count, Scroller = scroller, Content = content
            };
            if (status == Status.Backlog)
            {
                shelf.RailCount = Ui.Text("", "Muted");
                shelf.Rail = NewRail(shelf.RailCount);
                parts.Children.Add(shelf.Rail);
            }
            return shelf;
        }

        /// <summary>What shows of the backlog while it is closed.</summary>
        private Tile NewRail(TextBlock count)
        {
            var content = new StackPanel();
            content.Children.Add(new StatusIcon(Status.Backlog) { HorizontalAlignment = HorizontalAlignment.Center });
            count.HorizontalAlignment = HorizontalAlignment.Center;
            count.Margin = new Thickness(0, 10, 0, 0);
            content.Children.Add(count);
            var name = Ui.Text(Ui.NameOf(Status.Backlog), "Muted");
            name.TextWrapping = TextWrapping.NoWrap;
            name.LayoutTransform = new RotateTransform(90);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.Margin = new Thickness(0, 10, 0, 0);
            content.Children.Add(name);
            var rail = new Tile { Content = content, ToolTip = "Open the backlog (Ctrl+B), or drop unclear tasks here" }
                .Styled("RailTile").Named("Open backlog");
            rail.Click += () => ToggleBacklog();
            return rail;
        }

        private static UIElement EmptyNote(Status column)
        {
            var text = column == Status.Backlog ? "Unclear ideas can wait here" : column == Status.Todo ? "Nothing to do" : column == Status.Doing ? "Nothing in progress" : "Nothing finished this week";
            return new Border { Padding = new Thickness(12, 8, 8, 8), Child = Ui.Text(text, "Muted") };
        }

        private bool IsComposingIn(Project project, Status column)
        {
            return isComposing && composeProject == project && composeStatus == column;
        }

        private Group FindGroup(Project project, Status column)
        {
            var group = knownGroups.FirstOrDefault(g => g.Project == project && g.Status == column);
            if (group == null) knownGroups.Add(group = new Group { Project = project, Status = column });
            return group;
        }

        private void UpdateGroup(Group group, List<TaskItem> tasks, bool canCollapse)
        {
            group.Header = isGrouped ? GroupHeader(group, tasks.Count, canCollapse) : null;
            group.Root.Margin = new Thickness(0, 0, 0, isGrouped ? 4 : 0);
            var parts = new List<UIElement>();
            if (group.Header != null) parts.Add(group.Header);
            if (group.IsOpen) parts.Add(group.Cell);
            Update(group.Root, parts);
            if (!group.IsOpen) return;

            var content = new List<UIElement>();
            foreach (var task in tasks)
            {
                Tile tile;
                var card = new Card(task, HasTimer(task));
                if (!tiles.TryGetValue(task, out tile) || !card.LooksLike((Card)tile.DataContext))
                {
                    var isFinished = card.IsDone && tile != null && !((Card)tile.DataContext).IsDone;
                    StatusIcon check;
                    tiles[task] = tile = CardTile(task, card, out check);
                    newCards.Add(tile);
                    if (isFinished) check.Celebrate();
                }
                content.Add(tile);
            }
            if (IsComposingIn(group.Project, group.Status)) content.Add(composer);
            else if (!isGrouped && group.Status != Status.Done) content.Add(AddTile(group));
            else if (content.Count == 0) content.Add(EmptyNote(group.Status));
            Update(group.Cell, content);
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

        private Tile AddTile(Group group)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(Ui.Symbol("Plus"));
            content.Children.Add(Ui.Text("Add task", "Muted"));
            var add = new Tile { Content = content }.Styled("AddTile").Named("Add task to " + Ui.NameOf(group.Status));
            add.Click += () => Compose(group.Project, group.Status);
            return add;
        }

        private FrameworkElement GroupHeader(Group group, int taskCount, bool canCollapse)
        {
            var project = group.Project;
            var row = new DockPanel { Height = 28, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 4) };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal }.Styled("HoverButtons");
            DockPanel.SetDock(buttons, Dock.Right);
            if (group.Status != Status.Done)
            {
                var add = Ui.Button(Ui.Icon("Plus"), "Icon", "Add task to " + Ui.NameOf(project), () => Compose(project, group.Status));
                add.ToolTip = "Add task";
                buttons.Children.Add(add);
            }
            if (project != null)
            {
                var menu = ProjectMenu(project);
                row.ContextMenu = menu;
                var more = Ui.Button(Ui.Icon("More"), "Icon", "More for " + project.Name, () => menu.IsOpen = true);
                more.ToolTip = "More";
                buttons.Children.Add(more);
                if (canCollapse)
                {
                    var fold = Ui.Button(Ui.Icon(group.IsOpen ? "ChevronUp" : "ChevronDown"), "Icon",
                        (group.IsOpen ? "Collapse " : "Expand ") + project.Name, () => workspace.SetCollapsed(project, !project.Collapsed));
                    fold.ToolTip = group.IsOpen ? "Collapse in every column" : "Expand in every column";
                    if (group.IsOpen) buttons.Children.Add(fold);
                    else
                    {
                        // Always visible on a collapsed project, as a sign that there is more.
                        DockPanel.SetDock(fold, Dock.Right);
                        row.Children.Add(fold);
                    }
                }
            }
            row.Children.Add(buttons);

            var title = new DockPanel();
            title.Children.Add(Ui.Dot(project));
            var count = Ui.Text(taskCount.ToString(), "Muted");
            DockPanel.SetDock(count, Dock.Right);
            title.Children.Add(count);
            var name = Ui.Text(Ui.NameOf(project), "Title");
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.Margin = new Thickness(8, 0, 8, 1);
            title.Children.Add(name);
            var open = new Tile { Content = title, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }
                .Styled("GroupNameTile").Named("Open " + Ui.NameOf(project));
            open.Click += () => OpenProject(project);
            row.Children.Add(open);
            return row;
        }

        private Tile CardTile(TaskItem task, Card card, out StatusIcon check)
        {
            var color = Ui.ColorOf(workspace.ProjectOf(task));
            var text = new StackPanel { Margin = new Thickness(24, -1, 26, 0) };
            text.Children.Add(Ui.Text(card.Title, card.IsDone ? "DoneTitle" : "CardTitle"));
            if (card.Notes != "") text.Children.Add(Ui.Text(card.Notes, "NotesLine"));
            if (task.Images != null) text.Children.Add(Thumbnails(task));

            check = new StatusIcon(task.Status, task.Status == Status.Todo || task.Status == Status.Backlog ? Palette.Solid(color) : null)
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = card.IsDone ? "Move back to To do" : "Mark as done",
                Click = () => workspace.MoveTask(task, workspace.ProjectOf(task), card.IsDone ? Status.Todo : Status.Done, null)
            };
            var tile = new Tile { DataContext = card, BorderBrush = Palette.Solid(color) }.Styled("CardTile").Named(task.Title);
            Button more = null;
            more = Ui.Button(Ui.Icon("More"), "Icon", "Options for " + task.Title, () => OpenMenu(tile, task, more));
            more.ToolTip = "Options";
            more.Focusable = false; // The card has the focus. The menu key opens the same menu.
            more.HorizontalAlignment = HorizontalAlignment.Right;
            more.VerticalAlignment = VerticalAlignment.Top;
            more.Margin = new Thickness(0, -6, 0, -6);

            var head = new Grid { Margin = new Thickness(11, 9, 6, 9) };
            head.Children.Add(text);
            head.Children.Add(check);
            head.Children.Add(more);

            var details = new WrapPanel();
            if (card.Priority != Priority.None)
            {
                var flag = Ui.Flag(card.Priority);
                flag.Margin = new Thickness(0, 0, 7, 0);
                details.Children.Add(flag);
            }
            if (card.HasTimer)
            {
                var clock = Ui.Symbol("Clock").Named("Timer is running");
                clock.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
                clock.ToolTip = "The timer is running. Ctrl+T stops it.";
                details.Children.Add(clock);
            }
            var created = Ui.Text(card.Created, "SmallMuted");
            created.Margin = new Thickness(0, 4, 9, 4); // As high as a tag, so that every footer is.
            created.ToolTip = "Created " + task.CreatedAt.ToLocalTime().ToString("f");
            details.Children.Add(created);
            if (card.Steps != "") details.Children.Add(StepCount(task, card));
            foreach (var tag in task.Tags) details.Children.Add(Ui.TagPill(tag));

            var content = new StackPanel();
            content.Children.Add(head);
            content.Children.Add(new Border { Child = details }.Styled("CardFootPanel"));
            tile.Content = content;

            tile.Click += () => OpenTask(task);
            tile.ContextMenuOpening += (s, e) =>
            {
                e.Handled = true;
                OpenMenu(tile, task, e.CursorLeft < 0 ? more : null); // Negative when it was opened with the keyboard.
            };
            tile.PreviewKeyDown += (s, e) => { if (tile.IsKeyboardFocused) e.Handled = OnCardKey(GroupOf(task), tile, task, e.Key, Keyboard.Modifiers); };
            tile.Drag = new DragActions
            {
                Layer = layer,
                Move = point => { dragPoint = point; scrollTimer.Start(); FindTarget(task); },
                Drop = () => DropOn(task),
                End = () => { scrollTimer.Stop(); layer.Children.Remove(marker); target = null; }
            };
            return tile;
        }

        private static FrameworkElement StepCount(TaskItem task, Card card)
        {
            var count = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 9, 0), Background = Brushes.Transparent };
            var symbol = Ui.Symbol("Steps");
            symbol.Margin = new Thickness(0, 0, 4, 0);
            if (task.Steps.All(s => s.IsDone)) symbol.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
            count.Children.Add(symbol);
            count.Children.Add(Ui.Text(card.Steps, "SmallMuted"));
            count.ToolTip = string.Join("\n", task.Steps.Select(s => (s.IsDone ? "\u2713  " : "\u2013  ") + s.Text));
            return count;
        }

        private FrameworkElement Thumbnails(TaskItem task)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
            foreach (var name in task.Images.Take(MaxThumbnails))
                row.Children.Add(Ui.Thumbnail(images.Thumbnail(name, ThumbnailHeight), 52, ThumbnailHeight));
            if (task.Images.Count > MaxThumbnails) row.Children.Add(Ui.Text("+" + (task.Images.Count - MaxThumbnails), "SmallMuted"));
            return row;
        }

        /// <summary>Opens the options of a card below a button, or at the pointer when there is none.</summary>
        private void OpenMenu(Tile tile, TaskItem task, Button button)
        {
            tile.Focus();
            var menu = new ContextMenu();
            menu.AddItem("Edit", () => OpenTask(task), "Enter");
            if (HasTimer(task)) menu.AddItem("Stop timer", StopTimer, "Ctrl+T");
            else menu.AddItem("Start timer", () => StartTimer(task), "Ctrl+T");
            foreach (var status in AllColumns.Where(s => s != task.Status))
            {
                var next = status;
                menu.AddItem("Move to " + Ui.NameOf(next), () => workspace.MoveTask(task, workspace.ProjectOf(task), next, null));
            }
            foreach (var priority in new[] { Priority.Urgent, Priority.High, Priority.None }.Where(p => p != task.Priority))
            {
                var next = priority;
                menu.AddItem(next == Priority.None ? "Remove priority" : "Mark as " + (next == Priority.High ? "high priority" : "urgent"),
                    () => workspace.SetPriority(task, next));
            }
            menu.AddItem("Delete", () => DeleteTask(task), "Del");
            if (button != null)
            {
                menu.PlacementTarget = button;
                menu.Placement = PlacementMode.Bottom;
            }
            menu.IsOpen = true;
        }

        private Group GroupOf(TaskItem task) { return FindGroup(workspace.ProjectOf(task), task.Status); }

        private IEnumerable<Tile> CardsIn(Status column)
        {
            return groups.Where(g => g.Status == column).SelectMany(g => g.Cards);
        }

        // ---- New tasks ----

        public void Compose(Project project, Status status)
        {
            isComposing = true;
            composeProject = project;
            composeStatus = status;
            Redraw();
            composer.Tag = isGrouped && project == null ? "Task name  @project  #tag  !" : "Task name  #tag  !";
            composer.Focus();
            composer.BringIntoView();
        }

        /// <summary>Starts a new task in the project the user is working in.</summary>
        public void ComposeHere(Project project, Status status)
        {
            var focused = FocusedTask;
            Compose(focused == null ? project : workspace.ProjectOf(focused), columns.Contains(status) ? status : columns[0]);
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

        /// <summary>The task of the selected card, or null.</summary>
        public TaskItem FocusedTask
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
            var tile = groups.SelectMany(g => g.Cards).FirstOrDefault(t => ((Card)t.DataContext).Task == task);
            if (tile != null) tile.Focus();
        }

        private bool OnCardKey(Group group, Tile tile, TaskItem task, Key key, ModifierKeys modifiers)
        {
            var move = modifiers == ModifierKeys.Control;
            if (!move && modifiers != ModifierKeys.None) return false;

            var column = Array.IndexOf(columns, task.Status);
            switch (key)
            {
                case Key.Delete:
                    if (move) return false;
                    FocusNeighbour(group, tile);
                    DeleteTask(task);
                    return true;
                case Key.V:
                    var pasted = move ? images.PasteFromClipboard() : null;
                    if (pasted == null) return false;
                    if (pasted.Count > 0) workspace.AddImages(task, pasted);
                    return true;
                case Key.Up:
                case Key.Down:
                    var step = key == Key.Up ? -1 : 1;
                    if (move) MoveInGroup(group, task, step);
                    else
                    {
                        var all = CardsIn(task.Status).ToList();
                        FocusTile(all.ElementAtOrDefault(all.IndexOf(tile) + step));
                    }
                    return true;
                case Key.Left:
                case Key.Right:
                    var direction = key == Key.Left ? -1 : 1;
                    if (move)
                    {
                        if (columns.Length == 1 || column + direction < 0 || column + direction >= columns.Length) return true;
                        if (IsRail(columns[column + direction])) FocusNeighbour(group, tile); // The card itself disappears.
                        workspace.MoveTask(task, group.Project, columns[column + direction], null);
                        return true;
                    }
                    for (var c = column + direction; c >= 0 && c < columns.Length; c += direction)
                    {
                        var top = Bounds(tile).Top;
                        var nearest = CardsIn(columns[c]).OrderBy(t => Math.Abs(Bounds(t).Top - top)).FirstOrDefault();
                        if (nearest == null) continue;
                        FocusTile(nearest);
                        break;
                    }
                    return true;
                default:
                    return false;
            }
        }

        private void MoveInGroup(Group group, TaskItem task, int step)
        {
            if (task.Status == Status.Done) return; // Done is sorted by time.
            var tasks = group.Cards.Select(t => ((Card)t.DataContext).Task).ToList();
            var index = tasks.IndexOf(task) + step;
            if (index < 0 || index >= tasks.Count) return;
            workspace.MoveTask(task, group.Project, task.Status, step < 0 ? tasks[index] : tasks.ElementAtOrDefault(index + 1));
        }

        private static void FocusNeighbour(Group group, Tile tile)
        {
            var cards = group.Cards;
            var index = cards.IndexOf(tile);
            FocusTile(cards.ElementAtOrDefault(index + 1) ?? cards.ElementAtOrDefault(index - 1));
        }

        private static void FocusTile(Tile tile)
        {
            if (tile != null) tile.Focus();
        }

        // ---- Dragging ----

        private Rect Bounds(FrameworkElement element)
        {
            return new Rect(element.TranslatePoint(new Point(0, 0), layer), element.RenderSize);
        }

        private Status? ColumnAt(Point point)
        {
            if (!Bounds(panel).Contains(point)) return null;
            return columns.Cast<Status?>().FirstOrDefault(c => point.X < Bounds(shelves[c.Value].Frame).Right + Gap / 2) ?? columns.Last();
        }

        /// <summary>
        /// A card keeps its project in every column, whatever it is dropped next to. Only the name of another project moves it there.
        /// </summary>
        private void FindTarget(TaskItem dragged)
        {
            target = null;
            layer.Children.Remove(marker);

            var row = SidebarProjectAt(dragPoint);
            if (row != null)
            {
                target = new DropTarget { Project = row.DataContext as Project, Status = dragged.Status };
                ShowMarker(Bounds(row), 5);
                return;
            }

            var column = ColumnAt(dragPoint);
            if (column == null) return;
            var status = column.Value;
            var project = workspace.ProjectOf(dragged);
            var view = Bounds(shelves[status].Scroller);

            var named = !view.Contains(dragPoint) ? null
                : groups.FirstOrDefault(g => g.Status == status && g.Header != null && Bounds(g.Header).Contains(dragPoint));
            if (named != null && named.Project != project)
            {
                target = new DropTarget { Project = named.Project, Status = status };
                ShowMarker(Bounds(named.Header), 5);
                return;
            }

            target = new DropTarget { Project = project, Status = status };
            var group = groups.FirstOrDefault(g => g.Status == status && g.Project == project);
            if (group == null || !group.IsOpen)
            {
                ShowMarker(Bounds(shelves[status].Frame), 8);
                return;
            }

            // Done sorts itself, so the card always lands at the top there.
            var cell = Bounds(group.Cell);
            var y = cell.Top;
            if (status != Status.Done)
                foreach (var tile in group.Cards)
                {
                    var bounds = Bounds(tile);
                    if (dragPoint.Y < bounds.Top + bounds.Height / 2)
                    {
                        var task = ((Card)tile.DataContext).Task;
                        // Above itself means "stay here", which is above whatever follows it.
                        target.Before = task == dragged ? After(group, dragged) : task;
                        y = bounds.Top;
                        break;
                    }
                    y = bounds.Bottom + tile.Margin.Bottom;
                }
            y = Math.Max(view.Top + 2, Math.Min(view.Bottom - 2, y - 3));
            ShowMarker(new Rect(cell.Left, y - 1, cell.Width, 2), 1);
        }

        private static TaskItem After(Group group, TaskItem task)
        {
            return group.Cards.Select(t => ((Card)t.DataContext).Task).SkipWhile(t => t != task).Skip(1).FirstOrDefault();
        }

        /// <summary>Draws a line between cards, or an outline around something larger.</summary>
        private void ShowMarker(Rect bounds, double radius)
        {
            marker.Width = bounds.Width;
            marker.Height = bounds.Height;
            marker.CornerRadius = new CornerRadius(radius);
            marker.BorderThickness = new Thickness(bounds.Height > 2 ? 1.5 : 1);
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
            var column = ColumnAt(dragPoint);
            if (column == null) return;
            var scroller = shelves[column.Value].Scroller;
            var view = Bounds(scroller);
            var over = dragPoint.Y < view.Top + ScrollEdge ? dragPoint.Y - view.Top - ScrollEdge
                : dragPoint.Y > view.Bottom - ScrollEdge ? dragPoint.Y - view.Bottom + ScrollEdge : 0;
            if (over == 0) return;
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + Math.Max(-16, Math.Min(16, over / 3)));
            var tile = Mouse.Captured as Tile;
            if (tile != null) tile.Drag.Move(dragPoint);
        }
    }
}
