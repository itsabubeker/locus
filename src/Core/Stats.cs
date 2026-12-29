using System;
using System.Collections.Generic;
using System.Linq;

namespace Locus.Core
{
    /// <summary>A day or a few days together: one bar in the charts.</summary>
    public sealed class StatsPeriod
    {
        /// <summary>The first and the last day, in local time.</summary>
        public DateTime First { get; set; }
        public DateTime Last { get; set; }

        public List<TimeSlice> Slices { get; set; }
        public TimeSpan Time { get { return Stats.Sum(Slices); } }
        public int Added { get; set; }
        public int Finished { get; set; }
    }

    /// <summary>A task or a title, and the time that went to it.</summary>
    public sealed class StatsTopic
    {
        /// <summary>Null for time without a task, or when the task was deleted.</summary>
        public TaskItem Task { get; set; }

        /// <summary>Null when nothing was filled in.</summary>
        public string Title { get; set; }
        public string ProjectId { get; set; }
        public TimeSpan Time { get; set; }
    }

    /// <summary>
    /// What was recorded, added and finished in a number of days up to today, compared with as many days before. Only tasks that
    /// still exist are counted, and a task that was taken out of Done isn't finished any more.
    /// </summary>
    public sealed class Stats
    {
        private static readonly int[] ScaleSteps = { 2, 4, 6, 8, 10, 12, 16 };

        private readonly Dictionary<string, TimeSpan> timeByProject;
        private readonly Dictionary<string, int> finishedByProject;

        /// <summary>Oldest first.</summary>
        public List<StatsPeriod> Periods { get; private set; }

        public TimeSpan Time { get; private set; }
        public TimeSpan TimeBefore { get; private set; }
        public int Added { get; private set; }
        public int Finished { get; private set; }
        public int FinishedBefore { get; private set; }

        /// <summary>From adding a task to finishing it. Half of the finished tasks took less. Null when none was finished.</summary>
        public TimeSpan? TypicalAge { get; private set; }

        /// <summary>The most time first.</summary>
        public List<StatsTopic> Topics { get; private set; }

        public Stats(Document document, TimeLog log, DateTime today, int periodCount, int daysPerPeriod)
        {
            var dayCount = periodCount * daysPerPeriod;
            var first = today.Date.AddDays(1 - dayCount);
            var days = log.Days(today, 2 * dayCount);
            var slices = days.Take(dayCount).SelectMany(d => d.Slices).ToList();
            Time = Sum(slices);
            TimeBefore = Sum(days.Skip(dayCount).SelectMany(d => d.Slices));

            var added = document.Tasks.Select(t => DayOf(t.CreatedAt)).Where(d => d >= first && d <= today).ToList();
            var finishedTasks = document.Tasks.Where(t => t.Status == Status.Done && t.CompletedAt != null).ToList();
            var finished = finishedTasks.Where(t => DayOf(t.CompletedAt.Value) >= first && DayOf(t.CompletedAt.Value) <= today).ToList();
            Added = added.Count;
            Finished = finished.Count;
            FinishedBefore = finishedTasks.Count(t => DayOf(t.CompletedAt.Value) < first && DayOf(t.CompletedAt.Value) >= first.AddDays(-dayCount));
            TypicalAge = Median(finished.Select(t => t.CompletedAt.Value - t.CreatedAt));

            Periods = Enumerable.Range(0, periodCount).Select(i =>
            {
                DateTime from = first.AddDays(i * daysPerPeriod), to = from.AddDays(daysPerPeriod - 1);
                return new StatsPeriod
                {
                    First = from, Last = to,
                    Slices = days.Where(d => d.Date >= from && d.Date <= to).SelectMany(d => d.Slices).ToList(),
                    Added = added.Count(d => d >= from && d <= to),
                    Finished = finished.Count(t => DayOf(t.CompletedAt.Value) >= from && DayOf(t.CompletedAt.Value) <= to)
                };
            }).ToList();

            timeByProject = slices.GroupBy(s => s.Entry.ProjectId ?? "").ToDictionary(g => g.Key, g => Sum(g));
            finishedByProject = finished.GroupBy(t => t.ProjectId ?? "").ToDictionary(g => g.Key, g => g.Count());
            Topics = TopicsOf(document, slices);
        }

        /// <summary>Null means "No project", here and below.</summary>
        public TimeSpan TimeOf(Project project)
        {
            TimeSpan time;
            return timeByProject.TryGetValue(project == null ? "" : project.Id, out time) ? time : TimeSpan.Zero;
        }

        public int FinishedOf(Project project)
        {
            int count;
            return finishedByProject.TryGetValue(project == null ? "" : project.Id, out count) ? count : 0;
        }

        /// <summary>All time of a task counts together, also when an entry has a title of its own. Other entries go by title and project.</summary>
        private static List<StatsTopic> TopicsOf(Document document, IEnumerable<TimeSlice> slices)
        {
            var tasks = document.Tasks.ToDictionary(t => t.Id);
            return slices.GroupBy(s =>
                {
                    var hasTask = s.Entry.TaskId != null && tasks.ContainsKey(s.Entry.TaskId);
                    return hasTask ? Tuple.Create(s.Entry.TaskId, "", "") : Tuple.Create("", s.Entry.Title, s.Entry.ProjectId);
                })
                .Select(g =>
                {
                    var task = g.Key.Item1 == "" ? null : tasks[g.Key.Item1];
                    return new StatsTopic
                    {
                        Task = task, Title = task == null ? g.Key.Item2 : task.Title,
                        ProjectId = task == null ? g.Key.Item3 : task.ProjectId, Time = Sum(g)
                    };
                })
                .Where(t => t.Time > TimeSpan.Zero).OrderByDescending(t => t.Time).ToList();
        }

        /// <summary>The top of a scale from 0: a round number that can be halved.</summary>
        public static int ScaleTop(double highest)
        {
            for (var unit = 1; ; unit *= 10)
                foreach (var step in ScaleSteps)
                    if (step * unit >= highest) return step * unit;
        }

        internal static TimeSpan Sum(IEnumerable<TimeSlice> slices) { return new TimeSpan(slices.Sum(s => s.Length.Ticks)); }

        private static TimeSpan? Median(IEnumerable<TimeSpan> times)
        {
            var sorted = times.Select(t => t < TimeSpan.Zero ? TimeSpan.Zero : t).OrderBy(t => t).ToList();
            if (sorted.Count == 0) return null;
            var middle = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[middle] : new TimeSpan((sorted[middle - 1].Ticks + sorted[middle].Ticks) / 2);
        }

        private static DateTime DayOf(DateTime utc) { return utc.ToLocalTime().Date; }
    }
}
