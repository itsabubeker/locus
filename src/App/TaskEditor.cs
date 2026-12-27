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
    /// <summary>The panel that opens when a card is clicked. Closing it keeps the changes.</summary>
    sealed class TaskEditor
    {
        private const double ThumbnailHeight = 84;
        private static readonly Priority[] AllPriorities = { Priority.None, Priority.High, Priority.Urgent };

        private readonly Workspace workspace;
        private readonly ImageStore images;
        private readonly TextBox title;
        private readonly TextBox notes;
        private readonly TextBox tags;
        private readonly TextBox newStep;
        private readonly Panel stepList;
        private readonly Panel imageList;
        private readonly ScrollViewer scroller;
        private readonly Button projectButton;
        private readonly TextBlock created;
        private readonly RadioButton[] statuses;
        private readonly RadioButton[] priorities;
        private readonly List<StepRow> steps = new List<StepRow>();
        private readonly List<string> imageNames = new List<string>();

        private TaskItem task;
        private Project project;

        private sealed class StepRow
        {
            public DockPanel Root;
            public CheckBox Check;
            public TextBox Text;
        }

        public TaskEditor(Workspace workspace, ImageStore images, Window window, Action close, Action<TaskItem> delete)
        {
            this.workspace = workspace;
            this.images = images;
            title = (TextBox)window.FindName("EditTitle");
            notes = (TextBox)window.FindName("EditNotes");
            tags = (TextBox)window.FindName("EditTags");
            newStep = (TextBox)window.FindName("EditNewStep");
            stepList = (Panel)window.FindName("EditSteps");
            imageList = (Panel)window.FindName("EditImages");
            scroller = (ScrollViewer)window.FindName("EditScroller");
            projectButton = (Button)window.FindName("EditProject");
            created = (TextBlock)window.FindName("EditCreated");
            statuses = Board.AllColumns.Select(s => (RadioButton)window.FindName("Edit" + s)).ToArray();
            priorities = AllPriorities.Select(p => (RadioButton)window.FindName("EditPriority" + p)).ToArray();

            projectButton.Click += (s, e) => ChooseProject();
            title.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { close(); e.Handled = true; } };
            newStep.PreviewKeyDown += OnNewStepKeyDown;
            DataObject.AddPastingHandler(newStep, OnNewStepPaste);
            images.HandlePaste((UIElement)window.FindName("EditorPanel"), names => { imageNames.AddRange(names); ShowImages(); });
            ((Button)window.FindName("EditClose")).Click += (s, e) => close();
            ((Button)window.FindName("EditDelete")).Click += (s, e) =>
            {
                var deleted = task;
                task = null;
                close();
                delete(deleted);
            };
        }

        public void Open(TaskItem item)
        {
            task = item;
            title.Text = item.Title;
            notes.Text = item.Notes ?? "";
            tags.Text = string.Join(" ", item.Tags);
            created.Text = "Created " + Ui.ShortDate(item.CreatedAt);
            statuses[Array.IndexOf(Board.AllColumns, item.Status)].IsChecked = true;
            priorities[Array.IndexOf(AllPriorities, item.Priority)].IsChecked = true;
            SetProject(workspace.ProjectOf(item));

            steps.Clear();
            stepList.Children.Clear();
            newStep.Clear();
            foreach (var step in item.Steps ?? new List<Step>()) InsertStep(steps.Count, step.Text, step.IsDone);
            imageNames.Clear();
            imageNames.AddRange(item.Images ?? new List<string>());
            ShowImages();

            scroller.ScrollToTop();
            title.Focus();
            title.CaretIndex = title.Text.Length;
        }

        /// <summary>Saves what changed. An empty title keeps the old one.</summary>
        public TaskItem Commit()
        {
            if (task == null) return null;
            var saved = task;
            task = null;

            AddTypedStep(); // Typed, but not confirmed with Enter.
            var details = new TaskDetails
            {
                Title = title.Text.Trim() == "" ? saved.Title : title.Text.Trim(),
                Notes = notes.Text.Trim() == "" ? null : notes.Text,
                Project = project,
                Tags = tags.Text.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(t => t.TrimStart('@', '#').ToLowerInvariant()).Where(t => t != "").Distinct().ToList(),
                Priority = AllPriorities[Array.FindIndex(priorities, p => p.IsChecked == true)],
                Steps = steps.Where(s => s.Text.Text.Trim() != "")
                    .Select(s => new Step { Text = s.Text.Text.Trim(), IsDone = s.Check.IsChecked == true }).ToList(),
                Images = imageNames.ToList()
            };
            if (IsChanged(saved, details)) workspace.EditTask(saved, details);

            var status = Board.AllColumns[Array.FindIndex(statuses, s => s.IsChecked == true)];
            if (status != saved.Status) workspace.MoveTask(saved, project, status, null);
            return saved;
        }

        private bool IsChanged(TaskItem saved, TaskDetails details)
        {
            Func<IEnumerable<Step>, IEnumerable<string>> lines = list => (list ?? new Step[0]).Select(s => s.IsDone + s.Text);
            return details.Title != saved.Title || details.Notes != saved.Notes || details.Project != workspace.ProjectOf(saved)
                || details.Priority != saved.Priority || !details.Tags.SequenceEqual(saved.Tags)
                || !lines(details.Steps).SequenceEqual(lines(saved.Steps))
                || !details.Images.SequenceEqual(saved.Images ?? new List<string>());
        }

        // ---- Steps ----

        private StepRow InsertStep(int index, string text, bool isDone)
        {
            var row = new StepRow
            {
                Root = new DockPanel { Background = System.Windows.Media.Brushes.Transparent },
                Check = new CheckBox { IsChecked = isDone }.Styled("StepCheck").Named("Step done"),
                Text = new TextBox { Text = text, TextWrapping = TextWrapping.Wrap }.Styled(isDone ? "DoneStepInput" : "StepInput").Named("Step")
            };
            row.Check.Click += (s, e) => row.Text.Styled(row.Check.IsChecked == true ? "DoneStepInput" : "StepInput");
            row.Text.PreviewKeyDown += (s, e) => e.Handled = OnStepKey(row, e.Key);

            var buttons = new StackPanel().Styled("HoverButtons");
            var remove = Ui.Button(Ui.Icon("Close"), "Icon", "Remove step", () => RemoveStep(row));
            remove.ToolTip = "Remove";
            buttons.Children.Add(remove);
            DockPanel.SetDock(buttons, Dock.Right);
            row.Root.Children.Add(buttons);
            row.Root.Children.Add(row.Check);
            row.Root.Children.Add(row.Text);
            steps.Insert(index, row);
            stepList.Children.Insert(index, row.Root);
            return row;
        }

        private void RemoveStep(StepRow row)
        {
            var index = steps.IndexOf(row);
            steps.Remove(row);
            stepList.Children.Remove(row.Root);
            var next = steps.Count == 0 ? newStep : steps[Math.Max(0, index - 1)].Text;
            next.Focus();
            next.CaretIndex = next.Text.Length;
        }

        /// <summary>Enter starts another step below, and Backspace in an empty step removes it.</summary>
        private bool OnStepKey(StepRow row, Key key)
        {
            if (key == Key.Enter)
            {
                var index = steps.IndexOf(row) + 1;
                if (index == steps.Count) newStep.Focus();
                else InsertStep(index, "", false).Text.Focus();
                return true;
            }
            if (key != Key.Back || row.Text.Text != "") return false;
            RemoveStep(row);
            return true;
        }

        private void OnNewStepKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            AddTypedStep();
            newStep.BringIntoView();
            e.Handled = true;
        }

        private void AddTypedStep()
        {
            if (newStep.Text.Trim() == "") return;
            InsertStep(steps.Count, newStep.Text.Trim(), false);
            newStep.Clear();
        }

        /// <summary>A pasted list becomes one step per line.</summary>
        private void OnNewStepPaste(object sender, DataObjectPastingEventArgs e)
        {
            var text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
            if (text == null) return;
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Where(l => l.Trim() != "").ToList();
            if (lines.Count < 2) return;
            e.CancelCommand();
            AddTypedStep();
            foreach (var line in lines) InsertStep(steps.Count, line.Trim(), false);
        }

        // ---- Images ----

        private void ShowImages()
        {
            imageList.Children.Clear();
            imageList.Visibility = Ui.ShowIf(imageNames.Count > 0);
            foreach (var item in imageNames)
            {
                var name = item;
                var frame = Ui.Thumbnail(images.Thumbnail(name, ThumbnailHeight), 124, ThumbnailHeight);
                frame.Margin = new Thickness(0);
                var open = Ui.Button(frame, "ImageButton", "Open image", () => images.Open(name));
                open.ToolTip = "Open";
                var remove = Ui.Button(Ui.Icon("Close"), "ImageRemove", "Remove image", () => { imageNames.Remove(name); ShowImages(); });
                remove.ToolTip = "Remove";
                var cell = new Grid { Margin = new Thickness(0, 0, 8, 8) };
                cell.Children.Add(open);
                cell.Children.Add(remove);
                imageList.Children.Add(cell);
            }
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
    }
}
