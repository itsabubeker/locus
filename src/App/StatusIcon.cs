using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Locus.Core;

namespace Locus.App
{
    /// <summary>A ring that fills up: dashed for Backlog, empty for To do, half for Doing, checked for Done.</summary>
    sealed class StatusIcon : FrameworkElement
    {
        private static readonly DependencyProperty BrushProperty = DependencyProperty.Register("Brush", typeof(Brush),
            typeof(StatusIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        private static readonly DependencyProperty CheckBrushProperty = DependencyProperty.Register("CheckBrush", typeof(Brush),
            typeof(StatusIcon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        // From 0 to 1 while the finished task is celebrated.
        private static readonly DependencyProperty BurstProperty = DependencyProperty.Register("Burst", typeof(double),
            typeof(StatusIcon), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

        private readonly Status status;
        private bool pressed;

        /// <summary>Set this to make the ring a button.</summary>
        public Action Click;

        public StatusIcon(Status status, Brush brush = null)
        {
            this.status = status;
            Width = Height = 16;
            VerticalAlignment = VerticalAlignment.Top;
            if (brush != null) SetValue(BrushProperty, brush);
            else SetResourceReference(BrushProperty, status == Status.Doing ? "Doing" : status == Status.Done ? "AccentFill" : "TextMuted");
            SetResourceReference(CheckBrushProperty, "OnAccent");
        }

        /// <summary>A small burst around the check. Does nothing if animation is off in Windows.</summary>
        public void Celebrate()
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            BeginAnimation(BurstProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            });
            var scale = new ScaleTransform(1, 1, 8, 8);
            RenderTransform = scale;
            var pop = new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(380)) { EasingFunction = new BackEase { Amplitude = 0.9 } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }

        private void DrawBurst(DrawingContext context, Brush brush, Point center)
        {
            var burst = (double)GetValue(BurstProperty);
            if (burst >= 1) return;
            var pen = new Pen(brush, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            context.PushOpacity(1 - burst);
            for (var i = 0; i < 8; i++)
            {
                var direction = new Vector(Math.Cos(i * Math.PI / 4), Math.Sin(i * Math.PI / 4));
                context.DrawLine(pen, center + direction * (8 + 7 * burst), center + direction * (9 + 11 * burst));
            }
            context.Pop();
        }

        protected override void OnRender(DrawingContext context)
        {
            var brush = (Brush)GetValue(BrushProperty);
            var center = new Point(8, 8);
            var showCheck = Click != null && IsMouseOver;
            context.DrawRectangle(Brushes.Transparent, null, new Rect(-4, -4, 24, 24)); // Easier to hit.

            if (status == Status.Done && !showCheck)
            {
                DrawBurst(context, brush, center);
                context.DrawEllipse(brush, null, center, 7.25, 7.25);
                DrawCheck(context, (Brush)GetValue(CheckBrushProperty));
                return;
            }
            var ring = new Pen(brush, 1.5);
            // Eight dashes. The lengths are in line widths, and the ring is about 27.2 of those long.
            if (status == Status.Backlog && !showCheck) ring.DashStyle = new DashStyle(new[] { 1.8, 1.6 }, 0);
            if (status == Status.Backlog) ring.DashCap = PenLineCap.Flat;
            context.DrawEllipse(null, ring, center, 6.5, 6.5);
            if (showCheck && status != Status.Done) DrawCheck(context, brush);
            else if (status == Status.Doing)
                context.DrawGeometry(brush, null, Geometry.Parse("M8,4.2 A3.8,3.8 0 0 1 8,11.8 Z"));
        }

        private static void DrawCheck(DrawingContext context, Brush brush)
        {
            var pen = new Pen(brush, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            context.DrawGeometry(null, pen, Geometry.Parse("M4.9,8.3 L7.1,10.4 L11.1,6"));
        }

        protected override void OnMouseEnter(MouseEventArgs e) { InvalidateVisual(); }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            pressed = false;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Click == null) return;
            pressed = true;
            e.Handled = true; // Otherwise the card would open or start dragging.
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!pressed) return;
            pressed = false;
            e.Handled = true;
            Click();
        }
    }
}
