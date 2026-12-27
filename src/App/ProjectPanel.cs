using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Locus.Core;

namespace Locus.App
{
    /// <summary>The notes and links of a project. Closing the panel keeps the changes.</summary>
    sealed class ProjectPanel
    {
        private readonly Workspace workspace;
        private readonly TextBlock title;
        private readonly TextBox notes;
        private readonly TextBox input;
        private readonly TextBlock error;
        private readonly Panel list;

        private readonly List<string> links = new List<string>();
        private Project project;

        public ProjectPanel(Workspace workspace, Window window, Action close)
        {
            this.workspace = workspace;
            title = (TextBlock)window.FindName("ProjectTitle");
            notes = (TextBox)window.FindName("ProjectNotes");
            input = (TextBox)window.FindName("ProjectLinkInput");
            error = (TextBlock)window.FindName("ProjectLinkError");
            list = (Panel)window.FindName("ProjectLinks");
            ((Button)window.FindName("ProjectClose")).Click += (s, e) => close();
            input.TextChanged += (s, e) => ShowError("");
            input.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (input.Text.Trim() == "") close();
                else if (!AddLink()) ShowError("Enter a web address, or the full path of a folder or file.");
            };
        }

        public void Open(Project item)
        {
            project = item;
            title.Text = item.Name;
            notes.Text = item.Notes ?? "";
            links.Clear();
            links.AddRange(item.Links ?? new List<string>());
            input.Clear();
            ShowLinks();
            if (links.Count == 0) input.Focus();
            else notes.Focus();
        }

        public void Commit()
        {
            if (project == null) return;
            AddLink(); // Typed, but not confirmed with Enter.
            var saved = project;
            project = null;
            var newNotes = notes.Text.Trim() == "" ? null : notes.Text;
            if (newNotes != saved.Notes || !links.SequenceEqual(saved.Links ?? new List<string>()))
                workspace.SetProjectDetails(saved, newNotes, links);
        }

        private bool AddLink()
        {
            var link = Workspace.CleanLink(input.Text);
            if (link == null) return false;
            if (!links.Contains(link)) links.Add(link);
            input.Clear();
            ShowLinks();
            return true;
        }

        private void ShowError(string message)
        {
            error.Text = message;
            error.Visibility = Ui.ShowIf(message != "");
        }

        private void ShowLinks()
        {
            list.Children.Clear();
            foreach (var item in links)
            {
                var link = item;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var remove = Ui.Button(Ui.Icon("Close"), "Icon", "Remove " + link, () => { links.Remove(link); ShowLinks(); input.Focus(); });
                remove.ToolTip = "Remove";
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(Ui.LinkButton(link));
                list.Children.Add(row);
            }
        }
    }
}
