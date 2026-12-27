using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Locus.Core;

namespace Locus.App
{
    /// <summary>One row per project, to see where the work is and which projects were forgotten.</summary>
    sealed class Overview
    {
        private const int ForgottenDays = 14;
        private static readonly double[] Widths = { 72, 72, 72, 96, 112 };
        private static readonly string[] Titles = { "Backlog", "To do", "Doing", "Done, 7 days", "Last change" };

        private readonly Workspace workspace;
        private readonly Panel rows;
        private readonly Border heading;

        public Action<Project> OpenProject;
        public Func<Project, ContextMenu> ProjectMenu;

        public Overview(Workspace workspace, Panel rows, Border heading)
        {
            this.workspace = workspace;
            this.rows = rows;
            this.heading = heading;
            heading.Child = Row(Ui.Text("Project", "SmallMuted"), Titles.Select(t => Ui.Text(t, "SmallMuted")));
        }

        public void Show()
        {
            rows.Children.Clear();
            var projects = workspace.ActiveProjects.ToList();
            foreach (var project in projects) rows.Children.Add(ProjectRow(project));
            if (Board.AllColumns.Any(s => workspace.Column(null, s).Count > 0)) rows.Children.Add(ProjectRow(null));
            heading.Visibility = Ui.ShowIf(rows.Children.Count > 0);
        }

        public bool IsEmpty { get { return rows.Children.Count == 0; } }

        private Tile ProjectRow(Project project)
        {
            var tasks = Board.AllColumns.ToDictionary(s => s, s => workspace.Column(project, s));
            var doing = tasks[Status.Doing];

            var name = new DockPanel();
            var dot = Ui.Dot(project);
            dot.Margin = new Thickness(0, 0, 10, 0);
            name.Children.Add(dot);
            var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Ui.Text(Ui.NameOf(project), "Title");
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            lines.Children.Add(title);
            if (doing.Count > 0) lines.Children.Add(Ui.Text(string.Join(", ", doing.Select(t => t.Title)), "NotesLine"));
            name.Children.Add(lines);

            var cells = new[] { Status.Backlog, Status.Todo, Status.Doing, Status.Done }.Select(s => Count(tasks[s].Count)).ToList();
            cells.Add(LastChange(project, tasks[Status.Todo].Count + doing.Count > 0));

            var row = new Tile { Content = Row(name, cells) }.Styled("OverviewTile").Named(Ui.NameOf(project));
            AutomationProperties.SetHelpText(row, string.Join(", ", Titles.Take(4).Zip(cells, (t, c) => t + " " + c.Text)));
            row.Click += () => OpenProject(project);
            if (project != null) row.ContextMenu = ProjectMenu(project);
            return row;
        }

        private static TextBlock Count(int count)
        {
            var text = Ui.Text(count.ToString(), "Muted");
            if (count > 0) text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            else text.Opacity = 0.6;
            return text;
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

        private static Grid Row(FrameworkElement name, IEnumerable<TextBlock> cells)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var width in Widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            grid.Children.Add(name);
            var column = 1;
            foreach (var cell in cells)
            {
                cell.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(cell, column++);
                grid.Children.Add(cell);
            }
            return grid;
        }
    }
}
