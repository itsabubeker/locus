using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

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
    /// Keeps the document in locus.json. Each save goes to a temporary file that is then swapped in,
    /// so a crash can't leave a half-written file. The previous save stays as locus.backup.json.
    /// </summary>
    public sealed class Store
    {
        private static readonly string[] ImageTypes = { ".png", ".jpg", ".jpeg", ".gif", ".bmp" };

        private readonly string folder;
        private readonly string path;
        private readonly string backup;

        public Store(string folder)
        {
            this.folder = folder;
            path = Path.Combine(folder, "locus.json");
            backup = Path.Combine(folder, "locus.backup.json");
        }

        public static string DefaultFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Locus");
            }
        }

        public LoadResult Load()
        {
            var result = new LoadResult();
            if (File.Exists(path))
            {
                result.Document = TryRead(path);
                if (result.Document != null) return result;

                // Keep the damaged file: it may still be repairable by hand.
                result.DamagedFile = Path.Combine(folder,
                    "locus.damaged-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".json");
                File.Move(path, result.DamagedFile);
            }

            if (File.Exists(backup)) result.Document = TryRead(backup);
            result.FromBackup = result.Document != null;
            if (result.Document == null) result.Document = new Document();
            return result;
        }

        public void Save(Document document) { JsonFile.Write(path, document, backup); }

        public static string ImageFolder(string dataFolder) { return Path.Combine(dataFolder, "images"); }

        /// <summary>
        /// Deletes pasted images that no task uses any more. Every data file in the folder counts, so a backup or a damaged
        /// file that still names an image keeps it.
        /// </summary>
        public void DeleteUnusedImages()
        {
            var images = ImageFolder(folder);
            if (!File.Exists(path) || !Directory.Exists(images)) return;
            var texts = Directory.GetFiles(folder, "locus*.json").Select(File.ReadAllText).ToList();
            foreach (var file in Directory.GetFiles(images))
            {
                Guid ignored;
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out ignored)) continue; // Not made by Locus.
                if (texts.Any(t => t.Contains(Path.GetFileName(file)))) continue;
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal); // A read-only file can't be deleted.
                    File.Delete(file);
                }
                catch (IOException) { } // In use, for example. It must not keep the others from being deleted.
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>Returns null when the content is damaged. Access errors are thrown, not hidden.</summary>
        private static Document TryRead(string file)
        {
            var document = JsonFile.Read<Document>(file);
            if (document == null || document.Version < 1) return null;
            if (document.Version > Document.CurrentVersion)
                throw new NotSupportedException("Your tasks were saved by a newer version of Locus. Update Locus to open them.");
            Repair(document);
            return document;
        }

        /// <summary>
        /// Fills gaps that a hand-edited file can have, so the rest of the app can trust the data. Other programs can change
        /// the file too, so colours, links and images have to pass the same rules as in the app.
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
            foreach (var task in document.Tasks)
            {
                task.Id = task.Id ?? Workspace.NewId();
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
