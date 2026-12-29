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

        /// <summary>An icon and a text, for the content of a button.</summary>
        public static StackPanel IconLabel(string icon, string text)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(Symbol(icon));
            panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return panel;
        }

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

        public static void AddLine(this ContextMenu menu) { menu.Items.Add(new Separator().Styled("MenuLine")); }

        /// <summary>Opens a link of a project. Shows a short form of it, and all of it as a tooltip.</summary>
        public static Button LinkButton(string link)
        {
            var isWeb = link.StartsWith("http", StringComparison.OrdinalIgnoreCase);
            var content = new DockPanel();
            content.Children.Add(Symbol(isWeb ? "Globe" : "Folder"));
            content.Children.Add(new TextBlock { Text = LinkName(link), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var button = Button(content, "LinkButton", "Open " + link, () => Program.OpenOutside(link));
            button.ToolTip = link;
            return button;
        }

        /// <summary>"https://www.example.com/a/" becomes "example.com/a", and a path becomes the name of its folder or file.</summary>
        internal static string LinkName(string link)
        {
            var text = link.TrimEnd('/', '\\');
            var scheme = text.IndexOf("://", StringComparison.Ordinal);
            if (scheme < 0)
            {
                var name = text.Substring(text.LastIndexOfAny(new[] { '/', '\\' }) + 1);
                return name == "" ? link : name;
            }
            text = text.Substring(scheme + 3).Split('?', '#')[0].TrimEnd('/');
            return text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? text.Substring(4) : text;
        }

        /// <summary>A flag: an outline for high priority, filled for urgent.</summary>
        public static Path Flag(Priority priority)
        {
            var isUrgent = priority == Priority.Urgent;
            var flag = new Path { Data = Icon("Flag") }.Styled("IconLines");
            flag.SetResourceReference(Shape.StrokeProperty, isUrgent ? "Danger" : "Doing");
            if (isUrgent) flag.SetResourceReference(Shape.FillProperty, "Danger");
            flag.ToolTip = NameOf(priority);
            return flag.Named(NameOf(priority));
        }

        /// <summary>A cropped image with a thin outline. A missing file leaves an empty frame.</summary>
        public static Border Thumbnail(ImageSource image, double width, double height)
        {
            var frame = new Border
            {
                Width = width, Height = height, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 5, 5),
                Background = image == null ? null : new ImageBrush(image) { Stretch = Stretch.UniformToFill }
            };
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            return frame;
        }

        public static string NameOf(Priority priority) { return priority == Priority.High ? "High priority" : priority == Priority.Urgent ? "Urgent" : "No priority"; }

        public static string NameOf(Project project) { return project == null ? "No project" : project.Name; }

        public static string NameOf(Status status)
        {
            return status == Status.Todo ? "To do" : status.ToString();
        }

        /// <summary>For example "Dec 25". Other years are shown too.</summary>
        public static string ShortDate(DateTime utc)
        {
            var date = utc.ToLocalTime();
            return date.ToString(date.Year == DateTime.Now.Year ? "MMM d" : "MMM d, yyyy");
        }

        /// <summary>For example "Dec 23 - 29", for local dates. Other years are shown too.</summary>
        public static string DateRange(DateTime first, DateTime last)
        {
            return first.ToString("MMM d") + " \u2013 " + last.ToString(first.Month == last.Month ? "%d" : "MMM d")
                + (last.Year == DateTime.Today.Year ? "" : ", " + last.Year);
        }

        /// <summary>For example "3 days ago". After a month it is the date.</summary>
        public static string Ago(DateTime utc)
        {
            var days = (DateTime.Now.Date - utc.ToLocalTime().Date).Days;
            return days <= 0 ? "Today" : days == 1 ? "Yesterday" : days <= 30 ? days + " days ago" : ShortDate(utc);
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
