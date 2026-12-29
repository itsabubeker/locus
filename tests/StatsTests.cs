using System;
using System.Linq;
using Locus.Core;

/// <summary>Tests of the numbers in the Overview.</summary>
static partial class Tests
{
    public static void Stats_compare_these_days_with_the_ones_before()
    {
        WithTime((time, store, folder) =>
        {
            var today = now.ToLocalTime().Date;
            var w = New();
            var project = w.AddProject("P");
            store.Save(w.Document);
            var entry = Entry("Now", today.AddDays(-6), today.AddDays(-6).AddHours(2));
            entry.ProjectId = project.Id;
            time.Save(entry);
            time.Save(Entry("Now", today.AddHours(1), today.AddHours(2)));
            time.Save(Entry("Before", today.AddDays(-7).AddHours(23), today.AddDays(-6).AddHours(1))); // One hour on each side.
            time.Save(Entry("Long ago", today.AddDays(-14), today.AddDays(-14).AddHours(5)));

            FinishedTask(w, project, today.AddDays(-9), today.AddDays(-6));
            FinishedTask(w, null, today.AddDays(-1), today);
            FinishedTask(w, null, today.AddDays(-8), today.AddDays(-7));
            FinishedTask(w, null, today.AddDays(-20), today.AddDays(-14));
            Add(w, "Open");

            var stats = new Stats(w.Document, time, today, 7, 1);
            Equal(TimeSpan.FromHours(4), stats.Time);
            Equal(TimeSpan.FromHours(1), stats.TimeBefore);
            Equal(TimeSpan.FromHours(2), stats.TimeOf(project));
            Equal(TimeSpan.FromHours(2), stats.TimeOf(null));
            Equal(2, stats.Finished);
            Equal(1, stats.FinishedBefore);
            Equal(2, stats.Added);
            Equal(1, stats.FinishedOf(project));
            Equal(1, stats.FinishedOf(null));
            Equal(TimeSpan.FromDays(2), stats.TypicalAge); // Between one and three days.

            Equal("3 0 0 0 0 0 1", string.Join(" ", stats.Periods.Select(p => p.Time.TotalHours)));
            Equal("1 0 0 0 0 0 1", string.Join(" ", stats.Periods.Select(p => p.Finished)));
            Equal("0 0 0 0 0 1 1", string.Join(" ", stats.Periods.Select(p => p.Added)));

            var weeks = new Stats(w.Document, time, today, 2, 7);
            Equal("1 4", string.Join(" ", weeks.Periods.Select(p => p.Time.TotalHours)));
            Equal(today, weeks.Periods[1].Last);
            Equal(today.AddDays(-6), weeks.Periods[1].First);
        });
    }

    public static void Stats_add_up_the_time_of_a_task()
    {
        WithTime((time, store, folder) =>
        {
            var today = now.ToLocalTime().Date;
            var w = New();
            var task = Add(w, "Task");
            store.Save(w.Document);
            foreach (var title in new[] { null, "A part of it" })
            {
                var entry = Entry(title, today, today.AddMinutes(title == null ? 20 : 15));
                entry.TaskId = task.Id;
                time.Save(entry);
            }
            time.Save(Entry("Call", today, today.AddMinutes(30)));
            time.Save(Entry(null, today, today.AddMinutes(10)));

            Func<string> topics = () => string.Join(", ", new Stats(w.Document, time, today, 7, 1).Topics
                .Select(t => (t.Title ?? "-") + (t.Task == null ? " " : "* ") + t.Time.TotalMinutes));
            Equal("Task* 35, Call 30, - 10", topics());
            w.DeleteTask(task);
            store.Save(w.Document);
            Equal("Call 30, Task 20, A part of it 15, - 10", topics());
        });
    }

    public static void Stats_of_nothing_are_zero()
    {
        WithTime((time, store, folder) =>
        {
            var stats = new Stats(New().Document, time, now.ToLocalTime().Date, 12, 7);
            Equal(12, stats.Periods.Count);
            Equal(TimeSpan.Zero, stats.Time);
            Equal(null, stats.TypicalAge);
            Equal(0, stats.Topics.Count);
        });
    }

    public static void Scales_end_at_a_round_number()
    {
        Equal("2 2 4 10 12 20 100 120", string.Join(" ", new[] { 0, 1, 2.5, 9, 11, 17, 81, 101 }.Select(Stats.ScaleTop)));
    }

    public static void Rough_times_are_in_days_after_a_day()
    {
        Equal("5h 30m", TimeText.Rough(TimeSpan.FromHours(5.5)));
        Equal("1 day", TimeText.Rough(TimeSpan.FromHours(30)));
        Equal("3 days", TimeText.Rough(TimeSpan.FromHours(70)));
    }

    static void FinishedTask(Workspace w, Project project, DateTime added, DateTime finished)
    {
        var task = w.Add(w.Parse("Task"), project, Status.Done);
        task.CreatedAt = added.AddHours(12).ToUniversalTime();
        task.CompletedAt = finished.AddHours(12).ToUniversalTime();
    }
}
