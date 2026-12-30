using System;
using System.IO;
using System.Runtime.InteropServices;
using Locus.Core;

namespace Locus.App
{
    /// <summary>
    /// The user's own sound file, again and again. Windows decodes it bit by bit while it plays. When that fails, another sound
    /// plays instead: an alarm must be heard.
    /// </summary>
    sealed class FileSound : Sound, IDisposable
    {
        /// <summary>File types that Windows can play by itself.</summary>
        public const string Types = "*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac";

        private readonly string file;
        private readonly Sound other;
        private Decoder decoder;
        private bool isOpen, isBroken;

        // The file has its own number of samples per second, so the ones in between are worked out.
        private double position = 1, leftBefore, rightBefore, leftAfter, rightAfter;

        public FileSound(string file, Sound other)
        {
            this.file = file;
            this.other = other;
        }

        /// <summary>Reads the beginning, to find out whether Windows knows the format.</summary>
        public static bool CanPlay(string file)
        {
            try
            {
                using (var decoder = new Decoder(file))
                {
                    double left, right;
                    decoder.Next(out left, out right);
                    return true;
                }
            }
            catch (Exception) { return false; } // Windows has a different error for each format.
        }

        public override void Next(out double left, out double right)
        {
            if (!isBroken)
                try
                {
                    // Opened here, so that everything happens on the thread that plays it.
                    if (!isOpen) decoder = new Decoder(file);
                    isOpen = true;
                    for (; position >= 1; position--)
                    {
                        leftBefore = leftAfter;
                        rightBefore = rightAfter;
                        decoder.Next(out leftAfter, out rightAfter);
                    }
                    left = leftBefore + (leftAfter - leftBefore) * position;
                    right = rightBefore + (rightAfter - rightBefore) * position;
                    position += decoder.SamplesPerSecond / (double)Rate;
                    return;
                }
                catch (Exception) // Whatever is wrong with the file, the alarm goes on.
                {
                    isBroken = true;
                    Dispose();
                }
            other.Next(out left, out right);
        }

        public void Dispose()
        {
            if (decoder != null) decoder.Dispose();
            decoder = null;
        }

        /// <summary>Reads samples from a file with Media Foundation, which is part of Windows. Throws when that isn't possible.</summary>
        private sealed class Decoder : IDisposable
        {
            private const int AllStreams = -2, FirstAudio = -3, Error = 1, EndOfFile = 2, Version = 0x20070;

            private static Guid majorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), audio = new Guid("73647561-0000-0010-8000-00aa00389b71");
            private static Guid subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
            private static Guid bitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), channelCount = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
            private static Guid samplesPerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), noFormat = Guid.Empty;

            private readonly IMFSourceReader reader;
            private readonly int channels;
            private short[] samples = new short[0];
            private int next, count;

            public Decoder(string file)
            {
                MFStartup(Version, 0);
                try
                {
                    MFCreateSourceReaderFromURL(Path.GetFullPath(file), IntPtr.Zero, out reader);
                    reader.SetStreamSelection(AllStreams, false); // Not the picture of an album or a video.
                    reader.SetStreamSelection(FirstAudio, true);
                    IMFMediaType type;
                    MFCreateMediaType(out type);
                    type.SetGUID(ref majorType, ref audio);
                    type.SetGUID(ref subtype, ref pcm);
                    type.SetUINT32(ref bitsPerSample, 16);
                    reader.SetCurrentMediaType(FirstAudio, IntPtr.Zero, type);
                    reader.GetCurrentMediaType(FirstAudio, out type);
                    channels = type.GetUINT32(ref channelCount);
                    SamplesPerSecond = type.GetUINT32(ref samplesPerSecond);
                    if (channels < 1 || SamplesPerSecond < 1) throw new InvalidDataException();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public int SamplesPerSecond { get; private set; }

            public void Dispose()
            {
                if (reader != null) Marshal.ReleaseComObject(reader); // Closes the file.
                MFShutdown();
            }

            public void Next(out double left, out double right)
            {
                if (next + channels > count) Read();
                left = samples[next] / 32768.0;
                right = samples[next + Math.Min(1, channels - 1)] / 32768.0;
                next += channels;
            }

            /// <summary>Gets the next part. After the end, it begins again.</summary>
            private void Read()
            {
                var restarts = 0;
                for (next = count = 0; count < channels; )
                {
                    int stream, flags;
                    long time;
                    IMFSample sample;
                    reader.ReadSample(FirstAudio, 0, out stream, out flags, out time, out sample);
                    if ((flags & Error) != 0) throw new InvalidDataException();
                    if (sample != null)
                    {
                        Copy(sample);
                        Marshal.ReleaseComObject(sample); // There are many, so this doesn't wait for the garbage collector.
                    }
                    if ((flags & EndOfFile) == 0 || count >= channels) continue;
                    if (++restarts > 1) throw new InvalidDataException(); // There is nothing in it.
                    var start = new Position { Type = 20 };
                    reader.SetCurrentPosition(ref noFormat, ref start);
                }
            }

            private void Copy(IMFSample sample)
            {
                var buffer = sample.ConvertToContiguousBuffer();
                IntPtr data;
                int size, length;
                buffer.Lock(out data, out size, out length);
                try
                {
                    count = length / 2;
                    if (samples.Length < count) samples = new short[count];
                    Marshal.Copy(data, samples, 0, count);
                }
                finally
                {
                    buffer.Unlock();
                    Marshal.ReleaseComObject(buffer);
                }
            }
        }

        // ---- Media Foundation. The order of the functions matters, and the ones that aren't used only hold their place. ----

        [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] private static extern int MFShutdown();
        [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFCreateMediaType(out IMFMediaType type);

        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IMFSourceReader reader);

        /// <summary>A PROPVARIANT with a 64-bit number.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Position
        {
            public short Type, Reserved1, Reserved2, Reserved3;
            public long Value, Rest;
        }

        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSourceReader
        {
            void GetStreamSelection();
            void SetStreamSelection(int stream, bool isSelected);
            void GetNativeMediaType();
            void GetCurrentMediaType(int stream, out IMFMediaType type);
            void SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
            void SetCurrentPosition(ref Guid format, ref Position position);
            void ReadSample(int stream, int control, out int actualStream, out int flags, out long time, out IMFSample sample);
        }

        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaType
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare();
            int GetUINT32(ref Guid key);
            void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
            void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
            void SetUINT32(ref Guid key, int value);
            void SetUINT64(); void SetDouble();
            void SetGUID(ref Guid key, ref Guid value);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFSample
        {
            void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32(); void GetUINT64(); void GetDouble(); void GetGUID();
            void GetStringLength(); void GetString(); void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
            void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64(); void SetDouble(); void SetGUID(); void SetString();
            void SetBlob(); void SetUnknown(); void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
            void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration();
            void GetBufferCount(); void GetBufferByIndex();
            IMFMediaBuffer ConvertToContiguousBuffer();
        }

        [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMFMediaBuffer
        {
            void Lock(out IntPtr data, out int size, out int length);
            void Unlock();
        }
    }
}
