using System;
using System.Collections.Generic;
using System.Linq;
using Locus.Core;

/// <summary>Tests of the countdown, the lengths that somebody types, and the sounds.</summary>
static partial class Tests
{
    static Countdown Started(double minutes)
    {
        var countdown = new Countdown();
        countdown.SetLength(TimeSpan.FromMinutes(minutes));
        countdown.Start(now);
        return countdown;
    }

    public static void Countdown_rings_once_at_the_end()
    {
        var countdown = Started(10);
        Equal(now.AddMinutes(10), countdown.End);
        Equal(false, countdown.Look(now.AddMinutes(9.99)));
        Equal(0.25, countdown.Fraction(now.AddMinutes(7.5)));
        Equal(true, countdown.Look(now.AddMinutes(10)));
        Equal(CountdownState.Ringing, countdown.State);
        Equal(false, countdown.Look(now.AddMinutes(11)));
        Equal(TimeSpan.Zero, countdown.Left(now.AddMinutes(11)));
        countdown.Reset();
        Equal(CountdownState.Ready, countdown.State);
        Equal(TimeSpan.FromMinutes(10), countdown.Left(now));
    }

    public static void Countdown_waits_while_paused()
    {
        var countdown = Started(10);
        countdown.Pause(now.AddMinutes(4));
        Equal(false, countdown.Look(now.AddHours(3)));
        Equal(TimeSpan.FromMinutes(6), countdown.Left(now.AddHours(3)));
        countdown.Resume(now.AddHours(3));
        Equal(now.AddHours(3).AddMinutes(6), countdown.End);

        countdown.Pause(now.AddHours(4)); // Too late: it ended and has to ring.
        Equal(CountdownState.Running, countdown.State);
        Equal(true, countdown.Look(now.AddHours(4)));
    }

    public static void Countdown_can_get_more_time()
    {
        var countdown = Started(10);
        countdown.Add(TimeSpan.FromMinutes(5), now.AddMinutes(5));
        Equal(now.AddMinutes(15), countdown.End);
        Equal(TimeSpan.FromMinutes(15), countdown.Total);
        countdown.Pause(now.AddMinutes(5));
        countdown.Add(TimeSpan.FromMinutes(1), now.AddMinutes(9));
        Equal(TimeSpan.FromMinutes(11), countdown.Left(now.AddMinutes(9)));
        countdown.Add(TimeSpan.FromDays(3), now);
        Equal(Countdown.Longest, countdown.Left(now));

        // More time for an alarm that rings starts when somebody asks for it.
        countdown = Started(10);
        countdown.Look(now.AddMinutes(10));
        countdown.Add(TimeSpan.FromMinutes(5), now.AddMinutes(12));
        Equal(now.AddMinutes(17), countdown.End);
        Equal(1.0, countdown.Fraction(now.AddMinutes(12)));
        Equal(TimeSpan.FromMinutes(10), countdown.Length);
    }

    public static void Countdown_goes_on_after_a_restart()
    {
        InFolder((store, folder) =>
        {
            var countdown = Started(10);
            new Settings { Countdown = countdown.ToSaved() }.Save(folder);
            var loaded = Countdown.From(Settings.Load(folder).Countdown);
            Equal(CountdownState.Running, loaded.State);
            Equal(now.AddMinutes(10), loaded.End);
            Equal(DateTimeKind.Utc, loaded.End.Kind);
            Equal(true, loaded.Look(now.AddMinutes(20)));

            countdown.Pause(now.AddMinutes(4));
            new Settings { Countdown = countdown.ToSaved() }.Save(folder);
            loaded = Countdown.From(Settings.Load(folder).Countdown);
            Equal(CountdownState.Paused, loaded.State);
            Equal(0.6, loaded.Fraction(now));

            countdown.Reset();
            loaded = Countdown.From(countdown.ToSaved());
            Equal(CountdownState.Ready, loaded.State);
            Equal(TimeSpan.FromMinutes(10), loaded.Length);
        });
    }

    public static void Countdown_ignores_damaged_settings()
    {
        Equal(Countdown.DefaultLength, Countdown.From(null).Length);
        foreach (var bad in new[] { 0, -5, 1e300, double.NaN })
        {
            Equal(Countdown.DefaultLength, Countdown.From(new SavedCountdown { Length = bad }).Length);
            Equal(CountdownState.Ready, Countdown.From(new SavedCountdown { Length = 60, Total = bad, End = now }).State);
            Equal(CountdownState.Ready, Countdown.From(new SavedCountdown { Length = 60, Total = 60, Left = bad }).State);
        }
    }

    public static void Lengths_can_be_typed_in_many_ways()
    {
        foreach (var test in new[]
        {
            "25=25:00", " 90 =1:30:00", "1:30=1:30", "90:00=1:30:00", "1:30:00=1:30:00", "0:05=0:05", "1h=1:00:00", "1 hour=1:00:00", "2 hours=2:00:00",
            "1.5h=1:30:00", "1,5 h=1:30:00", "1h30=1:30:00", "1h 30m=1:30:00", "10m=10:00", "10 min=10:00", "5 minutes=5:00", "45s=45", "15s=15", "2m 30s=2:30",
            "90 sec=1:30", "24h=24:00:00"
        })
        {
            var parts = test.Split('=');
            var length = TimeText.ParseLength(parts[0]);
            if (length == null) throw new Exception("couldn't read " + parts[0]);
            Equal(parts[1].Contains(":") ? parts[1] : "0:" + parts[1], TimeText.Clock(length.Value));
            Equal(length, TimeText.ParseLength(TimeText.Length(length.Value))); // It reads what it writes.
            Equal(length, TimeText.ParseLength(TimeText.Clock(length.Value)));
        }
        foreach (var wrong in new[] { null, "", "0", "0:00", "abc", "-5", "1:75", "1:75:00", "25h", "9999", "5 6 7", "h", "1:", "10x", "\u0661" }) Equal(null, TimeText.ParseLength(wrong));
    }

    public static void Length_is_short_and_clear()
    {
        Equal("10 min, 1 hour, 2 hours, 1h 30m, 2m 30s, 45 sec, 1h 5s", string.Join(", ", new[] { 600, 3600, 7200, 5400, 150, 45, 3605 }
            .Select(s => TimeText.Length(TimeSpan.FromSeconds(s)))));
        Equal("10:00", TimeText.ClockLeft(TimeSpan.FromSeconds(599.2)));
        Equal("0:01", TimeText.ClockLeft(TimeSpan.FromSeconds(0.1)));
        Equal("0:00", TimeText.ClockLeft(TimeSpan.Zero));
    }

    // ---- Sounds ----

    static double[] Listen(Sound sound, double seconds)
    {
        var result = new double[(int)(seconds * Sound.Rate) * 2];
        for (var i = 0; i < result.Length; i += 2) sound.Next(out result[i], out result[i + 1]);
        return result;
    }

    static double Loudness(double[] samples) { return Math.Sqrt(samples.Sum(s => s * s) / samples.Length); }

    public static void Sounds_are_heard_and_not_distorted()
    {
        foreach (var heard in Sounds.Alarms.Concat(Sounds.Passing).AsParallel().Select(c => new { Choice = c, Samples = Listen(c.Create(), 30) }))
        {
            var choice = heard.Choice;
            var samples = heard.Samples;
            var peak = samples.Max(s => Math.Abs(s));
            var loudness = Loudness(samples);
            if (Environment.GetEnvironmentVariable("SOUND_LEVELS") != null) Console.WriteLine("{0,-10} peak {1:0.00}  loudness {2:0.000}", choice.Key, peak, loudness);
            if (!(peak > 0.2 && peak < 1.1)) throw new Exception(choice.Key + " has a peak of " + peak);
            if (!(loudness > 0.01 && loudness < 0.4)) throw new Exception(choice.Key + " has a loudness of " + loudness);
            Equal(true, Math.Abs(samples.Average()) < 0.01);
        }
    }

    public static void Clock_ticks_every_second()
    {
        var samples = Listen(Sounds.Find(Sounds.Passing, "ticktock").Create(0.25), 60.5);
        var starts = new List<int>();
        var silent = 4000; // How many samples it was silent. A click has no silence of this length inside.
        for (var i = 0; i < samples.Length / 2; i++)
        {
            if (samples[2 * i] != 0 && silent >= 4000) starts.Add(i);
            silent = samples[2 * i] == 0 ? silent + 1 : 0;
        }
        Equal(61, starts.Count);
        for (var i = 0; i < starts.Count; i++) Equal(true, Math.Abs(starts[i] / (double)Sound.Rate - 0.25 - i) < 0.001);
    }

    public static void Unknown_sound_is_none()
    {
        Equal(null, Sounds.Find(Sounds.Passing, null));
        Equal(null, Sounds.Find(Sounds.Alarms, "trumpet"));
        Equal(10, Sounds.Alarms.Concat(Sounds.Passing).Select(c => c.Key).Distinct().Count());
    }
}
