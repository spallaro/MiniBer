/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace MiniBer.Explorer
{
    /// <summary>
    /// A text in a box that shows it with the colors of its language, and lets it be selected and copied.
    /// </summary>
    public static class CodeDocument
    {
        private const double FontSize = 13;

        private static readonly FontFamily Font = new("Cascadia Mono, Consolas, Courier New");

        // Colors that can be read on a light background and on a dark one.
        private static readonly Dictionary<CodeKind, Brush> Brushes = new()
        {
            [CodeKind.Keyword] = Frozen(0x3B, 0x82, 0xD6),
            [CodeKind.Name] = Frozen(0x1A, 0x9E, 0x96),
            [CodeKind.String] = Frozen(0xC4, 0x70, 0x3A),
            [CodeKind.Number] = Frozen(0x9A, 0x66, 0xD9),
            [CodeKind.Comment] = Frozen(0x5F, 0x9E, 0x57),
        };

        private static SolidColorBrush Frozen(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }

        /// <summary>
        /// Shows a text in the box: with the colors of a language, or plain without one.
        /// </summary>
        public static void Show(RichTextBox box, string text, CodeLanguage? language)
        {
            ArgumentNullException.ThrowIfNull(box);
            ArgumentNullException.ThrowIfNull(text);
            text = text.Replace("\r\n", "\n");
            var parts = language is CodeLanguage known ? SyntaxColors.Parts(text, known) : [];

            var document = new FlowDocument
            {
                FontFamily = Font,
                FontSize = FontSize,
                PagePadding = new Thickness(6, 4, 6, 4),
            };
            int longest = 0, part = 0, start = 0;
            while (start <= text.Length)
            {
                int end = text.IndexOf('\n', start);
                if (end < 0) end = text.Length;
                longest = Math.Max(longest, end - start);

                var paragraph = new Paragraph { Margin = new Thickness(0) };
                int at = start;
                // The parts that are over this line: a part can go over more lines, a comment or a string.
                while (part < parts.Count && parts[part].Start + parts[part].Length <= at) part++;
                for (int p = part; p < parts.Count && parts[p].Start < end; p++)
                {
                    int from = Math.Max(parts[p].Start, at), to = Math.Min(parts[p].Start + parts[p].Length, end);
                    if (from > at) paragraph.Inlines.Add(new Run(text.Substring(at, from - at)));
                    if (to > from) paragraph.Inlines.Add(new Run(text.Substring(from, to - from)) { Foreground = Brushes[parts[p].Kind] });
                    at = Math.Max(at, to);
                }
                if (end > at) paragraph.Inlines.Add(new Run(text.Substring(at, end - at)));
                document.Blocks.Add(paragraph);
                start = end + 1;
            }

            // As wide as the longest line: lines are not wrapped, the box scrolls.
            double character = new FormattedText("0", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), FontSize, System.Windows.Media.Brushes.Black,
                VisualTreeHelper.GetDpi(box).PixelsPerDip).WidthIncludingTrailingWhitespace;
            document.PageWidth = Math.Ceiling((longest + 2) * character) + 24;
            box.Document = document;
        }
    }
}
