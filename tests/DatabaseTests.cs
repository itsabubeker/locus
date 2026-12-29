using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Locus.Core;

/// <summary>Tests of locus.db: saving, moving the old files, damage and backups.</summary>
static partial class Tests
{
    // ---- Saving ----

    public static void Every_field_survives_saving()
    {
        InFolder((store, folder) =>
        {
            var document = FullDocument();
            store.Save(document);
            Same(document, folder);
        });
    }

    public static void First_start_makes_the_folder()
    {
        InFolder((unused, parent) =>
        {
            var folder = Path.Combine(parent, "new");
            using (var store = new Store(folder))
            {
                Equal(0, store.Load().Document.Tasks.Count);
                var time = new TimeLog(store, () => now);
                Equal(0, time.Days(now, 7)[0].Slices.Count);
                Equal(false, Directory.Exists(folder));
                time.Start("Works");
                store.Save(FullDocument());
            }
            Same(FullDocument(), folder);
        });
    }

    public static void Any_series_of_changes_is_saved()
    {
        InFolder((store, folder) =>
        {
            var random = new Random(1);
            var w = New();
            for (var i = 0; i < 6; i++) w.AddProject("P" + i);
            for (var i = 0; i < 150; i++)
            {
                now = now.AddMinutes(1);
                var tasks = w.Document.Tasks;
                var projects = w.Document.Projects;
                var task = tasks.Count == 0 ? null : tasks[random.Next(tasks.Count)];
                var project = projects[random.Next(projects.Count)];
                var other = projects[random.Next(projects.Count)];
                var choice = random.Next(8);
                if (task == null || choice < 2) w.Add(w.Parse("Task " + i + " #t" + i % 3), project, (Status)random.Next(4), i % 4 == 0 ? new[] { i + ".png" } : null);
                else if (choice < 5) w.MoveTask(task, random.Next(5) == 0 ? null : project, (Status)random.Next(4), random.Next(3) == 0 ? null : tasks[random.Next(tasks.Count)]);
                else if (choice == 5) w.EditTask(task, new TaskDetails
                    {
                        Title = "Edited " + i, Project = project, Tags = new[] { "x" + i % 5 }, Steps = new[] { new Step { Text = "s", IsDone = i % 2 == 0 } }
                    });
                else if (choice == 6)
                {
                    var index = w.DeleteTask(task);
                    if (i % 2 == 0) store.Save(w.Document);
                    if (i % 4 != 1) w.RestoreTask(task, index);
                }
                else if (!w.HasTasks(project)) w.DeleteProject(project);
                else w.MoveProject(project, other);
                if (projects.Count < 3) w.AddProject("New " + i);

                store.Save(w.Document);
                if (i % 10 == 0) Same(w.Document, folder);
            }
            Same(w.Document, folder);
        });
    }

    public static void Moving_a_card_writes_only_that_card()
    {
        InFolder((store, folder) =>
        {
            var w = New();
            for (var i = 0; i < 20; i++) Add(w, "Task " + i);
            store.Save(w.Document);
            var before = SavedPositions(folder);
            var card = w.Document.Tasks[3];
            w.MoveTask(card, null, Status.Doing, null);
            w.DeleteTask(w.Document.Tasks[10]);
            store.Save(w.Document);
            var after = SavedPositions(folder);
            Equal(card.Id, after.Single(p => before[p.Key] != p.Value).Key);
            Equal(19, after.Count);
        });
    }

    public static void Positions_change_as_little_as_possible()
    {
        const long gap = 1 << 20;
        Equal("0 1 2", Gaps(null, null, null));
        Equal("0 1 2", Gaps(0, gap, null));
        Equal("-1 0 1", Gaps(null, 0, gap));
        Equal("-1 0 1", Gaps(2 * gap, 0, gap)); // The last one moved to the top.
        Equal("0 1 2 3", Gaps(0, gap, 2 * gap, gap));
        Equal("5,7,10", string.Join(",", DocumentTables.Positions(new long?[] { 5, null, 10 })));
        Equal("0 1 2", Gaps(5, null, 6)); // No room between them.
        Equal("", Gaps());
    }

    static string Gaps(params long?[] old) { return string.Join(" ", DocumentTables.Positions(old).Select(p => p / (1 << 20))); }

    static Dictionary<string, long> SavedPositions(string folder)
    {
        var positions = new Dictionary<string, long>();
        using (var database = new Database(Path.Combine(folder, "locus.db")))
            database.Read("SELECT id, position FROM tasks", row => positions.Add(row.Text(0), row.Number(1)));
        return positions;
    }

    public static void Failed_save_is_included_in_the_next_one()
    {
        InFolder((store, folder) =>
        {
            var w = New();
            store.Save(w.Document);
            Add(w, "First");
            store.Save(w.Document);
            using (var other = new Database(Path.Combine(folder, "locus.db")))
            {
                other.Run("BEGIN IMMEDIATE");
                Add(w, "Missed @home #tag");
                Throws<DatabaseException>(() => store.Save(w.Document));
                other.Run("ROLLBACK");
            }
            Add(w, "Third");
            store.Save(w.Document);
            Same(w.Document, folder);
        });
    }

    public static void Half_a_transaction_is_never_saved()
    {
        InFolder((store, folder) =>
        {
            using (var database = new Database(Path.Combine(folder, "x.db")))
            {
                database.RunScript("CREATE TABLE t (n INTEGER NOT NULL)");
                Throws<DatabaseException>(() => database.InTransaction(() =>
                {
                    database.Run("INSERT INTO t VALUES (?)", 1);
                    database.Run("INSERT INTO t VALUES (?)", new object[] { null });
                }));
                Equal(0L, database.ReadNumber("SELECT count(*) FROM t"));
                database.InTransaction(() => database.Run("INSERT INTO t VALUES (?)", 2));
                Equal(2L, database.ReadNumber("SELECT n FROM t"));
            }
        });
    }

    // ---- Moving the old files ----

    static string OldFile(string folder) { return Path.Combine(folder, "locus.json"); }

    public static void Old_files_move_to_the_database()
    {
        InFolder((store, folder) =>
        {
            var document = FullDocument();
            JsonFile.Write(OldFile(folder), document, null);
            JsonFile.Write(Path.Combine(folder, "locus.backup.json"), new Document(), null);
            var json = File.ReadAllText(OldFile(folder));

            var result = store.Load();
            Equal(null, result.DamagedFile);
            Equal(false, result.FromBackup);
            Equal(true, DocumentTables.Same(document, result.Document));
            Same(document, folder);
            Equal(0, Directory.GetFiles(folder, "*.json").Length);
            Equal(json, File.ReadAllText(Path.Combine(folder, "before-sqlite", "locus.json")));
            Equal(true, File.Exists(Path.Combine(folder, "before-sqlite", "locus.backup.json")));
            Equal(false, File.Exists(Path.Combine(folder, "locus.db.new")));
        });
    }

    public static void Interrupted_move_starts_again()
    {
        InFolder((store, folder) =>
        {
            var document = FullDocument();
            JsonFile.Write(OldFile(folder), document, null);
            File.WriteAllText(Path.Combine(folder, "locus.db.new"), "half a file");
            File.WriteAllText(Path.Combine(folder, "locus.db.new-journal"), "half a journal");
            Equal(true, DocumentTables.Same(document, store.Load().Document));
        });
    }

    public static void Failed_move_leaves_the_old_files()
    {
        InFolder((store, folder) =>
        {
            JsonFile.Write(OldFile(folder), FullDocument(), null);
            var blocker = Path.Combine(folder, "locus.db.new");
            using (File.Open(blocker, FileMode.Create, FileAccess.Write, FileShare.None))
                Throws<IOException>(() => store.Load());
            Equal(true, File.Exists(OldFile(folder)));
            Equal(false, File.Exists(Path.Combine(folder, "locus.db")));
            Equal(true, DocumentTables.Same(FullDocument(), store.Load().Document));
        });
    }

    public static void Database_wins_from_old_files_that_stayed()
    {
        InFolder((store, folder) =>
        {
            var document = FullDocument();
            JsonFile.Write(OldFile(folder), document, null);
            store.Load();
            JsonFile.Write(OldFile(folder), new Document(), null);
            Equal(true, DocumentTables.Same(document, store.Load().Document));
            Equal(false, File.Exists(OldFile(folder)));
            Equal(2, Directory.GetFiles(Path.Combine(folder, "before-sqlite")).Length); // The first one isn't replaced.
        });
    }

    public static void Odd_text_and_double_ids_move_too()
    {
        InFolder((store, folder) =>
        {
            File.WriteAllText(OldFile(folder),
                "{\"version\":2,\"tasks\":[{\"id\":\"a\",\"title\":\"Half \\ud83d emoji\"},{\"id\":\"a\",\"title\":\"\"},{\"id\":\"\",\"title\":\"\\ud83d\\ude00\",\"createdAt\":\"2026-01-01T10:00:00.000+02:00\"}]}");
            var tasks = store.Load().Document.Tasks;
            Equal("Half \ufffd emoji||\ud83d\ude00", string.Join("|", tasks.Select(t => t.Title)));
            Equal(3, tasks.Select(t => t.Id).Distinct().Count());
            Equal(new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc), tasks[2].CreatedAt);
        });
    }

    // ---- Damage and backups ----

    public static void Damaged_database_is_kept_and_backup_used()
    {
        var damages = new Action<string>[]
        {
            file => File.WriteAllText(file, ""),
            file => File.WriteAllText(file, "\0\0\0\0"),
            file => File.WriteAllText(file, new string('x', 5000)),
            file => File.WriteAllBytes(file, File.ReadAllBytes(file).Take(9000).ToArray()),
            file => File.WriteAllBytes(file, File.ReadAllBytes(file).Select((b, i) => i > 4096 && i % 4096 < 200 ? (byte)0x55 : b).ToArray()),
            file => { using (var database = new Database(file)) database.Run("UPDATE tasks SET status = 'what'"); }
        };
        foreach (var damage in damages)
            InFolder((store, folder) =>
            {
                var w = New();
                Add(w, "First");
                store.Save(w.Document);
                Add(w, "Second");
                store.Save(w.Document); // The first save of the day that has something to back up.
                store.Dispose();
                damage(Path.Combine(folder, "locus.db"));
                File.WriteAllText(Path.Combine(folder, "locus.db-journal"), "old journal");
                var content = File.ReadAllBytes(Path.Combine(folder, "locus.db"));

                var result = store.Load();
                Equal(true, result.FromBackup);
                Equal("First", result.Document.Tasks.Single().Title);
                Equal(true, content.SequenceEqual(File.ReadAllBytes(result.DamagedFile)));

                w = new Workspace(result.Document, () => now);
                Add(w, "Third");
                store.Save(w.Document);
                Same(w.Document, folder);
            });
    }

    public static void Damaged_database_without_backup_starts_empty()
    {
        InFolder((store, folder) =>
        {
            File.WriteAllText(Path.Combine(folder, "locus.db"), "oops");
            var result = store.Load();
            Equal(false, result.FromBackup);
            Equal("oops", File.ReadAllText(result.DamagedFile));
            Equal(0, result.Document.Tasks.Count);
            var w = new Workspace(result.Document, () => now);
            Add(w, "New start");
            store.Save(w.Document);
            Same(w.Document, folder);
        });
    }

    public static void Seven_backups_are_kept_and_a_bad_one_is_skipped()
    {
        InFolder((store, folder) =>
        {
            var backups = Directory.CreateDirectory(Path.Combine(folder, "backups")).FullName;
            var w = New();
            Add(w, "First");
            store.Save(w.Document);
            store.Dispose();
            for (var day = 1; day <= 9; day++) File.Copy(Path.Combine(folder, "locus.db"), Path.Combine(backups, "locus-2020-01-0" + day + ".db"));
            Add(w, "Second");
            store.Load();
            store.Save(w.Document);
            store.Save(w.Document);

            var files = Directory.GetFiles(backups).Select(Path.GetFileName).OrderBy(f => f).ToList();
            Equal(7, files.Count);
            Equal("locus-2020-01-04.db", files[0]);
            Equal("locus-" + DateTime.Today.ToString("yyyy-MM-dd") + ".db", files[6]);

            store.Dispose();
            File.WriteAllText(Path.Combine(backups, files[6]), "bad backup");
            File.WriteAllText(Path.Combine(folder, "locus.db"), "bad file");
            Equal("First", store.Load().Document.Tasks.Single().Title);
        });
    }

    public static void Newer_database_is_refused_and_untouched()
    {
        InFolder((store, folder) =>
        {
            store.Save(FullDocument());
            store.Dispose();
            var file = Path.Combine(folder, "locus.db");
            using (var database = new Database(file)) database.Run("PRAGMA user_version = 99");
            var content = File.ReadAllBytes(file);
            Throws<NotSupportedException>(() => store.Load());
            Equal(true, content.SequenceEqual(File.ReadAllBytes(file)));
        });
    }

    public static void Unsafe_values_in_the_database_are_replaced()
    {
        InFolder((store, folder) =>
        {
            store.Save(FullDocument());
            store.Dispose();
            using (var database = new Database(Path.Combine(folder, "locus.db")))
                database.RunScript("UPDATE projects SET color = 'ContextColor http://localhost/x.icc 1.0,0,0,0';"
                    + "UPDATE project_links SET link = 'ms-settings:'; UPDATE task_images SET file = '..\\run.exe';"
                    + "UPDATE tasks SET created_at = 9223372036854775807");
            var document = store.Load().Document;
            Equal(true, document.Projects.All(p => Workspace.IsColor(p.Color) && p.Links == null));
            Equal(true, document.Tasks.All(t => t.Images == null));
            store.Save(document);
            using (var database = new Database(Path.Combine(folder, "locus.db")))
                Equal(0L, database.ReadNumber("SELECT count(*) FROM projects WHERE color LIKE 'Context%'"));
        });
    }

    public static void Images_in_backups_and_old_files_are_kept()
    {
        InFolder((store, folder) =>
        {
            var images = Directory.CreateDirectory(Store.ImageFolder(folder)).FullName;
            Func<string> image = () => { var name = Guid.NewGuid().ToString("N") + ".png"; File.WriteAllText(Path.Combine(images, name), ""); return name; };
            string used = image(), inOldBackup = image(), inBackup = image(), inDamaged = image(), unused = image();
            var w = New();
            var task = w.Add(w.Parse("Task"), null, Status.Todo, new[] { used, inOldBackup });
            JsonFile.Write(Path.Combine(folder, "locus.backup.json"), w.Document, null);
            task.Images = new List<string> { used, inBackup };
            JsonFile.Write(OldFile(folder), w.Document, null);
            w = new Workspace(store.Load().Document, () => now);
            w.EditTask(w.Document.Tasks[0], new TaskDetails { Title = "Task", Images = new[] { used } });
            store.Save(w.Document);
            File.WriteAllText(Path.Combine(folder, "locus.damaged-1.db"), "\0\u00ff" + inDamaged + "\0");

            store.DeleteUnusedImages();
            Equal(string.Join(" ", new[] { used, inOldBackup, inBackup, inDamaged }.OrderBy(n => n)),
                string.Join(" ", Directory.GetFiles(images).Select(Path.GetFileName).OrderBy(n => n)));
        });
    }

    // ---- Helpers ----

    /// <summary>What another start of Locus would read.</summary>
    static void Same(Document expected, string folder)
    {
        using (var store = new Store(folder))
        {
            var result = store.Load();
            Equal(null, result.DamagedFile);
            Equal(true, DocumentTables.Same(expected, result.Document));
        }
    }

    /// <summary>Every field has a value somewhere, and is missing somewhere else.</summary>
    static Document FullDocument()
    {
        var time = new DateTime(2026, 1, 10, 9, 8, 7, 654, DateTimeKind.Utc);
        var document = new Document();
        document.Projects.Add(new Project
        {
            Id = "p1", Name = "Caf\u00e9 \"A\"", Color = "#5B7CFA", Collapsed = true, Archived = true, Pinned = true, Notes = "Line 1\r\nLine 2 \ud83d\ude00",
            CreatedAt = time, LastUsedAt = time.AddDays(1), Links = new List<string> { "https://example.com/?a=1&b='2'", @"C:\x" }
        });
        document.Projects.Add(new Project { Id = "p2", Name = "B", Color = "#abc", CreatedAt = time, LastUsedAt = time });
        document.Tasks.Add(new TaskItem
        {
            Id = "t2", ProjectId = "p1", Title = "It's; DROP TABLE tasks", Notes = "\u2713", Status = Status.Done, Priority = Priority.Urgent, CreatedAt = time,
            CompletedAt = time.AddHours(1), Tags = new List<string> { "b", "a" }, Images = new List<string> { "2.png", "1.png" },
            Steps = new List<Step> { new Step { Text = "Two", IsDone = true }, new Step { Text = "One" } }
        });
        foreach (Status status in Enum.GetValues(typeof(Status)))
            document.Tasks.Add(new TaskItem
            {
                Id = "s" + status, Title = status.ToString(), Status = status, Priority = Priority.High, CreatedAt = time,
                CompletedAt = status == Status.Done ? time : (DateTime?)null, Tags = new List<string>()
            });
        return document;
    }
}
