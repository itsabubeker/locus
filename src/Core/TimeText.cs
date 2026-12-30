using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Locus.Core
{
    /// <summary>Durations as text, and the dates and times that somebody types.</summary>
    public static class TimeText
    {
        private static readonly TimeSpan LongestNight = TimeSpan.FromHours(12);

        /// <summary>For a running clock: "4:05" or "1:04:05".</summary>
        public static string Clock(TimeSpan time)
        {
            return time.TotalHours < 1 ? time.ToString(@"m\:ss") : (int)time.TotalHours + time.ToString(@"\:mm\:ss");
        }

        /// <summary>For a countdown. A second that has begun still counts, so that it starts at the full time and rings at zero.</summary>
        public static string ClockLeft(TimeSpan time) { return Clock(TimeSpan.FromSeconds(Math.Ceiling(time.TotalSeconds))); }

        /// <summary>For totals: "1h 5m", "5m" or "40s".</summary>
        public static string Short(TimeSpan time)
        {
            return time.TotalHours >= 1 ? (int)time.TotalHours + "h " + time.Minutes + "m"
                : time.TotalMinutes >= 1 ? time.Minutes + "m" : time.Seconds > 0 ? time.Seconds + "s" : "0m";
        }

        /// <summary>For how long something took: "5h 30m", and in whole days from one day on.</summary>
        public static string Rough(TimeSpan time)
        {
            var days = (int)Math.Round(time.TotalDays);
            return time.TotalDays < 1 ? Short(time) : days == 1 ? "1 day" : days + " days";
        }

        /// <summary>For the length of a countdown, without parts that are zero: "10 min", "1 hour", "1h 30m" or "2m 30s".</summary>
        public static string Length(TimeSpan time)
        {
            var hours = (int)time.TotalHours;
            if (time.Seconds == 0 && time.Minutes == 0 && hours > 0) return hours + (hours == 1 ? " hour" : " hours");
            if (time.Seconds == 0 && hours == 0) return time.Minutes + " min";
            if (time.Minutes == 0 && hours == 0) return time.Seconds + " sec";
            return ((hours > 0 ? hours + "h " : "") + (time.Minutes > 0 ? time.Minutes + "m " : "") + (time.Seconds > 0 ? time.Seconds + "s" : "")).TrimEnd();
        }

        /// <summary>
        /// Reads a length: "25" is minutes, "1:30" is minutes and seconds as the clock shows it, and "1:30:00", "1h 30m", "1.5h"
        /// and "45s" work too. Returns null for anything else, and for more than a countdown can have.
        /// </summary>
        public static TimeSpan? ParseLength(string text)
        {
            var typed = (text ?? "").Trim().ToLowerInvariant();
            TimeSpan length;
            var clock = Regex.Match(typed, @"^(?:([0-9]{1,2}):)?([0-9]{1,4}):([0-9]{2})\z");
            if (Regex.IsMatch(typed, @"^[0-9]{1,4}\z")) length = TimeSpan.FromMinutes(int.Parse(typed));
            else if (clock.Success)
            {
                var minutes = int.Parse(clock.Groups[2].Value);
                var seconds = int.Parse(clock.Groups[3].Value);
                if (seconds > 59 || (clock.Groups[1].Success && minutes > 59)) return null;
                length = new TimeSpan(clock.Groups[1].Success ? int.Parse(clock.Groups[1].Value) : 0, minutes, seconds);
            }
            else
            {
                var match = Regex.Match(typed, @"^(?:([0-9]{1,2}(?:[.,][0-9]{1,2})?)\s*h(?:(?:ou)?rs?)?)?\s*(?:([0-9]{1,4})\s*(?:m(?:in(?:ute)?s?)?|\z))?\s*(?:([0-9]{1,5})\s*s(?:ec(?:ond)?s?)?)?\z");
                if (!match.Success) return null;
                var hours = match.Groups[1].Success ? double.Parse(match.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) : 0;
                length = TimeSpan.FromHours(hours) + new TimeSpan(0, match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0,
                    match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0);
            }
            return Countdown.IsAllowed(length) ? length : (TimeSpan?)null;
        }

        /// <summary>Reads "9", "9:30", "930", "9.30", "9:30 PM" and times as Windows writes them. Returns null for anything else.</summary>
        public static TimeSpan? ParseTime(string text)
        {
            var format = CultureInfo.CurrentCulture.DateTimeFormat;
            var typed = (text ?? "").Trim().ToLowerInvariant();
            if (format.AMDesignator != "") typed = typed.Replace(format.AMDesignator.ToLowerInvariant(), "a");
            if (format.PMDesignator != "") typed = typed.Replace(format.PMDesignator.ToLowerInvariant(), "p");
            var match = Regex.Match(typed, @"^([0-9]{1,2})(?:[:.h ]?([0-9]{2}))?\s*(?:([ap])m?)?\z");
            if (!match.Success)
            {
                // Some languages have more in a time, or write AM and PM before it.
                DateTime shown;
                return DateTime.TryParseExact((text ?? "").Trim(), "t", CultureInfo.CurrentCulture, DateTimeStyles.None, out shown) ? shown.TimeOfDay : (TimeSpan?)null;
            }

            var hour = int.Parse(match.Groups[1].Value);
            var minute = match.Groups[2].Success ? int.Parse(match.Groups[2].Value) : 0;
            if (match.Groups[3].Success)
            {
                if (hour < 1 || hour > 12) return null;
                hour = hour % 12 + (match.Groups[3].Value == "p" ? 12 : 0);
            }
            return hour > 23 || minute > 59 ? (TimeSpan?)null : new TimeSpan(hour, minute, 0);
        }

        /// <summary>A date for a text box, for example "Dec 29, 2026".</summary>
        public static string Date(DateTime date) { return date.ToString("MMM d, yyyy"); }

        /// <summary>Reads a date. Without a year, it is the last such day. Returns null for text that isn't a date.</summary>
        public static DateTime? ParseDate(string text, DateTime today)
        {
            var typed = (text ?? "").Trim();
            if (typed.Equals("today", StringComparison.OrdinalIgnoreCase)) return today;
            if (typed.Equals("yesterday", StringComparison.OrdinalIgnoreCase)) return today.AddDays(-1);
            DateTime date;
            if (!DateTime.TryParseExact(typed, "MMM d, yyyy", CultureInfo.CurrentCulture, DateTimeStyles.None, out date)
                && !DateTime.TryParse(typed, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out date)) return null;
            if (date.Year == 1 || date.TimeOfDay != TimeSpan.Zero) return null; // Only a time, or a time as well.
            var hasYear = Regex.IsMatch(typed, "[0-9]{4}") || Regex.Matches(typed, "[0-9]+").Count > 2;
            return date > today && !hasYear ? date.AddYears(-1) : date;
        }

        /// <summary>
        /// The end that belongs to a start: on the same day, or after midnight for something that started late. An end that is
        /// too early for that is returned as it is, before the start.
        /// </summary>
        public static DateTime EndAfter(DateTime start, TimeSpan time)
        {
            var end = start.Date + time;
            return end < start && end.AddDays(1) - start <= LongestNight ? end.AddDays(1) : end;
        }

        /// <summary>Says what is wrong with the local times of an entry. Null means nothing. Without an end, the timer still runs.</summary>
        public static string Problem(DateTime start, DateTime? end, DateTime now)
        {
            return start.Date > now.Date ? "This day is in the future."
                : end == null && start > now ? "The start is in the future."
                : end < start || (end != null && end.Value.ToUniversalTime() < start.ToUniversalTime()) // When the clocks change.
                    ? "The end is before the start." : null;
        }
    }
}
