using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Locus.Core
{
    /// <summary>
    /// The projects and tasks as tables. It remembers what the tables contain, so that a save writes only the rows that differ.
    /// </summary>
    sealed class DocumentTables
    {
        /// <summary>
        /// Each step brings the tables to the next version, starting from an empty file. Never change a step that has been
        /// released: add a new one.
        /// </summary>
        private static readonly string[] Upgrades =
        {
            @"CREATE TABLE projects (
                id TEXT PRIMARY KEY NOT NULL,
                position INTEGER NOT NULL,
                name TEXT NOT NULL,
                color TEXT NOT NULL,
                collapsed INTEGER NOT NULL,
                archived INTEGER NOT NULL,
                pinned INTEGER NOT NULL,
                notes TEXT,
                created_at INTEGER NOT NULL,
                last_used_at INTEGER NOT NULL);
            CREATE TABLE project_links (
                project_id TEXT NOT NULL REFERENCES projects (id) ON DELETE CASCADE,
                position INTEGER NOT NULL,
                link TEXT NOT NULL,
                PRIMARY KEY (project_id, position)) WITHOUT ROWID;
            CREATE TABLE tasks (
                id TEXT PRIMARY KEY NOT NULL,
                position INTEGER NOT NULL,
                project_id TEXT REFERENCES projects (id),
                title TEXT NOT NULL,
                notes TEXT,
                status TEXT NOT NULL,
                priority TEXT,
                created_at INTEGER NOT NULL,
                completed_at INTEGER);
            CREATE TABLE task_tags (
                task_id TEXT NOT NULL REFERENCES tasks (id) ON DELETE CASCADE,
                position INTEGER NOT NULL,
                tag TEXT NOT NULL,
                PRIMARY KEY (task_id, position)) WITHOUT ROWID;
            CREATE TABLE task_steps (
                task_id TEXT NOT NULL REFERENCES tasks (id) ON DELETE CASCADE,
                position INTEGER NOT NULL,
                text TEXT NOT NULL,
                done INTEGER NOT NULL,
                PRIMARY KEY (task_id, position)) WITHOUT ROWID;
            CREATE TABLE task_images (
                task_id TEXT NOT NULL REFERENCES tasks (id) ON DELETE CASCADE,
                position INTEGER NOT NULL,
                file TEXT NOT NULL,
                PRIMARY KEY (task_id, position)) WITHOUT ROWID;",

            // TimeLog uses this table. The index on a condition makes sure that only one entry runs.
            @"CREATE TABLE time_entries (
                id TEXT PRIMARY KEY NOT NULL,
                title TEXT,
                project_id TEXT REFERENCES projects (id) ON DELETE SET NULL,
                task_id TEXT,
                started_at INTEGER NOT NULL,
                ended_at INTEGER CHECK (ended_at >= started_at),
                seen_at INTEGER NOT NULL);
            CREATE UNIQUE INDEX time_entries_running ON time_entries (ended_at IS NULL) WHERE ended_at IS NULL;
            CREATE INDEX time_entries_by_end ON time_entries (ended_at);
            CREATE INDEX time_entries_by_task ON time_entries (task_id);"
        };

        /// <summary>The space between two new positions, so that a card fits in between without moving the others.</summary>
        private const long Gap = 1 << 20;

        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>One row as it is in the database.</summary>
        private sealed class Saved<T>
        {
            public T Item;
            public long Position;
        }

        private readonly Database database;
        private readonly Dictionary<string, Saved<Project>> projects = new Dictionary<string, Saved<Project>>();
        private readonly Dictionary<string, Saved<TaskItem>> tasks = new Dictionary<string, Saved<TaskItem>>();

        public DocumentTables(Database database) { this.database = database; }

        /// <summary>Creates the tables in a new file, or brings older ones up to date.</summary>
        public void Upgrade()
        {
            var version = database.ReadNumber("PRAGMA user_version");
            if (version > Upgrades.Length) throw new NotSupportedException(Store.NewerVersion);
            for (; version < Upgrades.Length; version++)
                database.InTransaction(() => database.RunScript(Upgrades[version] + "PRAGMA user_version = " + (version + 1)));
        }

        // ---- Reading ----

        public Document Read()
        {
            var document = new Document();
            projects.Clear();
            tasks.Clear();
            database.Read("SELECT id, position, name, color, collapsed, archived, pinned, notes, created_at, last_used_at FROM projects ORDER BY position", row =>
            {
                var project = new Project
                {
                    Id = row.Text(0), Name = row.Text(2), Color = row.Text(3), Collapsed = row.Flag(4), Archived = row.Flag(5),
                    Pinned = row.Flag(6), Notes = row.Text(7), CreatedAt = ToTime(row.Number(8)), LastUsedAt = ToTime(row.Number(9))
                };
                document.Projects.Add(project);
                projects.Add(project.Id, new Saved<Project> { Item = project, Position = row.Number(1) });
            });
            database.Read("SELECT id, position, project_id, title, notes, status, priority, created_at, completed_at FROM tasks ORDER BY position", row =>
            {
                var task = new TaskItem
                {
                    Id = row.Text(0), ProjectId = row.Text(2), Title = row.Text(3), Notes = row.Text(4), StatusText = row.Text(5),
                    PriorityText = row.Text(6), CreatedAt = ToTime(row.Number(7)),
                    CompletedAt = row.IsNull(8) ? (DateTime?)null : ToTime(row.Number(8)), Tags = new List<string>()
                };
                document.Tasks.Add(task);
                tasks.Add(task.Id, new Saved<TaskItem> { Item = task, Position = row.Number(1) });
            });

            ReadList("SELECT project_id, link FROM project_links ORDER BY project_id, position", projects,
                (project, row) => (project.Links = project.Links ?? new List<string>()).Add(row.Text(1)));
            ReadList("SELECT task_id, tag FROM task_tags ORDER BY task_id, position", tasks, (task, row) => task.Tags.Add(row.Text(1)));
            ReadList("SELECT task_id, text, done FROM task_steps ORDER BY task_id, position", tasks,
                (task, row) => (task.Steps = task.Steps ?? new List<Step>()).Add(new Step { Text = row.Text(1), IsDone = row.Flag(2) }));
            ReadList("SELECT task_id, file FROM task_images ORDER BY task_id, position", tasks,
                (task, row) => (task.Images = task.Images ?? new List<string>()).Add(row.Text(1)));

            // The app changes the objects in the document, so what was saved needs its own. They share their texts.
            foreach (var saved in projects.Values) saved.Item = Copy(saved.Item);
            foreach (var saved in tasks.Values) saved.Item = Copy(saved.Item);
            return document;
        }

        /// <summary>The images of all saved tasks.</summary>
        public HashSet<string> ImageNames()
        {
            return new HashSet<string>(tasks.Values.Where(t => t.Item.Images != null).SelectMany(t => t.Item.Images), StringComparer.OrdinalIgnoreCase);
        }

        private void ReadList<T>(string sql, Dictionary<string, Saved<T>> owners, Action<T, Database.Row> add)
        {
            database.Read(sql, row =>
            {
                Saved<T> owner; // Another program can leave rows without one.
                if (owners.TryGetValue(row.Text(0), out owner)) add(owner.Item, row);
            });
        }

        // ---- Writing ----

        /// <summary>Writes the differences since the last read or write. When that fails, the next write includes them again.</summary>
        public void Write(Document document)
        {
            var changedProjects = Changes(document.Projects, projects, p => p.Id, Copy, Same);
            var changedTasks = Changes(document.Tasks, tasks, t => t.Id, Copy, Same);
            var goneProjects = Gone(document.Projects, projects, p => p.Id);
            var goneTasks = Gone(document.Tasks, tasks, t => t.Id);
            if (changedProjects.Count + changedTasks.Count + goneProjects.Count + goneTasks.Count == 0) return;

            // A task needs its project, so new projects come first and deleted ones last.
            database.InTransaction(() =>
            {
                foreach (var project in changedProjects) WriteProject(project, Find(projects, project.Item.Id));
                foreach (var id in goneTasks)
                {
                    // The time that was spent on it keeps its title. It keeps the id too, for undo.
                    database.Run("UPDATE time_entries SET title = ? WHERE task_id = ? AND title IS NULL", tasks[id].Item.Title, id);
                    database.Run("DELETE FROM tasks WHERE id = ?", id);
                }
                foreach (var task in changedTasks) WriteTask(task, Find(tasks, task.Item.Id));
                foreach (var id in goneProjects) database.Run("DELETE FROM projects WHERE id = ?", id);
            });

            foreach (var project in changedProjects) projects[project.Item.Id] = project;
            foreach (var task in changedTasks) tasks[task.Item.Id] = task;
            foreach (var id in goneProjects) projects.Remove(id);
            foreach (var id in goneTasks) tasks.Remove(id);
        }

        private void WriteProject(Saved<Project> row, Project old)
        {
            var project = row.Item;
            database.Run(@"INSERT INTO projects (id, position, name, color, collapsed, archived, pinned, notes, created_at, last_used_at)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
                ON CONFLICT (id) DO UPDATE SET position = excluded.position, name = excluded.name, color = excluded.color,
                    collapsed = excluded.collapsed, archived = excluded.archived, pinned = excluded.pinned, notes = excluded.notes,
                    created_at = excluded.created_at, last_used_at = excluded.last_used_at",
                project.Id, row.Position, project.Name, project.Color, project.Collapsed, project.Archived, project.Pinned,
                project.Notes, ToNumber(project.CreatedAt), ToNumber(project.LastUsedAt));

            if (SameList(project.Links, old == null ? null : old.Links, SameText)) return;
            database.Run("DELETE FROM project_links WHERE project_id = ?", project.Id);
            WriteList(project.Links, (i, link) => database.Run("INSERT INTO project_links (project_id, position, link) VALUES (?, ?, ?)", project.Id, i, link));
        }

        private void WriteTask(Saved<TaskItem> row, TaskItem old)
        {
            var task = row.Item;
            database.Run(@"INSERT INTO tasks (id, position, project_id, title, notes, status, priority, created_at, completed_at)
                VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
                ON CONFLICT (id) DO UPDATE SET position = excluded.position, project_id = excluded.project_id, title = excluded.title,
                    notes = excluded.notes, status = excluded.status, priority = excluded.priority,
                    created_at = excluded.created_at, completed_at = excluded.completed_at",
                task.Id, row.Position, task.ProjectId, task.Title, task.Notes, task.StatusText, task.PriorityText,
                ToNumber(task.CreatedAt), task.CompletedAt == null ? (object)null : ToNumber(task.CompletedAt.Value));
            // A deleted task that is back shows its own title again.
            if (old == null) database.Run("UPDATE time_entries SET title = NULL WHERE task_id = ? AND title = ?", task.Id, task.Title);

            if (!SameList(task.Tags, old == null ? null : old.Tags, SameText))
            {
                database.Run("DELETE FROM task_tags WHERE task_id = ?", task.Id);
                WriteList(task.Tags, (i, tag) => database.Run("INSERT INTO task_tags (task_id, position, tag) VALUES (?, ?, ?)", task.Id, i, tag));
            }
            if (!SameList(task.Steps, old == null ? null : old.Steps, SameStep))
            {
                database.Run("DELETE FROM task_steps WHERE task_id = ?", task.Id);
                WriteList(task.Steps, (i, step) => database.Run("INSERT INTO task_steps (task_id, position, text, done) VALUES (?, ?, ?, ?)", task.Id, i, step.Text, step.IsDone));
            }
            if (!SameList(task.Images, old == null ? null : old.Images, SameText))
            {
                database.Run("DELETE FROM task_images WHERE task_id = ?", task.Id);
                WriteList(task.Images, (i, file) => database.Run("INSERT INTO task_images (task_id, position, file) VALUES (?, ?, ?)", task.Id, i, file));
            }
        }

        private static void WriteList<T>(List<T> list, Action<int, T> write)
        {
            for (var i = 0; list != null && i < list.Count; i++) write(i, list[i]);
        }

        // ---- What changed ----

        private static T Find<T>(Dictionary<string, Saved<T>> saved, string id) where T : class
        {
            Saved<T> row;
            return saved.TryGetValue(id, out row) ? row.Item : null;
        }

        /// <summary>The rows to write. Moved and new items are among them, because their position differs.</summary>
        private static List<Saved<T>> Changes<T>(List<T> items, Dictionary<string, Saved<T>> saved, Func<T, string> idOf,
            Func<T, T> copy, Func<T, T, bool> same)
        {
            var old = new Saved<T>[items.Count];
            for (var i = 0; i < old.Length; i++) saved.TryGetValue(idOf(items[i]), out old[i]);
            var positions = Positions(old.Select(o => o == null ? (long?)null : o.Position).ToArray());

            var changes = new List<Saved<T>>();
            for (var i = 0; i < old.Length; i++)
                if (old[i] == null || old[i].Position != positions[i] || !same(old[i].Item, items[i]))
                    changes.Add(new Saved<T> { Item = copy(items[i]), Position = positions[i] });
            return changes;
        }

        private static List<string> Gone<T>(List<T> items, Dictionary<string, Saved<T>> saved, Func<T, string> idOf)
        {
            var ids = new HashSet<string>(items.Select(idOf));
            return saved.Keys.Where(id => !ids.Contains(id)).ToList();
        }

        /// <summary>
        /// Gives each item in a list a position, so that sorting by it returns the same list. As many as possible keep their
        /// old one: moving one card then changes one row, not every row below it.
        /// </summary>
        internal static long[] Positions(long?[] old)
        {
            // The longest increasing series keeps its positions. ends[n] is the item where the best series of n + 1 items ends.
            var ends = new List<int>();
            var previous = new int[old.Length];
            for (var i = 0; i < old.Length; i++)
            {
                if (old[i] == null) continue;
                int low = 0, high = ends.Count;
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (old[ends[middle]] < old[i]) low = middle + 1;
                    else high = middle;
                }
                previous[i] = low == 0 ? -1 : ends[low - 1];
                if (low == ends.Count) ends.Add(i);
                else ends[low] = i;
            }
            var keeps = new bool[old.Length];
            for (var i = ends.Count == 0 ? -1 : ends[ends.Count - 1]; i >= 0; i = previous[i]) keeps[i] = true;

            // The others are spread out between their neighbours.
            var positions = new long[old.Length];
            for (var i = 0; i < old.Length; i++)
            {
                if (keeps[i])
                {
                    positions[i] = old[i].Value;
                    continue;
                }
                var end = i;
                while (end < old.Length && !keeps[end]) end++;
                var count = end - i;
                var step = Gap;
                if (i > 0 && end < old.Length) step = Math.Min(Gap, (old[end].Value - positions[i - 1]) / (count + 1));
                if (step <= 0) return old.Select((o, n) => n * Gap).ToArray(); // No room left, so start over.

                var before = i > 0 ? positions[i - 1] : end < old.Length ? old[end].Value - step * (count + 1) : -step;
                for (; i < end; i++) positions[i] = before += step;
                i--;
            }
            return positions;
        }

        // ---- Comparing and copying ----

        /// <summary>Whether two documents are the same once they are saved.</summary>
        public static bool Same(Document a, Document b)
        {
            return SameList(a.Projects, b.Projects, Same) && SameList(a.Tasks, b.Tasks, Same);
        }

        private static bool Same(Project a, Project b)
        {
            return a.Id == b.Id && SameText(a.Name, b.Name) && a.Color == b.Color && a.Collapsed == b.Collapsed
                && a.Archived == b.Archived && a.Pinned == b.Pinned && SameText(a.Notes, b.Notes)
                && ToNumber(a.CreatedAt) == ToNumber(b.CreatedAt) && ToNumber(a.LastUsedAt) == ToNumber(b.LastUsedAt)
                && SameList(a.Links, b.Links, SameText);
        }

        private static bool Same(TaskItem a, TaskItem b)
        {
            return a.Id == b.Id && a.ProjectId == b.ProjectId && SameText(a.Title, b.Title) && SameText(a.Notes, b.Notes)
                && a.Status == b.Status && a.Priority == b.Priority && ToNumber(a.CreatedAt) == ToNumber(b.CreatedAt)
                && a.CompletedAt.HasValue == b.CompletedAt.HasValue
                && (a.CompletedAt == null || ToNumber(a.CompletedAt.Value) == ToNumber(b.CompletedAt.Value))
                && SameList(a.Tags, b.Tags, SameText) && SameList(a.Steps, b.Steps, SameStep) && SameList(a.Images, b.Images, SameText);
        }

        private static bool SameStep(Step a, Step b) { return a.IsDone == b.IsDone && SameText(a.Text, b.Text); }

        /// <summary>The database replaces half an emoji, which .NET allows in a text, with a replacement character.</summary>
        private static bool SameText(string a, string b)
        {
            return a == b || (a != null && b != null && Encoding.UTF8.GetBytes(a).SequenceEqual(Encoding.UTF8.GetBytes(b)));
        }

        /// <summary>No list is the same as an empty one, because the tables don't know the difference.</summary>
        private static bool SameList<T>(List<T> a, List<T> b, Func<T, T, bool> same)
        {
            var count = a == null ? 0 : a.Count;
            if (count != (b == null ? 0 : b.Count)) return false;
            for (var i = 0; i < count; i++) if (!same(a[i], b[i])) return false;
            return true;
        }

        private static Project Copy(Project project)
        {
            return new Project
            {
                Id = project.Id, Name = project.Name, Color = project.Color, Collapsed = project.Collapsed, Archived = project.Archived,
                Pinned = project.Pinned, Notes = project.Notes, CreatedAt = project.CreatedAt, LastUsedAt = project.LastUsedAt,
                Links = Workspace.NullIfEmpty(project.Links)
            };
        }

        private static TaskItem Copy(TaskItem task)
        {
            return new TaskItem
            {
                Id = task.Id, ProjectId = task.ProjectId, Title = task.Title, Notes = task.Notes, Status = task.Status,
                Priority = task.Priority, CreatedAt = task.CreatedAt, CompletedAt = task.CompletedAt,
                Tags = Workspace.NullIfEmpty(task.Tags), Images = Workspace.NullIfEmpty(task.Images),
                Steps = task.Steps == null ? null : task.Steps.Select(s => new Step { Text = s.Text, IsDone = s.IsDone }).ToList()
            };
        }

        // ---- Times are saved as milliseconds since 1970, in UTC ----

        internal static long ToNumber(DateTime time)
        {
            var utc = time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time;
            return (utc.Ticks - Epoch.Ticks) / TimeSpan.TicksPerMillisecond;
        }

        internal static DateTime ToTime(long number)
        {
            var first = (DateTime.MinValue.Ticks - Epoch.Ticks) / TimeSpan.TicksPerMillisecond;
            var last = (DateTime.MaxValue.Ticks - Epoch.Ticks) / TimeSpan.TicksPerMillisecond;
            return Epoch.AddTicks(Math.Max(first, Math.Min(last, number)) * TimeSpan.TicksPerMillisecond);
        }
    }
}
