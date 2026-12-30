using System;
using System.Collections.Generic;
using System.Linq;

namespace Locus.Core
{
    /// <summary>A sound that is worked out while it plays, so that Locus needs no sound files and nothing repeats audibly.</summary>
    public abstract class Sound
    {
        /// <summary>Samples per second.</summary>
        public const int Rate = 44100;

        /// <summary>The next sample for each ear, mostly between -1 and 1.</summary>
        public abstract void Next(out double left, out double right);
    }

    /// <summary>One of the sounds that can be chosen.</summary>
    public sealed class SoundChoice
    {
        private readonly Func<double, Sound> create;

        internal SoundChoice(string key, string name, Func<double, Sound> create)
        {
            Key = key;
            Name = name;
            this.create = create;
        }

        /// <summary>For the settings file.</summary>
        public string Key { get; private set; }

        public string Name { get; private set; }

        /// <param name="delay">Seconds until the first tick, so that a clock ticks when the numbers change.</param>
        public Sound Create(double delay = 0) { return create(delay); }
    }

    /// <summary>The alarms, and the sounds for while the time passes.</summary>
    public static class Sounds
    {
        // Frequency compared with the note, loudness, and seconds until it is silent.
        private static readonly double[][] ChimeTone = { new[] { 1, 0.6, 2.2 }, new[] { 2.0, 0.25, 1.4 }, new[] { 3.01, 0.12, 0.8 }, new[] { 5.4, 0.05, 0.35 } };
        private static readonly double[][] BellTone = { new[] { 1, 0.4, 0.7 }, new[] { 1.52, 0.3, 0.5 }, new[] { 2.44, 0.25, 0.35 }, new[] { 3.6, 0.15, 0.2 } };
        private static readonly double[][] MarimbaTone = { new[] { 1, 0.8, 0.7 }, new[] { 3.93, 0.2, 0.18 }, new[] { 9.6, 0.08, 0.06 } };
        private static readonly double[][] GongTone =
        {
            new[] { 1, 0.4, 5.5 }, new[] { 1.48, 0.26, 4.5 }, new[] { 2.07, 0.24, 4 }, new[] { 2.76, 0.18, 3 }, new[] { 3.63, 0.12, 2 }, new[] { 5.2, 0.07, 1.2 }
        };

        public static readonly SoundChoice[] Alarms =
        {
            new SoundChoice("chime", "Chime", d => new Melody(ChimeTone, 3.2, 0, 659.3, 0.22, 784, 0.44, 987.8, 0.66, 1318.5)),
            new SoundChoice("bell", "Bell", d => new Melody(BellTone, 2.2, Ringing(1.3, 0.055, 1480, 1710))),
            new SoundChoice("marimba", "Marimba", d => new Melody(MarimbaTone, 2.6,
                0, 523.3, 0.18, 659.3, 0.36, 784, 0.54, 1046.5, 0.9, 784, 1.08, 1046.5, 1.26, 1318.5)),
            new SoundChoice("digital", "Digital", d => new Beeps()),
            new SoundChoice("gong", "Gong", d => new Melody(GongTone, 5, 0, 146.8))
        };

        public static readonly SoundChoice[] Passing =
        {
            new SoundChoice("ticktock", "Tick-tock", d => new TickTock(d)),
            new SoundChoice("wind", "Wind", d => new Wind()),
            new SoundChoice("rain", "Rain", d => new Rain()),
            new SoundChoice("waves", "Waves", d => new Waves()),
            new SoundChoice("fire", "Fire", d => new Fire())
        };

        /// <summary>Returns null for a sound that doesn't exist, or for none.</summary>
        public static SoundChoice Find(SoundChoice[] choices, string key) { return choices.FirstOrDefault(c => c.Key == key); }

        /// <summary>Two bells in turn, like the hammer of an alarm clock.</summary>
        private static double[] Ringing(double seconds, double step, double first, double second)
        {
            return Enumerable.Range(0, (int)(seconds / step)).SelectMany(i => new[] { i * step, i % 2 == 0 ? first : second }).ToArray();
        }
    }

    // ---- Building blocks ----

    /// <summary>White noise. Much faster than <see cref="Random"/>.</summary>
    sealed class Noise
    {
        private uint state;

        public Noise(uint seed) { state = seed * 2654435769 + 1; }

        /// <summary>Between -1 and 1.</summary>
        public double Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state / 2147483648.0 - 1;
        }

        /// <summary>Between two values.</summary>
        public double Between(double low, double high) { return low + (high - low) * (Next() + 1) / 2; }
    }

    /// <summary>A value that wanders slowly between two limits.</summary>
    sealed class Drift
    {
        private readonly Noise noise;
        private readonly double low, high, shortest, longest;
        private double from, to, position, step;

        public Drift(Noise noise, double low, double high, double shortestSeconds, double longestSeconds)
        {
            this.noise = noise;
            this.low = low;
            this.high = high;
            shortest = shortestSeconds;
            longest = longestSeconds;
            to = noise.Between(low, high);
            position = 1;
        }

        public double Next()
        {
            if (position >= 1)
            {
                from = to;
                to = noise.Between(low, high);
                position = 0;
                step = 1 / (noise.Between(shortest, longest) * Sound.Rate);
            }
            position += step;
            return from + (to - from) * position * position * (3 - 2 * position);
        }
    }

    /// <summary>Splits a sound into what is below, around and above a frequency.</summary>
    sealed class Filter
    {
        private readonly double damping;
        private double tuning;

        public double Low, Band, High;

        /// <param name="damping">Small values let the frequency itself ring.</param>
        public Filter(double frequency, double damping)
        {
            this.damping = damping;
            Tune(frequency);
        }

        public void Tune(double frequency) { tuning = 2 * Math.Sin(Math.PI * frequency / Sound.Rate); }

        public void Add(double value)
        {
            Low += tuning * Band;
            High = value - Low - damping * Band;
            Band += tuning * High;
        }
    }

    /// <summary>Struck things: tones that start at once and fade away.</summary>
    sealed class Strikes
    {
        private const double Silence = 0.001;

        /// <summary>A fading sine, worked out from its last two samples.</summary>
        private struct Tone
        {
            public double Last, BeforeLast, A, B, Left, Right;
            public int Remaining;
        }

        private readonly List<Tone> tones = new List<Tone>();

        public void Add(double frequency, double loudness, double seconds, double side = 0)
        {
            var fade = Math.Pow(Silence, 1 / (seconds * Sound.Rate));
            var angle = 2 * Math.PI * frequency / Sound.Rate;
            tones.Add(new Tone
            {
                Last = 0, BeforeLast = -loudness * Math.Sin(angle) / fade, A = 2 * fade * Math.Cos(angle), B = fade * fade,
                Left = 1 - Math.Max(0, side), Right = 1 + Math.Min(0, side), Remaining = (int)(seconds * Sound.Rate)
            });
        }

        public void Mix(ref double left, ref double right)
        {
            for (var i = tones.Count - 1; i >= 0; i--)
            {
                var tone = tones[i];
                var value = tone.A * tone.Last - tone.B * tone.BeforeLast;
                tone.BeforeLast = tone.Last;
                tone.Last = value;
                left += value * tone.Left;
                right += value * tone.Right;
                if (--tone.Remaining > 0) tones[i] = tone;
                else
                {
                    tones[i] = tones[tones.Count - 1];
                    tones.RemoveAt(tones.Count - 1);
                }
            }
        }
    }

    // ---- Alarms ----

    /// <summary>Notes on one instrument, again and again.</summary>
    sealed class Melody : Sound
    {
        private readonly Strikes strikes = new Strikes();
        private readonly double[][] instrument;
        private readonly double[] notes;
        private readonly int length;
        private int position, next;

        /// <param name="notes">The second and the frequency of each note.</param>
        public Melody(double[][] instrument, double seconds, params double[] notes)
        {
            this.instrument = instrument;
            this.notes = notes;
            length = (int)(seconds * Rate);
        }

        public override void Next(out double left, out double right)
        {
            for (; next < notes.Length && position >= notes[next] * Rate; next += 2)
                foreach (var part in instrument) strikes.Add(notes[next + 1] * part[0], part[1] * 0.7, part[2]);
            if (++position == length) position = next = 0;
            left = right = 0;
            strikes.Mix(ref left, ref right);
        }
    }

    /// <summary>Four short beeps and a pause, like a digital watch.</summary>
    sealed class Beeps : Sound
    {
        private const double Every = 0.13, On = 0.075, Edge = 0.004, Pattern = 1.05, Frequency = 1975;

        private int position;

        public override void Next(out double left, out double right)
        {
            var time = position / (double)Rate;
            if (++position >= Pattern * Rate) position = 0;
            var beep = time % Every;
            var loudness = time >= 4 * Every || beep >= On ? 0 : Math.Min(1, Math.Min(beep, On - beep) / Edge); // Without edges it clicks.
            var angle = 2 * Math.PI * Frequency * time;
            left = right = loudness * (0.4 * Math.Sin(angle) + 0.12 * Math.Sin(3 * angle));
        }
    }

    // ---- While the time passes ----

    /// <summary>A clock: a high and a low click in turn, one each second.</summary>
    sealed class TickTock : Sound
    {
        private readonly Strikes strikes = new Strikes();
        private int wait;
        private bool isTock;

        public TickTock(double delay) { wait = (int)(Math.Max(0, delay) * Rate); }

        public override void Next(out double left, out double right)
        {
            if (wait-- <= 0)
            {
                var pitch = isTock ? 0.76 : 1;
                strikes.Add(420 * pitch, 0.22, 0.07); // The case of the clock.
                strikes.Add(1900 * pitch, 0.36, 0.035);
                strikes.Add(3150 * pitch, 0.24, 0.022);
                strikes.Add(5200 * pitch, 0.14, 0.012);
                isTock = !isTock;
                wait = Rate - 1;
            }
            left = right = 0;
            strikes.Mix(ref left, ref right);
        }
    }

    /// <summary>Gusts that change in strength and pitch together, with a low rumble below.</summary>
    sealed class Wind : Sound
    {
        private readonly Noise noise = new Noise(11);
        private readonly Drift gust, detail;
        private readonly Filter[] body, whistle, rumble;
        private int position;
        private double strength;

        public Wind()
        {
            gust = new Drift(noise, 0.12, 1, 1.8, 5.5);
            detail = new Drift(noise, 0.75, 1.25, 0.25, 0.9);
            body = new[] { new Filter(300, 0.8), new Filter(300, 0.8) };
            whistle = new[] { new Filter(700, 0.09), new Filter(700, 0.09) };
            rumble = new[] { new Filter(110, 1), new Filter(110, 1) };
        }

        public override void Next(out double left, out double right)
        {
            strength = gust.Next() * detail.Next();
            if (position++ % 32 == 0)
                for (var side = 0; side < 2; side++)
                {
                    body[side].Tune(190 + 430 * strength + 25 * side);
                    whistle[side].Tune(420 + 520 * strength + 40 * side);
                }
            left = Side(0);
            right = Side(1);
        }

        private double Side(int side)
        {
            var value = noise.Next();
            body[side].Add(value);
            whistle[side].Add(value);
            rumble[side].Add(value);
            return strength * (1.3 * body[side].Band + 0.16 * strength * whistle[side].Band) + 1.1 * rumble[side].Low * (0.4 + 0.6 * strength);
        }
    }

    /// <summary>A soft hiss far away, and drops close by.</summary>
    sealed class Rain : Sound
    {
        private const double DropsPerSecond = 70;

        private readonly Noise noise = new Noise(23);
        private readonly Strikes drops = new Strikes();
        private readonly Drift strength;
        private readonly Filter[] hiss = { new Filter(2600, 1.5), new Filter(2600, 1.5) };
        private readonly Filter[] ground = { new Filter(420, 1), new Filter(420, 1) };

        public Rain() { strength = new Drift(noise, 0.75, 1, 3, 8); }

        public override void Next(out double left, out double right)
        {
            if (noise.Between(0, 1) < DropsPerSecond / Rate)
            {
                var size = noise.Between(0, 1);
                drops.Add(noise.Between(900, 4200), 0.02 + 0.13 * size * size * size, noise.Between(0.008, 0.03), noise.Next());
            }
            var now = strength.Next();
            left = now * Side(0);
            right = now * Side(1);
            drops.Mix(ref left, ref right);
        }

        private double Side(int side)
        {
            var value = noise.Next();
            hiss[side].Add(value);
            ground[side].Add(value);
            return 0.3 * hiss[side].Band + 0.42 * ground[side].Low;
        }
    }

    /// <summary>Waves on a beach. Each one comes in fast, breaks and runs back slowly, and the next one starts before it is gone.</summary>
    sealed class Waves : Sound
    {
        private sealed class Wave
        {
            public double Position, Step, Height, Side;
            public readonly Filter[] Water = { new Filter(400, 1.2), new Filter(400, 1.2) };
        }

        private readonly Noise noise = new Noise(37);
        private readonly Wave[] waves = { new Wave(), new Wave() };
        private readonly Filter[] sea = { new Filter(170, 1), new Filter(170, 1) };
        private int position;

        public Waves()
        {
            foreach (var wave in waves) Begin(wave);
            waves[0].Position = 0.12; // So that the first one is heard at once.
            waves[1].Position = 0.62;
        }

        private void Begin(Wave wave)
        {
            wave.Position = 0;
            wave.Step = 1 / (noise.Between(9, 13) * Rate);
            wave.Height = noise.Between(0.6, 1);
            wave.Side = noise.Between(-0.35, 0.35);
        }

        public override void Next(out double left, out double right)
        {
            var isStep = position++ % 32 == 0;
            var a = noise.Next();
            var b = noise.Next();
            sea[0].Add(a);
            sea[1].Add(b);
            left = 0.55 * sea[0].Low;
            right = 0.55 * sea[1].Low;
            foreach (var wave in waves)
            {
                wave.Position += wave.Step;
                if (wave.Position >= 1) Begin(wave);
                var rise = Math.Min(1, wave.Position / 0.3);
                var fall = Math.Max(0, (wave.Position - 0.3) / 0.7);
                var height = wave.Height * rise * rise * (1 - fall) * (1 - fall);
                if (isStep) foreach (var water in wave.Water) water.Tune(260 + 1500 * height);
                wave.Water[0].Add(a);
                wave.Water[1].Add(b);
                // The foam is the high part, and stays a little longer than the wave.
                left += height * (0.75 * wave.Water[0].Low + 0.07 * wave.Water[0].High) * (1 - wave.Side);
                right += height * (0.75 * wave.Water[1].Low + 0.07 * wave.Water[1].High) * (1 + wave.Side);
            }
        }
    }

    /// <summary>A fireplace: a low, uneven roar with crackles.</summary>
    sealed class Fire : Sound
    {
        private readonly Noise noise = new Noise(53);
        private readonly Strikes crackles = new Strikes();
        private readonly Drift roar, activity;
        private readonly Filter[] low = { new Filter(130, 0.9), new Filter(130, 0.9) };
        private readonly Filter[] air = { new Filter(750, 1.4), new Filter(750, 1.4) };

        public Fire()
        {
            roar = new Drift(noise, 0.55, 1, 0.2, 0.9);
            activity = new Drift(noise, 1, 16, 0.6, 3);
        }

        public override void Next(out double left, out double right)
        {
            if (noise.Between(0, 1) < activity.Next() / Rate)
            {
                // Each crackle is a few very short tones that don't fit together.
                var size = noise.Between(0, 1);
                var side = noise.Between(-0.7, 0.7);
                for (var i = 0; i < 4; i++)
                    crackles.Add(noise.Between(900, 6500), 0.03 + 0.17 * size * size, noise.Between(0.003, 0.014), side);
            }
            var now = roar.Next();
            left = now * Side(0);
            right = now * Side(1);
            crackles.Mix(ref left, ref right);
        }

        private double Side(int side)
        {
            var value = noise.Next();
            low[side].Add(value);
            air[side].Add(value);
            return 1.9 * low[side].Low + 0.1 * air[side].Band;
        }
    }
}
