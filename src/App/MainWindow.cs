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
        private enum View { AllProjects, DoingNow, OneProject }

        private readonly Workspace workspace;
        private readonly Window window;
        private readonly Board board;
        private readonly TaskEditor editor;
        private readonly JumpBox jumpBox;
        private readonly StackPanel sidebar;
        private readonly Canvas dragLayer;
        private readonly Border dropLine = new Border { Height = 2, IsHitTestVisible = false };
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
        private Project dropBefore;

        public static Window Create(Workspace workspace)
        {
            return new MainWindow(workspace).window;
        }

        internal MainWindow(Workspace workspace)
        {
            this.workspace = workspace;
            window = (Window)Program.LoadXaml("MainWindow.xaml");
            sidebar = Find<StackPanel>("SidebarItems");
            dragLayer = Find<Canvas>("DragLayer");
            dropLine.SetResourceReference(Border.BackgroundProperty, "Accent");
            AddCaptionButtons();

            board = new Board(workspace, Find<StackPanel>("Lanes"), Find<ScrollViewer>("Scroller"), dragLayer)
            {
                OpenTask = OpenTask,
                DeleteTask = DeleteTask,
                OpenProject = p => Show(View.OneProject, p),
                ProjectMenu = ProjectMenu,
                SidebarProjectAt = SidebarProjectAt,
                Redraw = Refresh
            };
            editor = new TaskEditor(workspace, window, CloseOverlay, DeleteTask);
            jumpBox = new JumpBox(workspace, window, CloseOverlay)
            {
                OpenProject = p => Show(View.OneProject, p),
                OpenTask = OpenTask
            };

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
            window.Closed += (s, e) =>
            {
                workspace.Changed -= refresh;
                toastTimer.Stop();
                editor.Commit();
            };
            Refresh();
        }

        private T Find<T>(string name) { return (T)window.FindName(name); }

        // ---- What is shown ----

        private void Show(View newView, Project newProject = null)
        {
            view = newView;
            project = newProject;
            tag = null;
            Find<ScrollViewer>("Scroller").ScrollToTop();
            Refresh();
        }

        private void Refresh()
        {
            if (project != null && !workspace.Document.Projects.Contains(project)) view = View.AllProjects;
            isRebuilding = true;
            ShowSidebar();
            ShowHeading();
            ShowBoard();
            isRebuilding = false;
        }

        private void ShowBoard()
        {
            var columns = view == View.DoingNow ? new[] { Status.Doing } : Board.AllColumns;
            var projects = view == View.OneProject ? new[] { project }
                : workspace.ActiveProjects.Concat(new Project[] { null }).ToArray();
            var counts = board.Show(projects, columns, view != View.OneProject, tag);

            Find<UIElement>("ColumnHeads").Visibility = Ui.ShowIf(view != View.DoingNow);
            var lanes = Find<StackPanel>("Lanes");
            lanes.Width = view == View.DoingNow ? 500 : double.NaN;
            lanes.HorizontalAlignment = view == View.DoingNow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            foreach (var count in counts) Find<TextBlock>(count.Key + "Count").Text = count.Value.ToString();

            var hint = Find<TextBlock>("BoardHint");
            hint.Visibility = Ui.ShowIf(board.IsEmpty);
            hint.Text = tag != null ? "No tasks tagged @" + tag + " here."
                : view == View.DoingNow ? "Nothing in progress. Drag a card to Doing when you start on it."
                : "No tasks yet. Press Ctrl+Alt+Space in any app to add one.";
        }

        private void ShowHeading()
        {
            var heading = Find<StackPanel>("Heading");
            heading.Children.Clear();
            if (view == View.OneProject) heading.Children.Add(Ui.Dot(project, 12));
            heading.Children.Add(Ui.Text(
                view == View.OneProject ? Ui.NameOf(project) : view == View.DoingNow ? "Doing now" : "All projects", "Heading"));

            if (tag != null)
            {
                var clear = Ui.Button("@" + tag + "   \u00d7", "FilterPill", "Stop filtering by " + tag, () => { tag = null; Refresh(); });
                clear.ToolTip = "Show all tags";
                heading.Children.Add(clear);
            }
            if (view != View.OneProject || project == null) return;

            if (project.Archived)
            {
                heading.Children.Add(Ui.Text("Archived", "Muted"));
                heading.Children.Add(Ui.Button("Restore", "TextButton", "Restore project", () => workspace.SetArchived(project, false)));
            }
            var menu = ProjectMenu(project);
            var more = Ui.Button("\uE712", "Icon", "More for " + project.Name, () => menu.IsOpen = true);
            more.ContextMenu = menu;
            heading.Children.Add(more);
        }

        // ---- Sidebar ----

        private void ShowSidebar()
        {
            var nameHadFocus = nameInput.IsKeyboardFocused;
            var focusedRow = Keyboard.FocusedElement as Tile;
            var focusedItem = focusedRow == null || !sidebar.Children.Contains(focusedRow) ? null : focusedRow.DataContext;
            sidebar.Children.Clear();

            var active = workspace.ActiveProjects.ToList();
            var doing = active.Concat(new Project[] { null }).Sum(p => workspace.Column(p, Status.Doing).Count);
            AddRow("All projects", null, "", view == View.AllProjects, View.AllProjects, () => Show(View.AllProjects)).ToolTip = "Ctrl+0";
            AddRow("Doing now", null, CountText(doing), view == View.DoingNow, View.DoingNow, () => Show(View.DoingNow)).ToolTip = "Ctrl+D";

            var title = new DockPanel { Margin = new Thickness(12, 22, 0, 4) };
            var add = Ui.Button("\uE710", "Icon", "New project", () => StartNaming(null));
            add.ToolTip = "New project";
            DockPanel.SetDock(add, Dock.Right);
            title.Children.Add(add);
            title.Children.Add(Ui.Text("Projects", "SidebarTitle"));
            sidebar.Children.Add(title);

            for (var i = 0; i < active.Count; i++)
            {
                var item = active[i];
                if (isNaming && naming == item) AddNameInput();
                else AddProjectRow(item, i);
            }
            if (isNaming && naming == null) AddNameInput();
            else if (active.Count == 0) sidebar.Children.Add(new Border { Padding = new Thickness(12, 2, 0, 0), Child = Ui.Text("None yet", "Muted") });

            var loose = OpenCount(null);
            if (loose > 0 || (view == View.OneProject && project == null))
                AddRow("No project", Ui.Dot(null), CountText(loose), view == View.OneProject && project == null,
                    View.OneProject, () => Show(View.OneProject));

            var tags = workspace.OpenTags();
            if (tag != null && !tags.Contains(tag)) tags.Add(tag);
            if (tags.Count > 0)
                sidebar.Children.Add(new Border { Padding = new Thickness(12, 26, 0, 8), Child = Ui.Text("Tags", "SidebarTitle") });
            foreach (var name in tags)
            {
                var value = name;
                var symbol = Ui.Text("@", "TagSymbol");
                AddRow(value, symbol, "", tag == value, "@" + value, () => { tag = tag == value ? null : value; Refresh(); });
            }

            if (nameHadFocus && isNaming) nameInput.Focus();
            else if (focusedItem != null)
            {
                var row = sidebar.Children.OfType<Tile>().FirstOrDefault(t => Equals(t.DataContext, focusedItem));
                if (row != null) row.Focus();
            }
        }

        private void AddProjectRow(Project item, int index)
        {
            var row = AddRow(item.Name, Ui.Dot(item), CountText(OpenCount(item)),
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
            var content = new DockPanel();
            if (symbol != null) content.Children.Add(symbol);
            var number = Ui.Text(count, "Muted");
            DockPanel.SetDock(number, Dock.Right);
            content.Children.Add(number);
            content.Children.Add(new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis });

            var row = new Tile { Content = content, DataContext = item, Tag = isSelected ? "Selected" : null }
                .Styled("SidebarTile").Named(text);
            row.Click += click;
            sidebar.Children.Add(row);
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
            get { return sidebar.Children.OfType<Tile>().Where(t => t.DataContext is Project); }
        }

        private Rect Bounds(FrameworkElement element)
        {
            return new Rect(element.TranslatePoint(new Point(0, 0), dragLayer), element.RenderSize);
        }

        /// <summary>Finds a row to drop a card on: a project, or "No project".</summary>
        private Tile SidebarProjectAt(Point point)
        {
            return sidebar.Children.OfType<Tile>()
                .Where(t => t.DataContext is Project || Equals(t.DataContext, View.OneProject))
                .FirstOrDefault(t => Bounds(t).Contains(point));
        }

        private void FindProjectPlace(Project dragged, Point point)
        {
            dragLayer.Children.Remove(dropLine);
            var rows = ProjectRows.ToList();
            if (point.X > Bounds(rows[0]).Right + 40) return; // Dragged away from the sidebar.

            var next = rows.FindIndex(r => { var b = Bounds(r); return point.Y < b.Top + b.Height / 2; });
            var place = next < 0 ? Bounds(rows[rows.Count - 1]) : Bounds(rows[next]);
            dropBefore = next < 0 ? null : (Project)rows[next].DataContext;
            if (dropBefore == dragged)
                dropBefore = next + 1 < rows.Count ? (Project)rows[next + 1].DataContext : null;

            dropLine.Width = place.Width;
            Canvas.SetLeft(dropLine, place.Left);
            Canvas.SetTop(dropLine, (next < 0 ? place.Bottom : place.Top) - 1);
            dragLayer.Children.Add(dropLine);
        }

        // ---- Projects ----

        private ContextMenu ProjectMenu(Project item)
        {
            var menu = new ContextMenu();
            menu.AddItem("Add task", () => { if (view == View.DoingNow) Show(View.OneProject, item); board.Compose(item, Status.Todo); });
            if (item.Archived)
                menu.AddItem("Restore", () => workspace.SetArchived(item, false));
            else
            {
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

        private void DeleteTask(TaskItem task)
        {
            var index = workspace.DeleteTask(task);
            ShowToast("Deleted \u201c" + task.Title + "\u201d", () => workspace.RestoreTask(task, index));
        }

        private void ShowToast(string text, Action undoAction)
        {
            undo = undoAction;
            Find<TextBlock>("ToastText").Text = text;
            Find<UIElement>("Toast").Visibility = Visibility.Visible;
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
            foreach (var name in new[] { "EditorPanel", "JumpPanel" })
                Find<UIElement>(name).Visibility = Ui.ShowIf(name == panel);
        }

        private void CloseOverlay()
        {
            if (!IsOverlayOpen) return;
            Find<UIElement>("Overlay").Visibility = Visibility.Collapsed;
            var task = editor.Commit();
            if (task != null) board.Focus(task);
        }

        private void OpenTask(TaskItem task)
        {
            OpenOverlay("EditorPanel");
            editor.Open(task);
        }

        private void OpenJumpBox()
        {
            OpenOverlay("JumpPanel");
            jumpBox.Open();
        }

        // ---- Keyboard ----

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            e.Handled = HandleKey(e.Key, Keyboard.Modifiers);
        }

        internal bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (IsOverlayOpen && key == Key.Escape)
            {
                CloseOverlay();
                return true;
            }
            if (modifiers != ModifierKeys.Control) return false;
            if (key == Key.K || key == Key.F)
            {
                OpenJumpBox();
                return true;
            }
            if (IsOverlayOpen) return false;

            // Text boxes have their own undo.
            if (key == Key.Z && undo != null && !(Keyboard.FocusedElement is TextBox)) Undo();
            else if (key == Key.N) board.ComposeHere(view == View.OneProject ? project : null);
            else if (key == Key.D) Show(View.DoingNow);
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
                maximize.Content = maximized ? "\uE923" : "\uE922";
                maximize.ToolTip = maximized ? "Restore" : "Maximize";
                // Windows places the edges of a maximized window outside the screen.
                root.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            };
            window.StateChanged += update;
            update(null, null);
        }
    }
}
