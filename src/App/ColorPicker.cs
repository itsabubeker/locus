using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Locus.App
{
    /// <summary>A square for the shade, a strip for the hue, and a box for a colour code.</summary>
    sealed class ColorPicker : StackPanel
    {
        private const double KnobSize = 14;

        private readonly Border square = new Border { CornerRadius = new CornerRadius(6) };
        private readonly Canvas squareArea = new Canvas { Height = 132, Background = Brushes.Transparent, Cursor = Cursors.Cross };
        private readonly Canvas hueArea = new Canvas { Height = 14, Background = Brushes.Transparent, Margin = new Thickness(0, 10, 0, 10) };
        private readonly Ellipse squareKnob = NewKnob();
        private readonly Ellipse hueKnob = NewKnob();
        private readonly TextBox code = new TextBox { MaxLength = 7 }.Styled("BoxInput").Named("Color code");

        private double hue;        // 0 to 360
        private double saturation; // 0 to 1
        private double value;      // 0 to 1
        private bool isShowing;

        /// <summary>Raised while the colour changes, also during a drag.</summary>
        public Action<Color> Changing;

        /// <summary>Raised when the user lets go.</summary>
        public Action Changed;

        public ColorPicker()
        {
            var white = Layer(new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0));
            var black = Layer(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90));
            var rainbow = new LinearGradientBrush { EndPoint = new Point(1, 0) };
            for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(FromHsv(i * 60, 1, 1), i / 6.0));
            var strip = new Border { CornerRadius = new CornerRadius(4), Background = rainbow, Height = 14 };

            foreach (var part in new UIElement[] { square, white, black, squareKnob }) squareArea.Children.Add(part);
            hueArea.Children.Add(strip);
            hueArea.Children.Add(hueKnob);
            squareArea.SizeChanged += (s, e) =>
            {
                foreach (var part in new[] { square, white, black }) { part.Width = e.NewSize.Width; part.Height = e.NewSize.Height; }
                strip.Width = e.NewSize.Width;
                PlaceKnobs();
            };

            Track(squareArea, p =>
            {
                saturation = Limit(p.X / squareArea.ActualWidth);
                value = 1 - Limit(p.Y / squareArea.ActualHeight);
            });
            Track(hueArea, p => hue = 359.9 * Limit(p.X / hueArea.ActualWidth));

            code.TextChanged += (s, e) =>
            {
                var text = code.Text.Trim().TrimStart('#');
                var typed = isShowing || text.Length != 6 ? null : Palette.Parse("#" + text);
                if (typed == null) return;
                ToHsv(typed.Value);
                PlaceKnobs();
                Changing(typed.Value);
                Changed();
            };
            code.LostKeyboardFocus += (s, e) => ShowCode();

            Children.Add(squareArea);
            Children.Add(hueArea);
            Children.Add(code);
        }

        public void Show(Color color)
        {
            ToHsv(color);
            PlaceKnobs();
            ShowCode();
        }

        private void Track(Canvas area, Action<Point> move)
        {
            Action<MouseEventArgs> update = e =>
            {
                move(e.GetPosition(area));
                PlaceKnobs();
                ShowCode();
                Changing(FromHsv(hue, saturation, value));
            };
            area.MouseLeftButtonDown += (s, e) => { area.CaptureMouse(); update(e); e.Handled = true; };
            area.MouseMove += (s, e) => { if (area.IsMouseCaptured) update(e); };
            area.MouseLeftButtonUp += (s, e) => area.ReleaseMouseCapture();
            area.LostMouseCapture += (s, e) => Changed();
        }

        private void PlaceKnobs()
        {
            square.Background = Palette.Solid(FromHsv(hue, 1, 1));
            squareKnob.Fill = Palette.Solid(FromHsv(hue, saturation, value));
            hueKnob.Fill = square.Background;
            Canvas.SetLeft(squareKnob, saturation * squareArea.ActualWidth - KnobSize / 2);
            Canvas.SetTop(squareKnob, (1 - value) * squareArea.Height - KnobSize / 2);
            Canvas.SetLeft(hueKnob, hue / 360 * squareArea.ActualWidth - KnobSize / 2);
        }

        private void ShowCode()
        {
            isShowing = true;
            code.Text = Palette.ToHex(FromHsv(hue, saturation, value));
            isShowing = false;
        }

        private static Border Layer(Brush brush)
        {
            return new Border { CornerRadius = new CornerRadius(6), Background = brush };
        }

        private static Ellipse NewKnob()
        {
            return new Ellipse { Width = KnobSize, Height = KnobSize, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false };
        }

        private static double Limit(double number) { return Math.Max(0, Math.Min(1, number)); }

        private void ToHsv(Color color)
        {
            double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var range = max - Math.Min(r, Math.Min(g, b));
            value = max;
            saturation = max == 0 ? 0 : range / max;
            if (range == 0) return; // Greys have no hue, so the strip stays where it is.
            hue = max == r ? 60 * ((g - b) / range) : max == g ? 60 * ((b - r) / range + 2) : 60 * ((r - g) / range + 4);
            if (hue < 0) hue += 360;
        }

        private static Color FromHsv(double hue, double saturation, double value)
        {
            Func<double, byte> channel = n =>
            {
                var k = (n + hue / 60) % 6;
                return (byte)Math.Round(255 * (value - value * saturation * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k)))));
            };
            return Color.FromRgb(channel(5), channel(3), channel(1));
        }
    }
}
