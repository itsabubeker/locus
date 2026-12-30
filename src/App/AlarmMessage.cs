using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Locus.Core;

namespace Locus.App
{
    /// <summary>Says that the countdown ended, above all other windows and without taking the keyboard. It stays until there is an answer.</summary>
    sealed class AlarmMessage : IDisposable
    {
        private readonly AlarmClock clock;
        private Window window; // Null while nothing rings.

        public AlarmMessage(AlarmClock clock)
        {
            this.clock = clock;
            clock.Changed += Update;
        }

        public void Dispose() { Close(); }

        private void Update()
        {
            if (clock.State != CountdownState.Ringing) Close();
            else if (window == null) Open();
        }

        private void Open()
        {
            window = (Window)Program.LoadXaml("AlarmMessage.xaml");
            var end = clock.End;
            ((TextBlock)window.FindName("Details")).Text = TimeText.Length(clock.Total) + ", ended at " + end.ToString("t")
                + (end.Date == DateTime.Today ? "" : " on " + end.ToString("MMM d"));
            OnClick("Stop", clock.Stop);
            OnClick("More", () => clock.Add(TimeSpan.FromMinutes(5)));
            OnClick("Repeat", clock.Start).Content = "Repeat " + TimeText.Length(clock.Length);

            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
            source.CompositionTarget.RenderMode = RenderMode.SoftwareOnly; // As in CaptureWindow.
            source.AddHook(IdleQuestion.OnMessage);
            window.SizeChanged += (s, e) => IdleQuestion.Place((Window)s);
            window.Show();
            if (SystemParameters.ClientAreaAnimation) Swing();
        }

        /// <summary>Swings the bell a few times, so that the message is noticed without sound, too.</summary>
        private void Swing()
        {
            var turn = new RotateTransform();
            ((UIElement)window.FindName("Bell")).RenderTransform = turn;
            var swing = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(1.6), RepeatBehavior = new RepeatBehavior(12) };
            var angles = new[] { 0, 16, -14, 11, -8, 4, 0 };
            for (var i = 0; i < angles.Length; i++) swing.KeyFrames.Add(new EasingDoubleKeyFrame(angles[i], TimeSpan.FromMilliseconds(120 * i)));
            turn.BeginAnimation(RotateTransform.AngleProperty, swing);
        }

        private Button OnClick(string name, Action action)
        {
            var button = (Button)window.FindName(name);
            button.Click += (s, e) => action();
            return button;
        }

        private void Close()
        {
            var open = window;
            window = null;
            if (open != null) open.Close();
        }
    }
}
