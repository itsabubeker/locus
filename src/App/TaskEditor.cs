using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Locus.Core;

namespace Locus.App
{
    /// <summary>The panel that opens when a card is clicked. Closing it keeps the changes.</summary>
    sealed class TaskEditor
    {
        private readonly Workspace workspace;
        private readonly TextBox title;
        private readonly TextBox notes;
        private readonly TextBox tags;
        private readonly Button projectButton;
        private readonly TextBlock created;
        private readonly RadioButton[] statuses;

        private TaskItem task;
        private Project project;

        public TaskEditor(Workspace workspace, Window window, Action close, Action<TaskItem> delete)
        {
            this.workspace = workspace;
            title = (TextBox)window.FindName("EditTitle");
            notes = (TextBox)window.FindName("EditNotes");
            tags = (TextBox)window.FindName("EditTags");
            projectButton = (Button)window.FindName("EditProject");
            created = (TextBlock)window.FindName("EditCreated");
            statuses = Board.AllColumns.Select(s => (RadioButton)window.FindName("Edit" + s)).ToArray();

            projectButton.Click += (s, e) => ChooseProject();
            title.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter) { close(); e.Handled = true; } };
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
            created.Text = "Added " + item.CreatedAt.ToLocalTime().ToString("d MMM yyyy");
            statuses[(int)item.Status].IsChecked = true;
            SetProject(workspace.ProjectOf(item));
            title.Focus();
            title.CaretIndex = title.Text.Length;
        }

        /// <summary>Saves what changed. An empty title keeps the old one.</summary>
        public TaskItem Commit()
        {
            if (task == null) return null;
            var saved = task;
            task = null;

            var newTitle = title.Text.Trim() == "" ? saved.Title : title.Text.Trim();
            var newNotes = notes.Text.Trim() == "" ? null : notes.Text;
            var newTags = tags.Text.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.TrimStart('@', '#').ToLowerInvariant()).Where(t => t != "").Distinct().ToList();
            if (newTitle != saved.Title || newNotes != saved.Notes || project != workspace.ProjectOf(saved)
                || !newTags.SequenceEqual(saved.Tags))
                workspace.EditTask(saved, newTitle, newNotes, project, newTags);

            var status = (Status)Array.FindIndex(statuses, s => s.IsChecked == true);
            if (status != saved.Status) workspace.MoveTask(saved, project, status, null);
            return saved;
        }

        private void SetProject(Project value)
        {
            project = value;
            projectButton.Content = Ui.ProjectLabel(value);
        }

        private void ChooseProject()
        {
            var menu = new ContextMenu { PlacementTarget = projectButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var choice in workspace.ActiveProjects.Concat(new Project[] { null }))
            {
                var value = choice;
                menu.AddItem(Ui.ProjectLabel(value), () => SetProject(value));
            }
            menu.IsOpen = true;
        }
    }
}
