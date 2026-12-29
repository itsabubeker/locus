using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Locus.App
{
    /// <summary>Colours, background, shortcut, timer and start with Windows. Every change shows at once.</summary>
    sealed class SettingsPanel
    {
        private readonly Preferences preferences;
        private readonly Window window;
        private readonly ColorPicker colorPicker = new ColorPicker { Margin = new Thickness(0, 14, 0, 0) };
        private readonly ColorPicker backgroundPicker = new ColorPicker();
        private readonly RadioButton customColor;
        private readonly Slider visibility;
        private readonly Button shortcut;
        private readonly TextBlock message;
        private readonly CheckBox start;
        private readonly CheckBox taskbar;
        private readonly CheckBox away;
        private bool isRecording;
        private bool isShowing;

        public SettingsPanel(Preferences preferences, Window window, Action close)
        {
            this.preferences = preferences;
            this.window = window;
            visibility = Find<Slider>("PictureVisibility");
            shortcut = Find<Button>("ShortcutButton");
            message = Find<TextBlock>("ShortcutMessage");
            start = Find<CheckBox>("StartSwitch");
            taskbar = Find<CheckBox>("TaskbarSwitch");
            away = Find<CheckBox>("AwaySwitch");

            OnClick("ThemeSystem", () => preferences.Theme = null);
            OnClick("ThemeLight", () => preferences.Theme = "light");
            OnClick("ThemeDark", () => preferences.Theme = "dark");
            OnClick("BackgroundNone", () => preferences.Background = null);
            OnClick("BackgroundColor", UseBackgroundColor);
            OnClick("BackgroundPicture", () => { if (preferences.HasPicture) preferences.Background = Preferences.PictureBackground; else ChoosePicture(); });
            Find<Button>("ChoosePicture").Click += (s, e) => Change(ChoosePicture);

            var swatches = Find<Panel>("Swatches");
            foreach (var preset in Palette.Presets)
            {
                var color = Palette.Parse(preset[1]).Value;
                var swatch = NewSwatch(preset[0], color);
                swatch.Click += (s, e) => Change(() => preferences.Color = color);
                swatches.Children.Add(swatch);
            }
            customColor = NewSwatch("Your own color", null);
            customColor.Content = Ui.Icon("Plus");
            customColor.Click += (s, e) => { colorPicker.Show(preferences.Color); colorPicker.Visibility = Visibility.Visible; };
            swatches.Children.Add(customColor);

            colorPicker.Changing = color => { preferences.Color = color; ShowCustomColor(color); };
            colorPicker.Changed = Save;
            Find<Panel>("ColorPanel").Children.Add(colorPicker);
            backgroundPicker.Changing = color => { preferences.BackgroundColor = color; ShowBackground(); };
            backgroundPicker.Changed = Save;
            Find<Panel>("BackgroundColorPanel").Children.Add(backgroundPicker);

            visibility.ValueChanged += (s, e) => { if (!isShowing) preferences.PictureVisibility = (int)visibility.Value; };
            visibility.LostMouseCapture += (s, e) => Save();
            visibility.KeyUp += (s, e) => Save();

            start.Click += (s, e) => Try(() => preferences.StartsWithWindows = start.IsChecked == true);
            taskbar.Click += (s, e) => Try(() => preferences.ShowsTaskbarTimer = taskbar.IsChecked == true);
            away.Click += (s, e) => Try(() => preferences.AsksWhenAway = away.IsChecked == true);
            Find<Button>("SettingsClose").Click += (s, e) => close();
            shortcut.Click += (s, e) => Record();
            shortcut.LostKeyboardFocus += (s, e) => { if (isRecording) StopRecording(""); };
            shortcut.PreviewKeyDown += (s, e) =>
            {
                if (!isRecording) return;
                // Alt combinations arrive as a "system" key.
                OnShortcutKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
                e.Handled = true;
            };
        }

        private T Find<T>(string name) { return (T)window.FindName(name); }

        /// <summary>While true, Esc stops recording instead of closing the panel.</summary>
        public bool IsRecording { get { return isRecording; } }

        public void Open()
        {
            start.IsChecked = preferences.StartsWithWindows;
            taskbar.IsChecked = preferences.ShowsTaskbarTimer;
            away.IsChecked = preferences.AsksWhenAway;
            StopRecording("");
            ShowLook();
            colorPicker.Visibility = Visibility.Collapsed;
            Find<UIElement>("SettingsPanel").Focus();
        }

        // ---- Look ----

        private void OnClick(string name, Action change)
        {
            Find<RadioButton>(name).Click += (s, e) => Change(change);
        }

        private void Change(Action change)
        {
            colorPicker.Visibility = Visibility.Collapsed; // One picker at a time.
            Try(() => { change(); preferences.Save(); });
            ShowLook();
        }

        private void Save() { Try(preferences.Save); }

        private void ShowLook()
        {
            Find<RadioButton>("ThemeSystem").IsChecked = preferences.Theme == null;
            Find<RadioButton>("ThemeLight").IsChecked = preferences.Theme == "light";
            Find<RadioButton>("ThemeDark").IsChecked = preferences.Theme == "dark";

            var current = Find<Panel>("Swatches").Children.OfType<RadioButton>()
                .FirstOrDefault(s => s != customColor && ((SolidColorBrush)s.Background).Color == preferences.Color);
            (current ?? customColor).IsChecked = true;
            if (current == null) ShowCustomColor(preferences.Color);
            colorPicker.Show(preferences.Color);
            backgroundPicker.Show(preferences.BackgroundColor ?? preferences.Color);
            ShowBackground();
        }

        private void ShowCustomColor(Color color)
        {
            customColor.Background = Palette.Solid(color);
            customColor.Foreground = Palette.NeedsDarkText(color) ? Brushes.Black : Brushes.White;
        }

        private void ShowBackground()
        {
            var background = preferences.Background;
            var isColor = background == Preferences.ColorBackground;
            var isPicture = background == Preferences.PictureBackground;
            Find<RadioButton>("BackgroundNone").IsChecked = !isColor && !isPicture;
            Find<RadioButton>("BackgroundColor").IsChecked = isColor;
            Find<RadioButton>("BackgroundPicture").IsChecked = isPicture;
            Find<UIElement>("BackgroundColorPanel").Visibility = Ui.ShowIf(isColor);
            Find<UIElement>("BackgroundPicturePanel").Visibility = Ui.ShowIf(isPicture);
            Find<UIElement>("ThemeChoice").IsEnabled = !isColor;
            Find<UIElement>("ThemeNote").Visibility = Ui.ShowIf(isColor);
            isShowing = true;
            visibility.Value = preferences.PictureVisibility;
            isShowing = false;
        }

        private void UseBackgroundColor()
        {
            // Start from what is on screen, so that nothing jumps.
            var color = preferences.BackgroundColor ?? ((SolidColorBrush)window.FindResource("Raised")).Color;
            preferences.Background = Preferences.ColorBackground;
            preferences.BackgroundColor = color;
        }

        private void ChoosePicture()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose a background picture",
                Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic|All files|*.*"
            };
            if (dialog.ShowDialog(window) == true) UsePicture(dialog.FileName);
        }

        internal void UsePicture(string file)
        {
            try { preferences.SetPicture(file); }
            catch (Exception e)
            {
                if (!Picture.IsProblem(e)) throw;
                MessageBox.Show("Locus can't open this picture. Try a JPG or PNG file.\n\n" + e.Message, "Locus");
            }
        }

        private static RadioButton NewSwatch(string name, Color? color)
        {
            var swatch = new RadioButton { GroupName = "Color", ToolTip = name }.Styled("Swatch").Named(name);
            if (color != null) swatch.Background = Palette.Solid(color.Value);
            return swatch;
        }

        // ---- Shortcut ----

        private void Record()
        {
            isRecording = true;
            shortcut.Content = "Press the new shortcut\u2026";
            message.Visibility = Visibility.Visible;
            message.Text = "Use Ctrl, Alt or Win with a letter, number, F key or Space. Esc cancels.";
        }

        internal void OnShortcutKey(Key key, ModifierKeys modifiers)
        {
            if (key == Key.Escape)
            {
                StopRecording("");
                return;
            }
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftShift
                || key == Key.RightShift || key == Key.LWin || key == Key.RWin) return; // Still pressing.

            var pressed = Shortcut.From(modifiers, key);
            if (pressed == null) return; // The message already says what works.
            Try(() => StopRecording(preferences.TrySetShortcut(pressed) ? "" : pressed + " is used by another app. Try a different one."));
        }

        private void StopRecording(string text)
        {
            isRecording = false;
            shortcut.Content = preferences.Shortcut.ToString();
            message.Text = text;
            message.Visibility = Ui.ShowIf(text != "");
        }

        internal static void Try(Action change)
        {
            try { change(); }
            catch (Exception e)
            {
                if (!Program.IsFileProblem(e)) throw;
                MessageBox.Show("Locus couldn't save this setting.\n\n" + e.Message, "Locus");
            }
        }
    }
}
