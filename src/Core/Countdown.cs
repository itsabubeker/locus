using System;
using System.Runtime.Serialization;

namespace Locus.Core
{
    public enum CountdownState { Ready, Running, Paused, Ringing }

    /// <summary>What a countdown needs to go on after a restart. In the settings file.</summary>
    [DataContract]
    public sealed class SavedCountdown
    {
        /// <summary>The chosen time in seconds, for the next start.</summary>
        [DataMember(Name = "length", Order = 0)] public double Length { get; set; }

        /// <summary>The seconds of this run, with the time that was added.</summary>
        [DataMember(Name = "total", Order = 1, EmitDefaultValue = false)] public double Total { get; set; }

        /// <summary>When it ends, in UTC. Null while it doesn't run.</summary>
        [DataMember(Name = "end", Order = 2, EmitDefaultValue = false)] public DateTime? End { get; set; }

        /// <summary>The seconds that are left while it is paused.</summary>
        [DataMember(Name = "left", Order = 3, EmitDefaultValue = false)] public double? Left { get; set; }
    }

    /// <summary>
    /// Counts down to an alarm. It remembers when it ends instead of counting seconds, so it stays right when the computer is busy
    /// or was asleep. All times are in UTC.
    /// </summary>
    public sealed class Countdown
    {
        public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(1), Longest = TimeSpan.FromHours(24);
        public static readonly TimeSpan DefaultLength = TimeSpan.FromMinutes(10);

        private TimeSpan left; // While it is paused.

        public Countdown() { Length = DefaultLength; }

        public CountdownState State { get; private set; }

        /// <summary>The chosen time. The next start uses it.</summary>
        public TimeSpan Length { get; private set; }

        /// <summary>The time of this run, with what was added.</summary>
        public TimeSpan Total { get; private set; }

        /// <summary>When it ends or ended. Only while it runs or rings.</summary>
        public DateTime End { get; private set; }

        public static bool IsAllowed(TimeSpan length) { return length >= Shortest && length <= Longest; }

        public TimeSpan Left(DateTime now)
        {
            if (State == CountdownState.Ready) return Length;
            if (State == CountdownState.Paused) return left;
            return State == CountdownState.Ringing || End <= now ? TimeSpan.Zero : End - now;
        }

        /// <summary>From 1 at the start to 0 at the end.</summary>
        public double Fraction(DateTime now)
        {
            return State == CountdownState.Ready ? 1 : Math.Max(0, Math.Min(1, Left(now).TotalSeconds / Total.TotalSeconds));
        }

        /// <summary>Chooses another time. One that is running goes on, and the time is for the next start.</summary>
        public void SetLength(TimeSpan length) { Length = Clamp(length); }

        /// <summary>Starts from the beginning, also when it is running, paused or ringing.</summary>
        public void Start(DateTime now) { Run(Length, now); }

        private void Run(TimeSpan time, DateTime now)
        {
            Total = time;
            End = now + time;
            State = CountdownState.Running;
        }

        public void Pause(DateTime now)
        {
            if (State != CountdownState.Running || End <= now) return; // It is about to ring.
            left = End - now;
            State = CountdownState.Paused;
        }

        public void Resume(DateTime now)
        {
            if (State != CountdownState.Paused) return;
            End = now + left;
            State = CountdownState.Running;
        }

        /// <summary>Gives it more time. When it rings, it runs again for just this time.</summary>
        public void Add(TimeSpan time, DateTime now)
        {
            if (State == CountdownState.Ready) return;
            if (State == CountdownState.Ringing)
            {
                Run(time, now);
                return;
            }
            var before = Left(now);
            var after = Clamp(before + time);
            Total += after - before;
            if (State == CountdownState.Paused) left = after;
            else End = now + after;
        }

        /// <summary>Stops it, or its alarm. The chosen time stays.</summary>
        public void Reset() { State = CountdownState.Ready; }

        /// <summary>Call this once a second. Returns true once, at the moment that the alarm has to ring.</summary>
        public bool Look(DateTime now)
        {
            if (State != CountdownState.Running || End > now) return false;
            State = CountdownState.Ringing;
            return true;
        }

        private static TimeSpan Clamp(TimeSpan time) { return time < Shortest ? Shortest : time > Longest ? Longest : time; }

        // ---- Saving ----

        /// <summary>An alarm that rings is saved as finished.</summary>
        public SavedCountdown ToSaved()
        {
            var isActive = State == CountdownState.Running || State == CountdownState.Paused;
            return new SavedCountdown
            {
                Length = Length.TotalSeconds,
                Total = isActive ? Total.TotalSeconds : 0,
                End = State == CountdownState.Running ? End : (DateTime?)null,
                Left = State == CountdownState.Paused ? left.TotalSeconds : (double?)null
            };
        }

        /// <summary>Goes on where it was saved. If it ended since then, the next <see cref="Look"/> says so.</summary>
        public static Countdown From(SavedCountdown saved)
        {
            var result = new Countdown();
            if (saved == null || !IsTime(saved.Length)) return result;
            result.Length = TimeSpan.FromSeconds(saved.Length);
            if (!IsTotal(saved.Total)) return result;
            if (saved.End != null)
            {
                result.End = saved.End.Value.ToUniversalTime();
                result.State = CountdownState.Running;
            }
            else if (saved.Left != null && IsTime(saved.Left.Value))
            {
                result.left = TimeSpan.FromSeconds(saved.Left.Value);
                result.State = CountdownState.Paused;
            }
            result.Total = TimeSpan.FromSeconds(saved.Total);
            return result;
        }

        // Somebody can edit the file. Written so that NaN is wrong, too.
        private static bool IsTime(double seconds) { return seconds > 0 && seconds <= Longest.TotalSeconds; }

        private static bool IsTotal(double seconds) { return seconds > 0 && seconds < TimeSpan.FromDays(3650).TotalSeconds; }
    }
}
