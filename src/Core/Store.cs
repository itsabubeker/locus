using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Xml;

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
        private static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(
            typeof(Document),
            new DataContractJsonSerializerSettings
            {
                DateTimeFormat = new DateTimeFormat("yyyy-MM-ddTHH:mm:ss.fffK", CultureInfo.InvariantCulture)
                {
                    DateTimeStyles = DateTimeStyles.RoundtripKind
                }
            });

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

        public void Save(Document document)
        {
            Directory.CreateDirectory(folder);
            var temporary = path + ".tmp";
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write))
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(file, new UTF8Encoding(false), false, true))
                    Serializer.WriteObject(writer, document);
                file.Flush(true);
            }

            // Antivirus and backup tools can hold the file for a moment.
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(temporary, path, backup, true);
                    else File.Move(temporary, path);
                    return;
                }
                catch (IOException)
                {
                    if (attempt == 4) throw;
                    Thread.Sleep(50 * attempt);
                }
            }
        }

        /// <summary>Returns null when the content is damaged. Access errors are thrown, not hidden.</summary>
        private static Document TryRead(string file)
        {
            Document document;
            try
            {
                // Reading as text first accepts the byte order mark that some editors add.
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(File.ReadAllText(file))))
                    document = (Document)Serializer.ReadObject(stream);
            }
            catch (SerializationException) { return null; }
            catch (XmlException) { return null; }
            catch (FormatException) { return null; }

            if (document == null || document.Version < 1) return null;
            if (document.Version > Document.CurrentVersion)
                throw new NotSupportedException("Your tasks were saved by a newer version of Locus. Update Locus to open them.");
            Repair(document);
            return document;
        }

        /// <summary>Fills gaps that a hand-edited file can have, so the rest of the app can trust the data.</summary>
        private static void Repair(Document document)
        {
            document.Projects = (document.Projects ?? new List<Project>()).Where(p => p != null).ToList();
            document.Tasks = (document.Tasks ?? new List<TaskItem>()).Where(t => t != null).ToList();

            var ids = new HashSet<string>();
            foreach (var project in document.Projects)
            {
                if (project.Id == null || !ids.Add(project.Id)) ids.Add(project.Id = Workspace.NewId());
                project.Name = project.Name ?? "Untitled";
                project.Color = project.Color ?? new Workspace(document).NextColor;
            }
            foreach (var task in document.Tasks)
            {
                task.Id = task.Id ?? Workspace.NewId();
                task.Title = task.Title ?? "Untitled";
                task.Tags = task.Tags ?? new List<string>();
                if (task.ProjectId != null && !ids.Contains(task.ProjectId)) task.ProjectId = null;
                if (task.Status == Status.Done && task.CompletedAt == null) task.CompletedAt = task.CreatedAt;
            }
        }
    }
}
