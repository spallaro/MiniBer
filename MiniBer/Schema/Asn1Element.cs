/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;
using System.Text;

namespace MiniBer.Schema
{
    /// <summary>
    /// A value decoded with a schema: its type, its value, and the node it came from.
    /// </summary>
    /// <remarks>
    /// Value accessors (Boolean, Integer, Text, Bytes...) throw InvalidOperationException when the
    /// element is not of that kind. On a CHOICE element they read the chosen alternative, so
    /// element["notAfter"].Time works whether notAfter is a UTCTime or a GeneralizedTime.
    /// </remarks>
    public sealed class Asn1Element
    {
        internal Asn1Element(string name, Asn1Type type, Asn1Type? definition, Node? node)
        {
            Name = name;
            Type = type;
            Definition = definition;
            Node = node;
        }

        /// <summary>
        /// The component name, or the type name for the outermost element.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// The type as written at this position (it can be a reference, it has the tag).
        /// </summary>
        public Asn1Type Type { get; }

        /// <summary>
        /// The definition behind references, or null if it can't be resolved (import from a module not given).
        /// </summary>
        public Asn1Type? Definition { get; }

        /// <summary>
        /// The kind of Definition; OpenType if it can't be resolved.
        /// </summary>
        public Asn1TypeKind Kind => Definition?.Kind ?? Asn1TypeKind.OpenType;

        /// <summary>
        /// The node the element was decoded from (with its tags). For a DEFAULT value not in the data: null,
        /// or for a REAL, a SEQUENCE, a SET, a list or a CHOICE the node built from the value in the module.
        /// </summary>
        public Node? Node { get; }

        /// <summary>
        /// True if the component was absent and the element holds its DEFAULT value.
        /// </summary>
        public bool IsDefault { get; internal set; }

        /// <summary>
        /// The value: bool, BigInteger, string, byte[], BitString, DateTimeOffset, Node (ANY and open types),
        /// or null (NULL, constructed types, DEFAULT values that can't be represented).
        /// </summary>
        public object? Value { get; internal set; }

        /// <summary>
        /// INTEGER named number or ENUMERATED item of the value, if it has one.
        /// </summary>
        public string? NamedValue { get; internal set; }

        /// <summary>
        /// Names of the named bits set in a BIT STRING.
        /// </summary>
        public IReadOnlyList<string> NamedBits { get; internal set; } = [];

        /// <summary>
        /// Components of a SEQUENCE or SET that are present (or have a DEFAULT), in definition order.
        /// </summary>
        public IReadOnlyList<Asn1Element> Fields { get; internal set; } = [];

        /// <summary>
        /// Elements of a SEQUENCE OF or SET OF.
        /// </summary>
        public IReadOnlyList<Asn1Element> Items { get; internal set; } = [];

        /// <summary>
        /// The name of the chosen alternative of a CHOICE (null for an unknown extension alternative).
        /// </summary>
        public string? Choice { get; internal set; }

        /// <summary>
        /// The chosen alternative of a CHOICE.
        /// </summary>
        public Asn1Element? Chosen { get; internal set; }

        /// <summary>
        /// The value decoded with the type found for it, if any: for ANY DEFINED BY and open types, the
        /// type registered for the identifying component (the definedBy table) or the one the object
        /// set of the schema gives for it; for an OCTET STRING or BIT STRING with a contents constraint
        /// (CONTAINING), the value encoded in the string.
        /// </summary>
        public Asn1Element? DefinedValue { get; internal set; }

        // The type of the contents constraint, when it depends on another component of the SEQUENCE.
        internal Asn1Type? containedType;

        // The nesting level, in the data, of the node the value was read from (inside its explicit tags).
        internal int depth = 1;

        /// <summary>
        /// Components of an extensible SEQUENCE or SET that the schema doesn't know (later versions), as nodes.
        /// </summary>
        public IReadOnlyList<Node> UnknownExtensions { get; internal set; } = [];

        /// <summary>
        /// The field with the given name, or null if absent (SEQUENCE, SET; on a CHOICE, of the chosen alternative).
        /// </summary>
        public Asn1Element? this[string name]
        {
            get
            {
                var target = Kind == Asn1TypeKind.Choice ? Chosen : this;
                return target?.Fields.FirstOrDefault(f => f.Name == name);
            }
        }

        /// <summary>
        /// The value for the C# dynamic keyword: components are read as members (order.customer,
        /// order.items[0].quantity) and give plain values.
        /// </summary>
        /// <remarks>
        /// <para>
        /// SEQUENCE, SET and CHOICE give an Asn1Dynamic; SEQUENCE OF and SET OF a List of values; INTEGER
        /// an int, a long or a BigInteger (the smallest that fits); ENUMERATED the name of the item;
        /// REAL a double; BOOLEAN a bool; character strings and OBJECT IDENTIFIER a string; OCTET STRING a byte[];
        /// BIT STRING a BitString, or the names of the bits set if it has named bits; UTCTime and
        /// GeneralizedTime a DateTimeOffset; NULL Asn1Null.Value; ANY and open types a Node, or their
        /// value if a definedBy table decoded them.
        /// </para>
        /// <para>
        /// Optional: an alternative to the indexers and to generated classes, not usable in
        /// applications published with Native AOT.
        /// </para>
        /// </remarks>
#if NET7_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.RequiresDynamicCode(Asn1Dynamic.NotForAot)]
#endif
#if NET5_0_OR_GREATER
        [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode(Asn1Dynamic.NotForTrimming)]
#endif
        public dynamic? AsDynamic() => Asn1Dynamic.ValueOf(this);

        /// <summary>
        /// The element at a path of field names separated by dots, e.g. "tbsCertificate.validity.notAfter".
        /// A CHOICE in the path can be crossed by naming its alternative or not. Null if any part is absent.
        /// </summary>
        public Asn1Element? Get(string path)
        {
            Ensure.NotNull(path, nameof(path));
            Asn1Element? current = this;
            foreach (var part in path.Split('.'))
            {
                if (current == null) return null;
                if (current.Kind == Asn1TypeKind.Choice && current.Choice == part)
                {
                    current = current.Chosen;
                    continue;
                }
                current = current[part];
            }
            return current;
        }

        public bool Boolean => As<bool>(Asn1TypeKind.Boolean);

        /// <summary>
        /// The characters an INTEGER can have as JSON or XML, written or read: its digits, and the
        /// minus sign of a negative one.
        /// </summary>
        internal const int MaxIntegerDigits = 4096;

        // No number of more octets is that short (256^1701 > 10^4096).
        private const int MaxIntegerTextOctets = 1702;

        /// <summary>
        /// The INTEGER or ENUMERATED as decimal digits, for JSON and XML. Writing the digits of a number
        /// takes a time that grows with the square of its length: a number that the readers would not
        /// take back is an error of the data, found before writing it.
        /// </summary>
        /// <exception cref="Asn1ParseException">The number takes more than 4096 characters.</exception>
        internal string IntegerText()
        {
            var value = Integer;
            if (value.ToByteArray().Length <= MaxIntegerTextOctets)
            {
                string text = value.ToString(CultureInfo.InvariantCulture);
                if (text.Length <= MaxIntegerDigits)
                {
                    return text;
                }
            }
            throw new Asn1ParseException($"{Name}: the integer is too long to be written as text (more than {MaxIntegerDigits} characters).");
        }

        public BigInteger Integer => Read().Value is BigInteger b
            ? b
            : throw NotA("INTEGER or ENUMERATED");

        public int Int32 => Integer is var value && value >= int.MinValue && value <= int.MaxValue
            ? (int)value
            : throw TooLarge("an Int32");

        public long Int64 => Integer is var value && value >= long.MinValue && value <= long.MaxValue
            ? (long)value
            : throw TooLarge("an Int64");

        /// <summary>
        /// The value came from the data, so this is an error of the data, like in Node.ReadInt32():
        /// Asn1ParseException, not OverflowException. The value is not written: it can be huge.
        /// </summary>
        private Asn1ParseException TooLarge(string what) =>
            new(Read().Node is Node node
                ? $"{Name}: the value doesn't fit {what} (offset {node.Offset})."
                : $"{Name}: the value doesn't fit {what}.");

        /// <summary>
        /// Character strings and times (as written).
        /// </summary>
        public string Text => Read().Value as string ?? Read().TimeText ?? throw NotA("character string");

        public byte[] Bytes => Read().Value as byte[] ?? throw NotA("OCTET STRING");

        /// <summary>
        /// The value of a REAL, as a double (see Node.ReadReal). Value stays the node of the REAL.
        /// </summary>
        public double Real => Read().Kind == Asn1TypeKind.Real && Read().Value is Node real
            ? real.ReadReal()
            : throw NotA("REAL");

        public BitString Bits => Read().Value as BitString ?? throw NotA("BIT STRING");

        public string ObjectIdentifier => Read().Kind is Asn1TypeKind.ObjectIdentifier or Asn1TypeKind.RelativeOid && Read().Value is string s
            ? s
            : throw NotA("OBJECT IDENTIFIER");

        /// <summary>
        /// The value of a UTCTime or GeneralizedTime; also of a DATE (at midnight) and of a DATE-TIME,
        /// which have no time zone and are given with offset 0.
        /// </summary>
        public DateTimeOffset Time => Read().Value is DateTimeOffset t
            ? t
            : Read().DateDigits(UniversalTypes.Date, 8, "yyyyMMdd") ??
              Read().DateDigits(UniversalTypes.DateTime, 14, "yyyyMMddHHmmss") ??
              throw NotA("UTCTime, GeneralizedTime, DATE or DATE-TIME");

        /// <summary>
        /// The value of a TIME-OF-DAY, as the time elapsed since midnight.
        /// </summary>
        public TimeSpan TimeOfDay => Read().DateDigits(UniversalTypes.TimeOfDay, 6, "HHmmss") is DateTimeOffset time
            ? time.TimeOfDay
            : throw NotA("TIME-OF-DAY");

        /// <summary>
        /// DATE, TIME-OF-DAY and DATE-TIME are kept as text in Value. Their digits are read with or
        /// without the separators of the value notation ("1985-11-06" or "19851106"): encoders differ.
        /// </summary>
        private DateTimeOffset? DateDigits(UniversalTypes type, int digits, string format)
        {
            if (Kind != Asn1TypeKind.Time || Definition?.UniversalType != type || Value is not string text)
            {
                return null;
            }
            var compact = text.Replace("-", "").Replace(":", "").Replace("T", "");
            if (compact.Length != digits ||
                !DateTime.TryParseExact(compact, format, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value))
            {
                // The text came from the data.
                throw new Asn1ParseException(Node is Node node
                    ? $"{Name}: invalid {Definition} value {text.ForMessage()} (offset {node.Offset})."
                    : $"{Name}: invalid {Definition} value {text.ForMessage()}.");
            }
            return new DateTimeOffset(value, TimeSpan.Zero);
        }

        internal string? TimeText { get; set; }

        private Asn1Element Read() => Kind == Asn1TypeKind.Choice && Chosen != null ? Chosen.Read() : this;

        private T As<T>(Asn1TypeKind kind) =>
            Read().Value is T value && Read().Kind == kind ? value : throw NotA(kind.ToString().ToUpperInvariant());

        private InvalidOperationException NotA(string what) =>
            new($"{Name} is {Describe()}, not {what}.");

        private string Describe() => Read().Definition?.ToString() ?? "of an unknown type";

        /// <summary>
        /// The value in ASN.1-like notation (for debugging).
        /// </summary>
        public override string ToString()
        {
            var sb = new StringBuilder();
            Write(sb, 0);
            return sb.ToString();
        }

        private void Write(StringBuilder sb, int indent)
        {
            switch (Kind)
            {
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                    sb.Append('{');
                    for (int i = 0; i < Fields.Count; i++)
                    {
                        sb.Append(i == 0 ? "\n" : ",\n").Append(' ', (indent + 1) * 2).Append(Fields[i].Name).Append(' ');
                        Fields[i].Write(sb, indent + 1);
                    }
                    sb.Append('\n').Append(' ', indent * 2).Append('}');
                    break;
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                    sb.Append('{');
                    for (int i = 0; i < Items.Count; i++)
                    {
                        sb.Append(i == 0 ? " " : ", ");
                        Items[i].Write(sb, indent);
                    }
                    sb.Append(" }");
                    break;
                case Asn1TypeKind.Choice:
                    sb.Append(Choice ?? "?").Append(" : ");
                    if (Chosen != null) Chosen.Write(sb, indent);
                    break;
                default:
                    sb.Append(Value switch
                    {
                        null when Kind == Asn1TypeKind.Null => "NULL",
                        null => IsDefault ? "(default)" : "-",
                        bool b => b ? "TRUE" : "FALSE",
                        // Writing a number in decimal takes time quadratic in its size, and the size
                        // comes from the data: beyond 64 octets, only the size is written.
                        BigInteger n when n.ToByteArray().Length > 64 => $"<INTEGER, {n.ToByteArray().Length} bytes>",
                        BigInteger n => NamedValue != null ? $"{NamedValue}({n})" : n.ToString(CultureInfo.InvariantCulture),
                        string s when Kind is Asn1TypeKind.ObjectIdentifier or Asn1TypeKind.RelativeOid => s,
                        string s => $"\"{s}\"",
                        byte[] bytes => $"'{HexOf(bytes)}'H",
                        BitString bits => $"'{bits}'B",
                        DateTimeOffset => $"\"{TimeText}\"",
                        Node node => $"<{node.Tag}, {node.Length} bytes>",
                        _ => Value.ToString(),
                    });
                    if (DefinedValue != null)
                    {
                        sb.Append(" -- ");
                        DefinedValue.Write(sb, indent);
                    }
                    break;
            }
        }

        // The bytes in hexadecimal, two digits each, with nothing between them.
        private static string HexOf(byte[] bytes) =>
#if NET6_0_OR_GREATER
            Convert.ToHexString(bytes);
#else
            BitConverter.ToString(bytes).Replace("-", "");
#endif
    }

    /// <summary>
    /// A SEQUENCE or SET value for Asn1Schema.Encode: field names and values, plus components of
    /// later versions (kept from decoding) to be written after the known ones.
    /// </summary>
    public sealed class Asn1Fields : Dictionary<string, object?>
    {
        public Asn1Fields() : base(StringComparer.Ordinal) { }

        /// <summary>
        /// Components unknown to the schema, encoded as they are after the known components.
        /// </summary>
        public List<Node> UnknownExtensions { get; } = [];

        internal static Asn1Fields From(Asn1Element element)
        {
            var fields = new Asn1Fields();
            foreach (var f in element.Fields.Where(f => !f.IsDefault))
            {
                fields[f.Name] = f;
            }
            fields.UnknownExtensions.AddRange(element.UnknownExtensions);
            return fields;
        }
    }

    /// <summary>
    /// The value of NULL, for Asn1Schema.Encode and generated classes.
    /// </summary>
    public readonly struct Asn1Null : IEquatable<Asn1Null>
    {
        public static readonly Asn1Null Value = default;

        public bool Equals(Asn1Null other) => true;

        /// <summary>Always true: NULL has one value.</summary>
        public static bool operator ==(Asn1Null left, Asn1Null right) => left.Equals(right);

        /// <summary>Always false: NULL has one value.</summary>
        public static bool operator !=(Asn1Null left, Asn1Null right) => !left.Equals(right);

        public override bool Equals(object? obj) => obj is Asn1Null;

        public override int GetHashCode() => 0;

        public override string ToString() => "NULL";
    }

    /// <summary>
    /// A CHOICE value for Asn1Schema.Encode: the name of the alternative and its value.
    /// </summary>
    public sealed class Asn1Choice(string alternative, object? value)
    {
        public string Alternative { get; } = alternative ?? throw new ArgumentNullException(nameof(alternative));
        public object? Value { get; } = value;
    }
}
