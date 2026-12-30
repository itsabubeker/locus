using System;
using System.Runtime.InteropServices;
using System.Threading;
using Locus.Core;

namespace Locus.App
{
    /// <summary>
    /// Plays one sound until it is stopped, on a thread of its own. It hands Windows a small part at a time, so that the
    /// volume can change while it plays.
    /// </summary>
    sealed class Speaker
    {
        private const int BufferCount = 4, BufferMilliseconds = 60, BufferFrames = Sound.Rate * BufferMilliseconds / 1000, FrameBytes = 4;
        private const double Silence = 0.0005;

        private static readonly TimeSpan FadeOut = TimeSpan.FromMilliseconds(180), LongestWait = TimeSpan.FromSeconds(2);

        private readonly Sound sound;
        private readonly double fadeIn;
        private readonly ManualResetEvent stopped = new ManualResetEvent(false);
        private volatile float volume;
        private volatile bool isStopping;
        private double level; // The volume right now. It follows the wanted one, because a jump would click.

        /// <param name="fadeInSeconds">How long it takes to get to its volume.</param>
        public Speaker(Sound sound, int volume, double fadeInSeconds)
        {
            this.sound = sound;
            fadeIn = fadeInSeconds;
            Volume = volume;
            new Thread(Run) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>From 0 to 100. Ears hear differences in loudness better when it is low, so half is more than half as quiet.</summary>
        public int Volume { set { volume = (float)Math.Pow(value / 100.0, 2); } }

        /// <summary>Fades out quickly. Returns at once.</summary>
        public void Stop()
        {
            isStopping = true;
            stopped.Set();
        }

        private void Run()
        {
            // There can be no speaker, or it is unplugged. Then it goes on as soon as there is one.
            while (!isStopping)
            {
                Play();
                stopped.WaitOne(LongestWait);
            }
            var file = sound as IDisposable;
            if (file != null) file.Dispose();
        }

        /// <summary>Returns when it is stopped, or when Windows can't play it now.</summary>
        private void Play()
        {
            var format = new Native.WaveFormat
            {
                Format = 1, Channels = 2, SamplesPerSecond = Sound.Rate, BytesPerSecond = Sound.Rate * FrameBytes, BytesPerSample = FrameBytes, BitsPerChannel = 16
            };
            var headerSize = Marshal.SizeOf(typeof(Native.WaveHeader));
            var samples = new short[BufferFrames * 2];
            level = 0;
            using (var ready = new AutoResetEvent(false))
            {
                IntPtr output;
                if (Native.waveOutOpen(out output, Native.WAVE_MAPPER, ref format, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, Native.CALLBACK_EVENT) != 0) return;
                var memory = Marshal.AllocHGlobal(BufferCount * (headerSize + samples.Length * 2));
                try
                {
                    var headers = new IntPtr[BufferCount];
                    for (var i = 0; i < BufferCount; i++)
                    {
                        headers[i] = memory + i * headerSize;
                        var data = memory + BufferCount * headerSize + i * samples.Length * 2;
                        Marshal.StructureToPtr(new Native.WaveHeader { Data = data, Length = samples.Length * 2 }, headers[i], false);
                    }
                    foreach (var header in headers)
                    {
                        if (Native.waveOutPrepareHeader(output, header, headerSize) != 0) return;
                        if (!Write(output, header, samples)) return;
                    }
                    for (var next = 0; !isStopping || level > Silence; next = (next + 1) % BufferCount)
                    {
                        while ((Read(headers[next]).Flags & Native.WHDR_DONE) == 0)
                            if (!ready.WaitOne(LongestWait)) return; // The speaker is gone.
                        if (!Write(output, headers[next], samples)) return;
                    }
                    Thread.Sleep(BufferCount * BufferMilliseconds); // What is still waiting ends in silence.
                }
                finally
                {
                    Native.waveOutReset(output);
                    for (var i = 0; i < BufferCount; i++) Native.waveOutUnprepareHeader(output, memory + i * headerSize, headerSize);
                    Native.waveOutClose(output);
                    Marshal.FreeHGlobal(memory);
                }
            }
        }

        private static Native.WaveHeader Read(IntPtr header) { return (Native.WaveHeader)Marshal.PtrToStructure(header, typeof(Native.WaveHeader)); }

        /// <summary>Hands over the next part. Returns false when Windows doesn't take it.</summary>
        private bool Write(IntPtr output, IntPtr header, short[] samples)
        {
            Fill(samples);
            Marshal.Copy(samples, 0, Read(header).Data, samples.Length);
            return Native.waveOutWrite(output, header, Marshal.SizeOf(typeof(Native.WaveHeader))) == 0;
        }

        private void Fill(short[] samples)
        {
            for (var i = 0; i < samples.Length; i += 2)
            {
                double left, right;
                sound.Next(out left, out right);
                var wanted = isStopping ? 0 : volume;
                var step = 1 / (Sound.Rate * (isStopping ? FadeOut.TotalSeconds : level < wanted && fadeIn > 0 ? fadeIn : FadeOut.TotalSeconds));
                level = level < wanted ? Math.Min(wanted, level + step) : Math.Max(wanted, level - step);
                samples[i] = ToSample(left * level);
                samples[i + 1] = ToSample(right * level);
            }
        }

        /// <summary>Rounds off what is too loud, instead of cutting it off.</summary>
        private static short ToSample(double value) { return (short)(32767 * Math.Tanh(value)); }
    }
}
