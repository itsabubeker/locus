using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Locus.Core;

namespace Locus.App
{
    /// <summary>The main window: sidebar, heading, shortcuts and undo around the <see cref="Board"/>.</summary>
    sealed class MainWindow
    {
        private enum View { AllProjects, DoingNow, Overview, History, Countdown, OneProject }

        private readonly Workspace workspace;
        private readonly Window window;
        private readonly Board board;
        private readonly TaskEditor editor;
        private readonly JumpBox jumpBox;
        private readonly SettingsPanel settings;
        private readonly ProjectPanel projectPanel;
        private readonly Overview overview;
        private readonly History history;
        private readonly EntryEditor entryEditor;
        private readonly Tracker tracker;
        private readonly AlarmClock alarmClock;
        private readonly CountdownPage countdown;
        private readonly Preferences preferences;
        private readonly StackPanel sidebar;
        private readonly Canvas dragLayer;
        private readonly Border dropLine = new Border { Height = 2, CornerRadius = new CornerRadius(1), IsHitTestVisible = false };
        private readonly List<Tile> rows = new List<Tile>();
        private readonly DispatcherTimer toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };

        private View view;
        private Project project; // Null means "No project" when one project is shown.
        private string tag;
        private Action undo;

        // The name box in the sidebar, for a new project (naming is null) or a rename.
        private readonly TextBox nameInput = new TextBox { Tag = "Project name" }.Styled("SidebarInput").Named("Project name");
        private readonly TextBlock nameError = Ui.Text("", "ErrorText");
        private bool isNaming;
        private Project naming;
        private bool isRebuilding;
        private TextBlock clock; // Next to "History" in the sidebar, while the timer runs.
        private TextBlock timeLeft; // Next to "Countdown", while it is on.
        private Project dropBefore;
        private string pictureVersion = "";

        public Window Window { get { return window; } }

        public MainWindow(Workspace workspace, Preferences preferences, ImageStore images, Tracker tracker, AlarmClock alarmClock)
        {
            this.alarmClock = alarmClock;
            this.tracker = tracker;
            this.preferences = preferences;
            this.workspace = workspace;
            window = (Window)Program.LoadXaml("MainWindow.xaml");
            sidebar = Find<StackPanel>("SidebarItems");
            dragLayer = Find<Canvas>("DragLayer");
            dropLine.SetResourceReference(Border.BackgroundProperty, "Accent");
            AddCaptionButtons();

            board = new Board(workspace, Find<Grid>("Columns"), dragLayer, images)
            {
                OpenTask = OpenTask,
                DeleteTask = DeleteTask,
                StartTimer = tracker.Start,
                StopTimer = tracker.Stop,
                HasTimer = tracker.IsRunningOn,
                OpenProject = p => Show(View.OneProject, p),
                NewTask = NewTask,
                ProjectMenu = ProjectMenu,
                SidebarProjectAt = SidebarProjectAt,
                IsBacklogOpen = preferences.BacklogOpen,
                ToggleBacklog = ToggleBacklog,
                Redraw = Refresh
            };
            editor = new TaskEditor(workspace, images, window, CloseOverlay, DeleteTask);
            projectPanel = new ProjectPanel(workspace, window, CloseOverlay);
            overview = new Overview(workspace, tracker, window)
            {
                OpenProject = p => Show(View.OneProject, p),
                OpenTask = OpenTask,
                OpenHistory = () => Show(View.History),
                ProjectMenu = ProjectMenu
            };
            history = new History(tracker, window) { OpenEntry = OpenEntry, DeleteEntry = DeleteEntry };
            countdown = new CountdownPage(alarmClock, preferences, window);
            entryEditor = new EntryEditor(workspace, tracker, window, CloseOverlay, DeleteEntry);
            jumpBox = new JumpBox(workspace, window, CloseOverlay)
            {
                OpenProject = p => Show(View.OneProject, p),
                OpenTask = OpenTask
            };

            settings = new SettingsPanel(preferences, window, CloseOverlay);

            Find<Button>("SettingsButton").Click += (s, e) => OpenSettings();
            Find<Button>("NewTaskButton").Click += (s, e) => NewTask(Status.Todo);
            Find<Button>("SearchButton").Click += (s, e) => OpenJumpBox();
            Find<Button>("ToastUndo").Click += (s, e) => Undo();
            Find<Border>("Scrim").MouseLeftButtonDown += (s, e) => CloseOverlay();
            nameInput.PreviewKeyDown += OnNameKeyDown;
            nameInput.LostKeyboardFocus += (s, e) =>
            {
                if (!isRebuilding && isNaming && e.NewFocus != null && !SaveName()) StopNaming();
            };
            toastTimer.Tick += (s, e) => HideToast();
            window.PreviewKeyDown += OnKeyDown;

            EventHandler refresh = (s, e) => Refresh();
            workspace.Changed += refresh;
            tracker.Changed += Refresh;
            tracker.Ticked += ShowClock;
            alarmClock.Changed += ShowCountdownState;
            alarmClock.Ticked += ShowTimeLeft;
            Action showPreferences = () => { ShowPicture(); ShowEmptyBoard(); };
            preferences.Changed += showPreferences;
            window.Closed += (s, e) =>
            {
                workspace.Changed -= refresh;
                tracker.Changed -= Refresh;
                tracker.Ticked -= ShowClock;
                alarmClock.Changed -= ShowCountdownState;
                alarmClock.Ticked -= ShowTimeLeft;
                alarmClock.StopPreview();
                preferences.Changed -= showPreferences;
                toastTimer.Stop();
                editor.Commit();
                projectPanel.Commit();
                entryEditor.Commit();
            };
            ShowPicture();
            Refresh();
        }

        private T Find<T>(string name) { return (T)window.FindName(name); }

        // ---- What is shown ----

        private void Show(View newView, Project newProject = null)
        {
            view = newView;
            project = newProject;
            tag = null;
            if (view == View.History) history.ShowLatest();
            if (view != View.Countdown) alarmClock.StopPreview();
            Refresh();
            if (view == View.History) Find<UIElement>("History").Appear();
            else if (view == View.Overview) Find<UIElement>("Overview").Appear();
            else if (view == View.Countdown)
            {
                Find<UIElement>("Countdown").Appear();
                countdown.Focus();
            }
            else board.Appear();
        }

        /// <summary>The other views have no cards.</summary>
        private bool HasBoard { get { return view != View.Overview && view != View.History && view != View.Countdown; } }

        private void Refresh()
        {
            if (project != null && !workspace.Document.Projects.Contains(project)) view = View.AllProjects;
            isRebuilding = true;
            ShowSidebar();
            ShowHeading();
            ShowBoard();
            entryEditor.Refresh();
            isRebuilding = false;
        }

        private void ShowBoard()
        {
            Find<UIElement>("Overview").Visibility = Ui.ShowIf(view == View.Overview);
            Find<UIElement>("History").Visibility = Ui.ShowIf(view == View.History);
            Find<UIElement>("Countdown").Visibility = Ui.ShowIf(view == View.Countdown);
            if (view == View.Countdown)
            {
                countdown.Show();
                Find<UIElement>("Columns").Visibility = Visibility.Collapsed;
                Find<TextBlock>("Subtitle").Text = "";
                ShowEmptyBoard();
                return;
            }
            if (view == View.History)
            {
                history.Show();
                Find<UIElement>("History").Visibility = Ui.ShowIf(!history.IsEmpty);
                Find<UIElement>("Columns").Visibility = Visibility.Collapsed;
                ShowToday();
                ShowEmptyBoard();
                return;
            }
            if (view == View.Overview)
            {
                overview.Show();
                Find<UIElement>("Overview").Visibility = Ui.ShowIf(!overview.IsEmpty);
                Find<UIElement>("Columns").Visibility = Visibility.Collapsed;
                Find<TextBlock>("Subtitle").Text = Plural(workspace.ActiveProjects.Count(), "project");
                ShowEmptyBoard();
                return;
            }

            var columns = view == View.DoingNow ? new[] { Status.Doing } : Board.AllColumns;
            var projects = view == View.OneProject ? new[] { project }
                : workspace.ActiveProjects.Concat(new Project[] { null }).ToArray();
            var counts = board.Show(projects, columns, view != View.OneProject, tag);

            // A single column would be too wide, so it gets a fixed width.
            var area = Find<FrameworkElement>("Columns");
            area.Visibility = Ui.ShowIf(!board.IsEmpty);
            area.Width = view == View.DoingNow ? 520 + Board.Gap : double.NaN;
            area.HorizontalAlignment = view == View.DoingNow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;

            ShowEmptyBoard();
            var open = counts.Where(c => c.Key == Status.Todo || c.Key == Status.Doing).Sum(c => c.Value);
            var doing = counts[Status.Doing];
            Find<TextBlock>("Subtitle").Text = view == View.DoingNow ? Plural(doing, "task")
                : open + " open" + (doing > 0 ? ", " + doing + " in progress" : "");
        }

        private void ShowEmptyBoard()
        {
            Find<UIElement>("EmptyBoard").Visibility = Ui.ShowIf(view == View.Countdown ? false : view == View.Overview ? overview.IsEmpty
                : view == View.History ? history.IsEmpty : board.IsEmpty);
            Find<TextBlock>("EmptyTitle").Text = tag != null ? "No tasks here" : view == View.DoingNow ? "Nothing in progress"
                : view == View.History ? "No time recorded yet" : "Ready when you are";
            Find<TextBlock>("EmptyText").Text = tag != null ? "Nothing on this board is tagged " + tag + "."
                : view == View.DoingNow ? "Drag a card to Doing when you start on it."
                : view == View.History ? "Press Ctrl+T to start the timer. You can say later what it was for."
                : "Press " + preferences.Shortcut + " in any app and type your first task.";
        }

        private void ShowToday()
        {
            Find<TextBlock>("Subtitle").Text = TimeText.Short(tracker.Log.Days(DateTime.Today, 1)[0].Total) + " today";
        }

        /// <summary>Once a second while the timer runs.</summary>
        private void ShowClock()
        {
            clock.Text = tracker.IsRunning ? TimeText.Clock(tracker.Log.Elapsed) : "";
            entryEditor.Tick();
            if (view == View.Overview) overview.Tick();
            if (view != View.History) return;
            history.Tick();
            ShowToday();
        }

        /// <summary>Once a second while the countdown runs.</summary>
        private void ShowTimeLeft()
        {
            timeLeft.Text = alarmClock.IsActive ? alarmClock.TimeLeft : "";
            if (view == View.Countdown) countdown.Tick();
        }

        /// <summary>Leaves everything else alone: an alarm can ring in the middle of a drag, and a rebuilt sidebar would end it.</summary>
        private void ShowCountdownState()
        {
            timeLeft.Text = alarmClock.IsActive ? alarmClock.TimeLeft : "";
            if (view == View.Countdown) countdown.Show();
        }

        private void ShowPicture()
        {
            if (pictureVersion == preferences.PictureVersion) return;
            pictureVersion = preferences.PictureVersion;
            Find<Image>("Picture").Source = preferences.LoadPicture();
        }

        private static string Plural(int count, string noun)
        {
            return count + " " + noun + (count == 1 ? "" : "s");
        }

        private void ShowHeading()
        {
            var heading = Find<StackPanel>("Heading");
            heading.Children.Clear();
            Find<Panel>("HeadingLinks").Children.Clear();
            if (view == View.OneProject)
            {
                var dot = Ui.Dot(project, 12);
                dot.Margin = new Thickness(0, 0, 10, 0);
                heading.Children.Add(dot);
            }
            var title = Ui.Text(view == View.OneProject ? Ui.NameOf(project) : view == View.DoingNow ? "Doing now"
                : view == View.Overview ? "Overview" : view == View.History ? "History" : view == View.Countdown ? "Countdown" : "All projects", "Heading");
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.MaxWidth = 300;
            heading.Children.Add(title);

            if (tag != null)
            {
                var clear = Ui.Button(tag + "   \u00d7", "FilterPill", "Stop filtering by " + tag, () => { tag = null; Refresh(); });
                clear.ToolTip = "Show all tags";
                clear.Background = Ui.TagFill(tag);
                clear.BorderBrush = Ui.TagLine(tag);
                heading.Children.Add(clear);
            }
            if (view == View.History)
            {
                var toggle = tracker.IsRunning ? "Stop timer" : "Start timer";
                var timer = Ui.Button(Ui.IconLabel(tracker.IsRunning ? "Stop" : "Play", toggle), "LinkButton", toggle, () => tracker.Toggle());
                timer.ToolTip = "Ctrl+T";
                var add = Ui.Button(Ui.IconLabel("Plus", "Add time"), "LinkButton", "Add time", () => { OpenOverlay("EntryPanel"); entryEditor.OpenNew(history.DayToAdd); });
                add.ToolTip = "Add time by hand";
                add.Margin = new Thickness(6, 0, 0, 0);
                Find<Panel>("HeadingLinks").Children.Add(timer);
                Find<Panel>("HeadingLinks").Children.Add(add);
            }
            if (view != View.OneProject || project == null) return;

            if (project.Archived)
            {
                var archived = Ui.Text("Archived", "Muted");
                archived.Margin = new Thickness(12, 0, 0, 0);
                heading.Children.Add(archived);
                heading.Children.Add(Ui.Button("Restore", "TextButton", "Restore project", () => workspace.SetArchived(project, false)));
            }
            var menu = ProjectMenu(project);
            var more = Ui.Button(Ui.Icon("More"), "Icon", "More for " + project.Name, () => menu.IsOpen = true);
            more.ContextMenu = menu;
            heading.Children.Add(more);

            var details = Ui.Button(Ui.Icon("Note"), "Icon", "Notes and links of " + project.Name, () => OpenProjectPanel(project));
            details.ToolTip = project.Notes == null ? "Notes and links" : project.Notes;
            heading.Children.Add(details);
            foreach (var link in project.Links ?? new List<string>())
            {
                var button = Ui.LinkButton(link);
                button.MaxWidth = 190;
                button.Margin = new Thickness(4, 0, 0, 0);
                button.Focusable = false; // It may be out of sight. The panel has the same links for the keyboard.
                Find<Panel>("HeadingLinks").Children.Add(button);
            }
        }

        // ---- Sidebar ----

        private void ShowSidebar()
        {
            var nameHadFocus = nameInput.IsKeyboardFocused;
            var focusedRow = Keyboard.FocusedElement as Tile;
            var focusedItem = focusedRow == null || !rows.Contains(focusedRow) ? null : focusedRow.DataContext;
            sidebar.Children.Clear();
            rows.Clear();

            var active = workspace.ActiveProjects.ToList();
            var doing = active.Concat(new Project[] { null }).Sum(p => workspace.Column(p, Status.Doing).Count);
            AddRow("All projects", Ui.Symbol("Grid"), "", view == View.AllProjects, View.AllProjects, () => Show(View.AllProjects)).ToolTip = "Ctrl+0";
            AddRow("Doing now", Ui.Symbol("Bolt"), CountText(doing), view == View.DoingNow, View.DoingNow, () => Show(View.DoingNow)).ToolTip = "Ctrl+D";
            AddRow("Overview", Ui.Symbol("Chart"), "", view == View.Overview, View.Overview, () => Show(View.Overview)).ToolTip = "Ctrl+P";
            clock = RunningTime(tracker.IsRunning ? TimeText.Clock(tracker.Log.Elapsed) : "");
            AddRow("History", Ui.Symbol("Clock"), clock, view == View.History, View.History, () => Show(View.History)).ToolTip = "Ctrl+H";
            timeLeft = RunningTime(alarmClock.IsActive ? alarmClock.TimeLeft : "");
            AddRow("Countdown", Ui.Symbol("Hourglass"), timeLeft, view == View.Countdown, View.Countdown, () => Show(View.Countdown)).ToolTip = "Ctrl+M";

            var pinned = active.TakeWhile(p => p.Pinned).Count();
            if (pinned > 0) sidebar.Children.Add(new Border { Padding = new Thickness(8, 16, 0, 6), Child = Ui.Text("Pinned", "SmallMuted") });
            for (var i = 0; i < pinned; i++) AddProjectOrInput(active[i], i);

            var title = new DockPanel { Margin = new Thickness(8, pinned > 0 ? 8 : 14, 3, 2) };
            var add = Ui.Button(Ui.Icon("Plus"), "Icon", "New project", () => StartNaming(null));
            add.ToolTip = "New project";
            DockPanel.SetDock(add, Dock.Right);
            title.Children.Add(add);
            title.Children.Add(Ui.Text("Projects", "SmallMuted"));
            sidebar.Children.Add(title);

            for (var i = pinned; i < active.Count; i++) AddProjectOrInput(active[i], i);
            if (isNaming && naming == null) AddNameInput();
            else if (active.Count == 0) sidebar.Children.Add(new Border { Padding = new Thickness(9, 2, 0, 0), Child = Ui.Text("None yet", "Muted") });

            var loose = OpenCount(null);
            if (loose > 0 || (view == View.OneProject && project == null))
                AddRow("No project", SidebarDot(null), CountText(loose), view == View.OneProject && project == null,
                    View.OneProject, () => Show(View.OneProject));

            var tags = workspace.OpenTags();
            if (tag != null && !tags.Contains(tag)) tags.Add(tag);
            if (tags.Count > 0)
            {
                sidebar.Children.Add(new Border { Padding = new Thickness(8, 16, 0, 7), Child = Ui.Text("Tags", "SmallMuted") });
                var pills = new WrapPanel { Margin = new Thickness(6, 0, 0, 0) };
                foreach (var name in tags) pills.Children.Add(TagRow(name));
                sidebar.Children.Add(pills);
            }

            if (nameHadFocus && isNaming) nameInput.Focus();
            else if (focusedItem != null)
            {
                var row = rows.FirstOrDefault(t => Equals(t.DataContext, focusedItem));
                if (row != null) row.Focus();
            }
        }

        private static TextBlock RunningTime(string time)
        {
            var text = Ui.Text(time, "SmallMuted");
            text.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
            return text;
        }

        private Tile TagRow(string name)
        {
            var pill = new Tile
            {
                Content = Ui.TagLabel(name), DataContext = "#" + name,
                Background = Ui.TagFill(name, tag == name), BorderBrush = Ui.TagLine(name, tag == name)
            }.Styled("TagTile").Named(name);
            pill.Click += () =>
            {
                if (!HasBoard) view = View.AllProjects;
                tag = tag == name ? null : name;
                Refresh();
            };
            rows.Add(pill);
            return pill;
        }

        private static Border SidebarDot(Project item)
        {
            var dot = Ui.Dot(item);
            dot.Margin = new Thickness(3, 0, 11, 0); // As wide as the symbols above.
            return dot;
        }

        private void AddProjectOrInput(Project item, int index)
        {
            if (isNaming && naming == item) AddNameInput();
            else AddProjectRow(item, index);
        }

        private void AddProjectRow(Project item, int index)
        {
            var row = AddRow(item.Name, SidebarDot(item), CountText(OpenCount(item)),
                view == View.OneProject && project == item, item, () => Show(View.OneProject, item));
            if (index < 9) row.ToolTip = "Ctrl+" + (index + 1);
            row.ContextMenu = ProjectMenu(item);
            row.PreviewKeyDown += (s, e) =>
            {
                if (Keyboard.Modifiers != ModifierKeys.Control || (e.Key != Key.Up && e.Key != Key.Down)) return;
                MoveProject(item, e.Key == Key.Up ? -1 : 1);
                e.Handled = true;
            };
            row.Drag = new DragActions
            {
                Layer = dragLayer,
                Move = point => FindProjectPlace(item, point),
                Drop = () => { if (dropLine.Parent != null) workspace.MoveProject(item, dropBefore); },
                End = () => dragLayer.Children.Remove(dropLine)
            };
        }

        private Tile AddRow(string text, FrameworkElement symbol, string count, bool isSelected, object item, Action click)
        {
            return AddRow(text, symbol, Ui.Text(count, "SmallMuted"), isSelected, item, click);
        }

        private Tile AddRow(string text, FrameworkElement symbol, TextBlock number, bool isSelected, object item, Action click)
        {
            var content = new DockPanel { Height = 26 };
            if (symbol != null) content.Children.Add(symbol);
            number.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(number, Dock.Right);
            content.Children.Add(number);
            content.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });

            var row = new Tile { Content = content, DataContext = item, Tag = isSelected ? "Selected" : null }
                .Styled("SidebarTile").Named(text);
            row.Click += click;
            sidebar.Children.Add(row);
            rows.Add(row);
            return row;
        }

        private int OpenCount(Project item)
        {
            return workspace.Column(item, Status.Todo).Count + workspace.Column(item, Status.Doing).Count;
        }

        private static string CountText(int count) { return count == 0 ? "" : count.ToString(); }

        private void MoveProject(Project item, int step)
        {
            var active = workspace.ActiveProjects.ToList();
            var index = active.IndexOf(item) + step;
            if (index < 0 || index >= active.Count) return;
            workspace.MoveProject(item, step < 0 ? active[index] : active.ElementAtOrDefault(index + 1));
        }

        private IEnumerable<Tile> ProjectRows
        {
            get { return rows.Where(t => t.DataContext is Project); }
        }

        private Rect Bounds(FrameworkElement element)
        {
            return new Rect(element.TranslatePoint(new Point(0, 0), dragLayer), element.RenderSize);
        }

        /// <summary>Finds a row to drop a card on: a project, or "No project".</summary>
        private Tile SidebarProjectAt(Point point)
        {
            return rows.Where(t => t.DataContext is Project || Equals(t.DataContext, View.OneProject))
                .FirstOrDefault(t => Bounds(t).Contains(point));
        }

        private void FindProjectPlace(Project dragged, Point point)
        {
            dragLayer.Children.Remove(dropLine);
            var places = ProjectRows.ToList();
            if (point.X > Bounds(places[0]).Right + 40) return; // Dragged away from the sidebar.

            var next = places.FindIndex(r => { var b = Bounds(r); return point.Y < b.Top + b.Height / 2; });
            var place = next < 0 ? Bounds(places[places.Count - 1]) : Bounds(places[next]);
            dropBefore = next < 0 ? null : (Project)places[next].DataContext;
            if (dropBefore == dragged)
                dropBefore = next + 1 < places.Count ? (Project)places[next + 1].DataContext : null;

            dropLine.Width = place.Width;
            Canvas.SetLeft(dropLine, place.Left);
            Canvas.SetTop(dropLine, (next < 0 ? place.Bottom : place.Top) - 1);
            dragLayer.Children.Add(dropLine);
        }

        // ---- Projects ----

        private ContextMenu ProjectMenu(Project item)
        {
            var menu = new ContextMenu();
            menu.AddItem("Notes and links", () => OpenProjectPanel(item));
            menu.AddItem("Add task", () => { if (view == View.DoingNow || !HasBoard) Show(View.OneProject, item); board.Compose(item, Status.Todo); });
            if (item.Archived)
                menu.AddItem("Restore", () => workspace.SetArchived(item, false));
            else
            {
                menu.AddItem(item.Pinned ? "Unpin" : "Pin to top", () => workspace.SetPinned(item, !item.Pinned));
                menu.AddItem("Rename", () => StartNaming(item));
                menu.AddItem("Archive", () => Archive(item));
            }
            if (!workspace.HasTasks(item)) menu.AddItem("Delete", () => workspace.DeleteProject(item));
            return menu;
        }

        private void Archive(Project item)
        {
            if (project == item) Show(View.AllProjects);
            workspace.SetArchived(item, true);
            ShowToast("Archived " + item.Name, () => workspace.SetArchived(item, false));
        }

        private void StartNaming(Project item)
        {
            isNaming = true;
            naming = item;
            nameInput.Text = item == null ? "" : item.Name;
            nameError.Text = "";
            Refresh();
            nameInput.Focus();
            nameInput.SelectAll();
        }

        private void AddNameInput()
        {
            sidebar.Children.Add(nameInput);
            nameError.Visibility = Ui.ShowIf(nameError.Text != "");
            sidebar.Children.Add(nameError);
        }

        private void StopNaming()
        {
            isNaming = false;
            Refresh();
        }

        private bool SaveName()
        {
            var item = naming;
            var name = nameInput.Text;
            isNaming = false;
            try
            {
                if (item == null) workspace.AddProject(name);
                else if (item.Name != name.Trim()) workspace.RenameProject(item, name);
                else Refresh();
                return true;
            }
            catch (ArgumentException e)
            {
                isNaming = true;
                nameError.Text = e.Message;
                nameError.Visibility = Visibility.Visible;
                return false;
            }
        }

        private void OnNameKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) SaveName();
            else if (e.Key == Key.Escape) StopNaming();
            else return;
            e.Handled = true;
        }

        // ---- Tasks and undo ----

        private void NewTask(Status status)
        {
            if (!HasBoard) Show(View.AllProjects);
            board.ComposeHere(view == View.OneProject ? project : null, status);
        }

        private void ToggleBacklog()
        {
            if (view == View.DoingNow || !HasBoard) return; // It isn't on screen there.
            preferences.BacklogOpen = board.IsBacklogOpen = !board.IsBacklogOpen;
            Refresh();
            try { preferences.Save(); }
            catch (Exception e) { if (!Program.IsFileProblem(e)) throw; } // Not worth a message: only the next start opens it differently.
        }

        private void DeleteTask(TaskItem task)
        {
            var index = workspace.DeleteTask(task);
            ShowToast("Deleted \u201c" + task.Title + "\u201d", () => workspace.RestoreTask(task, index));
        }

        private void DeleteEntry(TimeEntry entry)
        {
            var now = DateTime.UtcNow;
            var length = (entry.End ?? now) - entry.Start;
            var title = tracker.TitleOf(entry);
            tracker.Delete(entry);
            ShowToast("Deleted " + TimeText.Short(length) + (title == null ? "" : " of \u201c" + title + "\u201d"), () => tracker.Restore(entry, now));
        }

        private void ShowToast(string text, Action undoAction)
        {
            undo = undoAction;
            Find<TextBlock>("ToastText").Text = text;
            Find<UIElement>("Toast").Visibility = Visibility.Visible;
            Find<UIElement>("Toast").Appear(16);
            toastTimer.Stop();
            toastTimer.Start();
        }

        private void HideToast()
        {
            toastTimer.Stop();
            Find<UIElement>("Toast").Visibility = Visibility.Collapsed;
        }

        private void Undo()
        {
            HideToast();
            var action = undo;
            undo = null;
            if (action != null) action();
        }

        // ---- Panels above the board ----

        private bool IsOverlayOpen { get { return Find<UIElement>("Overlay").Visibility == Visibility.Visible; } }

        private void OpenOverlay(string panel)
        {
            CloseOverlay();
            Find<UIElement>("Overlay").Visibility = Visibility.Visible;
            Find<UIElement>("Scrim").Opacity = panel == "SettingsPanel" ? 0 : 1; // The board previews the settings.
            foreach (var name in new[] { "EditorPanel", "EntryPanel", "JumpPanel", "SettingsPanel", "ProjectPanel" })
                Find<UIElement>(name).Visibility = Ui.ShowIf(name == panel);
            Find<UIElement>(panel).Appear();
        }

        private void CloseOverlay()
        {
            if (!IsOverlayOpen) return;
            Find<UIElement>("Overlay").Visibility = Visibility.Collapsed;
            projectPanel.Commit();
            var task = editor.Commit();
            if (task != null) board.Focus(task);
            var entry = entryEditor.Commit();
            if (entry != null && view == View.History) history.Focus(entry);
        }

        private void OpenTask(TaskItem task)
        {
            OpenOverlay("EditorPanel");
            editor.Open(task);
        }

        private void OpenEntry(TimeEntry entry)
        {
            OpenOverlay("EntryPanel");
            entryEditor.Open(entry);
        }

        /// <summary>For the taskbar: shows the history, and what is running now.</summary>
        public void ShowHistory(bool openRunning)
        {
            CloseOverlay();
            Show(View.History);
            if (openRunning && tracker.IsRunning) OpenEntry(tracker.Log.Running);
        }

        /// <summary>For the taskbar and the tray.</summary>
        public void ShowCountdown()
        {
            CloseOverlay();
            Show(View.Countdown);
        }

        private void OpenProjectPanel(Project item)
        {
            OpenOverlay("ProjectPanel");
            projectPanel.Open(item);
        }

        private void OpenJumpBox()
        {
            OpenOverlay("JumpPanel");
            jumpBox.Open();
        }

        private void OpenSettings()
        {
            OpenOverlay("SettingsPanel");
            settings.Open();
        }

        // ---- Keyboard ----

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = HandleKey(e.Key, Keyboard.Modifiers);
        }

        internal bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (settings.IsRecording) return false;
            if (IsOverlayOpen && key == Key.Escape)
            {
                if (entryEditor.IsChoosing) entryEditor.StopChoosing();
                else CloseOverlay();
                return true;
            }
            if (modifiers != ModifierKeys.Control) return false;
            if (key == Key.K || key == Key.F)
            {
                OpenJumpBox();
                return true;
            }
            if (key == Key.OemComma)
            {
                OpenSettings();
                return true;
            }
            if (IsOverlayOpen) return false;

            // Text boxes have their own undo.
            if (key == Key.Z && undo != null && !(Keyboard.FocusedElement is TextBox)) Undo();
            else if (key == Key.N) NewTask(Status.Todo);
            else if (key == Key.D) Show(View.DoingNow);
            else if (key == Key.P) Show(View.Overview);
            else if (key == Key.H) Show(View.History);
            else if (key == Key.M) Show(View.Countdown);
            else if (key == Key.T) tracker.Switch(board.FocusedTask);
            else if (key == Key.B) ToggleBacklog();
            else if (key == Key.D0 || key == Key.NumPad0) Show(View.AllProjects);
            else
            {
                var number = key >= Key.D1 && key <= Key.D9 ? key - Key.D1
                    : key >= Key.NumPad1 && key <= Key.NumPad9 ? key - Key.NumPad1 : -1;
                var item = number < 0 ? null : workspace.ActiveProjects.ElementAtOrDefault(number);
                if (item == null) return false;
                Show(View.OneProject, item);
            }
            return true;
        }

        // ---- Title bar ----

        private void AddCaptionButtons()
        {
            window.CommandBindings.Add(new CommandBinding(SystemCommands.MinimizeWindowCommand,
                (s, e) => SystemCommands.MinimizeWindow(window)));
            window.CommandBindings.Add(new CommandBinding(SystemCommands.CloseWindowCommand,
                (s, e) => SystemCommands.CloseWindow(window)));
            window.CommandBindings.Add(new CommandBinding(SystemCommands.MaximizeWindowCommand, (s, e) =>
            {
                if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
                else SystemCommands.MaximizeWindow(window);
            }));

            var root = Find<FrameworkElement>("Root");
            var maximize = Find<Button>("MaximizeButton");
            EventHandler update = (s, e) =>
            {
                var maximized = window.WindowState == WindowState.Maximized;
                maximize.Content = Ui.Icon(maximized ? "Restore" : "Maximize");
                maximize.ToolTip = maximized ? "Restore" : "Maximize";
                // Windows places the edges of a maximized window outside the screen.
                root.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            };
            window.StateChanged += update;
            update(null, null);
        }
    }
}
