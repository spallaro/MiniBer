/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace MiniBer.Explorer
{
    /// <summary>
    /// Bytes as a hex editor shows them: the offset of each row, sixteen bytes in hexadecimal, and
    /// the same bytes as characters. The bytes of the selected value are marked in both: its tag and
    /// length, then its contents.
    /// </summary>
    public sealed class HexView : FrameworkElement
    {
        private const int PerRow = 16;
        private const int OffsetDigits = 8;

        // In characters: where the hexadecimal bytes and the characters start.
        private const int HexColumn = OffsetDigits + 2;
        private const int HexWidth = PerRow * 3 + 1;       // "xx " for each byte, and one more space in the middle
        private const int TextColumn = HexColumn + HexWidth + 1;
        private const int Columns = TextColumn + PerRow;

        private const double FontSize = 13;
        private const double RowSpace = 5;

        private static readonly Typeface Font = new("Cascadia Mono, Consolas, Courier New");

        public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
            typeof(HexView),
            new FrameworkPropertyMetadata(SystemColors.ControlTextBrush,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty HeaderBrushProperty = DependencyProperty.Register(
            nameof(HeaderBrush), typeof(Brush), typeof(HexView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty ContentsBrushProperty = DependencyProperty.Register(
            nameof(ContentsBrush), typeof(Brush), typeof(HexView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        private byte[] data = [];
        private int count;
        private int headerStart, contentsStart, end;

        /// <summary>A click on a byte, in the hexadecimal column or in the characters: its index in the data.</summary>
        public event EventHandler<int>? ByteClicked;

        public Brush Foreground
        {
            get => (Brush)GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        /// <summary>Behind the tag and length of the selected value.</summary>
        public Brush? HeaderBrush
        {
            get => (Brush?)GetValue(HeaderBrushProperty);
            set => SetValue(HeaderBrushProperty, value);
        }

        /// <summary>Behind the contents of the selected value.</summary>
        public Brush? ContentsBrush
        {
            get => (Brush?)GetValue(ContentsBrushProperty);
            set => SetValue(ContentsBrushProperty, value);
        }

        /// <summary>
        /// The bytes to show, and those of the selected value: its header from headerStart, its
        /// contents from contentsStart to end. Three equal numbers mark nothing.
        /// </summary>
        public void Show(byte[] bytes, int shown, int headerStart, int contentsStart, int end)
        {
            data = bytes ?? throw new ArgumentNullException(nameof(bytes));
            count = Math.Min(Math.Max(shown, 0), data.Length);
            this.headerStart = Math.Min(Math.Max(headerStart, 0), count);
            this.contentsStart = Math.Min(Math.Max(contentsStart, this.headerStart), count);
            this.end = Math.Min(Math.Max(end, this.contentsStart), count);
            InvalidateMeasure();
            InvalidateVisual();
            if (this.end > this.headerStart)
            {
                // After the layout: the first rows of the value, with the row before them.
                int row = this.headerStart / PerRow;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                {
                    double height = RowHeight();
                    BringIntoView(new Rect(0, row * height, 1, height * 3));
                });
            }
        }

        private double PixelsPerDip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

        private FormattedText Text(string text) => new(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Font, FontSize, Foreground, PixelsPerDip);

        private double RowHeight() => Math.Ceiling(Text("0").Height + RowSpace);

        private int Rows => (count + PerRow - 1) / PerRow;

        protected override Size MeasureOverride(Size availableSize)
        {
            double character = Text("0").WidthIncludingTrailingWhitespace;
            // One more row: the titles of the columns.
            return new Size(Math.Ceiling(Columns * character) + 2, (Rows + 1) * RowHeight());
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var point = e.GetPosition(this);
            int index = IndexAt(point.X / Text("0").WidthIncludingTrailingWhitespace, (int)Math.Floor(point.Y / RowHeight()) - 1);
            if (index >= 0 && index < count)
            {
                ByteClicked?.Invoke(this, index);
                e.Handled = true;
            }
        }

        // The byte at a place of the view, in characters from the left and rows of bytes from the top; -1 if none.
        private static int IndexAt(double column, int row)
        {
            if (row < 0) return -1;
            int inRow;
            if (column >= TextColumn)
            {
                inRow = (int)(column - TextColumn);
            }
            else
            {
                // Half a character on each side of the two digits, as the marks are drawn.
                double hex = column - HexColumn + 0.5;
                if (hex >= PerRow / 2 * 3) hex -= 1;
                inRow = hex < 0 ? -1 : (int)(hex / 3);
            }
            return inRow < 0 || inRow >= PerRow ? -1 : row * PerRow + inRow;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            double character = Text("0").WidthIncludingTrailingWhitespace;
            double height = RowHeight();
            double textTop = RowSpace / 2;

            // Nothing to see, but a click anywhere in the view is a click on the view.
            drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

            // The titles: the offset of a byte is the offset of its row plus the number above it.
            var titles = new StringBuilder("Offset".PadRight(HexColumn));
            for (int i = 0; i < PerRow; i++)
            {
                titles.Append(i.ToString("X2", CultureInfo.InvariantCulture)).Append(i == PerRow / 2 - 1 ? "  " : " ");
            }
            titles.Append(' ').Append("Text");
            drawingContext.PushOpacity(0.55);
            drawingContext.DrawText(Text(titles.ToString()), new Point(0, textTop));
            drawingContext.Pop();

            for (int row = 0; row < Rows; row++)
            {
                int first = row * PerRow, last = Math.Min(first + PerRow, count);
                double top = (row + 1) * height;
                Mark(drawingContext, HeaderBrush, headerStart, contentsStart, first, last, top, height, character);
                Mark(drawingContext, ContentsBrush, contentsStart, end, first, last, top, height, character);

                var hex = new StringBuilder(HexWidth);
                var text = new StringBuilder(PerRow);
                for (int i = first; i < last; i++)
                {
                    hex.Append(data[i].ToString("X2", CultureInfo.InvariantCulture)).Append((i - first) == PerRow / 2 - 1 ? "  " : " ");
                    text.Append(data[i] is >= 0x20 and <= 0x7E ? (char)data[i] : '.');
                }
                drawingContext.PushOpacity(0.55);
                drawingContext.DrawText(Text(first.ToString("X" + OffsetDigits, CultureInfo.InvariantCulture)), new Point(0, top + textTop));
                drawingContext.Pop();
                drawingContext.DrawText(Text(hex.ToString()), new Point(HexColumn * character, top + textTop));
                drawingContext.DrawText(Text(text.ToString()), new Point(TextColumn * character, top + textTop));
            }
        }

        // The part of a range of bytes that is in a row: marked behind the hexadecimal bytes and behind the characters.
        private static void Mark(DrawingContext drawingContext, Brush? brush, int from, int to, int first, int last, double top, double height, double character)
        {
            from = Math.Max(from, first);
            to = Math.Min(to, last);
            if (brush == null || to <= from)
            {
                return;
            }
            int a = from - first, b = to - 1 - first;
            double left = (HexColumn + HexPosition(a) - 0.5) * character;
            double right = (HexColumn + HexPosition(b) + 2.5) * character;
            drawingContext.DrawRectangle(brush, null, new Rect(left, top, right - left, height - 1));
            drawingContext.DrawRectangle(brush, null, new Rect((TextColumn + a) * character, top, (b - a + 1) * character, height - 1));
        }

        // In characters from the first byte of the row: three for each byte, and one more after the eighth.
        private static int HexPosition(int index) => index * 3 + (index >= PerRow / 2 ? 1 : 0);
    }
}
