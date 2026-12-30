using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Locus.Core;
using Microsoft.Win32;

namespace Locus.App
{
    /// <summary>The countdown: its time, which can be typed, and the sounds.</summary>
    sealed class CountdownPage
    {
        private static readonly int[] Presets = { 5, 10, 15, 25, 30, 45, 60, 120 };
        private static readonly int[] More = { 1, 5, 10 };

        private readonly AlarmClock clock;
        private readonly Preferences preferences;
        private readonly Window window;
        private readonly Dial dial = new Dial();
        private readonly TextBox time;
        private readonly TextBlock note;
        private readonly Button main, second, third, file;
        private readonly Panel presets, more, alarms, passing;
        private readonly Slider alarmVolume, passingVolume;
        private Action mainAction, secondAction, thirdAction;
        private bool isShowing;
        private int turned; // How far the mouse wheel went since the last full step.

        public CountdownPage(AlarmClock clock, Preferences preferences, Window window)
        {
            this.clock = clock;
            this.preferences = preferences;
            this.window = window;
            time = Find<TextBox>("CountdownTime");
            note = Find<TextBlock>("CountdownNote");
            main = Find<Button>("CountdownMain");
            second = Find<Button>("CountdownSecond");
            third = Find<Button>("CountdownThird");
            file = Find<Button>("AlarmFile");
            presets = Find<Panel>("CountdownPresets");
            more = Find<Panel>("CountdownMore");
            alarms = Find<Panel>("AlarmSounds");
            passing = Find<Panel>("PassingSounds");
            alarmVolume = Find<Slider>("AlarmVolume");
            passingVolume = Find<Slider>("PassingVolume");

            var face = Find<Grid>("CountdownFace");
            face.Children.Insert(0, dial);
            face.MouseWheel += (s, e) => { e.Handled = Turn(e.Delta); };
            time.PreviewKeyDown += OnTimeKeyDown;
            time.TextChanged += (s, e) => { if (IsTyping) ShowNote(); };
            time.GotKeyboardFocus += (s, e) => { time.SelectAll(); ShowNote(); };
            time.LostKeyboardFocus += (s, e) => { if (!clock.IsActive) TakeTime(); Show(); };
            time.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (time.IsKeyboardFocused) return;
                time.Focus(); // Without this, the click would put the caret somewhere and lose the selection.
                e.Handled = true;
            };

            main.Click += (s, e) => mainAction();
            // Enter in the time starts the countdown and moves here. While the key stays down, it would pause and resume it.
            main.PreviewKeyDown += (s, e) => { if (e.IsRepeat && e.Key == Key.Enter) e.Handled = true; };
            // As with Enter, what isn't a time starts nothing. The click would take the focus, and the old time would come back.
            main.PreviewMouseLeftButtonDown += (s, e) => { if (IsWrong) e.Handled = true; };
            second.Click += (s, e) => { main.Focus(); secondAction(); };
            third.Click += (s, e) => { main.Focus(); thirdAction(); };

            foreach (var minutes in Presets)
            {
                var length = TimeSpan.FromMinutes(minutes);
                var preset = new RadioButton { Content = TimeText.Length(length), DataContext = length, GroupName = "Length" }.Styled("Preset").Named(TimeText.Length(length));
                preset.Click += (s, e) => clock.SetLength(length);
                preset.MouseDoubleClick += (s, e) => { if (!clock.IsActive) Start(); };
                presets.Children.Add(preset);
            }
            foreach (var minutes in More)
            {
                var extra = TimeSpan.FromMinutes(minutes);
                var button = Ui.Button("+" + minutes + " min", "BoxButton", "Add " + TimeText.Length(extra), () => clock.Add(extra));
                button.Margin = new Thickness(3, 0, 3, 0);
                more.Children.Add(button);
            }

            foreach (var choice in Sounds.Alarms) AddSound(alarms, "Alarm", choice.Name, choice.Name, choice.Key, () => clock.ChooseAlarm(choice.Key));
            AddSound(alarms, "Alarm", "Your own", "Folder", Preferences.FileAlarm, () => { if (preferences.HasAlarmFile) clock.ChooseAlarm(Preferences.FileAlarm); else ChooseFile(); });
            AddSound(passing, "Passing", "Silent", "Mute", null, () => clock.ChoosePassing(null));
            foreach (var choice in Sounds.Passing)
                AddSound(passing, "Passing", choice.Name, choice.Key == "ticktock" ? "Clock" : choice.Name, choice.Key, () => clock.ChoosePassing(choice.Key));
            file.Click += (s, e) => { ChooseFile(); ShowSounds(); };

            alarmVolume.ValueChanged += (s, e) => { if (!isShowing) { clock.AlarmVolume = (int)alarmVolume.Value; clock.PreviewAlarm(); ShowSounds(); } };
            passingVolume.ValueChanged += (s, e) => { if (!isShowing) { clock.PassingVolume = (int)passingVolume.Value; clock.PreviewPassing(); ShowSounds(); } };
            foreach (var slider in new[] { alarmVolume, passingVolume })
            {
                slider.LostMouseCapture += (s, e) => clock.Save();
                slider.KeyUp += (s, e) => clock.Save();
            }
        }

        private T Find<T>(string name) { return (T)window.FindName(name); }

        /// <summary>The user is typing another time.</summary>
        private bool IsTyping { get { return time.IsKeyboardFocused && !clock.IsActive; } }

        private bool IsWrong { get { return IsTyping && time.Text.Trim() != "" && TimeText.ParseLength(time.Text) == null; } }

        /// <summary>For the keyboard: Space and Enter press this button.</summary>
        public void Focus() { main.Focus(); }

        // ---- What is shown ----

        public void Show()
        {
            var state = clock.State;
            var isReady = state == CountdownState.Ready;
            time.IsReadOnly = !isReady;
            time.Focusable = time.IsHitTestVisible = isReady;
            Tick();

            if (isReady) SetButtons("Play", "Start", Start, null, null, null, null);
            else if (state == CountdownState.Running) SetButtons("Pause", "Pause", clock.Pause, "Cancel", clock.Stop, null, null);
            else if (state == CountdownState.Paused) SetButtons("Play", "Resume", clock.Continue, "Cancel", clock.Stop, null, null);
            else SetButtons("Stop", "Stop", clock.Stop, "+5 min", () => clock.Add(TimeSpan.FromMinutes(5)), "Repeat", clock.Start);

            presets.Visibility = isReady ? Visibility.Visible : Visibility.Hidden;
            more.Visibility = Ui.ShowIf(state == CountdownState.Running || state == CountdownState.Paused);
            foreach (var preset in presets.Children.OfType<RadioButton>()) preset.IsChecked = (TimeSpan)preset.DataContext == clock.Length;
            dial.Pulse(state == CountdownState.Ringing);
            ShowSounds();
        }

        /// <summary>Only updates what moves.</summary>
        public void Tick()
        {
            if (!IsTyping)
            {
                time.Text = clock.TimeLeft;
                time.FontSize = time.Text.Length > 5 ? 40 : 48;
            }
            // When the alarm rings, the ring is full again, so that there is something to see.
            dial.Show(clock.State == CountdownState.Ringing ? 1 : clock.Fraction, clock.State == CountdownState.Paused);
            ShowNote();
        }

        private void ShowNote()
        {
            var typed = IsTyping ? TimeText.ParseLength(time.Text) : null;
            var isWrong = IsWrong;
            note.Text = isWrong ? "Try 25, 1:30 or 1h 20m"
                : typed != null ? TimeText.Length(typed.Value) + ", until " + (DateTime.Now + typed.Value).ToString("t")
                : clock.State == CountdownState.Ready ? "Click the time to type another"
                : clock.State == CountdownState.Running ? "Ends at " + clock.End.ToString("t")
                : clock.State == CountdownState.Paused ? "Paused" : "Time\u2019s up";
            note.SetResourceReference(TextBlock.ForegroundProperty, isWrong ? "Danger" : clock.State == CountdownState.Ringing ? "Accent" : "TextMuted");
        }

        private void SetButtons(string icon, string text, Action action, string secondText, Action newSecond, string thirdText, Action newThird)
        {
            mainAction = action;
            secondAction = newSecond;
            thirdAction = newThird;
            var label = new StackPanel { Orientation = Orientation.Horizontal };
            var symbol = Ui.Symbol(icon);
            symbol.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "OnAccent");
            if (icon != "Pause") symbol.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "OnAccent");
            label.Children.Add(symbol);
            label.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            main.Content = label;
            main.Named(text);
            second.Content = secondText;
            second.Visibility = Ui.ShowIf(secondText != null);
            third.Content = thirdText;
            third.Visibility = Ui.ShowIf(thirdText != null);
        }

        // ---- The time ----

        private void Start()
        {
            clock.Start();
            main.Focus();
        }

        /// <summary>Uses what was typed. Returns false when it isn't a time.</summary>
        private bool TakeTime()
        {
            var typed = TimeText.ParseLength(time.Text);
            if (typed != null && typed != clock.Length) clock.SetLength(typed.Value);
            return typed != null;
        }

        /// <summary>A minute for each step of the mouse wheel. A touchpad sends many small parts of a step. Returns false when the time can't be changed now.</summary>
        private bool Turn(int delta)
        {
            if (clock.IsActive) return false;
            if (Math.Sign(delta) != Math.Sign(turned)) turned = 0;
            turned += delta;
            var steps = turned / Mouse.MouseWheelDeltaForOneLine;
            turned %= Mouse.MouseWheelDeltaForOneLine;
            Step(steps);
            return true;
        }

        /// <summary>Some minutes more or less, in full minutes.</summary>
        private void Step(int minutes)
        {
            if (clock.IsActive || minutes == 0) return;
            var from = (IsTyping ? TimeText.ParseLength(time.Text) : null) ?? clock.Length;
            var full = minutes > 0 ? Math.Floor(from.TotalMinutes) : Math.Ceiling(from.TotalMinutes);
            clock.SetLength(TimeSpan.FromMinutes(Math.Max(1, full + minutes)));
            if (!IsTyping) return;
            time.Text = clock.TimeLeft;
            time.SelectAll();
        }

        private void OnTimeKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { if (TakeTime()) Start(); }
            else if (e.Key == Key.Escape)
            {
                time.Text = clock.TimeLeft;
                main.Focus();
            }
            else if (e.Key == Key.Up || e.Key == Key.Down) Step(e.Key == Key.Up ? 1 : -1);
            else return;
            e.Handled = true;
        }

        // ---- The sounds ----

        private void AddSound(Panel panel, string group, string name, string icon, string key, Action choose)
        {
            var tile = new RadioButton { Content = name, Tag = Ui.Icon(icon), DataContext = key, GroupName = group }.Styled("SoundTile").Named(name);
            tile.Click += (s, e) => { choose(); ShowSounds(); };
            panel.Children.Add(tile);
        }

        private void ShowSounds()
        {
            isShowing = true;
            foreach (var tile in alarms.Children.OfType<RadioButton>()) tile.IsChecked = Equals(tile.DataContext, preferences.Alarm);
            foreach (var tile in passing.Children.OfType<RadioButton>()) tile.IsChecked = Equals(tile.DataContext, preferences.PassingSound);
            file.Visibility = Ui.ShowIf(preferences.Alarm == Preferences.FileAlarm);
            file.Content = new TextBlock { Text = Path.GetFileName(preferences.AlarmFile), TextTrimming = TextTrimming.CharacterEllipsis };
            ShowVolume(alarmVolume, Find<TextBlock>("AlarmVolumeText"), clock.AlarmVolume);
            ShowVolume(passingVolume, Find<TextBlock>("PassingVolumeText"), clock.PassingVolume);
            var row = Find<UIElement>("PassingVolumeRow");
            row.IsEnabled = preferences.PassingSound != null;
            row.Opacity = row.IsEnabled ? 1 : 0.4;
            isShowing = false;
        }

        private static void ShowVolume(RangeBase slider, TextBlock text, int volume)
        {
            slider.Value = volume;
            text.Text = volume == 0 ? "Off" : volume + "%";
        }

        private void ChooseFile()
        {
            var dialog = new OpenFileDialog { Title = "Choose an alarm sound", Filter = "Sounds|" + FileSound.Types + "|All files|*.*" };
            if (preferences.HasAlarmFile) dialog.InitialDirectory = Path.GetDirectoryName(preferences.AlarmFile);
            if (dialog.ShowDialog(window) == true) UseFile(dialog.FileName);
        }

        internal void UseFile(string path)
        {
            if (!FileSound.CanPlay(path))
            {
                MessageBox.Show("Locus can't play this file. Try an MP3 or WAV file.\n\n" + path, "Locus");
                return;
            }
            clock.StopPreview();
            preferences.AlarmFile = path;
            clock.ChooseAlarm(Preferences.FileAlarm);
        }
    }
}
