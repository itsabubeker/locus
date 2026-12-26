using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Locus.Core;

namespace Locus.App
{
    /// <summary>Small building blocks for the parts of the window that are made in code.</summary>
    static class Ui
    {
        // ---- Elements ----

        public static T Styled<T>(this T element, string style) where T : FrameworkElement
        {
            element.SetResourceReference(FrameworkElement.StyleProperty, style);
            return element;
        }

        public static T Named<T>(this T element, string name) where T : FrameworkElement
        {
            AutomationProperties.SetName(element, name);
            return element;
        }

        public static TextBlock Text(string text, string style)
        {
            return new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }.Styled(style);
        }

        /// <summary>One of the shapes in Styles.xaml, for the content of an icon button.</summary>
        public static Geometry Icon(string name) { return (Geometry)Application.Current.FindResource(name + "Icon"); }

        /// <summary>An icon in front of a text.</summary>
        public static Path Symbol(string name) { return new Path { Data = Icon(name) }.Styled("Symbol"); }

        /// <summary>A project's colour.</summary>
        public static Border Dot(Project project, double size = 10)
        {
            return Dot(ColorOf(project), size);
        }

        private static Border Dot(Color color, double size)
        {
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
                Background = Palette.Solid(color), VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static StackPanel ProjectLabel(Project project)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(Dot(project));
            panel.Children.Add(new TextBlock { Text = NameOf(project), Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return panel;
        }

        public static StackPanel TagLabel(string tag)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(Dot(Parse(Workspace.TagColor(tag)), 7));
            var name = Text(tag, "SmallMuted");
            name.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            name.Margin = new Thickness(6, 0, 0, 0);
            panel.Children.Add(name);
            return panel;
        }

        public static Border TagPill(string tag)
        {
            return new Border
            {
                Background = TagFill(tag),
                BorderBrush = TagLine(tag),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 1, 9, 2),
                Margin = new Thickness(0, 2, 5, 2),
                Child = TagLabel(tag)
            };
        }

        public static Brush TagFill(string tag, bool isSelected = false)
        {
            return Tint(Parse(Workspace.TagColor(tag)), isSelected ? 0.36 : 0.16);
        }

        public static Brush TagLine(string tag, bool isSelected = false)
        {
            return Tint(Parse(Workspace.TagColor(tag)), isSelected ? 1 : 0.55);
        }

        public static Button Button(object content, string style, string name, Action click)
        {
            var button = new Button { Content = content }.Styled(style).Named(name);
            button.Click += (s, e) => click();
            return button;
        }

        public static void AddItem(this ContextMenu menu, object header, Action click, string shortcut = "")
        {
            var item = new MenuItem { Header = header, InputGestureText = shortcut };
            item.Click += (s, e) => click();
            menu.Items.Add(item);
        }

        public static string NameOf(Project project) { return project == null ? "No project" : project.Name; }

        public static string NameOf(Status status)
        {
            return status == Status.Todo ? "To do" : status.ToString();
        }

        /// <summary>For example "Created Dec 25". Other years are shown too.</summary>
        public static string CreatedText(TaskItem task)
        {
            var date = task.CreatedAt.ToLocalTime();
            return "Created " + date.ToString(date.Year == DateTime.Now.Year ? "MMM d" : "MMM d, yyyy");
        }

        public static Visibility ShowIf(bool condition)
        {
            return condition ? Visibility.Visible : Visibility.Collapsed;
        }

        // ---- Colour ----

        /// <summary>A see-through colour, so that it works on any theme.</summary>
        public static Brush Tint(Color color, double opacity)
        {
            return Palette.Solid(Color.FromArgb((byte)(255 * opacity), color.R, color.G, color.B));
        }

        public static Color ColorOf(Project project)
        {
            return project == null ? Color.FromRgb(0x7D, 0x84, 0x9C) : Parse(project.Color);
        }

        private static Color Parse(string color) { return Palette.Parse(color) ?? Colors.Gray; }

        // ---- Motion ----

        /// <summary>Fades an element in while it moves up. Does nothing if animation is off in Windows.</summary>
        public static void Appear(this UIElement element, double distance = 4)
        {
            if (!SystemParameters.ClientAreaAnimation) return;
            element.BeginAnimation(UIElement.OpacityProperty, Ease(0, 1, 140));
            var move = new TranslateTransform();
            element.RenderTransform = move;
            move.BeginAnimation(TranslateTransform.YProperty, Ease(distance, 0, 180));
        }

        public static void MoveTo(this TranslateTransform transform, double y)
        {
            if (SystemParameters.ClientAreaAnimation) transform.BeginAnimation(TranslateTransform.YProperty, Ease(null, y, 130));
        }

        private static DoubleAnimation Ease(double? from, double to, int milliseconds)
        {
            return new DoubleAnimation
            {
                From = from, To = to, Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
        }
    }
}
