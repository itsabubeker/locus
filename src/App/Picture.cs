using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace Locus.App
{
    /// <summary>The background picture. Locus keeps its own smaller copy, so the original can move or go.</summary>
    static class Picture
    {
        private const int LongestSide = 1920; // It sits behind a tint, so more detail would only cost memory.

        public static void Import(string source, string target)
        {
            int width, height;
            Rotation rotation;
            using (var stream = File.OpenRead(source))
            {
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                width = frame.PixelWidth;
                height = frame.PixelHeight;
                rotation = RotationOf(frame);
            }

            var image = new BitmapImage();
            using (var stream = File.OpenRead(source))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.Rotation = rotation;
                // Decoding at the final size keeps large photos from using a lot of memory.
                if (width >= height) image.DecodePixelWidth = Math.Min(width, LongestSide);
                else image.DecodePixelHeight = Math.Min(height, LongestSide);
                image.EndInit();
            }

            var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
            encoder.Frames.Add(BitmapFrame.Create(image));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            var temporary = target + ".tmp";
            using (var stream = File.Create(temporary)) encoder.Save(stream);
            if (File.Exists(target)) File.Replace(temporary, target, null);
            else File.Move(temporary, target);
        }

        /// <summary>Returns null when the file is missing or damaged. The board just has no picture then.</summary>
        /// <param name="height">Decodes a smaller version to save memory. 0 keeps the full size.</param>
        public static BitmapSource Load(string path, int height = 0)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = stream;
                    image.DecodePixelHeight = height;
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch (Exception e)
            {
                if (!IsProblem(e)) throw;
                return null;
            }
        }

        /// <summary>The errors that Windows' picture decoders give for files they can't read.</summary>
        public static bool IsProblem(Exception e)
        {
            return Program.IsFileProblem(e) || e is NotSupportedException || e is FormatException || e is ArgumentException
                || e is OverflowException || e is ExternalException;
        }

        /// <summary>Phones store photos sideways and note which way is up.</summary>
        private static Rotation RotationOf(BitmapFrame frame)
        {
            const string orientation = "System.Photo.Orientation";
            try
            {
                var metadata = frame.Metadata as BitmapMetadata;
                if (metadata == null || !metadata.ContainsQuery(orientation)) return Rotation.Rotate0;
                switch (Convert.ToInt32(metadata.GetQuery(orientation)))
                {
                    case 3: return Rotation.Rotate180;
                    case 6: return Rotation.Rotate90;
                    case 8: return Rotation.Rotate270;
                    default: return Rotation.Rotate0;
                }
            }
            catch (NotSupportedException) { return Rotation.Rotate0; } // This format has no such note.
        }
    }
}
