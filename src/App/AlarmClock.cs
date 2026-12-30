using System;
using System.Windows.Threading;
using Locus.Core;

namespace Locus.App
{
    /// <summary>Runs the countdown: ticks once a second, plays its sounds, saves it, and tells the windows about it.</summary>
    sealed class AlarmClock : IDisposable
    {
        /// <summary>After this the alarm is silent, but its message stays.</summary>
        private static readonly TimeSpan LongestRinging = TimeSpan.FromMinutes(2);

        /// <summary>When the computer slept or Locus was closed at the end, a later alarm only shows its message.</summary>
        private static readonly TimeSpan TooLate = TimeSpan.FromMinutes(5);

        private readonly Preferences preferences;
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Send);
        private readonly DispatcherTimer silence = new DispatcherTimer { Interval = LongestRinging };
        private readonly DispatcherTimer previewEnd = new DispatcherTimer();
        private readonly Countdown countdown;

        private Speaker alarm, passing, preview;
        private string passingKey, previewKey;
        private DateTime rung; // The end that the alarm was for, so that it rings once.

        /// <summary>The countdown started, stopped, rang, or has another length.</summary>
        public event Action Changed;

        /// <summary>Once a second while it runs.</summary>
        public event Action Ticked;

        public AlarmClock(Preferences preferences)
        {
            this.preferences = preferences;
            countdown = Countdown.From(preferences.Countdown);
            timer.Tick += (s, e) => Tick();
            silence.Tick += (s, e) => { silence.Stop(); StopAlarm(); Native.StayAwake(false); };
            previewEnd.Tick += (s, e) => StopPreview();
        }

        /// <summary>Goes on with the countdown of before a restart. Call this when the windows are listening.</summary>
        public void Resume()
        {
            if (State == CountdownState.Running) Tick();
            Update();
        }

        public void Dispose()
        {
            timer.Stop();
            StopAlarm();
            StopPreview();
            StopPassing();
        }

        // ---- What it shows ----

        public CountdownState State { get { return countdown.State; } }

        public bool IsActive { get { return State != CountdownState.Ready; } }

        public TimeSpan Length { get { return countdown.Length; } }

        /// <summary>The time of this run, with what was added.</summary>
        public TimeSpan Total { get { return countdown.Total; } }

        /// <summary>As local time.</summary>
        public DateTime End { get { return countdown.End.ToLocalTime(); } }

        public double Fraction { get { return countdown.Fraction(DateTime.UtcNow); } }

        public string TimeLeft { get { return TimeText.ClockLeft(countdown.Left(DateTime.UtcNow)); } }

        // ---- Changes ----

        public void SetLength(TimeSpan length) { Change(() => countdown.SetLength(length)); }

        public void Start() { Change(() => countdown.Start(DateTime.UtcNow)); }

        public void Pause() { Change(() => countdown.Pause(DateTime.UtcNow)); }

        public void Continue() { Change(() => countdown.Resume(DateTime.UtcNow)); }

        public void Add(TimeSpan time) { Change(() => countdown.Add(time, DateTime.UtcNow)); }

        /// <summary>Stops the countdown or the alarm.</summary>
        public void Stop() { Change(countdown.Reset); }

        private void Change(Action change)
        {
            StopPreview();
            change();
            Update();
        }

        private void Tick()
        {
            if (countdown.Look(DateTime.UtcNow)) Update();
            else
            {
                Schedule();
                if (Ticked != null) Ticked();
            }
        }

        /// <summary>Waits until the shown number changes. The last time is the end itself.</summary>
        private void Schedule()
        {
            timer.IsEnabled = State == CountdownState.Running;
            if (timer.IsEnabled) timer.Interval = TimeSpan.FromMilliseconds(countdown.Left(DateTime.UtcNow).TotalMilliseconds % 1000 + 2);
        }

        private void Update()
        {
            Schedule();
            UpdatePassing();
            if (State != CountdownState.Ringing) StopAlarm();
            else if (rung != countdown.End && DateTime.UtcNow - countdown.End < TooLate)
            {
                rung = countdown.End;
                StopPreview();
                alarm = CreateAlarm(4);
                silence.Start();
            }
            Native.StayAwake(State == CountdownState.Running || alarm != null); // A computer that sleeps can't ring.
            if (Changed != null) Changed();
            preferences.Countdown = countdown.ToSaved();
            Save();
        }

        // ---- Sounds ----

        /// <summary>Plays another alarm from now on, and lets it be heard.</summary>
        public void ChooseAlarm(string key)
        {
            preferences.Alarm = key;
            Save();
            if (State != CountdownState.Ringing) Preview("alarm " + key, 4.5, () => CreateAlarm(0));
        }

        /// <summary>Plays another sound while the time passes. Null is none. It is heard at once, also while nothing runs.</summary>
        public void ChoosePassing(string key)
        {
            preferences.PassingSound = key;
            Save();
            UpdatePassing();
            if (key == null || State == CountdownState.Running) StopPreview();
            else Preview("passing " + key, 7, () => CreatePassing(0.4));
        }

        public int AlarmVolume
        {
            get { return preferences.AlarmVolume; }
            set
            {
                preferences.AlarmVolume = value;
                if (alarm != null) alarm.Volume = value;
                if (preview != null && previewKey.StartsWith("alarm")) preview.Volume = value;
            }
        }

        public int PassingVolume
        {
            get { return preferences.PassingVolume; }
            set
            {
                preferences.PassingVolume = value;
                if (passing != null) passing.Volume = value;
                if (preview != null && previewKey.StartsWith("passing")) preview.Volume = value;
            }
        }

        /// <summary>Not worth a message: only the next start would be different.</summary>
        public void Save()
        {
            try { preferences.Save(); }
            catch (Exception e) { if (!Program.IsFileProblem(e)) throw; }
        }

        /// <summary>Lets the alarm be heard while its volume changes.</summary>
        public void PreviewAlarm() { if (alarm == null && preview == null) Preview("alarm " + preferences.Alarm, 2.5, () => CreateAlarm(0)); }

        /// <summary>The same for the other sound.</summary>
        public void PreviewPassing() { if (passing == null && preview == null && preferences.PassingSound != null) ChoosePassing(preferences.PassingSound); }

        public void StopPreview()
        {
            previewEnd.Stop();
            if (preview != null) preview.Stop();
            preview = null;
            previewKey = null;
        }

        /// <summary>Plays something for a moment. The same choice again stops it.</summary>
        private void Preview(string key, double seconds, Func<Speaker> create)
        {
            var isSame = previewKey == key;
            StopPreview();
            if (isSame) return;
            preview = create();
            previewKey = key;
            previewEnd.Interval = TimeSpan.FromSeconds(seconds);
            previewEnd.Start();
        }

        private Speaker CreateAlarm(double fadeInSeconds)
        {
            var sound = preferences.Alarm == Preferences.FileAlarm ? new FileSound(preferences.AlarmFile, Sounds.Alarms[0].Create())
                : Sounds.Find(Sounds.Alarms, preferences.Alarm).Create();
            return new Speaker(sound, preferences.AlarmVolume, fadeInSeconds);
        }

        private Speaker CreatePassing(double fadeInSeconds)
        {
            // The first tick comes when the shown number changes.
            var delay = State == CountdownState.Running ? countdown.Left(DateTime.UtcNow).TotalSeconds % 1 : 0;
            return new Speaker(Sounds.Find(Sounds.Passing, preferences.PassingSound).Create(delay), preferences.PassingVolume, fadeInSeconds);
        }

        private void UpdatePassing()
        {
            var wanted = State == CountdownState.Running ? preferences.PassingSound : null;
            // The end moves when it starts again or gets more time, but a second stays a second.
            if (wanted == passingKey) return;
            StopPassing();
            passingKey = wanted;
            if (wanted != null) passing = CreatePassing(0.8);
        }

        private void StopPassing()
        {
            if (passing != null) passing.Stop();
            passing = null;
            passingKey = null;
        }

        private void StopAlarm()
        {
            silence.Stop();
            if (alarm != null) alarm.Stop();
            alarm = null;
        }
    }
}
