using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Locus.Core;

namespace Locus.App
{
    /// <summary>Ctrl+K: finds any project or task, finished and archived ones included.</summary>
    sealed class JumpBox
    {
        private const int MaxProjects = 5;
        private const int MaxTasks = 8;

        private readonly Workspace workspace;
        private readonly TextBox input;
        private readonly ListBox results;
        private readonly TextBlock empty;
        private readonly Action close;

        public Action<Project> OpenProject;
        public Action<TaskItem> OpenTask;

        private sealed class Result
        {
            public string Symbol { get; set; }
            public string Color { get; set; }
            public string Name { get; set; }
            public string Detail { get; set; }
            public Action Open;
        }

        public JumpBox(Workspace workspace, Window window, Action close)
        {
            this.workspace = workspace;
            this.close = close;
            input = (TextBox)window.FindName("JumpInput");
            results = (ListBox)window.FindName("JumpResults");
            empty = (TextBlock)window.FindName("JumpEmpty");

            input.TextChanged += (s, e) => Refresh();
            input.PreviewKeyDown += OnKeyDown;
            results.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(results, (DependencyObject)e.OriginalSource) as ListBoxItem;
                if (item != null) Choose((Result)item.Content);
            };
        }

        public void Open()
        {
            input.Clear();
            Refresh();
            input.Focus();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            var count = results.Items.Count;
            if (e.Key == Key.Enter) Choose((Result)results.SelectedItem);
            else if ((e.Key == Key.Down || e.Key == Key.Up) && count > 0)
                results.SelectedIndex = (results.SelectedIndex + (e.Key == Key.Down ? 1 : count - 1)) % count;
            else return;
            e.Handled = true;
        }

        private void Choose(Result result)
        {
            if (result == null) return;
            close();
            result.Open();
        }

        private void Refresh()
        {
            var query = input.Text.Trim();
            var projects = query == "" ? workspace.ActiveProjects
                : CaptureParser.Slug(query) == "" ? Enumerable.Empty<Project>()
                : workspace.SuggestProjects(query, true).Take(MaxProjects);

            var found = projects.Select(p => new Result
            {
                Symbol = "#", Color = p.Color, Name = p.Name, Detail = p.Archived ? "Archived project" : "Project",
                Open = () => OpenProject(p)
            }).ToList();
            found.AddRange(workspace.Search(query).Take(MaxTasks).Select(t =>
            {
                var project = workspace.ProjectOf(t);
                return new Result
                {
                    Symbol = "\u2022", Color = project == null ? "Gray" : project.Color, Name = t.Title,
                    Detail = (project == null ? "" : project.Name + "  \u00b7  ") + Ui.NameOf(t.Status),
                    Open = () => OpenTask(t)
                };
            }));

            results.ItemsSource = found;
            results.SelectedIndex = found.Count > 0 ? 0 : -1;
            empty.Visibility = Ui.ShowIf(found.Count == 0);
            empty.Text = query == "" ? "Type to find a task" : "Nothing found";
        }
    }
}
