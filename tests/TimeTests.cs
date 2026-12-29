using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Locus.Core;

/// <summary>Tests of the timer, its entries and the totals.</summary>
static partial class Tests
{
    // ---- The timer ----

    public static void Timer_needs_nothing_but_a_start()
    {
        WithTime((time, store, folder) =>
        {
            Equal(null, time.Running);
            time.Start();
            now = now.AddMinutes(3);
            Equal("3:00", TimeText.Clock(time.Elapsed));
            time.Stop();
            Equal(null, time.Running);
            var entry = Entries(time).Single();
            Equal(true, entry.IsBlank);
            Equal(TimeSpan.FromMinutes(3), entry.End - entry.Start);
        });
    }

    public static void Only_one_entry_runs()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("One");
            Run(time, 60);
            time.Start("Two");
            Run(time, 30);
            Equal("Two", time.Running.Title);
            Equal("Two One", string.Join(" ", Entries(time).Select(e => e.Title)));
            Equal(TimeSpan.FromSeconds(60), Entries(time)[1].End - Entries(time)[1].Start);
            Throws<DatabaseException>(() => store.Database.Run("INSERT INTO time_entries (id, started_at, seen_at) VALUES ('x', 1, 1)"));
        });
    }

    public static void Wrong_clicks_are_dropped()
    {
        WithTime((time, store, folder) =>
        {
            time.Start();
            Run(time, 9);
            time.Stop();
            Equal(0, Entries(time).Count);
            time.Start("Short, but it has a title");
            Run(time, 9);
            time.Start();
            Run(time, 10);
            time.Stop();
            Equal(2, Entries(time).Count);
        });
    }

    public static void Time_asleep_is_not_counted()
    {
        WithTime((time, store, folder) =>
        {
            time.Start();
            Run(time, 600);
            now = now.AddHours(8);
            time.Tick();
            Equal(null, time.Running);
            Equal(TimeSpan.FromSeconds(600), Entries(time).Single().End - Entries(time).Single().Start);

            // A click can come before the first tick.
            time.Start();
            Run(time, 600);
            now = now.AddHours(8);
            time.Start();
            Equal(TimeSpan.FromSeconds(600), Entries(time)[1].End - Entries(time)[1].Start);

            Run(time, 60);
            now = now.AddMinutes(5); // Not long enough to be sleep.
            time.Tick();
            Equal(true, time.Running != null);
        });
    }

    public static void Change_right_after_sleep_does_not_count_it()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("Work");
            Run(time, 600);
            var entry = time.Find(time.Running.Id);
            entry.Title = "Renamed";
            now = now.AddHours(8);
            time.Save(entry);
            Equal(null, time.Running);
            Equal("Renamed", Entries(time).Single().Title);
            Equal(TimeSpan.FromSeconds(600), Entries(time).Single().End - Entries(time).Single().Start);
        });
    }

    public static void Failed_read_does_not_lose_the_timer()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("Work");
            store.Database.RunScript("ALTER TABLE time_entries RENAME TO hidden");
            Throws<DatabaseException>(time.Reload);
            store.Database.RunScript("ALTER TABLE hidden RENAME TO time_entries");
            Equal("Work", time.Running.Title);
            time.Start("Next");
            Equal("Next", time.Running.Title);
        });
    }

    public static void Crash_loses_a_minute_at_most()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("Work");
            Run(time, 150);
            now = now.AddHours(2);
            using (var next = new Store(folder))
            {
                next.Load();
                var later = new TimeLog(next, () => now);
                Equal(null, later.Running);
                var entry = Entries(later).Single();
                Equal(TimeSpan.FromSeconds(120), entry.End - entry.Start);
            }
        });
    }

    public static void Timer_goes_on_after_a_quick_restart()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("Work");
            Run(time, 90);
            time.Quit();
            now = now.AddMinutes(4);
            using (var next = new Store(folder))
            {
                next.Load();
                Equal("5:30", TimeText.Clock(new TimeLog(next, () => now).Elapsed));
            }
        });
    }

    public static void Clock_that_is_set_back_breaks_nothing()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("Work");
            now = now.AddHours(-1);
            time.Tick();
            Equal(TimeSpan.Zero, time.Elapsed);
            time.Stop();
            Equal(Entries(time).Single().Start, Entries(time).Single().End);
        });
    }

    // ---- Tasks and projects ----

    public static void Deleted_task_leaves_its_title_and_undo_connects_it_again()
    {
        WithTime((time, store, folder) =>
        {
            var w = New();
            var task = Add(w, "Fix login");
            w.Changed += (s, e) => { store.Save(w.Document); time.Reload(); };
            store.Save(w.Document);
            time.Start("My own title", null, task.Id);
            Run(time, 60);
            time.Start(null, null, task.Id);

            var index = w.DeleteTask(task);
            Equal("Fix login", time.Running.Title);
            w.RestoreTask(task, index);
            Equal(null, time.Running.Title);
            Equal(task.Id, time.Running.TaskId);
            Equal("My own title", Entries(time)[1].Title);

            w.MoveTask(task, null, Status.Done, null);
            Equal(true, time.Running != null);
        });
    }

    public static void Time_stays_with_the_old_project_until_that_is_deleted()
    {
        WithTime((time, store, folder) =>
        {
            var w = New();
            Project old = w.AddProject("Old"), other = w.AddProject("Other");
            var task = w.Add(w.Parse("Task"), old);
            store.Save(w.Document);
            time.Start(null, old.Id, task.Id);
            Run(time, 60);
            time.Stop();
            var entry = Entries(time).Single();

            w.MoveTask(task, other, Status.Todo, null);
            store.Save(w.Document);
            Equal(old.Id, Entries(time).Single().ProjectId);

            w.DeleteProject(old);
            store.Save(w.Document);
            Equal(null, Entries(time).Single().ProjectId);

            time.Delete(entry);
            time.Save(entry); // Undo, with a project that is gone.
            Equal(null, Entries(time).Single().ProjectId);
        });
    }

    // ---- Changing entries ----

    public static void Every_field_of_an_entry_can_be_changed()
    {
        WithTime((time, store, folder) =>
        {
            var w = New();
            var project = w.AddProject("P");
            var task = Add(w, "Task");
            store.Save(w.Document);
            time.Start();
            Run(time, 60);

            var entry = time.Running;
            entry.Title = "  Named \U0001F600 ";
            entry.ProjectId = project.Id;
            entry.TaskId = task.Id;
            entry.Start = entry.Start.AddHours(-1);
            time.Save(entry);
            Equal("1:01:00", TimeText.Clock(time.Elapsed));

            entry.End = now.AddMinutes(-1); // Filling in the end stops the timer.
            time.Save(entry);
            Equal(null, time.Running);
            var saved = time.Find(entry.Id);
            Equal("Named \U0001F600", saved.Title);
            Equal(project.Id, saved.ProjectId);
            Equal(task.Id, saved.TaskId);
            Equal(entry.Start, saved.Start);
            Equal(entry.End, saved.End);

            entry.End = entry.Start.AddSeconds(-1);
            Throws<ArgumentException>(() => time.Save(entry));
            Equal(saved.End, time.Find(entry.Id).End);
        });
    }

    public static void Deleted_entry_can_be_put_back_while_another_runs()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("First");
            Run(time, 60);
            var first = time.Running;
            time.Delete(first);
            Equal(null, time.Running);
            Equal(0, Entries(time).Count);
            time.Start("Second");
            Run(time, 60);
            time.Save(first);
            Equal("First", time.Running.Title);
            Equal(2, Entries(time).Count);
        });
    }

    public static void Running_entry_that_was_deleted_long_ago_comes_back_ended()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("Work");
            Run(time, 60);
            var entry = time.Running;
            var deleted = now;
            time.Delete(entry);
            now = now.AddMinutes(2);
            time.Restore(entry, deleted);
            Equal("Work", time.Running.Title);

            deleted = now;
            time.Delete(entry);
            now = now.AddHours(16);
            time.Restore(entry, deleted);
            Equal(null, time.Running);
            Equal(TimeSpan.FromMinutes(3), Entries(time).Single().End - Entries(time).Single().Start);
        });
    }

    public static void Changes_to_time_are_announced()
    {
        WithTime((time, store, folder) =>
        {
            var changes = 0;
            time.Changed += () => changes++;
            time.Start("A");
            Run(time, 120);
            Equal(1, changes);
            time.Stop();
            time.Stop();
            Equal(2, changes);
            time.Delete(Entries(time).Single());
            Equal(3, changes);
        });
    }

    // ---- Totals ----

    public static void Totals_split_at_local_midnight_and_count_overlaps_twice()
    {
        WithTime((time, store, folder) =>
        {
            var today = now.ToLocalTime().Date;
            time.Save(Entry("Night", today.AddMinutes(-30), today.AddMinutes(45)));
            time.Save(Entry("Same time", today.AddMinutes(15), today.AddMinutes(45)));
            var days = time.Days(today, 3);
            Equal("1h 15m", TimeText.Short(days[0].Total));
            Equal("Same time Night", string.Join(" ", days[0].Slices.Select(s => s.Entry.Title)));
            Equal("30m", TimeText.Short(days[1].Total));
            Equal(0, days[2].Slices.Count);
            Equal(false, time.HasBefore(today.AddDays(-1)));
            Equal(true, time.HasBefore(today.AddDays(1)));
            Equal(true, time.HasBefore(today)); // The part before midnight.
        });
    }

    public static void Running_entry_counts_up_to_now()
    {
        WithTime((time, store, folder) =>
        {
            time.Start();
            Equal(1, Entries(time).Count);
            Run(time, 200);
            Equal(TimeSpan.FromSeconds(200), time.Days(now.ToLocalTime(), 1)[0].Total);
        });
    }

    public static void Recent_work_is_listed_once()
    {
        WithTime((time, store, folder) =>
        {
            foreach (var title in new[] { "A", "B", null, "A", "C" })
            {
                time.Start(title);
                Run(time, 60);
            }
            time.Stop();
            Equal("C A B", string.Join(" ", time.Recent(5).Select(e => e.Title)));
            Equal("C A", string.Join(" ", time.Recent(2).Select(e => e.Title)));
        });
    }

    // ---- The database ----

    public static void Database_from_before_time_tracking_gets_the_table()
    {
        InFolder((store, folder) =>
        {
            var document = FullDocument();
            store.Save(document);
            store.Dispose();
            using (var old = new Database(Path.Combine(folder, "locus.db"))) old.RunScript("DROP TABLE time_entries; PRAGMA user_version = 1;");
            Same(document, folder);
            using (var next = new Store(folder))
            {
                next.Load();
                var time = new TimeLog(next, () => now);
                time.Start("Works");
                Equal("Works", time.Running.Title);
            }
        });
    }

    public static void Time_alone_makes_a_backup_too()
    {
        WithTime((time, store, folder) =>
        {
            time.Start("A");
            Run(time, 60);
            time.Stop();
            Equal(1, Directory.GetFiles(Path.Combine(folder, "backups")).Length);
        });
    }

    // ---- Typed times ----

    public static void Times_can_be_typed_in_many_ways()
    {
        InCulture("en-US", () =>
        {
            foreach (var text in new[] { "9:30", "930", "0930", "9.30", " 9:30 am", "9:30AM", "9:30 a", "9h30" })
                Equal(new TimeSpan(9, 30, 0), TimeText.ParseTime(text));
            Equal(new TimeSpan(14, 0, 0), TimeText.ParseTime("2 pm"));
            Equal(new TimeSpan(0, 5, 0), TimeText.ParseTime("12:05 AM"));
            Equal(new TimeSpan(12, 0, 0), TimeText.ParseTime("12p"));
            foreach (var text in new[] { null, "", "x", "24:00", "9:60", "13 pm", "9:3", "-1", "9:30 AM x" }) Equal(null, TimeText.ParseTime(text));
        });
        // What the app shows must be readable again.
        foreach (var name in new[] { "en-US", "de-DE", "nl-NL", "fr-FR", "ja-JP", "es-MX", "fi-FI", "ko-KR", "zh-TW" })
            InCulture(name, () => Equal(new TimeSpan(15, 7, 0), TimeText.ParseTime(new DateTime(2026, 1, 2, 15, 7, 0).ToString("t"))));
    }

    public static void Dates_can_be_typed_in_many_ways()
    {
        var today = new DateTime(2026, 1, 10);
        InCulture("en-US", () =>
        {
            Equal(today, TimeText.ParseDate("Today", today));
            Equal(new DateTime(2026, 1, 9), TimeText.ParseDate("yesterday", today));
            Equal(new DateTime(2026, 1, 3), TimeText.ParseDate("jan 3", today));
            Equal(new DateTime(2025, 12, 29), TimeText.ParseDate("Dec 29", today));
            Equal(new DateTime(2025, 12, 29), TimeText.ParseDate("12/29/25", today));
            Equal(new DateTime(2026, 12, 29), TimeText.ParseDate("Dec 29, 2026", today));
            foreach (var text in new[] { null, "", "x", "9:30", "Jan 40" }) Equal(null, TimeText.ParseDate(text, today));
        });
        foreach (var name in new[] { "en-US", "de-DE", "nl-NL", "fr-FR", "ja-JP" })
            InCulture(name, () => Equal(new DateTime(2025, 3, 4), TimeText.ParseDate(TimeText.Date(new DateTime(2025, 3, 4)), today)));
    }

    public static void End_can_be_after_midnight_but_not_before_the_start()
    {
        var day = new DateTime(2026, 1, 9);
        Equal(day.AddHours(25), TimeText.EndAfter(day.AddHours(22), TimeSpan.FromHours(1)));
        Equal(day.AddHours(11), TimeText.EndAfter(day.AddHours(10), TimeSpan.FromHours(11)));
        Equal(day.AddHours(9), TimeText.EndAfter(day.AddHours(10), TimeSpan.FromHours(9)));

        var noon = day.AddHours(12);
        Equal(null, TimeText.Problem(noon, noon.AddHours(1), noon));
        Equal("The end is before the start.", TimeText.Problem(noon, noon.AddHours(-1), noon));

        // When the clocks go forward, 2:30 is 3:30.
        var zone = TimeZoneInfo.Local;
        for (var date = new DateTime(2026, 1, 1); date.Year == 2026; date = date.AddMinutes(30))
            if (zone.IsInvalidTime(date) && !zone.IsInvalidTime(date.AddMinutes(30)))
                Equal("The end is before the start.", TimeText.Problem(date, date.AddMinutes(40), date.AddDays(1)));
        Equal("The start is in the future.", TimeText.Problem(noon.AddHours(1), null, noon));
        Equal("This day is in the future.", TimeText.Problem(noon.AddDays(1), noon.AddDays(2), noon));
    }

    // ---- Helpers ----

    static void WithTime(Action<TimeLog, Store, string> test)
    {
        InFolder((store, folder) =>
        {
            store.Load();
            test(new TimeLog(store, () => now), store, folder);
        });
    }

    /// <summary>Lets the timer run, with a tick every second.</summary>
    static void Run(TimeLog time, int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            now = now.AddSeconds(1);
            time.Tick();
        }
    }

    static System.Collections.Generic.List<TimeEntry> Entries(TimeLog time)
    {
        return time.Days(now.ToLocalTime(), 3).SelectMany(d => d.Slices).Select(s => s.Entry).GroupBy(e => e.Id).Select(g => g.First()).ToList();
    }

    static TimeEntry Entry(string title, DateTime start, DateTime end)
    {
        return new TimeEntry { Title = title, Start = start.ToUniversalTime(), End = end.ToUniversalTime() };
    }

    static void InCulture(string name, Action test)
    {
        var before = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
        try { test(); }
        finally { Thread.CurrentThread.CurrentCulture = before; }
    }
}
