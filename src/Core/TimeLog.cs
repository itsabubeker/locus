using System;
using System.Collections.Generic;
using System.Linq;

namespace Locus.Core
{
    /// <summary>Time that was spent on something. Everything but the start is optional. Times are in UTC.</summary>
    public sealed class TimeEntry
    {
        public string Id { get; set; }

        /// <summary>The user's own title. When it is null, the one of the task is shown.</summary>
        public string Title { get; set; }

        public string ProjectId { get; set; }

        /// <summary>The task can be deleted. The entry still has its id then, so that undo connects them again.</summary>
        public string TaskId { get; set; }

        public DateTime Start { get; set; }

        /// <summary>Null while the timer runs.</summary>
        public DateTime? End { get; set; }

        public bool IsBlank { get { return Title == null && ProjectId == null && TaskId == null; } }
    }

    /// <summary>The part of an entry that falls on one day. For the running entry, it ends now.</summary>
    public sealed class TimeSlice
    {
        public TimeEntry Entry { get; set; }
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public TimeSpan Length { get { return End - Start; } }
    }

    public sealed class TimeDay
    {
        /// <summary>Midnight, in local time.</summary>
        public DateTime Date { get; set; }

        /// <summary>Newest first.</summary>
        public List<TimeSlice> Slices { get; set; }
        public TimeSpan Total { get { return new TimeSpan(Slices.Sum(s => s.Length.Ticks)); } }
    }

    /// <summary>
    /// The timer and everything it recorded, in the table time_entries. Only the running entry is kept in memory: the rest is
    /// asked for when it is shown.
    /// </summary>
    public sealed class TimeLog
    {
        /// <summary>After a longer silence the computer slept or Locus was closed, so the entry ends where the silence began.</summary>
        public static readonly TimeSpan LongestGap = TimeSpan.FromMinutes(5);

        /// <summary>A shorter entry with nothing filled in was a wrong click.</summary>
        public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(10);

        private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(1);
        private const string Columns = "id, title, project_id, task_id, started_at, ended_at";

        private readonly Store store;
        private readonly Func<DateTime> utcNow;
        private DateTime seen; // When the timer was last seen running,
        private DateTime savedSeen; // and what the database knows about it.

        /// <summary>Raised when the timer starts or stops, or an entry changes. Not while the time just goes on.</summary>
        public event Action Changed;

        /// <summary>Load the store first. An entry that was still running goes on, or ends when it was last seen.</summary>
        public TimeLog(Store store, Func<DateTime> utcNow = null)
        {
            this.store = store;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
            Reload();
            seen = savedSeen;
            Tick();
        }

        /// <summary>Null when the timer is stopped.</summary>
        public TimeEntry Running { get; private set; }

        public TimeSpan Elapsed
        {
            get
            {
                var elapsed = Running == null ? TimeSpan.Zero : utcNow() - Running.Start;
                return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
            }
        }

        // ---- The timer ----

        /// <summary>Starts a new entry. If the timer runs, the old one ends here.</summary>
        public void Start(string title = null, string projectId = null, string taskId = null)
        {
            Tick(); // Time asleep doesn't count, also when this comes before the next tick.
            Write(new TimeEntry { Id = Workspace.NewId(), Title = title, ProjectId = projectId, TaskId = taskId, Start = utcNow() });
        }

        public void Stop()
        {
            Tick();
            if (Running == null) return;
            End(store.OpenToWrite(), utcNow());
            Reload();
            OnChanged();
        }

        /// <summary>Call this once a second while the timer runs.</summary>
        public void Tick()
        {
            if (Running == null) return;
            var now = utcNow();
            if (now - seen > LongestGap)
            {
                End(store.OpenToWrite(), seen);
                Reload();
                OnChanged();
                return;
            }
            seen = now;
            if (now < savedSeen || now - savedSeen >= SaveInterval) SaveSeen();
        }

        /// <summary>Locus quits. When it starts again soon, the entry goes on. Otherwise it ends here.</summary>
        public void Quit()
        {
            Tick();
            if (Running != null) SaveSeen();
        }

        private void SaveSeen()
        {
            savedSeen = seen; // Also when saving fails: trying again every second would be slow.
            store.OpenToWrite().Run("UPDATE time_entries SET seen_at = ? WHERE id = ?", DocumentTables.ToNumber(seen), Running.Id);
        }

        /// <summary>Reads the running entry again. Needed after the tasks changed, because deleting one gives its title to the entry.</summary>
        public void Reload()
        {
            TimeEntry running = null;
            if (store.Database != null)
                store.Database.Read("SELECT " + Columns + ", seen_at FROM time_entries WHERE ended_at IS NULL", row =>
                {
                    running = ToEntry(row);
                    savedSeen = DocumentTables.ToTime(row.Number(6));
                });
            Running = running; // Only now: when reading fails, the timer still runs.
        }

        private void End(Database database, DateTime end)
        {
            if (Running == null) return;
            if (end < Running.Start) end = Running.Start; // The clock of the computer was changed.
            if (Running.IsBlank && end - Running.Start < Shortest) database.Run("DELETE FROM time_entries WHERE id = ?", Running.Id);
            else database.Run("UPDATE time_entries SET ended_at = ?, seen_at = ? WHERE id = ?",
                DocumentTables.ToNumber(end), DocumentTables.ToNumber(end), Running.Id);
        }

        // ---- Entries ----

        /// <summary>Returns null when there is no such entry, for example because it was a wrong click.</summary>
        public TimeEntry Find(string id)
        {
            TimeEntry found = null;
            if (store.Database != null)
                store.Database.Read("SELECT " + Columns + " FROM time_entries WHERE id = ?", row => found = ToEntry(row), id);
            return found;
        }

        /// <summary>Adds an entry, changes it, or puts a deleted one back. One without an end becomes the running entry.</summary>
        public void Save(TimeEntry entry)
        {
            if (entry.End < entry.Start) throw new ArgumentException("The end is before the start.");
            var wasRunning = entry.End == null && Running != null && Running.Id == entry.Id;
            var last = seen;
            Tick();
            // The computer slept, so the entry has just ended. This change must not start it again and count that time.
            if (wasRunning && Running == null) entry.End = last < entry.Start ? entry.Start : last;
            Write(entry);
        }

        private void Write(TimeEntry entry)
        {
            entry.Id = entry.Id ?? Workspace.NewId();
            entry.Title = string.IsNullOrWhiteSpace(entry.Title) ? null : entry.Title.Trim();
            var now = utcNow();
            var database = store.OpenToWrite();
            database.InTransaction(() =>
            {
                if (entry.End == null && Running != null && Running.Id != entry.Id) End(database, now);
                Put(database, entry, now);
            });
            if (entry.End == null) seen = now;
            Reload();
            OnChanged();
        }

        private static void Put(Database database, TimeEntry entry, DateTime now)
        {
            // The project can be gone when a deleted entry is put back.
            database.Run(@"INSERT INTO time_entries (id, title, project_id, task_id, started_at, ended_at, seen_at)
                VALUES (?, ?, (SELECT id FROM projects WHERE id = ?), ?, ?, ?, ?)
                ON CONFLICT (id) DO UPDATE SET title = excluded.title, project_id = excluded.project_id, task_id = excluded.task_id,
                    started_at = excluded.started_at, ended_at = excluded.ended_at, seen_at = excluded.seen_at",
                entry.Id, entry.Title, entry.ProjectId, entry.TaskId, DocumentTables.ToNumber(entry.Start),
                entry.End == null ? (object)null : DocumentTables.ToNumber(entry.End.Value), DocumentTables.ToNumber(entry.End ?? now));
        }

        /// <summary>
        /// Takes a part out of an entry, for example because nobody was there. What comes after it becomes an entry of its own, and
        /// goes on when the timer runs. Does nothing when the entry is gone or was at another time.
        /// </summary>
        public void Cut(string id, DateTime from, DateTime to)
        {
            Tick();
            var entry = Find(id);
            if (entry == null || to <= from || to <= entry.Start || entry.End <= from) return;
            var hasBefore = from > entry.Start && !(entry.IsBlank && from - entry.Start < Shortest);
            var hasAfter = entry.End == null || entry.End > to;
            var now = utcNow();
            var database = store.OpenToWrite();
            database.InTransaction(() =>
            {
                if (!hasBefore) database.Run("DELETE FROM time_entries WHERE id = ?", id);
                else Put(database, Part(entry, id, entry.Start, from), now);
                if (hasAfter) Put(database, Part(entry, hasBefore ? Workspace.NewId() : id, to, entry.End), now);
            });
            Reload();
            OnChanged();
        }

        private static TimeEntry Part(TimeEntry entry, string id, DateTime start, DateTime? end)
        {
            return new TimeEntry { Id = id, Title = entry.Title, ProjectId = entry.ProjectId, TaskId = entry.TaskId, Start = start, End = end };
        }

        public void Delete(TimeEntry entry)
        {
            store.OpenToWrite().Run("DELETE FROM time_entries WHERE id = ?", entry.Id);
            Reload();
            OnChanged();
        }

        /// <summary>Puts a deleted entry back. A running one goes on, but after a longer time it ends where it was deleted.</summary>
        public void Restore(TimeEntry entry, DateTime deleted)
        {
            if (entry.End == null && utcNow() - deleted > LongestGap) entry.End = deleted < entry.Start ? entry.Start : deleted;
            Save(entry);
        }

        // ---- What was recorded ----

        /// <summary>A number of days up to and including <paramref name="last"/>, newest first. Days without entries are included.</summary>
        public List<TimeDay> Days(DateTime last, int count)
        {
            var days = Enumerable.Range(0, count).Select(i => new TimeDay { Date = last.Date.AddDays(-i), Slices = new List<TimeSlice>() }).ToList();
            DateTime from = ToUtc(days[count - 1].Date), to = ToUtc(last.Date.AddDays(1));
            var entries = new List<TimeEntry>();
            if (store.Database != null)
                store.Database.Read("SELECT " + Columns + " FROM time_entries WHERE ended_at > ? AND started_at < ?", row => entries.Add(ToEntry(row)),
                    DocumentTables.ToNumber(from), DocumentTables.ToNumber(to));
            if (Running != null) entries.Add(Running);

            var now = utcNow();
            foreach (var day in days)
            {
                DateTime start = ToUtc(day.Date), end = ToUtc(day.Date.AddDays(1));
                foreach (var entry in entries)
                {
                    // The running one is listed from its first moment, while it has no length yet.
                    var entryEnd = entry.End ?? (now < entry.Start ? entry.Start : now);
                    if (entry.Start >= end || (entryEnd <= start && entry.Start != start)) continue;
                    day.Slices.Add(new TimeSlice { Entry = entry, Start = entry.Start < start ? start : entry.Start, End = entryEnd > end ? end : entryEnd });
                }
                day.Slices.Sort((a, b) => b.Start.CompareTo(a.Start));
            }
            return days;
        }

        /// <summary>Whether something was recorded before a day.</summary>
        public bool HasBefore(DateTime day)
        {
            var found = false;
            if (store.Database != null) // By the start, because an entry can go on after midnight.
                store.Database.Read("SELECT 1 FROM time_entries WHERE started_at < ? LIMIT 1", row => found = true, DocumentTables.ToNumber(ToUtc(day.Date)));
            return found;
        }

        /// <summary>What the last month was spent on, each thing once and the newest first. These entries have no id and no times.</summary>
        public List<TimeEntry> Recent(int count)
        {
            var recent = new List<TimeEntry>();
            if (store.Database == null) return recent;
            store.Database.Read(@"SELECT title, project_id, task_id FROM time_entries
                WHERE ended_at > ? AND (title IS NOT NULL OR task_id IS NOT NULL)
                GROUP BY title, project_id, task_id ORDER BY MAX(started_at) DESC LIMIT ?",
                row => recent.Add(new TimeEntry { Title = row.Text(0), ProjectId = row.Text(1), TaskId = row.Text(2) }),
                DocumentTables.ToNumber(utcNow().AddDays(-30)), count);
            return recent;
        }

        private static TimeEntry ToEntry(Database.Row row)
        {
            return new TimeEntry
            {
                Id = row.Text(0), Title = row.Text(1), ProjectId = row.Text(2), TaskId = row.Text(3), Start = DocumentTables.ToTime(row.Number(4)),
                End = row.IsNull(5) ? (DateTime?)null : DocumentTables.ToTime(row.Number(5))
            };
        }

        /// <summary>Works for a midnight that daylight saving time skips, too.</summary>
        private static DateTime ToUtc(DateTime local) { return DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime(); }

        private void OnChanged()
        {
            var handler = Changed;
            if (handler != null) handler();
        }
    }
}
