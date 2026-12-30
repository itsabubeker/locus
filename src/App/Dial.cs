using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Locus.App
{
    /// <summary>The ring around the countdown. It empties clockwise, from the top.</summary>
    sealed class Dial : FrameworkElement
    {
        private const double Thickness = 8;

        private static readonly DependencyProperty FractionProperty = DependencyProperty.Register("Fraction", typeof(double),
            typeof(Dial), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        private static readonly DependencyProperty LineProperty = DependencyProperty.Register("Line", typeof(Brush),
            typeof(Dial), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        private static readonly DependencyProperty TrackProperty = DependencyProperty.Register("Track", typeof(Brush),
            typeof(Dial), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        private double shown = 1;
        private bool isPulsing;

        public Dial()
        {
            IsHitTestVisible = false;
            SetResourceReference(TrackProperty, "Selected");
            SetResourceReference(LineProperty, "AccentFill");
        }

        /// <summary>Moves the end of the line, from 1 for all of it to 0 for nothing.</summary>
        public void Show(double fraction, bool isPaused)
        {
            SetResourceReference(LineProperty, isPaused ? "TextMuted" : "AccentFill");
            if (fraction == shown) return;
            shown = fraction;
            if (SystemParameters.ClientAreaAnimation && IsVisible)
                BeginAnimation(FractionProperty, new DoubleAnimation(fraction, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            else
            {
                BeginAnimation(FractionProperty, null);
                SetValue(FractionProperty, fraction);
            }
        }

        /// <summary>While the alarm rings, the whole ring comes and goes.</summary>
        public void Pulse(bool isOn)
        {
            if (isOn == isPulsing) return;
            isPulsing = isOn;
            BeginAnimation(OpacityProperty, !isOn || !SystemParameters.ClientAreaAnimation ? null : new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(650))
            {
                AutoReverse = true, RepeatBehavior = new RepeatBehavior(TimeSpan.FromMinutes(2)), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
        }

        protected override void OnRender(DrawingContext context)
        {
            var radius = (Math.Min(ActualWidth, ActualHeight) - Thickness) / 2;
            if (radius <= 0) return;
            var center = new Point(ActualWidth / 2, ActualHeight / 2);
            context.DrawEllipse(null, new Pen((Brush)GetValue(TrackProperty), Thickness), center, radius, radius);

            var fraction = (double)GetValue(FractionProperty);
            var line = new Pen((Brush)GetValue(LineProperty), Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (fraction <= 0) return;
            if (fraction > 0.9995)
            {
                context.DrawEllipse(null, line, center, radius, radius);
                return;
            }
            var angle = (1 - fraction) * 2 * Math.PI;
            var arc = new StreamGeometry();
            using (var path = arc.Open())
            {
                path.BeginFigure(center + radius * new Vector(Math.Sin(angle), -Math.Cos(angle)), false, false);
                path.ArcTo(center + new Vector(0, -radius), new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
            }
            context.DrawGeometry(null, line, arc);
        }
    }
}
