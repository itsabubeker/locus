using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Locus.Core;

namespace Locus.App
{
    /// <summary>
    /// The images pasted into tasks. Each is a file of its own, and a task keeps only the name. Files that no task uses any
    /// more are deleted at the next start, so that a delete can be undone until then.
    /// </summary>
    sealed class ImageStore
    {
        private static readonly string[] FileTypes = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" };

        /// <summary>Not constant, so that tests can leave the real clipboard alone.</summary>
        internal static Func<IDataObject> Source = Clipboard.GetDataObject;

        private readonly string folder;

        public ImageStore(string dataFolder) { folder = Store.ImageFolder(dataFolder); }

        /// <summary>Makes Ctrl+V in an element, and in the text boxes inside it, accept images too.</summary>
        public void HandlePaste(UIElement element, Action<List<string>> pasted)
        {
            CommandManager.AddPreviewCanExecuteHandler(element, (s, e) =>
            {
                if (e.Command != ApplicationCommands.Paste || !HasImages(ReadClipboard())) return;
                e.CanExecute = true;
                e.Handled = true;
            });
            CommandManager.AddPreviewExecutedHandler(element, (s, e) =>
            {
                if (e.Command != ApplicationCommands.Paste) return;
                var names = PasteFromClipboard();
                if (names == null) return;
                e.Handled = true;
                if (names.Count > 0) pasted(names);
            });
        }

        /// <summary>Saves the images on the clipboard. Returns null when there are none, so that text can be pasted as usual.</summary>
        public List<string> PasteFromClipboard()
        {
            var data = ReadClipboard();
            if (!HasImages(data)) return null;
            try { return Save(data); }
            catch (Exception e)
            {
                if (!Picture.IsProblem(e)) throw;
                MessageBox.Show("Locus couldn't paste this image.\n\n" + e.Message, "Locus");
                return new List<string>();
            }
        }

        private static IDataObject ReadClipboard()
        {
            try { return Source(); }
            catch (ExternalException) { return null; } // Another app is using it.
        }

        /// <summary>Text comes first: cells from a spreadsheet, for example, are on the clipboard as text and as a picture.</summary>
        internal static bool HasImages(IDataObject data)
        {
            try
            {
                if (data == null || data.GetDataPresent(DataFormats.UnicodeText)) return false;
                return data.GetDataPresent("PNG") || data.GetDataPresent(DataFormats.Bitmap) || ImageFiles(data).Count > 0;
            }
            catch (ExternalException) { return false; } // Another app is using the clipboard.
        }

        private static List<string> ImageFiles(IDataObject data)
        {
            var files = data.GetDataPresent(DataFormats.FileDrop) ? data.GetData(DataFormats.FileDrop) as string[] : null;
            return (files ?? new string[0]).Where(f => FileTypes.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        }

        internal List<string> Save(IDataObject data)
        {
            var files = ImageFiles(data);
            if (files.Count > 0) return files.Select(SaveFile).ToList();

            BitmapSource image;
            var png = data.GetData("PNG") as Stream;
            if (png != null) image = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            else
            {
                image = data.GetData(DataFormats.Bitmap, true) as BitmapSource;
                if (image == null) return new List<string>();
                // Many apps leave the transparency of a copied picture at zero, which would make it invisible.
                image = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
            }

            var name = NewName(".png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(PathOf(name))) encoder.Save(stream);
            return new List<string> { name };
        }

        /// <summary>Keeps a PNG as it is, because it is often a screenshot. Photos become smaller.</summary>
        private string SaveFile(string file)
        {
            var isPng = Path.GetExtension(file).ToLowerInvariant() == ".png";
            var name = NewName(isPng ? ".png" : ".jpg");
            if (isPng)
            {
                File.Copy(file, PathOf(name));
                File.SetAttributes(PathOf(name), FileAttributes.Normal); // A read-only copy could never be deleted.
            }
            else Picture.Import(file, PathOf(name));
            return name;
        }

        private string NewName(string type)
        {
            Directory.CreateDirectory(folder);
            return Guid.NewGuid().ToString("N") + type;
        }

        private string PathOf(string name) { return Path.Combine(folder, name); }

        /// <summary>Reads a small version, or returns null when the file is missing or damaged.</summary>
        public BitmapSource Thumbnail(string name, double height)
        {
            // Twice the size, so that it stays sharp on screens with scaling.
            return Picture.Load(PathOf(name), (int)(height * 2));
        }

        public void Open(string name) { Program.OpenOutside(PathOf(name)); }

        /// <summary>For images that never became part of a task.</summary>
        public void Delete(IEnumerable<string> names)
        {
            foreach (var name in names)
            {
                try { File.Delete(PathOf(name)); }
                catch (Exception e) { if (!Program.IsFileProblem(e)) throw; } // The next start tries again.
            }
        }
    }
}
