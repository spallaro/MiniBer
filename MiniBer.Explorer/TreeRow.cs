/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MiniBer.Explorer
{
    /// <summary>
    /// Where the columns of the structure are: their widths, from the left edge of the tree.
    /// </summary>
    /// <param name="Name">The width of the column of the names, with the lines that indent them.</param>
    /// <param name="Type">The width of the column of the types.</param>
    /// <param name="Offset">The width of the column of the offsets.</param>
    /// <param name="Length">The width of the column of the lengths.</param>
    /// <param name="Total">The width of all the columns: what is left is of the values.</param>
    public sealed record TreeColumns(double Name, double Type, double Offset, double Length, double Total);

    /// <summary>
    /// A row of the structure, in columns that are in the same place whatever the depth of the row.
    /// A tree indents its rows: this panel finds how far it is from the left edge of the tree, and
    /// gives its first child, the name, what is left of the first column. Its children are, in order:
    /// name, type, offset, length, value.
    /// </summary>
    public sealed class TreeRow : Panel
    {
        // Empty space at the right of a column.
        private const double Gap = 12;

        /// <summary>The columns, set on the tree and read by its rows.</summary>
        public static readonly DependencyProperty ColumnsProperty = DependencyProperty.RegisterAttached(
            "Columns", typeof(TreeColumns), typeof(TreeRow),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

        private TreeView? tree;

        // How far the row is from the left edge of the tree: what its columns were laid out with.
        private double indent;

        public TreeRow()
        {
            Loaded += (_, _) => LayoutUpdated += OnLayoutUpdated;
            Unloaded += (_, _) => LayoutUpdated -= OnLayoutUpdated;
        }

        public static TreeColumns? GetColumns(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (TreeColumns?)element.GetValue(ColumnsProperty);
        }

        public static void SetColumns(DependencyObject element, TreeColumns? value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(ColumnsProperty, value);
        }

        // Where the row is can be known only after the tree has placed it: if it is not where the
        // columns were laid out for, they are laid out again.
        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            double now = Indent();
            if (Math.Abs(now - indent) > 0.5)
            {
                indent = now;
                InvalidateMeasure();
            }
        }

        private double Indent()
        {
            if (tree == null)
            {
                DependencyObject? parent = this;
                while (parent != null && parent is not TreeView)
                {
                    parent = VisualTreeHelper.GetParent(parent);
                }
                tree = parent as TreeView;
            }
            return tree != null && tree.IsAncestorOf(this) ? TranslatePoint(new Point(0, 0), tree).X : 0;
        }

        // Where each child begins, from the left edge of the row, and how wide it is.
        private (double Start, double Width)[] Cells()
        {
            var columns = GetColumns(this) ?? new TreeColumns(260, 200, 70, 70, 800);
            double type = columns.Name;
            double offset = type + columns.Type;
            double length = offset + columns.Offset;
            double value = length + columns.Length;
            return
            [
                (0, columns.Name - indent - Gap),
                (type - indent, columns.Type - Gap),
                (offset - indent, columns.Offset - Gap),
                (length - indent, columns.Length - Gap),
                (value - indent, columns.Total - value),
            ];
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var cells = Cells();
            double height = 0, width = 0;
            for (int i = 0; i < InternalChildren.Count && i < cells.Length; i++)
            {
                var child = InternalChildren[i];
                child.Measure(new Size(Math.Max(0, cells[i].Width), double.PositiveInfinity));
                height = Math.Max(height, child.DesiredSize.Height);
                width = Math.Max(width, cells[i].Start + Math.Max(0, cells[i].Width));
            }
            return new Size(Math.Max(0, width), height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var cells = Cells();
            for (int i = 0; i < InternalChildren.Count && i < cells.Length; i++)
            {
                InternalChildren[i].Arrange(new Rect(Math.Max(0, cells[i].Start), 0, Math.Max(0, cells[i].Width), finalSize.Height));
            }
            return finalSize;
        }
    }
}
