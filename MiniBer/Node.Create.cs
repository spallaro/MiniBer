/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;
using System.Text;

namespace MiniBer
{
    /// <summary>
    /// Factory methods: build nodes with canonical (DER) contents, ready for Encoder.
    /// </summary>
    /// <remarks>
    /// A built node looks like a node decoded from DER: IdentifierOctets, LengthOctets, Length
    /// and Contents are set (for constructed nodes, Contents is the DER encoding of the inner
    /// nodes, computed when the node is created). Encoder always encodes constructed nodes from
    /// Nodes, so changing inner nodes later is fine; only Length and Contents of the parent
    /// would then be out of date.
    /// </remarks>
    public partial class Node
    {
        /// <summary>
        /// True for nodes built with SetOf(): DER and CER sort their components by encoding,
        /// instead of by tag (X.690 11.6 and 10.3).
        /// </summary>
        internal bool IsSetOf { get; private set; }

        /// <summary>
        /// For nodes built with Implicit(): the universal type of the original node, so the
        /// encoder can apply its rules (SET sorting, string segmentation) under the new tag.
        /// Null for decoded nodes, whose base type is unknown without a schema.
        /// </summary>
        internal UniversalTypes? ImplicitBaseType { get; private set; }

        /// <summary>
        /// The universal type whose encoding rules apply to this node: its own tag if universal,
        /// otherwise the type it was implicitly tagged from (if known).
        /// </summary>
        internal UniversalTypes? EffectiveUniversalType =>
            Class == Classes.Universal ? (UniversalTypes)TagNumber : ImplicitBaseType;

        // ---------------------------------------------------------------
        // Generic nodes.
        // ---------------------------------------------------------------

        /// <summary>
        /// A primitive node with the given tag and contents.
        /// </summary>
        public static Node Create(Tag tag, byte[] contents)
        {
            if (contents == null)
            {
                throw new ArgumentNullException(nameof(contents));
            }
            var node = new Node
            {
                Class = tag.Class,
                TagNumber = tag.Number,
                ContentType = ContentTypes.Primitive,
                IdentifierOctets = [.. TlvWriter.Identifier(tag.Class, tag.Number, constructed: false)],
                // A copy: the node must not change when the caller's array does.
                Contents = (byte[])contents.Clone(),
                Length = contents.Length,
                LengthOctets = [.. TlvWriter.Length(contents.Length)],
            };
            return node;
        }

        /// <summary>
        /// A constructed node with the given tag and inner nodes.
        /// </summary>
        public static Node Create(Tag tag, params Node[] nodes) =>
            Create(tag, (IEnumerable<Node>)nodes);

        /// <summary>
        /// A constructed node with the given tag and inner nodes.
        /// </summary>
        public static Node Create(Tag tag, IEnumerable<Node> nodes) =>
            CreateConstructed(tag, nodes, isSetOf: false);

        private static Node CreateConstructed(Tag tag, IEnumerable<Node> nodes, bool isSetOf)
        {
            if (nodes == null)
            {
                throw new ArgumentNullException(nameof(nodes));
            }
            var children = new Nodes(nodes);
            if (children.Any(n => n == null))
            {
                throw new ArgumentException("Inner nodes can't be null.", nameof(nodes));
            }
            var node = new Node
            {
                Class = tag.Class,
                TagNumber = tag.Number,
                ContentType = ContentTypes.Constructed,
                IdentifierOctets = [.. TlvWriter.Identifier(tag.Class, tag.Number, constructed: true)],
                Nodes = children,
                IsSetOf = isSetOf,
            };
            // Snapshot of the DER contents (SET components already sorted).
            var contents = Encoder.ConstructedContents(node, EncodingRules.Der, depth: 1);
            node.Contents = contents;
            node.Length = contents.Length;
            node.LengthOctets = [.. TlvWriter.Length(contents.Length)];
            return node;
        }

        /// <summary>
        /// SEQUENCE (and SEQUENCE OF) of the given nodes, in the given order.
        /// </summary>
        public static Node Sequence(params Node[] nodes) => Create(Tag.Sequence, nodes);

        /// <summary>
        /// SEQUENCE (and SEQUENCE OF) of the given nodes, in the given order.
        /// </summary>
        public static Node Sequence(IEnumerable<Node> nodes) => Create(Tag.Sequence, nodes);

        /// <summary>
        /// SET of the given nodes: DER and CER encode them in tag order.
        /// </summary>
        public static Node Set(params Node[] nodes) => Create(Tag.Set, nodes);

        /// <summary>
        /// SET of the given nodes: DER and CER encode them in tag order.
        /// </summary>
        public static Node Set(IEnumerable<Node> nodes) => Create(Tag.Set, nodes);

        /// <summary>
        /// SET OF the given nodes: DER and CER encode them in the order of their encodings.
        /// </summary>
        public static Node SetOf(params Node[] nodes) => SetOf((IEnumerable<Node>)nodes);

        /// <summary>
        /// SET OF the given nodes: DER and CER encode them in the order of their encodings.
        /// </summary>
        public static Node SetOf(IEnumerable<Node> nodes) =>
            CreateConstructed(Tag.Set, nodes, isSetOf: true);

        // ---------------------------------------------------------------
        // Tagging.
        // ---------------------------------------------------------------

        /// <summary>
        /// A copy of this node with its tag replaced ([n] IMPLICIT): same contents, same form.
        /// </summary>
        /// <remarks>The copy shares Contents and Nodes with this node.</remarks>
        public Node Implicit(Tag tag) => new()
        {
            Class = tag.Class,
            TagNumber = tag.Number,
            ContentType = ContentType,
            IdentifierOctets = [.. TlvWriter.Identifier(tag.Class, tag.Number, IsConstructed)],
            Nodes = Nodes,
            Contents = Contents,
            Length = Length,
            LengthOctets = LengthOctets == null ? null : [.. LengthOctets],
            IndefiniteLength = IndefiniteLength,
            IsSetOf = IsSetOf,
            ImplicitBaseType = EffectiveUniversalType,
        };

        /// <summary>
        /// A constructed node with the given tag, wrapping this node ([n] EXPLICIT).
        /// </summary>
        public Node Explicit(Tag tag) => Create(tag, this);

        // ---------------------------------------------------------------
        // Copies with something changed: nodes themselves don't change.
        // ---------------------------------------------------------------

        /// <summary>
        /// A primitive node with the same tag and the given contents.
        /// </summary>
        public Node WithContents(byte[] contents)
        {
            var node = Create(Tag, contents);
            node.ImplicitBaseType = ImplicitBaseType;
            return node;
        }

        /// <summary>
        /// A constructed node with the same tag and the given inner nodes: the way to replace, add or
        /// remove a node inside a tree. Length and contents are those of the new inner nodes.
        /// </summary>
        public Node WithNodes(IEnumerable<Node> nodes)
        {
            var node = CreateConstructed(Tag, nodes, IsSetOf);
            node.ImplicitBaseType = ImplicitBaseType;
            return node;
        }

        /// <summary>
        /// A constructed node with the same tag and the given inner nodes.
        /// </summary>
        public Node WithNodes(params Node[] nodes) => WithNodes((IEnumerable<Node>)nodes);

        // ---------------------------------------------------------------
        // Universal types.
        // ---------------------------------------------------------------

        /// <summary>
        /// BOOLEAN: TRUE is 0xFF, FALSE is 0x00 (X.690 11.1).
        /// </summary>
        public static Node Boolean(bool value) => Create(Tag.Boolean, [value ? (byte)0xFF : (byte)0x00]);

        /// <summary>
        /// INTEGER, in the minimum number of octets (X.690 8.3).
        /// </summary>
        public static Node Integer(long value) => Integer(new BigInteger(value));

        /// <summary>
        /// INTEGER, in the minimum number of octets (X.690 8.3).
        /// </summary>
        public static Node Integer(BigInteger value) => Create(Tag.Integer, IntegerContents(value));

        /// <summary>
        /// ENUMERATED (X.690 8.4).
        /// </summary>
        public static Node Enumerated(int value) => Create(Tag.Enumerated, IntegerContents(value));

        /// <summary>
        /// NULL.
        /// </summary>
        public static Node Null() => Create(Tag.Null, Array.Empty<byte>());

        /// <summary>
        /// BIT STRING. Unused bits are written as zeros (X.690 11.2.1).
        /// </summary>
        public static Node BitString(BitString value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }
            var contents = new byte[value.Bytes.Length + 1];
            contents[0] = (byte)value.UnusedBits;
            Array.Copy(value.Bytes, 0, contents, 1, value.Bytes.Length);
            if (value.UnusedBits > 0)
            {
                contents[contents.Length - 1] &= (byte)(0xFF << value.UnusedBits);
            }
            return Create(Tag.BitString, contents);
        }

        /// <summary>
        /// BIT STRING. Unused bits are written as zeros (X.690 11.2.1).
        /// </summary>
        public static Node BitString(byte[] bytes, int unusedBits = 0) =>
            BitString(new BitString(bytes, unusedBits));

        /// <summary>
        /// OCTET STRING.
        /// </summary>
        public static Node OctetString(byte[] value) =>
            Create(Tag.OctetString, value ?? throw new ArgumentNullException(nameof(value)));

        /// <summary>
        /// OBJECT IDENTIFIER, from dotted notation (e.g. "1.2.840.113549").
        /// </summary>
        /// <exception cref="ArgumentException">The value is not a valid object identifier.</exception>
        public static Node ObjectIdentifier(string value) => Create(Tag.ObjectIdentifier, OidContents(value, relative: false));

        /// <summary>
        /// RELATIVE-OID, from dotted notation (e.g. "8571.3.2").
        /// </summary>
        /// <exception cref="ArgumentException">The value is not a valid relative object identifier.</exception>
        public static Node RelativeObjectIdentifier(string value) =>
            Create(Tag.Universal(UniversalTypes.RelativeOid), OidContents(value, relative: true));

        /// <summary>
        /// UTF8String.
        /// </summary>
        public static Node Utf8String(string value) => String(UniversalTypes.Utf8String, value);

        /// <summary>
        /// PrintableString (A-Z a-z 0-9 space ' ( ) + , - . / : = ?).
        /// </summary>
        public static Node PrintableString(string value) => String(UniversalTypes.PrintableString, value);

        /// <summary>
        /// IA5String (ASCII).
        /// </summary>
        public static Node IA5String(string value) => String(UniversalTypes.IA5String, value);

        /// <summary>
        /// A character string of the given universal type.
        /// </summary>
        /// <exception cref="ArgumentException">The value has characters the type doesn't allow.</exception>
        /// <remarks>
        /// The one-octet types are written as ISO 8859-1, like ReadString() reads them; NumericString,
        /// PrintableString, IA5String and VisibleString are checked against their character sets.
        /// </remarks>
        public static Node String(UniversalTypes stringType, string value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }
            return Create(Tag.Universal(stringType), StringContents(stringType, value));
        }

        /// <summary>
        /// UTCTime, in the DER form YYMMDDhhmmssZ (converted to UTC). Years 1950 to 2049 only.
        /// </summary>
        public static Node UtcTime(DateTimeOffset value)
        {
            var utc = value.UtcDateTime;
            if (utc.Year < 1950 || utc.Year > 2049)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "UTCTime covers years 1950 to 2049: use GeneralizedTime.");
            }
            return String(UniversalTypes.UtcTime, utc.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture) + "Z");
        }

        /// <summary>
        /// GeneralizedTime, in the DER form YYYYMMDDhhmmss[.f]Z (converted to UTC, fraction
        /// without trailing zeros, X.690 11.7).
        /// </summary>
        public static Node GeneralizedTime(DateTimeOffset value)
        {
            var utc = value.UtcDateTime;
            var text = utc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            long fractionTicks = utc.Ticks % TimeSpan.TicksPerSecond;
            if (fractionTicks != 0)
            {
                text += "." + fractionTicks.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
            }
            return String(UniversalTypes.GeneralizedTime, text + "Z");
        }

        // ---------------------------------------------------------------
        // Contents.
        // ---------------------------------------------------------------

        internal static byte[] IntegerContents(BigInteger value)
        {
            // ToByteArray: little-endian two's complement, already minimal.
            var littleEndian = value.ToByteArray();
            Array.Reverse(littleEndian);
            return littleEndian;
        }

        private static byte[] OidContents(string value, bool relative)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }
            string typeName = relative ? "RELATIVE-OID" : "OBJECT IDENTIFIER";
            var parts = value.Split('.');
            var arcs = new BigInteger[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0 ||
                    parts[i].Any(ch => ch < '0' || ch > '9') ||
                    (parts[i].Length > 1 && parts[i][0] == '0'))
                {
                    throw new ArgumentException($"Invalid {typeName} \"{value}\".", nameof(value));
                }
                arcs[i] = BigInteger.Parse(parts[i], CultureInfo.InvariantCulture);
            }

            var subidentifiers = new List<BigInteger>();
            if (relative)
            {
                subidentifiers.AddRange(arcs);
            }
            else
            {
                // X.660: first arc 0, 1 or 2; under 0 and 1, the second arc is at most 39.
                if (arcs.Length < 2 || arcs[0] > 2 || (arcs[0] < 2 && arcs[1] > 39))
                {
                    throw new ArgumentException($"Invalid {typeName} \"{value}\".", nameof(value));
                }
                subidentifiers.Add(arcs[0] * 40 + arcs[1]);
                subidentifiers.AddRange(arcs.Skip(2));
            }

            var ret = new List<byte>();
            foreach (var sub in subidentifiers)
            {
                var groups = new List<byte>();
                var v = sub;
                do
                {
                    groups.Add((byte)(int)(v & 0x7F));
                    v >>= 7;
                } while (v > 0);
                if (groups.Count > MaxOidSubidentifierOctets)
                {
                    throw new ArgumentException($"{typeName} arc too large (maximum {MaxOidSubidentifierOctets} octets).", nameof(value));
                }
                for (int i = groups.Count - 1; i >= 0; i--)
                {
                    ret.Add((byte)(groups[i] | (i > 0 ? 0x80 : 0)));
                }
            }
            return [.. ret];
        }

        private static byte[] StringContents(UniversalTypes stringType, string value)
        {
            switch (stringType)
            {
                case UniversalTypes.Utf8String:
                    try
                    {
                        return StrictUtf8.GetBytes(value);
                    }
                    catch (EncoderFallbackException)
                    {
                        // The default encoder would write U+FFFD in its place, changing the text silently.
                        throw new ArgumentException("UTF8String can't hold an unpaired surrogate.", nameof(value));
                    }

                case UniversalTypes.BmpString:
                    // BMPString is UCS-2: no characters outside the Basic Multilingual Plane.
                    if (value.Any(char.IsSurrogate))
                    {
                        throw new ArgumentException("BMPString can't hold characters outside the Basic Multilingual Plane.", nameof(value));
                    }
                    return Encoding.BigEndianUnicode.GetBytes(value);

                case UniversalTypes.UniversalString:
                    return new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true).GetBytes(value);

                case UniversalTypes.NumericString:
                    return OneOctet(stringType, value, ch => (ch >= '0' && ch <= '9') || ch == ' ');

                case UniversalTypes.PrintableString:
                    return OneOctet(stringType, value, IsPrintable);

                case UniversalTypes.IA5String:
                    return OneOctet(stringType, value, ch => ch <= 0x7F);

                case UniversalTypes.VisibleString:
                case UniversalTypes.UtcTime:
                case UniversalTypes.GeneralizedTime:
                    return OneOctet(stringType, value, ch => ch >= 0x20 && ch <= 0x7E);

                case UniversalTypes.T61String:
                case UniversalTypes.VideotexString:
                case UniversalTypes.GraphicString:
                case UniversalTypes.GeneralString:
                case UniversalTypes.ObjectDescriptor:
                    return OneOctet(stringType, value, ch => ch <= 0xFF);

                default:
                    throw new ArgumentException($"{stringType} is not a character string type.", nameof(stringType));
            }
        }

        internal static bool IsPrintable(char ch) =>
            (ch >= 'A' && ch <= 'Z') ||
            (ch >= 'a' && ch <= 'z') ||
            (ch >= '0' && ch <= '9') ||
            " '()+,-./:=?".IndexOf(ch) >= 0;

        private static byte[] OneOctet(UniversalTypes stringType, string value, Func<char, bool> allowed)
        {
            var ret = new byte[value.Length];
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                if (!allowed(ch))
                {
                    throw new ArgumentException($"Character '{ch}' (U+{(int)ch:X4}) is not allowed in {stringType}.", nameof(value));
                }
                ret[i] = (byte)ch;
            }
            return ret;
        }
    }
}
