using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Locus.Core;
using Microsoft.Win32;

namespace Locus.App
{
    /// <summary>The settings in use: applies them, saves them and tells the windows about changes.</summary>
    sealed class Preferences
    {
        /// <summary>Starts Locus in the tray, without opening the board.</summary>
        public const string TrayOption = "--tray";

        /// <summary>Values of <see cref="Background"/>. Null is the normal background.</summary>
        public const string ColorBackground = "color", PictureBackground = "picture";

        private const int DefaultVisibility = 40;
        private const string RunValue = "Locus";
        private const string ThemeKey = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        /// <summary>Not constant, so that tests can use another key.</summary>
        internal static string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        private readonly string folder;
        private readonly Settings settings;
        private readonly string forcedTheme;
        private string applied;

        /// <summary>Asks Windows for a shortcut. Returns false when another app has it.</summary>
        public Func<Shortcut, bool> Register = shortcut => true;

        public event Action Changed;

        public Preferences(string folder, string forcedTheme = null)
        {
            this.folder = folder;
            this.forcedTheme = forcedTheme;
            settings = Settings.Load(folder);
            Shortcut = Shortcut.Parse(settings.Shortcut) ?? Shortcut.Default;
        }

        public Shortcut Shortcut { get; private set; }

        // ---- Look. These apply at once; call Save to keep them. ----

        /// <summary>"light", "dark", or null to follow Windows.</summary>
        public string Theme
        {
            get { return settings.Theme; }
            set { settings.Theme = value; ApplyTheme(); }
        }

        public Color Color
        {
            get { return Palette.Parse(settings.Color) ?? Palette.Parse(Palette.DefaultColor).Value; }
            set { settings.Color = Palette.ToHex(value); ApplyTheme(); }
        }

        public string Background
        {
            get { return settings.Background; }
            set { settings.Background = value; ApplyTheme(); }
        }

        /// <summary>Null until the user chooses one.</summary>
        public Color? BackgroundColor
        {
            get { return Palette.Parse(settings.BackgroundColor); }
            set { settings.BackgroundColor = value == null ? null : Palette.ToHex(value.Value); ApplyTheme(); }
        }

        /// <summary>How much of the picture shows, from 0 to 100.</summary>
        public int PictureVisibility
        {
            get { return Math.Max(0, Math.Min(100, settings.PictureVisibility ?? DefaultVisibility)); }
            set { settings.PictureVisibility = value; ApplyTheme(); }
        }

        public bool HasPicture { get { return File.Exists(PicturePath); } }

        /// <summary>Copies the picture into the data folder and shows it.</summary>
        public void SetPicture(string file)
        {
            Picture.Import(file, PicturePath);
            settings.Background = PictureBackground;
            applied = null; // The new picture has the same name as the old one.
            ApplyTheme();
        }

        /// <summary>Reads the picture, or returns null when there is none to show.</summary>
        public BitmapSource LoadPicture()
        {
            return Background == PictureBackground ? Picture.Load(PicturePath) : null;
        }

        /// <summary>Changes whenever the picture has to be loaded again.</summary>
        public string PictureVersion
        {
            get { return Background == PictureBackground && HasPicture ? File.GetLastWriteTimeUtc(PicturePath).Ticks.ToString() : ""; }
        }

        /// <summary>Whether the backlog is a full column, or just a narrow strip.</summary>
        public bool BacklogOpen
        {
            get { return settings.BacklogOpen; }
            set { settings.BacklogOpen = value; }
        }

        public void Save() { settings.Save(folder); }

        private string PicturePath { get { return Path.Combine(folder, "background.jpg"); } }

        /// <summary>Loads the right colours. Also called when the Windows theme changes.</summary>
        public void ApplyTheme()
        {
            var background = Background == ColorBackground ? BackgroundColor : null;
            var showsPicture = Background == PictureBackground && HasPicture;
            var theme = forcedTheme ?? settings.Theme;
            // On the user's own background colour, only one of the two is readable.
            var isLight = background != null ? Palette.NeedsDarkText(background.Value)
                : theme == null ? !0.Equals(Registry.GetValue(ThemeKey, "AppsUseLightTheme", 1)) : theme == "light";

            var look = string.Join("|", isLight, Color, background, showsPicture, PictureVisibility);
            if (look == applied) return;
            var isFirst = Application.Current.Resources.MergedDictionaries.Count == 1;
            applied = look;

            var colors = Palette.Create(isLight, Color, background, showsPicture ? PictureVisibility / 100.0 : (double?)null);
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            if (isFirst) dictionaries.Insert(0, colors);
            else dictionaries[0] = colors;
            RaiseChanged();
        }

        // ---- Timer, shortcut and start with Windows ----

        public bool ShowsTaskbarTimer
        {
            get { return !settings.TaskbarTimerHidden; }
            set
            {
                settings.TaskbarTimerHidden = !value;
                RaiseChanged();
                Save();
            }
        }

        /// <summary>Whether Locus asks what to do with the time when the timer ran but nobody was there.</summary>
        public bool AsksWhenAway
        {
            get { return !settings.AwayQuestionOff; }
            set
            {
                settings.AwayQuestionOff = !value;
                RaiseChanged();
                Save();
            }
        }

        // ---- Countdown. Call Save to keep these. ----

        /// <summary>The value of <see cref="Alarm"/> for the user's own file.</summary>
        public const string FileAlarm = "file";

        public const int DefaultAlarmVolume = 70, DefaultPassingVolume = 50;

        /// <summary>
        /// One of <see cref="Sounds.Alarms"/>, or <see cref="FileAlarm"/>. This doesn't look for the file: on a network drive that is
        /// away, that takes half a minute, and the alarm would wait for it. <see cref="FileSound"/> plays the chime when it is gone.
        /// </summary>
        public string Alarm
        {
            get
            {
                if (settings.Alarm == FileAlarm && !string.IsNullOrEmpty(settings.AlarmFile)) return FileAlarm;
                return (Sounds.Find(Sounds.Alarms, settings.Alarm) ?? Sounds.Alarms[0]).Key;
            }
            set { settings.Alarm = value; }
        }

        public string AlarmFile
        {
            get { return settings.AlarmFile; }
            set { settings.AlarmFile = value; }
        }

        public bool HasAlarmFile { get { return File.Exists(settings.AlarmFile); } }

        /// <summary>One of <see cref="Sounds.Passing"/>, or null for none.</summary>
        public string PassingSound
        {
            get { return Sounds.Find(Sounds.Passing, settings.PassingSound) == null ? null : settings.PassingSound; }
            set { settings.PassingSound = value; }
        }

        /// <summary>From 0 to 100.</summary>
        public int AlarmVolume
        {
            get { return Math.Max(0, Math.Min(100, settings.AlarmVolume ?? DefaultAlarmVolume)); }
            set { settings.AlarmVolume = value; }
        }

        public int PassingVolume
        {
            get { return Math.Max(0, Math.Min(100, settings.PassingVolume ?? DefaultPassingVolume)); }
            set { settings.PassingVolume = value; }
        }

        public SavedCountdown Countdown
        {
            get { return settings.Countdown; }
            set { settings.Countdown = value; }
        }

        public bool TrySetShortcut(Shortcut shortcut)
        {
            if (!Register(shortcut)) return false;
            Shortcut = shortcut;
            settings.Shortcut = shortcut.ToString();
            Save();
            RaiseChanged();
            return true;
        }

        public bool StartsWithWindows
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && RunCommand.Equals(key.GetValue(RunValue));
            }
            set
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(RunValue, RunCommand);
                    else key.DeleteValue(RunValue, false);
                }
            }
        }

        private static string RunCommand
        {
            get { return "\"" + Assembly.GetExecutingAssembly().Location + "\" " + TrayOption; }
        }

        private void RaiseChanged()
        {
            var handler = Changed;
            if (handler != null) handler();
        }
    }
}
