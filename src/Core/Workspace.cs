using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Locus.Core
{
    /// <summary>Everything that the task editor can change at once.</summary>
    public sealed class TaskDetails
    {
        public string Title { get; set; }
        public string Notes { get; set; }
        public Project Project { get; set; }
        public IEnumerable<string> Tags { get; set; }
        public Priority Priority { get; set; }
        public IEnumerable<Step> Steps { get; set; }
        public IEnumerable<string> Images { get; set; }
    }

    /// <summary>Every rule about projects and tasks. The UI changes data only through this class.</summary>
    public sealed class Workspace
    {
        public static readonly TimeSpan DoneWindow = TimeSpan.FromDays(7);

        private static readonly string[] Palette =
        {
            "#5B7CFA", "#22B39A", "#F08C4A", "#E8618C", "#3BA7E5", "#9A6CF0", "#DDA92E", "#5FB35A"
        };

        /// <summary>The same tag always gets the same colour.</summary>
        public static string TagColor(string tag)
        {
            return Palette[tag.Aggregate(7, (hash, c) => (hash * 31 + c) & 0xFFFFFF) % Palette.Length];
        }

        /// <summary>
        /// Only "#RRGGBB" and "#RGB". WPF reads more than that: "ContextColor" followed by an address would download a file.
        /// </summary>
        public static bool IsColor(string text)
        {
            return text != null && Regex.IsMatch(text, @"^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6})\z");
        }

        private readonly Document document;
        private readonly Func<DateTime> utcNow;

        /// <summary>Raised after each change, so the app can save and redraw.</summary>
        public event EventHandler Changed;

        public Workspace(Document document, Func<DateTime> utcNow = null)
        {
            this.document = document;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public Document Document { get { return document; } }

        /// <summary>The colour the next new project will get: the least used one.</summary>
        public string NextColor
        {
            get { return Palette.OrderBy(c => document.Projects.Count(p => p.Color == c)).First(); }
        }

        // ---- Projects ----

        /// <summary>Pinned projects first.</summary>
        public IEnumerable<Project> ActiveProjects
        {
            get { return document.Projects.Where(p => !p.Archived).OrderByDescending(p => p.Pinned); }
        }

        /// <summary>Matches the exact name first, then the typed form ("client-a" finds "Client A").</summary>
        public Project FindProject(string name)
        {
            var trimmed = (name ?? "").Trim();
            var slug = CaptureParser.Slug(trimmed);
            return document.Projects.FirstOrDefault(p => SameText(p.Name, trimmed))
                ?? document.Projects.FirstOrDefault(p => slug != "" && CaptureParser.Slug(p.Name) == slug);
        }

        public Project AddProject(string name)
        {
            var project = CreateProject(name);
            OnChanged();
            return project;
        }

        public void RenameProject(Project project, string name)
        {
            project.Name = CheckProjectName(name, project);
            OnChanged();
        }

        public void SetArchived(Project project, bool archived)
        {
            project.Archived = archived;
            OnChanged();
        }

        public void SetCollapsed(Project project, bool collapsed)
        {
            project.Collapsed = collapsed;
            OnChanged();
        }

        public void SetPinned(Project project, bool pinned)
        {
            project.Pinned = pinned;
            OnChanged();
        }

        public void SetProjectDetails(Project project, string notes, IEnumerable<string> links)
        {
            project.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes;
            project.Links = NullIfEmpty(links);
            OnChanged();
        }

        /// <summary>
        /// Turns typed text into a web address or an absolute path, or returns null when it is neither. "example.com/a" gets
        /// "https://", and the quotes that "Copy as path" adds are removed.
        /// </summary>
        public static string CleanLink(string text)
        {
            var link = (text ?? "").Trim().Trim('"').Trim();
            if (link == "") return null;
            if (link.StartsWith(@"\\") || (link.Length > 2 && char.IsLetter(link[0]) && link[1] == ':' && (link[2] == '\\' || link[2] == '/')))
                return link;
            if (link.Any(char.IsWhiteSpace)) return null;

            Uri address;
            if (link.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                var host = link.Split('/', '?', '#')[0];
                if (!host.Contains(".") && !host.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)) return null;
                link = "https://" + link;
            }
            var isWeb = Uri.TryCreate(link, UriKind.Absolute, out address) && address.Host != ""
                && (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps);
            return isWeb ? link : null;
        }

        public bool HasTasks(Project project)
        {
            return document.Tasks.Any(t => t.ProjectId == project.Id);
        }

        /// <summary>Only for projects without tasks. Archive the others.</summary>
        public void DeleteProject(Project project)
        {
            if (HasTasks(project)) throw new ArgumentException("This project still has tasks.");
            document.Projects.Remove(project);
            OnChanged();
        }

        /// <summary>
        /// Places a project above another one, or last when <paramref name="before"/> is null. Among pinned projects it gets
        /// pinned, and among the others it loses its pin. On the border between them it stays as it is.
        /// </summary>
        public void MoveProject(Project project, Project before)
        {
            if (project == before) return;
            var others = ActiveProjects.Where(p => p != project).ToList();
            var index = before == null ? others.Count : others.IndexOf(before);
            var above = index > 0 ? others[index - 1] : null;
            if (before != null && before.Pinned) project.Pinned = true;
            else if (above != null && !above.Pinned) project.Pinned = false;

            // The last of the pinned ones: "above the first other project" would put it before pins further down the list.
            if (project.Pinned && before != null && !before.Pinned) before = null;
            MoveInList(document.Projects, project, before);
            OnChanged();
        }

        /// <summary>Best matches for the text after '@'. Closer matches first, then recently used.</summary>
        public List<Project> SuggestProjects(string typed, bool includeArchived = false)
        {
            var slug = CaptureParser.Slug(typed);
            return document.Projects
                .Where(p => includeArchived || !p.Archived)
                .Select(p => new { Project = p, Rank = MatchRank(CaptureParser.Slug(p.Name), slug) })
                .Where(m => m.Rank >= 0)
                .OrderBy(m => m.Rank)
                .ThenByDescending(m => m.Project.LastUsedAt)
                .Select(m => m.Project)
                .ToList();
        }

        // ---- Tasks ----

        public Capture Parse(string text)
        {
            return CaptureParser.Parse(text, name => FindProject(name) != null, name => AllTags().Contains(name));
        }

        /// <summary>
        /// Adds a captured task at the end of its column. Without a "@project" it goes to the fallback. Creates the project if it is new and brings it
        /// back if it was archived. Returns null when there is no title.
        /// </summary>
        public TaskItem Add(Capture capture, Project fallback = null, Status status = Status.Todo, IEnumerable<string> images = null)
        {
            if (string.IsNullOrWhiteSpace(capture.Title)) return null;

            var project = fallback;
            if (capture.Project != null)
                project = FindProject(capture.Project) ?? CreateProject(capture.Project);
            if (project != null)
            {
                project.Archived = false;
                Touch(project);
            }

            var task = new TaskItem
            {
                Id = NewId(),
                Title = capture.Title.Trim(),
                ProjectId = IdOf(project),
                Tags = CleanTags(capture.Tags),
                Priority = capture.Priority,
                Images = NullIfEmpty(images),
                Status = status,
                CreatedAt = utcNow(),
                CompletedAt = status == Status.Done ? utcNow() : (DateTime?)null
            };
            document.Tasks.Add(task);
            OnChanged();
            return task;
        }

        public void EditTask(TaskItem task, TaskDetails details)
        {
            if (string.IsNullOrWhiteSpace(details.Title)) throw new ArgumentException("A task needs a title.");
            task.Title = details.Title.Trim();
            task.Notes = string.IsNullOrWhiteSpace(details.Notes) ? null : details.Notes;
            task.ProjectId = IdOf(details.Project);
            task.Tags = CleanTags(details.Tags);
            task.Priority = details.Priority;
            task.Steps = NullIfEmpty((details.Steps ?? Enumerable.Empty<Step>()).Where(s => !string.IsNullOrWhiteSpace(s.Text))
                .Select(s => new Step { Text = s.Text.Trim(), IsDone = s.IsDone }));
            task.Images = NullIfEmpty(details.Images);
            Touch(details.Project);
            OnChanged();
        }

        public void SetPriority(TaskItem task, Priority priority)
        {
            task.Priority = priority;
            Touch(ProjectOf(task));
            OnChanged();
        }

        public void AddImages(TaskItem task, IEnumerable<string> images)
        {
            task.Images = NullIfEmpty((task.Images ?? new List<string>()).Concat(images));
            Touch(ProjectOf(task));
            OnChanged();
        }

        /// <summary>Drops a task above another one, or last when <paramref name="before"/> is null.</summary>
        public void MoveTask(TaskItem task, Project project, Status status, TaskItem before)
        {
            MoveInList(document.Tasks, task, before);
            if (status != Status.Done) task.CompletedAt = null;
            else if (task.Status != Status.Done) task.CompletedAt = utcNow();
            task.ProjectId = IdOf(project);
            task.Status = status;
            Touch(project);
            OnChanged();
        }

        /// <summary>Returns the task's old position, which <see cref="RestoreTask"/> needs for undo.</summary>
        public int DeleteTask(TaskItem task)
        {
            var index = document.Tasks.IndexOf(task);
            if (index < 0) throw new ArgumentException("The task is not on the board.");
            document.Tasks.RemoveAt(index);
            OnChanged();
            return index;
        }

        public void RestoreTask(TaskItem task, int index)
        {
            // The project can be gone if it was deleted after the task.
            if (document.Projects.All(p => p.Id != task.ProjectId)) task.ProjectId = null;
            document.Tasks.Insert(Math.Min(index, document.Tasks.Count), task);
            OnChanged();
        }

        /// <summary>One board cell. Done shows only recent tasks, newest first.</summary>
        public List<TaskItem> Column(Project project, Status status)
        {
            var id = IdOf(project);
            var tasks = document.Tasks.Where(t => t.ProjectId == id && t.Status == status);
            if (status != Status.Done) return tasks.ToList();

            var since = utcNow() - DoneWindow;
            return tasks.Where(t => t.CompletedAt >= since).OrderByDescending(t => t.CompletedAt).ToList();
        }

        /// <summary>Finds tasks containing every word, archived projects and old Done tasks included.</summary>
        public List<TaskItem> Search(string query)
        {
            var words = (query ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return new List<TaskItem>();

            var names = document.Projects.ToDictionary(p => p.Id, p => p.Name);
            return document.Tasks
                .Where(t =>
                {
                    var project = t.ProjectId == null ? "" : names[t.ProjectId];
                    var steps = t.Steps == null ? "" : string.Join("\n", t.Steps.Select(s => s.Text));
                    var text = string.Join("\n", t.Title, t.Notes, project, string.Join("\n", t.Tags), steps);
                    return words.All(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
                })
                .OrderBy(t => t.Status == Status.Done)
                .ToList();
        }

        public List<string> AllTags()
        {
            return document.Tasks.SelectMany(t => t.Tags).Distinct().OrderBy(t => t).ToList();
        }

        /// <summary>Tags that still have work left, for the sidebar.</summary>
        public List<string> OpenTags()
        {
            var archived = new HashSet<string>(document.Projects.Where(p => p.Archived).Select(p => p.Id));
            return document.Tasks
                .Where(t => t.Status != Status.Done && (t.ProjectId == null || !archived.Contains(t.ProjectId)))
                .SelectMany(t => t.Tags).Distinct().OrderBy(t => t).ToList();
        }

        public Project ProjectOf(TaskItem task)
        {
            return document.Projects.FirstOrDefault(p => p.Id == task.ProjectId);
        }

        // ---- Helpers ----

        private Project CreateProject(string name)
        {
            var project = new Project
            {
                Id = NewId(),
                Name = CheckProjectName(name, null),
                Color = NextColor,
                CreatedAt = utcNow(),
                LastUsedAt = utcNow()
            };
            document.Projects.Add(project);
            return project;
        }

        private string CheckProjectName(string name, Project current)
        {
            var trimmed = (name ?? "").Trim();
            if (trimmed == "") throw new ArgumentException("A project needs a name.");
            var slug = CaptureParser.Slug(trimmed);
            if (slug == "") throw new ArgumentException("Use at least one letter or number.");
            var clash = document.Projects.FirstOrDefault(p => p != current && CaptureParser.Slug(p.Name) == slug);
            if (clash != null)
                throw new ArgumentException(SameText(clash.Name, trimmed)
                    ? "You already have a project called " + clash.Name + "."
                    : "Too close to " + clash.Name + ". You would type @" + slug + " for both.");
            return trimmed;
        }

        private void Touch(Project project)
        {
            if (project != null) project.LastUsedAt = utcNow();
        }

        internal static List<T> NullIfEmpty<T>(IEnumerable<T> items)
        {
            var list = items == null ? null : items.ToList();
            return list == null || list.Count == 0 ? null : list;
        }

        private static bool MoveInList<T>(List<T> list, T item, T before) where T : class
        {
            if (item == before) return false;
            if (!list.Contains(item) || (before != null && !list.Contains(before)))
                throw new ArgumentException("The item is not in the list.");
            list.Remove(item);
            list.Insert(before == null ? list.Count : list.IndexOf(before), item);
            return true;
        }

        private static int MatchRank(string slug, string typed)
        {
            if (slug == typed) return 0;
            if (slug.StartsWith(typed, StringComparison.Ordinal)) return 1;
            if (slug.Contains("-" + typed)) return 2;
            if (slug.Contains(typed)) return 3;

            var next = 0;
            foreach (var c in slug)
                if (next < typed.Length && c == typed[next]) next++;
            return next == typed.Length ? 4 : -1;
        }

        internal static List<string> CleanTags(IEnumerable<string> tags)
        {
            var clean = new List<string>();
            foreach (var tag in tags ?? Enumerable.Empty<string>())
                if (!string.IsNullOrWhiteSpace(tag)) CaptureParser.AddTag(clean, tag.Trim());
            return clean;
        }

        private static bool SameText(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static string IdOf(Project project) { return project == null ? null : project.Id; }

        internal static string NewId() { return Guid.NewGuid().ToString("N"); }

        private void OnChanged()
        {
            var handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
