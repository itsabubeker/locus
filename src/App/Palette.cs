using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Locus.Core;

namespace Locus.App
{
    /// <summary>Works out every colour in the app from one theme colour and an optional background.</summary>
    static class Palette
    {
        public const string DefaultColor = "#5E6AD2";

        /// <summary>The colour themes offered in the settings: name, colour.</summary>
        public static readonly string[][] Presets =
        {
            new[] { "Indigo", DefaultColor }, new[] { "Blue", "#2F80ED" }, new[] { "Teal", "#1F9E94" }, new[] { "Green", "#3E9B5B" },
            new[] { "Amber", "#D98E1F" }, new[] { "Orange", "#E2673A" }, new[] { "Rose", "#D6547E" }, new[] { "Graphite", "#7A7F8A" }
        };

        /// <param name="background">Replaces the normal surface colour. Null keeps it.</param>
        /// <param name="picture">How much of a background picture shows, from 0 to 1. Null means no picture.</param>
        public static ResourceDictionary Create(bool isLight, Color theme, Color? background, double? picture)
        {
            var far = isLight ? Colors.Black : Colors.White; // Text and lines move this way, away from the surfaces.
            var panel = background ?? (isLight ? Mix(Colors.White, theme, 0.008) : Mix(Rgb(0x0F1011), theme, 0.03));
            var canvas = background != null ? Mix(panel, Colors.Black, isLight ? 0.04 : 0.22)
                : isLight ? Mix(Rgb(0xF7F7F8), theme, 0.025) : Mix(Rgb(0x08090A), theme, 0.03);
            var shelf = Mix(panel, Colors.Black, isLight ? 0.04 : 0.3);
            var raised = Mix(panel, Colors.White, isLight ? 0.6 : 0.05);
            var highlight = isLight ? 0.09 : 0.1;
            var surfaces = new[] { panel, canvas, raised, Mix(panel, far, highlight), Mix(raised, far, highlight) };

            var text = Readable(Mix(panel, far, isLight ? 0.9 : 0.93), far, 7, surfaces);
            var muted = Readable(Mix(panel, text, 0.58), far, 4.5, surfaces);
            var accentFill = Readable(theme, far, 2, panel, raised);

            // A picture shows between the sidebar, the header and the columns, and a little through them. The cards of the board stay solid.
            // The Overview and the History fill the window, without gaps. The picture shows through them and their cards instead.
            var veil = picture == null ? 0 : 0.7 - 0.55 * picture.Value;
            var opacity = picture == null ? 1 : 0.92 - 0.2 * picture.Value;
            if (picture != null) muted = Mix(muted, text, 0.6 * picture.Value);

            var colors = new Dictionary<string, Color>
            {
                { "Canvas", canvas },
                { "Veil", Fade(canvas, veil) },
                { "Surface", Fade(panel, opacity) },
                { "Shelf", Fade(shelf, opacity) },
                { "Page", Fade(shelf, picture == null ? 1 : 0.6) },
                { "PageCard", Fade(raised, picture == null ? 1 : 0.5) }, // On top of the page, so half as much shows.
                { "SurfaceFill", picture == null ? panel : Colors.Transparent }, // Behind scrolling text. See MainWindow.xaml.
                { "ShelfFill", picture == null ? shelf : Colors.Transparent },
                { "Raised", raised },
                { "CardFoot", Mix(raised, isLight ? Colors.Black : Colors.White, 0.03) },
                { "Hover", Fade(far, highlight * 0.6) },
                { "Selected", Fade(far, highlight) },
                { "Line", Mix(panel, far, isLight ? 0.11 : 0.12) },
                { "Shadow", Fade(Colors.Black, isLight ? 0.07 : 0.3) },
                { "Scrim", Fade(Colors.Black, isLight ? 0.25 : 0.5) },
                { "Text", text },
                { "TextMuted", muted },
                { "Accent", Readable(theme, far, 4.5, panel, raised) },
                { "AccentFill", accentFill },
                { "OnAccent", Contrast(Colors.White, accentFill) >= 3 ? Colors.White : Rgb(0x111214) },
                { "Doing", Readable(Rgb(0xF2B93B), far, 1.9, raised) },
                { "Danger", Readable(Rgb(0xEB5757), far, 4.5, panel, raised) }
            };

            var result = new ResourceDictionary();
            foreach (var color in colors) result[color.Key] = Solid(color.Value);

            // The line of the logo takes the theme colour too.
            var logo = (DrawingImage)((ResourceDictionary)Program.LoadXaml("Logo.xaml"))["Logo"];
            foreach (var part in ((DrawingGroup)logo.Drawing).Children.Cast<GeometryDrawing>().Where(p => p.Pen != null))
            {
                var fading = part.Pen.Brush as GradientBrush;
                if (fading == null) part.Pen.Brush = Solid(accentFill);
                else foreach (var stop in fading.GradientStops) stop.Color = Fade(accentFill, stop.Color.A / 255.0);
            }
            result["Logo"] = logo;
            return result;
        }

        /// <summary>True when dark text is easier to read on this colour than light text.</summary>
        public static bool NeedsDarkText(Color color)
        {
            return Contrast(color, Colors.Black) > Contrast(color, Colors.White);
        }

        public static Brush Solid(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        /// <summary>Returns null for text that isn't a colour, such as a typo in a hand-edited file.</summary>
        public static Color? Parse(string text)
        {
            return Workspace.IsColor(text) ? (Color)ColorConverter.ConvertFromString(text) : (Color?)null;
        }

        public static string ToHex(Color color)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
        }

        /// <summary>The WCAG contrast ratio, from 1 to 21.</summary>
        public static double Contrast(Color a, Color b)
        {
            var x = Luminance(a);
            var y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        /// <summary>Moves a colour towards black or white until it stands out from all the given surfaces.</summary>
        private static Color Readable(Color color, Color towards, double ratio, params Color[] surfaces)
        {
            for (var amount = 0.0; amount < 1; amount += 0.04)
            {
                var candidate = Mix(color, towards, amount);
                if (surfaces.All(s => Contrast(candidate, s) >= ratio)) return candidate;
            }
            return towards;
        }

        private static double Luminance(Color color)
        {
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        private static double Linear(byte channel)
        {
            var value = channel / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        private static Color Mix(Color a, Color b, double amount)
        {
            return Color.FromRgb(Mix(a.R, b.R, amount), Mix(a.G, b.G, amount), Mix(a.B, b.B, amount));
        }

        private static byte Mix(byte a, byte b, double amount) { return (byte)Math.Round(a + (b - a) * amount); }

        private static Color Fade(Color color, double opacity)
        {
            return Color.FromArgb((byte)Math.Round(255 * opacity), color.R, color.G, color.B);
        }

        private static Color Rgb(int value)
        {
            return Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        }
    }
}
