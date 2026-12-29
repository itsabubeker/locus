using System;

namespace Locus.Core
{
    /// <summary>A time when nobody used the computer. In UTC.</summary>
    public sealed class Absence
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public TimeSpan Length { get { return To - From; } }
    }

    /// <summary>
    /// Notices that somebody was away, from the time of the last key press or mouse move. No input can also mean reading or a
    /// meeting, so this only leads to a question.
    /// </summary>
    public sealed class IdleWatch
    {
        public static readonly TimeSpan LongestPause = TimeSpan.FromMinutes(10);

        /// <summary>Who locks the computer leaves it, so a shorter time counts.</summary>
        public static readonly TimeSpan LongestLock = TimeSpan.FromMinutes(2);

        /// <summary>The time of the last input is worked out again each time, and can differ a little.</summary>
        private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(1);

        private DateTime? since;
        private bool wasLocked;

        /// <summary>Call this once a second. Returns the absence at the moment that somebody is back, and null otherwise.</summary>
        public Absence Look(DateTime now, DateTime lastInput, bool isLocked)
        {
            if (isLocked || now - lastInput >= LongestPause)
            {
                since = since ?? lastInput;
                wasLocked |= isLocked;
                return null;
            }
            if (since == null) return null;
            // Windows may not count the password as input. Then somebody came back just now.
            return Finish(lastInput - since.Value > Tolerance ? lastInput : now);
        }

        /// <summary>Ends the absence here, for example because the timer stopped when the computer went to sleep. Null when there was none.</summary>
        public Absence Finish(DateTime end)
        {
            var absence = since == null ? null : new Absence { From = since.Value, To = end };
            var isLong = absence != null && absence.Length >= (wasLocked ? LongestLock : LongestPause);
            Reset();
            return isLong ? absence : null;
        }

        public void Reset()
        {
            since = null;
            wasLocked = false;
        }
    }
}
