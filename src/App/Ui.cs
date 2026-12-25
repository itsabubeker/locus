using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Locus.Core;

namespace Locus.App
{
    /// <summary>Small building blocks for the parts of the window that are made in code.</summary>
    static class Ui
    {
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

        /// <summary>A project's coloured dot, or a hollow one for "No project".</summary>
        public static Ellipse Dot(Project project, double size = 8)
        {
            var dot = new Ellipse
            {
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, size, 0)
            };
            if (project == null)
            {
                dot.StrokeThickness = 1.5;
                dot.SetResourceReference(Shape.StrokeProperty, "TextMuted");
            }
            else dot.Fill = Brush(project.Color);
            return dot;
        }

        public static StackPanel ProjectLabel(Project project)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(Dot(project));
            panel.Children.Add(new TextBlock { Text = NameOf(project) });
            return panel;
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

        public static Visibility ShowIf(bool condition)
        {
            return condition ? Visibility.Visible : Visibility.Collapsed;
        }

        private static Brush Brush(string color)
        {
            try { return (Brush)new BrushConverter().ConvertFromString(color); }
            catch (FormatException) { return Brushes.Gray; } // A typo in a hand-edited file.
        }
    }
}
