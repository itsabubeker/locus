using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Locus.Core;

namespace Locus.App
{
    /// <summary>Runs the timer: ticks once a second while it is on, and tells the windows about it.</summary>
    sealed class Tracker
    {
        private readonly Workspace workspace;
        private readonly DispatcherTimer timer = new DispatcherTimer();

        public readonly TimeLog Log;

        /// <summary>The timer started or stopped, or an entry changed.</summary>
        public event Action Changed;

        /// <summary>Once a second while the timer runs.</summary>
        public event Action Ticked;

        /// <summary>Make this after the tasks are saved on each change, because deleting a task changes its entries.</summary>
        public Tracker(TimeLog log, Workspace workspace)
        {
            Log = log;
            this.workspace = workspace;
            log.Changed += OnChanged;
            workspace.Changed += (s, e) => { if (IsRunning) Try(log.Reload); };
            timer.Tick += (s, e) => Tick();
            Schedule();
        }

        public bool IsRunning { get { return Log.Running != null; } }

        public bool IsRunningOn(TaskItem task) { return IsRunning && Log.Running.TaskId == task.Id; }

        // ---- What an entry is about ----

        public TaskItem TaskOf(TimeEntry entry)
        {
            return entry.TaskId == null ? null : workspace.Document.Tasks.FirstOrDefault(t => t.Id == entry.TaskId);
        }

        public Project ProjectOf(TimeEntry entry)
        {
            return entry.ProjectId == null ? null : workspace.Document.Projects.FirstOrDefault(p => p.Id == entry.ProjectId);
        }

        /// <summary>Its own title, or the one of its task. Null when it has neither.</summary>
        public string TitleOf(TimeEntry entry)
        {
            var task = entry.Title == null ? TaskOf(entry) : null;
            return task == null ? entry.Title : task.Title;
        }

        public const string NoTitle = "No title";

        // ---- Changes ----

        /// <summary>Stops the timer when it runs. Otherwise it starts, on a task if there is one.</summary>
        public void Toggle(TaskItem task = null)
        {
            if (IsRunning) Stop();
            else Start(task);
        }

        /// <summary>For the shortcut: on another task, the timer goes there instead of stopping.</summary>
        public void Switch(TaskItem task)
        {
            if (task != null && !IsRunningOn(task)) Start(task);
            else Toggle(task);
        }

        public void Start(TaskItem task = null)
        {
            Try(() => Log.Start(null, task == null ? null : task.ProjectId, task == null ? null : task.Id));
        }

        /// <summary>Starts a new entry about the same thing.</summary>
        public void Continue(TimeEntry entry) { Try(() => Log.Start(entry.Title, entry.ProjectId, entry.TaskId)); }

        public void Stop() { Try(Log.Stop); }

        public void Save(TimeEntry entry) { Try(() => Log.Save(entry)); }

        /// <summary>Takes the time out when nobody was there.</summary>
        public void Cut(string id, DateTime from, DateTime to) { Try(() => Log.Cut(id, from, to)); }

        public void Delete(TimeEntry entry) { Try(() => Log.Delete(entry)); }

        /// <summary>Undoes a delete.</summary>
        public void Restore(TimeEntry entry, DateTime deleted) { Try(() => Log.Restore(entry, deleted)); }

        /// <summary>When this fails, a minute at most is missing after the next start.</summary>
        public void Quit()
        {
            try { Log.Quit(); }
            catch (Exception e) { if (!Program.IsFileProblem(e)) throw; }
        }

        private void Tick()
        {
            try
            {
                Log.Tick();
                if (IsRunning && Ticked != null) Ticked(); // The windows read the database, too.
            }
            catch (Exception e) { if (!Program.IsFileProblem(e)) throw; } // It tries again later.
            Schedule();
        }

        /// <summary>Waits for the next full second, so that the clock never skips one.</summary>
        private void Schedule()
        {
            timer.IsEnabled = IsRunning;
            if (IsRunning) timer.Interval = TimeSpan.FromMilliseconds(1010 - Log.Elapsed.Milliseconds);
        }

        private void OnChanged()
        {
            Schedule();
            if (Changed != null) Changed();
        }

        private static void Try(Action change)
        {
            try { change(); }
            catch (Exception e)
            {
                if (!Program.IsFileProblem(e)) throw;
                MessageBox.Show("Locus couldn't save your time.\n\n" + e.Message, "Locus");
            }
        }
    }
}
