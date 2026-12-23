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
    /// Readers of the contents of universal types (X.690 8.2 to 8.26).
    /// </summary>
    /// <remarks>
    /// Readers don't check the tag of the node, so they work on implicitly tagged values too
    /// (e.g. an INTEGER tagged [0] IMPLICIT). Invalid contents throw Asn1ParseException.
    /// </remarks>
    public partial class Node
    {
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly Encoding StrictUtf16BE = new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true);
        private static readonly Encoding StrictUtf32BE = new UTF32Encoding(bigEndian: true, byteOrderMark: false, throwOnInvalidCharacters: true);

        /// <summary>
        /// Throws DecoderFallbackException if the octets are not UTF-8.
        /// </summary>
        internal static void CheckUtf8(byte[] octets) => StrictUtf8.GetCharCount(octets);

        /// <summary>
        /// Reads a BOOLEAN (8.2): any non-zero octet is true.
        /// </summary>
        public bool ReadBoolean()
        {
            var c = PrimitiveContents("BOOLEAN");
            if (c.Length != 1)
            {
                throw Error($"BOOLEAN must have 1 content octet, found {c.Length}");
            }
            return c[0] != 0;
        }

        /// <summary>
        /// Reads an INTEGER (8.3), of any size.
        /// </summary>
        public BigInteger ReadInteger()
        {
            var c = PrimitiveContents("INTEGER");
            if (c.Length == 0)
            {
                throw Error("INTEGER must have at least 1 content octet");
            }

            // Contents are big-endian two's complement; BigInteger wants little-endian.
            var littleEndian = new byte[c.Length];
            for (int i = 0; i < c.Length; i++)
            {
                littleEndian[i] = c[c.Length - 1 - i];
            }
            return new BigInteger(littleEndian);
        }

        /// <summary>
        /// Reads an INTEGER (8.3) that must fit an Int32.
        /// </summary>
        public int ReadInt32()
        {
            long value = ReadInt64();
            if (value < int.MinValue || value > int.MaxValue)
            {
                throw Error($"INTEGER {value} doesn't fit an Int32");
            }
            return (int)value;
        }

        /// <summary>
        /// Reads an INTEGER (8.3) that must fit an Int64.
        /// </summary>
        public long ReadInt64()
        {
            var c = PrimitiveContents("INTEGER");
            if (c.Length == 0)
            {
                throw Error("INTEGER must have at least 1 content octet");
            }

            // Skip redundant sign octets (allowed in BER), so the size check doesn't depend on them.
            int start = 0;
            while (start < c.Length - 1 &&
                   ((c[start] == 0x00 && (c[start + 1] & 0x80) == 0) ||
                    (c[start] == 0xFF && (c[start + 1] & 0x80) != 0)))
            {
                start++;
            }

            // Checked before building the value: a huge INTEGER is never converted nor formatted.
            if (c.Length - start > 8)
            {
                throw Error($"INTEGER of {c.Length - start} octets doesn't fit an Int64");
            }

            long value = (c[start] & 0x80) != 0 ? -1 : 0;
            for (int i = start; i < c.Length; i++)
            {
                value = (value << 8) | c[i];
            }
            return value;
        }

        /// <summary>
        /// Reads an ENUMERATED (8.4), encoded as an INTEGER.
        /// </summary>
        public int ReadEnumerated() => ReadInt32();

        /// <summary>
        /// Reads a NULL (8.8): contents must be empty.
        /// </summary>
        public void ReadNull()
        {
            var c = PrimitiveContents("NULL");
            if (c.Length != 0)
            {
                throw Error($"NULL must have no contents, found {c.Length} octets");
            }
        }

        /// <summary>
        /// Reads a BIT STRING (8.6), primitive or constructed (BER segments).
        /// </summary>
        public BitString ReadBitString()
        {
            if (!IsConstructed)
            {
                return BitStringSegment(PrimitiveContents("BIT STRING"), this);
            }

            // 8.6.4: constructed form, segments of primitive BIT STRINGs; only the last one may have unused bits.
            var segments = PrimitiveSegments(UniversalTypes.BitString, null);
            var bytes = new List<byte>();
            int unusedBits = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                var segment = BitStringSegment(segments[i].Contents ?? [], segments[i]);
                if (segment.UnusedBits != 0 && i != segments.Count - 1)
                {
                    throw segments[i].Error("only the last segment of a constructed BIT STRING can have unused bits");
                }
                bytes.AddRange(segment.Bytes);
                unusedBits = segment.UnusedBits;
            }
            return new BitString([.. bytes], unusedBits);
        }

        private static BitString BitStringSegment(byte[] c, Node node)
        {
            if (c.Length == 0)
            {
                throw node.Error("BIT STRING must have at least the unused bits octet");
            }
            int unusedBits = c[0];
            if (unusedBits > 7 || (c.Length == 1 && unusedBits != 0))
            {
                throw node.Error($"invalid BIT STRING unused bits: {unusedBits}");
            }
            var bytes = new byte[c.Length - 1];
            Array.Copy(c, 1, bytes, 0, bytes.Length);
            return new BitString(bytes, unusedBits);
        }

        /// <summary>
        /// Reads an OCTET STRING (8.7), primitive or constructed (BER segments, concatenated).
        /// </summary>
        public byte[] ReadOctetString() => SegmentedContents(EffectiveUniversalType);

        /// <summary>
        /// Reads an OBJECT IDENTIFIER (8.19), in dotted notation (e.g. "1.2.840.113549").
        /// </summary>
        public string ReadObjectIdentifier() => ReadOid(relative: false);

        /// <summary>
        /// Reads a RELATIVE-OID (8.20), in dotted notation (e.g. "8571.3.2").
        /// </summary>
        public string ReadRelativeObjectIdentifier() => ReadOid(relative: true);

        /// <summary>
        /// Maximum length of one OBJECT IDENTIFIER subidentifier (64 octets = 448 bits;
        /// a 128-bit UUID arc takes 19). Longer ones throw, so a crafted value can't cost quadratic time.
        /// </summary>
        public static readonly int MaxOidSubidentifierOctets = 64;

        private string ReadOid(bool relative)
        {
            string typeName = relative ? "RELATIVE-OID" : "OBJECT IDENTIFIER";
            var c = PrimitiveContents(typeName);
            if (c.Length == 0)
            {
                throw Error($"{typeName} must have at least 1 content octet");
            }

            var sb = new StringBuilder();
            int i = 0;
            bool first = true;
            while (i < c.Length)
            {
                // 8.19.2: subidentifier, base 128, bit 8 set on all but the last octet, no leading 0x80.
                if (c[i] == 0x80)
                {
                    throw Error($"{typeName} subidentifier with a leading 0x80 octet");
                }

                // Find the end of the subidentifier first, so its size is checked before decoding it.
                int start = i;
                while (i < c.Length && (c[i] & 0x80) != 0)
                {
                    i++;
                }
                if (i >= c.Length)
                {
                    throw Error($"{typeName} ends inside a subidentifier");
                }
                i++;
                int octets = i - start;
                if (octets > MaxOidSubidentifierOctets)
                {
                    throw Error($"{typeName} subidentifier of {octets} octets is too long (maximum {MaxOidSubidentifierOctets})");
                }

                // Up to 9 octets (63 bits) fit a ulong; longer ones (e.g. 128-bit UUID arcs) use BigInteger.
                BigInteger value;
                if (octets <= 9)
                {
                    ulong small = 0;
                    for (int j = start; j < i; j++) small = (small << 7) | (uint)(c[j] & 0x7F);
                    value = small;
                }
                else
                {
                    value = BigInteger.Zero;
                    for (int j = start; j < i; j++) value = (value << 7) | (c[j] & 0x7F);
                }

                if (first && !relative)
                {
                    // 8.19.4: the first subidentifier encodes the first two arcs.
                    if (value < 40)
                    {
                        sb.Append("0.").Append(value.ToString(CultureInfo.InvariantCulture));
                    }
                    else if (value < 80)
                    {
                        sb.Append("1.").Append((value - 40).ToString(CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append("2.").Append((value - 80).ToString(CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    if (!first) sb.Append('.');
                    sb.Append(value.ToString(CultureInfo.InvariantCulture));
                }
                first = false;
            }
            return sb.ToString();
        }

        /// <summary>
        /// Reads a character string, decoded according to the universal tag of this node.
        /// </summary>
        /// <exception cref="Asn1ParseException">The node is not of the universal class: use ReadString(UniversalTypes).</exception>
        public string ReadString()
        {
            if (Class != Classes.Universal)
            {
                throw Error($"{Tag} is not a universal string type: use ReadString(UniversalTypes)");
            }
            return ReadString((UniversalTypes)TagNumber);
        }

        /// <summary>
        /// Reads a character string, decoded as the given universal string type
        /// (useful for implicitly tagged strings).
        /// </summary>
        /// <remarks>
        /// One-octet types (IA5String, PrintableString, VisibleString, NumericString, T61String,
        /// VideotexString, GraphicString, GeneralString, ObjectDescriptor, UTCTime, GeneralizedTime)
        /// are decoded octet by octet as ISO 8859-1; this is exact for the ASCII-based types and an
        /// approximation for T61String/VideotexString.
        /// </remarks>
        public string ReadString(UniversalTypes stringType)
        {
            var c = SegmentedContents(stringType);
            try
            {
                switch (stringType)
                {
                    case UniversalTypes.Utf8String:
                        return StrictUtf8.GetString(c);

                    case UniversalTypes.BmpString:
                        if (c.Length % 2 != 0) throw Error("BMPString length must be a multiple of 2");
                        return StrictUtf16BE.GetString(c);

                    case UniversalTypes.UniversalString:
                        if (c.Length % 4 != 0) throw Error("UniversalString length must be a multiple of 4");
                        return StrictUtf32BE.GetString(c);

                    case UniversalTypes.NumericString:
                    case UniversalTypes.PrintableString:
                    case UniversalTypes.IA5String:
                    case UniversalTypes.VisibleString:
                    case UniversalTypes.T61String:
                    case UniversalTypes.VideotexString:
                    case UniversalTypes.GraphicString:
                    case UniversalTypes.GeneralString:
                    case UniversalTypes.ObjectDescriptor:
                    case UniversalTypes.UtcTime:
                    case UniversalTypes.GeneralizedTime:
                        var chars = new char[c.Length];
                        for (int i = 0; i < c.Length; i++) chars[i] = (char)c[i];
                        return new string(chars);

                    default:
                        throw Error($"{stringType} is not a character string type");
                }
            }
            catch (DecoderFallbackException ex)
            {
                throw new Asn1ParseException($"Invalid {stringType} contents (offset {Offset}).", ex);
            }
        }

        /// <summary>
        /// Reads a UTCTime (X.680 47): YYMMDDhhmm[ss] followed by Z or a ±hhmm offset.
        /// Years 50-99 are 1950-1999, 00-49 are 2000-2049 (RFC 5280 4.1.2.5.1).
        /// </summary>
        public DateTimeOffset ReadUtcTime()
        {
            string s = ReadString(UniversalTypes.UtcTime);
            var p = new TimeParser(s, this);
            int yy = p.Digits(2);
            int year = yy < 50 ? 2000 + yy : 1900 + yy;
            int month = p.Digits(2);
            int day = p.Digits(2);
            int hour = p.Digits(2);
            int minute = p.Digits(2);
            int second = p.HasDigit ? p.Digits(2) : 0;
            var offset = p.Zone(required: true);
            p.End();
            return p.Build(year, month, day, hour, minute, second, TimeSpan.Zero, offset);
        }

        /// <summary>
        /// Reads a GeneralizedTime (X.680 46): YYYYMMDDhh[mm[ss]][.fraction] optionally followed
        /// by Z or a ±hh[mm] offset. A fraction applies to the last unit present.
        /// </summary>
        /// <remarks>A value without Z or offset is local time of an unknown zone: it is returned with offset 0.</remarks>
        public DateTimeOffset ReadGeneralizedTime()
        {
            string s = ReadString(UniversalTypes.GeneralizedTime);
            var p = new TimeParser(s, this);
            int year = p.Digits(4);
            int month = p.Digits(2);
            int day = p.Digits(2);
            int hour = p.Digits(2);
            int minute = 0, second = 0;
            var unit = TimeSpan.FromHours(1);
            if (p.HasDigit)
            {
                minute = p.Digits(2);
                unit = TimeSpan.FromMinutes(1);
                if (p.HasDigit)
                {
                    second = p.Digits(2);
                    unit = TimeSpan.FromSeconds(1);
                }
            }
            var fraction = p.Fraction(unit);
            var offset = p.Zone(required: false);
            p.End();
            return p.Build(year, month, day, hour, minute, second, fraction, offset);
        }

        private sealed class TimeParser(string text, Node node)
        {
            private int pos;

            public bool HasDigit => pos < text.Length && text[pos] >= '0' && text[pos] <= '9';

            public int Digits(int count)
            {
                int value = 0;
                for (int i = 0; i < count; i++)
                {
                    if (!HasDigit) throw Invalid();
                    value = value * 10 + (text[pos++] - '0');
                }
                return value;
            }

            public TimeSpan Fraction(TimeSpan unit)
            {
                if (pos >= text.Length || (text[pos] != '.' && text[pos] != ',')) return TimeSpan.Zero;
                pos++;
                if (!HasDigit) throw Invalid();
                decimal fraction = 0, scale = 0.1m;
                while (HasDigit)
                {
                    fraction += (text[pos++] - '0') * scale;
                    scale /= 10;
                }
                return TimeSpan.FromTicks((long)(unit.Ticks * fraction));
            }

            public TimeSpan? Zone(bool required)
            {
                if (pos >= text.Length)
                {
                    if (required) throw Invalid();
                    return null;
                }
                char c = text[pos];
                if (c == 'Z')
                {
                    pos++;
                    return TimeSpan.Zero;
                }
                if (c != '+' && c != '-') throw Invalid();
                pos++;
                int hours = Digits(2);
                int minutes = HasDigit ? Digits(2) : 0;
                if (hours > 14 || minutes > 59) throw Invalid();
                var offset = new TimeSpan(hours, minutes, 0);
                return c == '-' ? offset.Negate() : offset;
            }

            public void End()
            {
                if (pos != text.Length) throw Invalid();
            }

            public DateTimeOffset Build(int year, int month, int day, int hour, int minute, int second, TimeSpan fraction, TimeSpan? offset)
            {
                try
                {
                    // hour 24 is not accepted (X.680 allows it only for the end of a day in some profiles).
                    return new DateTimeOffset(year, month, day, hour, minute, second, offset ?? TimeSpan.Zero) + fraction;
                }
                catch (ArgumentException ex)
                {
                    throw new Asn1ParseException($"Invalid time value {text.ForMessage()} (offset {node.Offset}).", ex);
                }
            }

            private Asn1ParseException Invalid() =>
                new($"Invalid time value {text.ForMessage()} (offset {node.Offset}).");
        }

        /// <summary>
        /// Contents of a type that must be primitive.
        /// </summary>
        private byte[] PrimitiveContents(string typeName)
        {
            if (IsConstructed)
            {
                throw Error($"{typeName} must use the primitive encoding");
            }
            return Contents ?? [];
        }

        /// <summary>
        /// Contents of a string type: primitive, or constructed with primitive segments (8.7.3, 8.23.6).
        /// </summary>
        /// <param name="stringType">The string type being read, if known: see PrimitiveSegments.</param>
        private byte[] SegmentedContents(UniversalTypes? stringType)
        {
            if (!IsConstructed)
            {
                return Contents ?? [];
            }
            var bytes = new List<byte>();
            foreach (var segment in PrimitiveSegments(UniversalTypes.OctetString, stringType))
            {
                bytes.AddRange(segment.Contents ?? []);
            }
            return [.. bytes];
        }

        /// <summary>
        /// Primitive segments of a constructed string, in order (segments can be nested in BER).
        /// </summary>
        /// <remarks>
        /// X.690 8.6.4, 8.7.3: the segments of a BIT STRING are BIT STRINGs, those of an OCTET STRING are
        /// OCTET STRINGs; character strings are encoded as OCTET STRINGs (8.23.6). Segments carrying the
        /// tag of the character string type itself are accepted too: some encoders write them, and so did
        /// this library up to version 2.0.3. Anything else is not a segment.
        /// </remarks>
        private List<Node> PrimitiveSegments(UniversalTypes segmentType, UniversalTypes? stringType)
        {
            var own = stringType is UniversalTypes s && s != UniversalTypes.BitString && Encoder.IsStringType(s)
                ? Tag.Universal(s)
                : Tag.Universal(segmentType);
            var ret = new List<Node>();
            foreach (var node in Nodes?.Descendants() ?? [])
            {
                if (node.Tag != Tag.Universal(segmentType) && node.Tag != own)
                {
                    throw node.Error($"{node.Tag} can't be a segment of a constructed {(stringType ?? segmentType).ToString()}");
                }
                if (!node.IsConstructed)
                {
                    ret.Add(node);
                }
            }
            return ret;
        }

        private Asn1ParseException Error(string message) =>
            new($"{char.ToUpperInvariant(message[0])}{message.Substring(1)} (offset {Offset}).");
    }
}
