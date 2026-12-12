/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.ComponentModel;

namespace MiniBer.Explorer
{
    /// <summary>
    /// A row of the structure: a value of the data, with where its bytes are.
    /// </summary>
    public sealed class TreeItem : INotifyPropertyChanged
    {
        private bool isExpanded = true;
        private bool isSelected;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string Name { get; init; } = "";

        public string TypeText { get; internal set; } = "";

        /// <summary>The value, shortened to fit a row.</summary>
        public string ValueText { get; init; } = "";

        /// <summary>Offset of the first identifier octet in the data; -1 if the value is not in the data.</summary>
        public int Offset { get; init; } = -1;

        /// <summary>Identifier and length octets.</summary>
        public int HeaderLength { get; init; }

        /// <summary>Contents octets.</summary>
        public int Length { get; init; }

        /// <summary>The offset as its column shows it: empty if the value is not in the data.</summary>
        public string OffsetText => Offset < 0 ? "" : Offset.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The number of contents octets as its column shows it: empty if the value is not in the data.</summary>
        public string LengthText => Offset < 0 ? "" : Length.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Whether the value is primitive: its contents are bytes, not other values.</summary>
        public bool IsPrimitive { get; init; }

        /// <summary>Whether the value is a BIT STRING: its contents begin with the number of unused bits.</summary>
        public bool IsBitString { get; init; }

        /// <summary>Whether the rows inside this one are nodes read in its contents, as asked.</summary>
        public bool ContentsRead { get; internal set; }

        /// <summary>
        /// Whether reading the contents as nodes can be asked: a primitive value of the data, with
        /// contents, that shows nothing inside it. It does not say that the contents are nodes.
        /// </summary>
        public bool CanReadContents => IsPrimitive && Offset >= 0 && Length > 0 && Children.Count == 0;

        public List<TreeItem> Children { get; } = [];

        /// <summary>What is shown of the value when its row is selected.</summary>
        public List<KeyValuePair<string, string>> Details { get; } = [];

        /// <summary>Whether the rows inside this one are shown. The window follows it.</summary>
        public bool IsExpanded
        {
            get => isExpanded;
            set
            {
                if (isExpanded == value) return;
                isExpanded = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }

        /// <summary>Whether this is the row whose value is shown. The window follows it.</summary>
        public bool IsSelected
        {
            get => isSelected;
            set
            {
                if (isSelected == value) return;
                isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    /// <summary>
    /// The answer of a check on the data: the encoding rules, the type, the constraints.
    /// </summary>
    public sealed class Check(bool passed, string text)
    {
        public bool Passed { get; } = passed;

        public string Text { get; } = text;

        public string Mark => Passed ? "OK" : "Failed";
    }

    /// <summary>
    /// What is shown of the data, decoded with a type or without.
    /// </summary>
    public sealed class DecodeResult
    {
        public List<TreeItem> Roots { get; } = [];

        public List<Check> Checks { get; } = [];

        /// <summary>The value as JSON; null without a type.</summary>
        public string? Json { get; set; }

        /// <summary>The value as XML; null without a type.</summary>
        public string? Xml { get; set; }
    }
}
