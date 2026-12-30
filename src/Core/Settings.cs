using System.IO;
using System.Runtime.Serialization;

namespace Locus.Core
{
    [DataContract]
    public sealed class Settings
    {
        /// <summary>"light", "dark", or null to follow Windows.</summary>
        [DataMember(Name = "theme", Order = 0, EmitDefaultValue = false)] public string Theme { get; set; }

        /// <summary>For example "Ctrl+Alt+Space". Null means the default.</summary>
        [DataMember(Name = "shortcut", Order = 1, EmitDefaultValue = false)] public string Shortcut { get; set; }

        /// <summary>The theme colour, for example "#5E6AD2". Null means the default.</summary>
        [DataMember(Name = "color", Order = 2, EmitDefaultValue = false)] public string Color { get; set; }

        /// <summary>"color", "picture", or null for the normal background.</summary>
        [DataMember(Name = "background", Order = 3, EmitDefaultValue = false)] public string Background { get; set; }

        [DataMember(Name = "backgroundColor", Order = 4, EmitDefaultValue = false)] public string BackgroundColor { get; set; }

        /// <summary>How much of the picture shows, from 0 to 100. Null means the default.</summary>
        [DataMember(Name = "pictureVisibility", Order = 5, EmitDefaultValue = false)] public int? PictureVisibility { get; set; }

        [DataMember(Name = "backlogOpen", Order = 6, EmitDefaultValue = false)] public bool BacklogOpen { get; set; }

        [DataMember(Name = "taskbarTimerHidden", Order = 7, EmitDefaultValue = false)] public bool TaskbarTimerHidden { get; set; }

        [DataMember(Name = "awayQuestionOff", Order = 8, EmitDefaultValue = false)] public bool AwayQuestionOff { get; set; }

        /// <summary>One of <see cref="Sounds.Alarms"/>, or "file" for the user's own. Null means the default.</summary>
        [DataMember(Name = "alarm", Order = 9, EmitDefaultValue = false)] public string Alarm { get; set; }

        [DataMember(Name = "alarmFile", Order = 10, EmitDefaultValue = false)] public string AlarmFile { get; set; }

        /// <summary>From 0 to 100. Null means the default.</summary>
        [DataMember(Name = "alarmVolume", Order = 11, EmitDefaultValue = false)] public int? AlarmVolume { get; set; }

        /// <summary>One of <see cref="Sounds.Passing"/>. Null means none.</summary>
        [DataMember(Name = "passingSound", Order = 12, EmitDefaultValue = false)] public string PassingSound { get; set; }

        [DataMember(Name = "passingVolume", Order = 13, EmitDefaultValue = false)] public int? PassingVolume { get; set; }

        [DataMember(Name = "countdown", Order = 14, EmitDefaultValue = false)] public SavedCountdown Countdown { get; set; }

        /// <summary>Settings are easy to choose again, so a damaged file just means the defaults.</summary>
        public static Settings Load(string folder)
        {
            var path = PathIn(folder);
            return (File.Exists(path) ? JsonFile.Read<Settings>(path) : null) ?? new Settings();
        }

        public void Save(string folder) { JsonFile.Write(PathIn(folder), this, null); }

        private static string PathIn(string folder) { return Path.Combine(folder, "settings.json"); }
    }
}
