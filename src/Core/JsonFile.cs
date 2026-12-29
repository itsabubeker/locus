using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Xml;

namespace Locus.Core
{
    /// <summary>Reads and writes one object as readable JSON, without ever leaving a half-written file.</summary>
    static class JsonFile
    {
        private static readonly DataContractJsonSerializerSettings Format = new DataContractJsonSerializerSettings
        {
            DateTimeFormat = new DateTimeFormat("yyyy-MM-ddTHH:mm:ss.fffK", CultureInfo.InvariantCulture)
            {
                DateTimeStyles = DateTimeStyles.RoundtripKind
            }
        };

        /// <summary>Returns null when the content is damaged. Access errors are thrown, not hidden.</summary>
        public static T Read<T>(string path) where T : class
        {
            try
            {
                // Reading as text first accepts the byte order mark that some editors add.
                using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(File.ReadAllText(path))))
                    return (T)new DataContractJsonSerializer(typeof(T), Format).ReadObject(stream);
            }
            catch (SerializationException) { return null; }
            catch (XmlException) { return null; }
            catch (FormatException) { return null; }
        }

        /// <summary>Writes a temporary file and swaps it in. The old file becomes the backup, if a path is given.</summary>
        public static void Write<T>(string path, T value, string backup)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temporary = path + ".tmp";
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write))
            {
                using (var writer = JsonReaderWriterFactory.CreateJsonWriter(file, new UTF8Encoding(false), false, true))
                    new DataContractJsonSerializer(typeof(T), Format).WriteObject(writer, value);
                file.Flush(true);
            }

            Retry(() =>
            {
                if (File.Exists(path)) File.Replace(temporary, path, backup, true);
                else File.Move(temporary, path);
            });
        }

        /// <summary>Antivirus and backup tools can hold a file for a moment.</summary>
        public static void Retry(Action action)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    action();
                    return;
                }
                catch (IOException)
                {
                    if (attempt == 4) throw;
                    Thread.Sleep(50 * attempt);
                }
            }
        }
    }
}
