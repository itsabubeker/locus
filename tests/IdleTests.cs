using System;
using System.Linq;
using Locus.Core;

/// <summary>Tests of noticing that nobody was there, and of taking that time out of an entry.</summary>
static partial class Tests
{
    public static void Long_pause_is_noticed_when_somebody_is_back()
    {
        var watch = new IdleWatch();
        var left = now;
        Equal(null, watch.Look(left.AddMinutes(9), left, false));
        for (var minute = 10; minute < 24; minute++) Equal(null, watch.Look(left.AddMinutes(minute), left.AddMilliseconds(-minute), false));
        var back = left.AddMinutes(24);
        var absence = watch.Look(back.AddSeconds(1), back, false);
        Equal(left.AddMilliseconds(-10), absence.From);
        Equal(back, absence.To);
        Equal(null, watch.Look(back.AddSeconds(2), back, false)); // Asked once.
    }

    public static void Short_pause_is_nothing()
    {
        var watch = new IdleWatch();
        Equal(null, watch.Look(now.AddMinutes(9), now, false));
        Equal(null, watch.Look(now.AddMinutes(9.5), now.AddMinutes(9.4), false));
    }

    public static void Locked_computer_counts_sooner()
    {
        var watch = new IdleWatch();
        Equal(null, watch.Look(now.AddSeconds(1), now, true));
        Equal(null, watch.Look(now.AddMinutes(1), now.AddMinutes(1), true)); // Somebody touches the mouse, but doesn't unlock it.
        var absence = watch.Look(now.AddMinutes(3), now, false); // The password didn't count as input.
        Equal(TimeSpan.FromMinutes(3), absence.Length);

        watch.Look(now.AddSeconds(1), now, true);
        Equal(null, watch.Look(now.AddSeconds(90), now.AddSeconds(90), false));
        watch.Look(now.AddMinutes(10), now, false); // The lock of before doesn't count any more.
        Equal(null, watch.Finish(now.AddMinutes(5)));
    }

    public static void Absence_can_end_when_the_computer_sleeps()
    {
        var watch = new IdleWatch();
        Equal(null, watch.Finish(now));
        watch.Look(now.AddMinutes(30), now, false);
        Equal(TimeSpan.FromMinutes(30), watch.Finish(now.AddMinutes(30)).Length);
        watch.Look(now.AddMinutes(30), now, false);
        watch.Reset();
        Equal(null, watch.Finish(now.AddMinutes(30)));
    }

    public static void Time_away_can_be_taken_out_of_the_running_entry()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("Work");
            var start = now;
            Run(time, 3600);
            time.Cut(time.Running.Id, start.AddMinutes(20), start.AddMinutes(50));
            Equal("Work", time.Running.Title);
            Equal(start.AddMinutes(50), time.Running.Start);
            Equal(TimeSpan.FromMinutes(10), time.Elapsed);
            Equal(TimeSpan.FromMinutes(20), Entries(time)[1].End - Entries(time)[1].Start);
            Equal("Work", Entries(time)[1].Title);

            // Away since before the start: there is nothing to keep before it.
            time.Cut(time.Running.Id, start, start.AddMinutes(55));
            Equal(2, Entries(time).Count);
            Equal(TimeSpan.FromMinutes(5), time.Elapsed);
        });
    }

    public static void Time_away_can_be_taken_out_of_an_ended_entry()
    {
        WithTime((time, store, folder) =>
        {
            var start = now.AddHours(-1);
            Func<double, double, string> cut = (from, to) =>
            {
                foreach (var old in Entries(time)) time.Delete(old);
                var entry = new TimeEntry { Title = "Work", Start = start, End = now };
                time.Save(entry);
                time.Cut(entry.Id, start.AddMinutes(from), start.AddMinutes(to));
                return string.Join(", ", Entries(time).OrderBy(e => e.Start).Select(e => (e.Start - start).TotalMinutes + "-" + (e.End.Value - start).TotalMinutes));
            };
            Equal("0-30", cut(30, 60));
            Equal("0-30", cut(30, 90));
            Equal("0-20, 40-60", cut(20, 40));
            Equal("40-60", cut(-5, 40));
            Equal("", cut(-5, 60));
            Equal("0-60", cut(60, 90));
            Equal("0-60", cut(-20, 0));
            time.Cut("gone", start, now);
            Equal(null, time.Running);
        });
    }
}
