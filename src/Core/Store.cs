using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace Locus.Core
{
    public sealed class LoadResult
    {
        public Document Document { get; set; }

        /// <summary>Where an unreadable data file was moved, or null when loading went normally.</summary>
        public string DamagedFile { get; set; }

        public bool FromBackup { get; set; }
    }

    /// <summary>
    /// Keeps the document in locus.db, an SQLite database that also has the time entries. A save writes only what changed, in one transaction, so a crash
    /// can't leave half of it. Before the first save of a day, a copy goes to the backups folder.
    /// </summary>
    public sealed class Store : IDisposable
    {
        internal const string NewerVersion = "Your tasks were saved by a newer version of Locus. Update Locus to open them.";

        private const int BackupsToKeep = 7;

        private static readonly string[] ImageTypes = { ".png", ".jpg", ".jpeg", ".gif", ".bmp" };

        private readonly string folder;
        private readonly string path;
        private readonly string newPath;
        private readonly string backups;
        private readonly string oldFiles;

        /// <summary>These are null as long as there is no locus.db.</summary>
        private Database database;
        private DocumentTables tables;

        private bool isLoaded;

        public Store(string folder)
        {
            this.folder = folder;
            path = Path.Combine(folder, "locus.db");
            newPath = path + ".new";
            backups = Path.Combine(folder, "backups");
            oldFiles = Path.Combine(folder, "before-sqlite");
        }

        public static string DefaultFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Locus");
            }
        }

        public void Dispose() { Close(); }

        private void Close()
        {
            if (database != null) database.Dispose();
            database = null;
            tables = null;
        }

        // ---- For TimeLog, which reads and writes its own table ----

        /// <summary>Null as long as nothing was ever saved. Don't keep it: loading opens another one.</summary>
        internal Database Database { get { return database; } }

        /// <summary>Creates the database when there is none, and backs it up like a save does.</summary>
        internal Database OpenToWrite()
        {
            if (!isLoaded) Load();
            if (database == null) Create(new Document()); // The next save adds the tasks, if there are any.
            else BackUp();
            return database;
        }

        // ---- Loading ----

        public LoadResult Load()
        {
            Close();
            var result = new LoadResult();
            if (File.Exists(path))
            {
                result.Document = Open(path);
                if (result.Document == null) result.DamagedFile = SetAside(path);
            }
            else result.Document = LoadOldFiles(result);

            if (result.Document == null)
            {
                result.Document = Restore();
                result.FromBackup = result.Document != null;
            }
            if (database != null) MoveOldFiles();
            isLoaded = true;
            result.Document = result.Document ?? new Document();
            return result;
        }

        /// <summary>Opens a database and reads it. Returns null when it is damaged. Access errors are thrown, not hidden.</summary>
        private Document Open(string file)
        {
            try
            {
                database = new Database(file);
                tables = new DocumentTables(database);
                // Locus never leaves a file without tables, so an empty one has lost its content.
                if (database.ReadNumber("PRAGMA user_version") > 0 && IsHealthy())
                {
                    tables.Upgrade();
                    var document = tables.Read();
                    Repair(document);
                    return document;
                }
            }
            catch (DatabaseException e)
            {
                Close();
                if (!e.IsDamage) throw;
            }
            catch (SerializationException) { } // A status that doesn't exist.
            catch
            {
                Close();
                throw;
            }
            Close();
            return null;
        }

        /// <summary>Finds damage that reading alone would miss. This takes less than a millisecond for 1,000 tasks.</summary>
        private bool IsHealthy()
        {
            var answer = "";
            database.Read("PRAGMA quick_check(1)", row => answer = row.Text(0));
            return answer == "ok";
        }

        /// <summary>Keeps a damaged file: it may still be repairable by hand.</summary>
        private string SetAside(string file)
        {
            var target = Path.Combine(folder, "locus.damaged-" + TimeStamp() + Path.GetExtension(file));
            JsonFile.Retry(() => File.Move(file, target));
            // SQLite would apply what is left in the journal to the next locus.db.
            if (File.Exists(file + "-journal")) JsonFile.Retry(() => File.Move(file + "-journal", target + "-journal"));
            return target;
        }

        /// <summary>Opens a copy of the newest good backup as locus.db. Returns null when there is none.</summary>
        private Document Restore()
        {
            foreach (var backup in Backups())
            {
                DeleteNewFile();
                File.Copy(backup, newPath);
                File.SetAttributes(newPath, FileAttributes.Normal);
                if (Open(newPath) != null) return UseNewFile();
            }
            DeleteNewFile();
            return null;
        }

        private static string TimeStamp() { return DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture); }

        // ---- A new database. It gets its real name when it is complete, so an interruption can't leave half of one. ----

        private Document Create(Document document)
        {
            Directory.CreateDirectory(folder);
            DeleteNewFile();
            try
            {
                database = new Database(newPath);
                tables = new DocumentTables(database);
                tables.Upgrade();
                tables.Write(document);
                if (!DocumentTables.Same(document, tables.Read())) throw new DatabaseException("The new locus.db isn't the same as your tasks.");
                return UseNewFile();
            }
            catch
            {
                Close();
                isLoaded = false; // The new file can have its real name already. The next save looks again.
                throw;
            }
        }

        private Document UseNewFile()
        {
            Close(); // An open file can't be renamed.
            File.Delete(newPath + "-journal");
            File.Delete(path + "-journal"); // Left from a locus.db that is gone. SQLite would apply it to this one.
            JsonFile.Retry(() => File.Move(newPath, path));
            var document = Open(path);
            if (document == null) throw new DatabaseException("Locus can't read the new locus.db.");
            return document;
        }

        private void DeleteNewFile()
        {
            if (!Directory.Exists(folder)) return; // The first start.
            File.Delete(newPath);
            File.Delete(newPath + "-journal");
        }

        // ---- Tasks from before SQLite, in locus.json and locus.backup.json ----

        private string[] OldFiles
        {
            get { return new[] { Path.Combine(folder, "locus.json"), Path.Combine(folder, "locus.backup.json") }; }
        }

        /// <summary>Copies the old tasks to a database. Returns null when there are none. If it fails, the next start tries again.</summary>
        private Document LoadOldFiles(LoadResult result)
        {
            Document document = null;
            string file = OldFiles[0], backup = OldFiles[1];
            if (File.Exists(file))
            {
                document = ReadOldFile(file);
                if (document == null) result.DamagedFile = SetAside(file);
            }
            if (document == null && File.Exists(backup))
            {
                document = ReadOldFile(backup);
                result.FromBackup = document != null;
            }
            return document == null ? null : Create(document);
        }

        private static Document ReadOldFile(string file)
        {
            var document = JsonFile.Read<Document>(file);
            if (document == null || document.Version < 1) return null;
            if (document.Version > Document.CurrentVersion) throw new NotSupportedException(NewerVersion);
            Repair(document);
            return document;
        }

        /// <summary>An older Locus would open these files if they stayed, and then there would be two versions of the tasks.</summary>
        private void MoveOldFiles()
        {
            foreach (var file in OldFiles.Where(File.Exists))
            {
                try
                {
                    Directory.CreateDirectory(oldFiles);
                    var target = Path.Combine(oldFiles, Path.GetFileName(file));
                    if (File.Exists(target)) target = Path.Combine(oldFiles, Path.GetFileNameWithoutExtension(file) + "-" + TimeStamp() + ".json");
                    File.Move(file, target);
                }
                catch (IOException) { } // The tasks are in the database already. The next start tries again.
                catch (UnauthorizedAccessException) { }
            }
        }

        // ---- Saving ----

        public void Save(Document document)
        {
            if (!isLoaded) Load(); // What is there now decides what has to be written.
            if (database == null)
            {
                Create(document);
                return;
            }
            BackUp();
            tables.Write(document);
        }

        /// <summary>Copies the database, at most once a day. The copy is made by SQLite, which fails on a damaged file.</summary>
        private void BackUp()
        {
            var target = Path.Combine(backups, "locus-" + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".db");
            if (File.Exists(target)) return;
            try
            {
                Directory.CreateDirectory(backups);
                var temporary = Path.Combine(backups, "new.tmp");
                File.Delete(temporary);
                database.Run("VACUUM INTO ?", temporary);
                File.Move(temporary, target);
                foreach (var old in Backups().Skip(BackupsToKeep)) File.Delete(old);
            }
            catch (IOException) { } // It must not keep the task from being saved. The next save tries again.
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Newest first.</summary>
        private List<string> Backups()
        {
            if (!Directory.Exists(backups)) return new List<string>();
            return Directory.GetFiles(backups, "locus-*.db").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ---- Images ----

        public static string ImageFolder(string dataFolder) { return Path.Combine(dataFolder, "images"); }

        /// <summary>
        /// Deletes pasted images that no task uses any more. Backups, damaged files and the files from before SQLite count too,
        /// so an image that one of them still names is kept.
        /// </summary>
        public void DeleteUnusedImages()
        {
            var images = ImageFolder(folder);
            if (database == null || !Directory.Exists(images)) return;

            Guid ignored; // Other names were not made by Locus.
            var used = tables.ImageNames();
            var unused = Directory.GetFiles(images)
                .Where(f => Guid.TryParseExact(Path.GetFileNameWithoutExtension(f), "N", out ignored) && !used.Contains(Path.GetFileName(f)))
                .ToList();

            // Usually nothing is left here, so the other files are rarely read. All of them contain the names as plain text.
            var others = Backups().Concat(Directory.GetFiles(folder, "locus*.json")).Concat(Directory.GetFiles(folder, "locus.damaged-*"))
                .Concat(Directory.Exists(oldFiles) ? Directory.GetFiles(oldFiles, "*.json") : new string[0]);
            foreach (var other in others)
            {
                if (unused.Count == 0) return;
                var text = File.ReadAllText(other, Encoding.ASCII);
                unused.RemoveAll(f => text.IndexOf(Path.GetFileName(f), StringComparison.OrdinalIgnoreCase) >= 0);
            }

            foreach (var file in unused)
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal); // A read-only file can't be deleted.
                    File.Delete(file);
                }
                catch (IOException) { } // In use, for example. It must not keep the others from being deleted.
                catch (UnauthorizedAccessException) { }
            }
        }

        // ---- Checking ----

        /// <summary>
        /// Fills gaps and replaces values that the app can't have written, so the rest of the app can trust the data. Other
        /// programs can change the files too, so colours, links and images have to pass the same rules as in the app.
        /// </summary>
        private static void Repair(Document document)
        {
            document.Version = Document.CurrentVersion;
            document.Projects = (document.Projects ?? new List<Project>()).Where(p => p != null).ToList();
            document.Tasks = (document.Tasks ?? new List<TaskItem>()).Where(t => t != null).ToList();

            var ids = new HashSet<string>();
            foreach (var project in document.Projects)
            {
                if (project.Id == null || !ids.Add(project.Id)) ids.Add(project.Id = Workspace.NewId());
                project.Name = project.Name ?? "Untitled";
                if (!Workspace.IsColor(project.Color)) project.Color = new Workspace(document).NextColor;
                project.Links = Filled((project.Links ?? new List<string>()).Select(Workspace.CleanLink).Distinct().ToList(), l => l != null);
            }
            var taskIds = new HashSet<string>();
            foreach (var task in document.Tasks)
            {
                if (task.Id == null || !taskIds.Add(task.Id)) taskIds.Add(task.Id = Workspace.NewId());
                task.Title = task.Title ?? "Untitled";
                task.Tags = Workspace.CleanTags(task.Tags);
                task.Steps = Filled(task.Steps, s => s != null && !string.IsNullOrWhiteSpace(s.Text));
                task.Images = Filled(task.Images, IsImageName);
                if (task.ProjectId != null && !ids.Contains(task.ProjectId)) task.ProjectId = null;
                if (task.Status == Status.Done && task.CompletedAt == null) task.CompletedAt = task.CreatedAt;
            }
        }

        /// <summary>The plain name of a picture, so that a task can't open a program or something outside the images folder.</summary>
        private static bool IsImageName(string name)
        {
            return name != null && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && ImageTypes.Contains(Path.GetExtension(name).ToLowerInvariant());
        }

        private static List<T> Filled<T>(List<T> list, Func<T, bool> isGood)
        {
            return Workspace.NullIfEmpty((list ?? new List<T>()).Where(isGood));
        }
    }
}
