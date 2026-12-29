using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Locus.Core;

namespace Locus.App
{
    /// <summary>A small chart with upright bars on a scale from 0. With two series, their bars stand next to each other.</summary>
    static class BarChart
    {
        private const double Height = 104, Above = 9, BarWidth = 20, Radius = 3; // Above: half a line of text, for the highest number.
        private const int TightCount = 20;

        public sealed class Bar
        {
            public string Label;
            public string Name; // For screen readers.
            public object ToolTip;
            public double[] Values;
        }

        public sealed class Series
        {
            public string Color; // A key in Palette.
            public double Opacity = 1;
        }

        /// <param name="labelStep">Labels every so many bars, counted from the last one.</param>
        public static Grid Create(IList<Bar> bars, IList<Series> series, int labelStep, Func<int, string> format)
        {
            var top = Stats.ScaleTop(bars.Max(b => b.Values.Max()));
            var chart = new Grid();
            chart.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 26 });
            chart.ColumnDefinitions.Add(new ColumnDefinition());
            chart.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Above + Height) });
            chart.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });

            foreach (var value in new[] { top, top / 2, 0 })
            {
                var y = Above + Height * (top - value) / top;
                var line = new Border { Height = 1, Margin = new Thickness(0, y - 1, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                line.SetResourceReference(Border.BackgroundProperty, "Line");
                Place(chart, line, 1, 0);

                var number = Ui.Text(format(value), "SmallMuted");
                number.VerticalAlignment = VerticalAlignment.Top;
                number.HorizontalAlignment = HorizontalAlignment.Right;
                number.Margin = new Thickness(0, y - 10, 8, 0);
                Grid.SetRowSpan(number, 2);
                Place(chart, number, 0, 0);
            }

            var columns = new EvenColumns();
            var labels = new Grid();
            for (var i = 0; i < bars.Count; i++)
            {
                columns.Children.Add(Column(bars[i], series, top, bars.Count));
                labels.ColumnDefinitions.Add(new ColumnDefinition());
                if ((bars.Count - 1 - i) % labelStep == 0) AddLabel(labels, bars[i].Label, i, bars.Count, labelStep / 2);
            }
            Place(chart, columns, 1, 0);
            Place(chart, labels, 1, 1);
            return chart;
        }

        private static void Place(Grid chart, UIElement element, int column, int row)
        {
            Grid.SetColumn(element, column);
            Grid.SetRow(element, row);
            chart.Children.Add(element);
        }

        /// <summary>The whole height reacts to the mouse, because a short bar would be hard to hit.</summary>
        private static Border Column(Bar bar, IList<Series> series, int top, int barCount)
        {
            // Pairs of thin bars need every pixel, so the space around them shrinks with the window.
            var isTight = series.Count > 1 && barCount > TightCount;
            var group = new Grid { MaxWidth = BarWidth * (series.Count == 1 ? 1 : 1.3), Margin = new Thickness(isTight ? 0 : 1, 0, isTight ? 0 : 1, 0) };
            for (var i = 0; i < series.Count; i++)
            {
                if (i > 0) group.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(isTight ? 1 : 2) });
                group.ColumnDefinitions.Add(new ColumnDefinition());
                if (bar.Values[i] <= 0) continue;
                var mark = new Border
                {
                    Height = Math.Max(2, Math.Round(Height * bar.Values[i] / top)), VerticalAlignment = VerticalAlignment.Bottom,
                    CornerRadius = new CornerRadius(Radius, Radius, 0, 0), Opacity = series[i].Opacity
                };
                mark.SetResourceReference(Border.BackgroundProperty, series[i].Color);
                Grid.SetColumn(mark, 2 * i);
                group.Children.Add(mark);
            }
            if (isTight) group.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.5, GridUnitType.Star) });
            var column = new Border { Child = group, ToolTip = bar.ToolTip }.Styled("HistoryDay").Named(bar.Name);
            column.CornerRadius = new CornerRadius(Radius, Radius, 0, 0);
            ToolTipService.SetInitialShowDelay(column, 150);
            return column;
        }

        /// <summary>A label is as wide as the columns around its bar. The last one ends with the chart, and one that doesn't fit is left out.</summary>
        private static void AddLabel(Grid labels, string text, int index, int count, int around)
        {
            if (index < around) return;
            var isAtEnd = around > 0 && index + around >= count;
            var label = Ui.Text(text, "SmallMuted");
            label.TextWrapping = TextWrapping.NoWrap;
            label.VerticalAlignment = VerticalAlignment.Bottom;
            label.HorizontalAlignment = isAtEnd ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            Grid.SetColumn(label, index - around);
            Grid.SetColumnSpan(label, isAtEnd ? count - index + around : 2 * around + 1);
            labels.Children.Add(label);
        }

        /// <summary>Columns of whole pixels, all equally wide. A normal grid makes some of them a pixel wider, which shows in thin bars.</summary>
        private sealed class EvenColumns : Panel
        {
            protected override Size MeasureOverride(Size available)
            {
                var width = WidthOf(available);
                foreach (UIElement child in InternalChildren) child.Measure(new Size(width, available.Height));
                return new Size(0, 0);
            }

            protected override Size ArrangeOverride(Size size)
            {
                for (var i = 0; i < InternalChildren.Count; i++)
                    InternalChildren[i].Arrange(new Rect(Math.Floor((i + 0.5) * size.Width / InternalChildren.Count - WidthOf(size) / 2), 0, WidthOf(size), size.Height));
                return size;
            }

            private double WidthOf(Size size) { return Math.Floor(size.Width / InternalChildren.Count); }
        }
    }
}
