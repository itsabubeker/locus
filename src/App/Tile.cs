using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Locus.App
{
    /// <summary>What happens while a tile is dragged. Points are relative to the layer.</summary>
    sealed class DragActions
    {
        /// <summary>A canvas above everything else, where the dragged picture is drawn.</summary>
        public Canvas Layer;
        public Action<Point> Move;
        public Action Drop;

        /// <summary>Always called last, after a drop as well as after a cancelled drag.</summary>
        public Action End;
    }

    /// <summary>A card or sidebar row: something to click, reach with Tab, and optionally drag.</summary>
    sealed class Tile : ContentControl
    {
        private const double DraggedOpacity = 0.35;

        private bool pressed;
        private Point grab;
        private Image picture;
        private TranslateTransform lift;

        public DragActions Drag { get; set; }
        public event Action Click;

        public Tile() { Focusable = true; } // Before the style applies, so that a new tile can take the focus at once.

        private bool IsDragging { get { return picture != null; } }

        public override void OnApplyTemplate()
        {
            // Only the picture of the card moves. If the tile did, it could slip out from under the pointer.
            var part = GetTemplateChild("Lift") as UIElement;
            if (part != null) part.RenderTransform = lift = new TranslateTransform();
        }

        protected override void OnMouseEnter(MouseEventArgs e) { if (lift != null) lift.MoveTo(-2); }

        protected override void OnMouseLeave(MouseEventArgs e) { if (lift != null) lift.MoveTo(0); }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            grab = e.GetPosition(this);
            pressed = CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!pressed || Drag == null) return;
            var moved = e.GetPosition(this) - grab;
            if (!IsDragging
                && Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            DragTo(e.GetPosition(Drag.Layer));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!pressed) return;
            e.Handled = true;
            if (IsDragging) FinishDrag(true);
            else
            {
                var inside = new Rect(RenderSize).Contains(e.GetPosition(this));
                Release();
                if (inside) RaiseClick();
            }
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (pressed) FinishDrag(false);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (IsDragging)
            {
                if (e.Key == Key.Escape) FinishDrag(false);
                e.Handled = true;
            }
            else if (e.OriginalSource == this && Keyboard.Modifiers == ModifierKeys.None
                && (e.Key == Key.Enter || e.Key == Key.Space))
            {
                RaiseClick();
                e.Handled = true;
            }
        }

        internal void DragTo(Point point)
        {
            if (!IsDragging)
            {
                picture = new Image { Source = Draw(), Width = ActualWidth, Height = ActualHeight, RenderTransform = new RotateTransform(2) };
                Drag.Layer.Children.Add(picture);
                Opacity = DraggedOpacity;
            }
            Canvas.SetLeft(picture, point.X - grab.X);
            Canvas.SetTop(picture, point.Y - grab.Y);
            Drag.Move(point);
        }

        internal void FinishDrag(bool drop)
        {
            var wasDragging = IsDragging;
            if (wasDragging)
            {
                Drag.Layer.Children.Remove(picture);
                picture = null;
                Opacity = 1;
            }
            Release();
            if (!wasDragging) return;
            if (drop) Drag.Drop();
            Drag.End();
        }

        private void Release()
        {
            pressed = false;
            ReleaseMouseCapture();
        }

        internal void RaiseClick()
        {
            var handler = Click;
            if (handler != null) handler();
        }

        private ImageSource Draw()
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
                context.DrawRectangle(new VisualBrush(this), null, new Rect(RenderSize));
            var dpi = VisualTreeHelper.GetDpi(this);
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            return bitmap;
        }
    }
}
