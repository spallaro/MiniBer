/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// Checks of the DER (X.690 10 and 11) and CER (X.690 9 and 11) restrictions, used by
    /// DecodeOptions.RequireDer and DecodeOptions.RequireCer.
    /// </summary>
    /// <remarks>
    /// The BER rules that the lenient decoder doesn't enforce (short form for small tag numbers,
    /// form of the universal types, BOOLEAN/INTEGER/NULL lengths) are checked here as well, since
    /// DER and CER data must first of all be valid BER.
    /// </remarks>
    internal static class StrictRules
    {
        private const int CerSegmentSize = 1000;

        /// <summary>
        /// The rules required by the options, or null for lenient decoding.
        /// </summary>
        internal static EncodingRules? FromOptions(DecodeOptions options)
        {
            bool der = options.HasFlag(DecodeOptions.RequireDer);
            bool cer = options.HasFlag(DecodeOptions.RequireCer);
            if (der && cer)
            {
                throw new ArgumentException("RequireDer and RequireCer can't be used together.", nameof(options));
            }
            return der ? EncodingRules.Der : cer ? EncodingRules.Cer : null;
        }

        /// <summary>
        /// Identifier and length octets.
        /// </summary>
        internal static void CheckHeader(Node node, EncodingRules rules)
        {
            if (node.IdentifierCount > 1)
            {
                if (node.TagNumber < 0b00011111)
                {
                    Fail(node, rules, "tag numbers below 31 must use a single identifier octet (8.1.2.2)");
                }
                if (node.IdentifierOctetAt(1) == 0x80)
                {
                    Fail(node, rules, "the tag number has a leading 0x80 octet (8.1.2.4.2 c)");
                }
            }

            if (node.IndefiniteLength)
            {
                if (rules == EncodingRules.Der)
                {
                    Fail(node, rules, "lengths must use the definite form (10.1)");
                }
                return;
            }

            if (rules == EncodingRules.Cer && node.IsConstructed)
            {
                Fail(node, rules, "constructed encodings must use the indefinite length form (9.1)");
            }

            if (node.LengthOctetCount > 1 &&
                (node.Length < 0x80 || node.LengthOctetAt(1) == 0))
            {
                Fail(node, rules, $"the length must use the minimum number of octets ({(rules == EncodingRules.Der ? "10.1" : "9.1")})");
            }
        }

        /// <summary>
        /// Contents of a complete node (its inner nodes already checked).
        /// </summary>
        /// <param name="node">The node.</param>
        /// <param name="rules">DER or CER.</param>
        /// <param name="data">The decoded buffer.</param>
        /// <param name="baseOffset">Offset of data[0] on the original data.</param>
        internal static void CheckContents(Node node, EncodingRules rules, byte[] data, int baseOffset)
        {
            if (node.Class != Classes.Universal)
            {
                // Without the schema, the type of a tagged node is unknown.
                return;
            }

            var type = (UniversalTypes)node.TagNumber;
            switch (type)
            {
                case UniversalTypes.Boolean:
                    Primitive(node, rules, "8.2.1");
                    if (node.Length != 1)
                    {
                        Fail(node, rules, "BOOLEAN must have one contents octet (8.2.1)");
                    }
                    byte b = node.Contents![0];
                    if (b != 0x00 && b != 0xFF)
                    {
                        Fail(node, rules, $"BOOLEAN TRUE must be 0xFF, found 0x{b:X2} (11.1)");
                    }
                    break;

                case UniversalTypes.Integer:
                case UniversalTypes.Enumerated:
                    Primitive(node, rules, "8.3.1");
                    CheckInteger(node, rules);
                    break;

                case UniversalTypes.Null:
                    Primitive(node, rules, "8.8.1");
                    if (node.Length != 0)
                    {
                        Fail(node, rules, "NULL must have no contents (8.8.2)");
                    }
                    break;

                case UniversalTypes.ObjectIdentifier:
                    Primitive(node, rules, "8.19.1");
                    node.ReadObjectIdentifier(); // no empty, truncated or 0x80-padded subidentifiers (8.19.2)
                    break;

                case UniversalTypes.RelativeOid:
                    Primitive(node, rules, "8.20.1");
                    node.ReadRelativeObjectIdentifier();
                    break;

                case UniversalTypes.Real:
                    Primitive(node, rules, "8.5.1");
                    CheckReal(node, rules);
                    break;

                case UniversalTypes.EndOfContents:
                    // The reader consumes the end-of-contents of indefinite lengths: any other is out of place.
                    Fail(node, rules, "end-of-contents octets out of an indefinite-length encoding (8.1.5)");
                    break;

                case UniversalTypes.Sequence:
                    Constructed(node, rules, "8.9.1");
                    break;

                case UniversalTypes.Set:
                    Constructed(node, rules, "8.11.1");
                    CheckSetOrder(node, rules, data, baseOffset);
                    break;

                case UniversalTypes.UtcTime:
                    CheckString(node, rules, type);
                    CheckUtcTime(node, rules);
                    break;

                case UniversalTypes.GeneralizedTime:
                    CheckString(node, rules, type);
                    CheckGeneralizedTime(node, rules);
                    break;

                case UniversalTypes.External:
                    Constructed(node, rules, "8.18.1");
                    break;

                case UniversalTypes.EmbeddedPdv:
                    Constructed(node, rules, "8.17.1");
                    break;

                case UniversalTypes.CharacterString:
                    Constructed(node, rules, "8.24.1");
                    break;

                case UniversalTypes.Time:
                case UniversalTypes.Date:
                case UniversalTypes.TimeOfDay:
                case UniversalTypes.DateTime:
                case UniversalTypes.Duration:
                    Primitive(node, rules, "8.26");
                    CheckTimeText(node, rules, type, node.Contents!);
                    break;

                case UniversalTypes.OidIri:
                case UniversalTypes.RelativeOidIri:
                    Primitive(node, rules, type == UniversalTypes.OidIri ? "8.21.1" : "8.22.1");
                    CheckIri(node, rules, type);
                    break;

                default:
                    if (Encoder.IsStringType(type))
                    {
                        CheckString(node, rules, type);
                        CheckCharacters(node, rules, type);
                    }
                    else
                    {
                        Fail(node, rules, $"universal tag number {node.TagNumber} is not assigned (X.680, table 1)");
                    }
                    break;
            }
        }

        /// <summary>
        /// With DecodeOptions.NoData the data holds identifier and length octets alone: what they say
        /// by themselves is checked as when the contents are there (the form of the universal types,
        /// the lengths that are fixed or can't be zero, end-of-contents octets out of place).
        /// </summary>
        /// <param name="node">The node: tag, form and length.</param>
        /// <param name="rules">DER or CER.</param>
        /// <param name="open">How many indefinite lengths are waiting for their end-of-contents octets.</param>
        internal static void CheckWithoutContents(Node node, EncodingRules rules, ref int open)
        {
            if (node.IndefiniteLength && node.IsConstructed)
            {
                open++;
            }
            if (node.Class != Classes.Universal)
            {
                return;
            }

            var type = (UniversalTypes)node.TagNumber;
            switch (type)
            {
                case UniversalTypes.Boolean:
                    Primitive(node, rules, "8.2.1");
                    if (node.Length != 1)
                    {
                        Fail(node, rules, "BOOLEAN must have one contents octet (8.2.1)");
                    }
                    break;

                case UniversalTypes.Integer:
                case UniversalTypes.Enumerated:
                    Primitive(node, rules, "8.3.1");
                    if (node.Length == 0)
                    {
                        Fail(node, rules, "INTEGER must have at least one contents octet (8.3.1)");
                    }
                    break;

                case UniversalTypes.Null:
                    Primitive(node, rules, "8.8.1");
                    if (node.Length != 0)
                    {
                        Fail(node, rules, "NULL must have no contents (8.8.2)");
                    }
                    break;

                case UniversalTypes.ObjectIdentifier:
                    Primitive(node, rules, "8.19.1");
                    if (node.Length == 0)
                    {
                        node.ReadObjectIdentifier(); // the error of a value without contents
                    }
                    break;

                case UniversalTypes.RelativeOid:
                    Primitive(node, rules, "8.20.1");
                    if (node.Length == 0)
                    {
                        node.ReadRelativeObjectIdentifier();
                    }
                    break;

                case UniversalTypes.Real:
                    Primitive(node, rules, "8.5.1");
                    break;

                case UniversalTypes.EndOfContents:
                    // The two octets 00 00 that end an indefinite length; anything else is out of place.
                    if (node.IsConstructed || node.IndefiniteLength || node.Length != 0 || node.LengthOctetCount != 1 ||
                        node.IdentifierCount != 1 || open == 0)
                    {
                        Fail(node, rules, "end-of-contents octets out of an indefinite-length encoding (8.1.5)");
                    }
                    open--;
                    break;

                case UniversalTypes.Sequence:
                    Constructed(node, rules, "8.9.1");
                    break;

                case UniversalTypes.Set:
                    Constructed(node, rules, "8.11.1");
                    break;

                case UniversalTypes.External:
                    Constructed(node, rules, "8.18.1");
                    break;

                case UniversalTypes.EmbeddedPdv:
                    Constructed(node, rules, "8.17.1");
                    break;

                case UniversalTypes.CharacterString:
                    Constructed(node, rules, "8.24.1");
                    break;

                case UniversalTypes.Time:
                case UniversalTypes.Date:
                case UniversalTypes.TimeOfDay:
                case UniversalTypes.DateTime:
                case UniversalTypes.Duration:
                    Primitive(node, rules, "8.26");
                    if (node.Length == 0)
                    {
                        CheckTimeText(node, rules, type, []);
                    }
                    break;

                case UniversalTypes.OidIri:
                case UniversalTypes.RelativeOidIri:
                    Primitive(node, rules, type == UniversalTypes.OidIri ? "8.21.1" : "8.22.1");
                    break;

                default:
                    if (!Encoder.IsStringType(type))
                    {
                        Fail(node, rules, $"universal tag number {node.TagNumber} is not assigned (X.680, table 1)");
                    }
                    if (node.IsConstructed)
                    {
                        if (rules == EncodingRules.Der)
                        {
                            Fail(node, rules, "strings must use the primitive form (10.2)");
                        }
                        break; // CER: the segments are not there to be counted
                    }
                    if (rules == EncodingRules.Cer && node.Length > CerSegmentSize)
                    {
                        Fail(node, rules, "strings longer than 1000 octets must be constructed (9.2)");
                    }
                    if (type == UniversalTypes.BitString && node.Length == 0)
                    {
                        Fail(node, rules, "BIT STRING must have the unused bits octet (8.6.2)");
                    }
                    break;
            }
        }

        /// <summary>
        /// X.690 8.26: TIME, DATE, TIME-OF-DAY, DATE-TIME and DURATION are the characters of their
        /// value notation, which are visible ones and never none. The value itself is not read.
        /// </summary>
        private static void CheckTimeText(Node node, EncodingRules rules, UniversalTypes type, byte[] contents)
        {
            bool valid = contents.Length > 0;
            foreach (byte b in contents)
            {
                valid &= b >= 0x21 && b <= 0x7E;
            }
            if (!valid)
            {
                Fail(node, rules, $"the contents are not a valid {type} (X.690 8.26)");
            }
        }

        /// <summary>
        /// X.690 8.21 and 8.22: OID-IRI and RELATIVE-OID-IRI are UTF-8 text. The value itself is not read.
        /// </summary>
        private static void CheckIri(Node node, EncodingRules rules, UniversalTypes type)
        {
            try
            {
                Node.CheckUtf8(node.Contents!);
            }
            catch (System.Text.DecoderFallbackException)
            {
                Fail(node, rules, $"the contents are not a valid {type} (X.690 {(type == UniversalTypes.OidIri ? "8.21" : "8.22")})");
            }
        }

        /// <summary>
        /// X.690 11.3: a binary REAL uses base 2, no scaling factor, an odd mantissa and the exponent in
        /// the fewest octets; a decimal one is written in one way alone (11.3.2).
        /// </summary>
        private static void CheckReal(Node node, EncodingRules rules)
        {
            var c = node.Contents!;
            if (c.Length == 0)
            {
                return; // zero
            }
            byte first = c[0];
            if ((first & 0x80) == 0)
            {
                if ((first & 0x40) != 0)
                {
                    // Special values: one octet, checked when the value is read.
                    node.ReadReal();
                    return;
                }
                if (first != 0x03)
                {
                    Fail(node, rules, "a decimal REAL must use the NR3 form (11.3.2)");
                }
                if (!IsCanonicalDecimal(c))
                {
                    Fail(node, rules, "a decimal REAL must be written as mantissa, \".E\" and exponent, with no digit, sign or space that can be left out (11.3.2)");
                }
                node.ReadReal();
                return;
            }

            if ((first & 0x30) != 0)
            {
                Fail(node, rules, "a binary REAL must use base 2 (11.3.1)");
            }
            if ((first & 0x0C) != 0)
            {
                Fail(node, rules, "a binary REAL must not use a scaling factor (11.3.1)");
            }
            node.ReadReal(); // the octets are all there

            int format = first & 0x03;
            int exponentStart = format == 3 ? 2 : 1;
            int exponentLength = format == 3 ? c[1] : format + 1;
            // 8.5.7.4: one, two or three exponent octets have their own formats; the fourth only for more.
            bool minimalFormat = format == 3 ? exponentLength > 3 : true;
            bool minimalExponent = exponentLength == 1 ||
                !((c[exponentStart] == 0x00 && (c[exponentStart + 1] & 0x80) == 0) ||
                  (c[exponentStart] == 0xFF && (c[exponentStart + 1] & 0x80) != 0));
            if (!minimalFormat || !minimalExponent)
            {
                Fail(node, rules, "the exponent of a REAL must use the minimum number of octets (11.3.1)");
            }

            int mantissaStart = exponentStart + exponentLength;
            if (c[mantissaStart] == 0x00 || (c[c.Length - 1] & 0x01) == 0)
            {
                Fail(node, rules, "the mantissa of a REAL must be odd, without leading zero octets (11.3.1)");
            }
        }

        /// <summary>
        /// X.690 11.3.2: after the first octet, [-] digits ".E" exponent. The mantissa has no leading
        /// zeros and doesn't end with 0 (zero is a REAL without contents); the exponent is "+0", or
        /// [-] digits without leading zeros.
        /// </summary>
        private static bool IsCanonicalDecimal(byte[] c)
        {
            int pos = 1;
            if (pos < c.Length && c[pos] == '-') pos++;
            int mantissa = pos;
            while (pos < c.Length && c[pos] >= '0' && c[pos] <= '9') pos++;
            if (pos == mantissa || c[mantissa] == '0' || c[pos - 1] == '0')
            {
                return false;
            }
            if (pos + 1 >= c.Length || c[pos] != '.' || c[pos + 1] != 'E')
            {
                return false;
            }
            pos += 2;
            if (c.Length - pos == 2 && c[pos] == '+' && c[pos + 1] == '0')
            {
                return true;
            }
            if (pos < c.Length && c[pos] == '-') pos++;
            int exponent = pos;
            while (pos < c.Length && c[pos] >= '0' && c[pos] <= '9') pos++;
            return pos == c.Length && pos > exponent && c[exponent] != '0';
        }

        private static void CheckInteger(Node node, EncodingRules rules)
        {
            var c = node.Contents!;
            if (c.Length == 0)
            {
                Fail(node, rules, "INTEGER must have at least one contents octet (8.3.1)");
            }
            if (c.Length > 1 &&
                ((c[0] == 0x00 && (c[1] & 0x80) == 0) ||
                 (c[0] == 0xFF && (c[1] & 0x80) != 0)))
            {
                Fail(node, rules, "INTEGER must use the minimum number of octets (8.3.2)");
            }
        }

        /// <summary>
        /// Strings: primitive in DER; in CER primitive up to 1000 octets, otherwise 1000-octet segments.
        /// </summary>
        private static void CheckString(Node node, EncodingRules rules, UniversalTypes type)
        {
            bool bitString = type == UniversalTypes.BitString;

            if (!node.IsConstructed)
            {
                if (rules == EncodingRules.Cer && node.Length > CerSegmentSize)
                {
                    Fail(node, rules, "strings longer than 1000 octets must be constructed (9.2)");
                }
                if (bitString)
                {
                    CheckUnusedBits(node, rules, node.Contents!);
                }
                return;
            }

            if (rules == EncodingRules.Der)
            {
                Fail(node, rules, "strings must use the primitive form (10.2)");
            }

            // CER 9.2: primitive segments, 1000 octets each but the last. They are BIT STRINGs for a
            // BIT STRING and OCTET STRINGs for the other types (8.6.4, 8.7.3, 8.23.6).
            var segmentType = bitString ? UniversalTypes.BitString : UniversalTypes.OctetString;
            var segments = node.Nodes ?? new Nodes();
            int total = bitString ? 1 : 0;
            for (int i = 0; i < segments.Count; i++)
            {
                var segment = segments[i];
                if (segment.IsConstructed || segment.Tag != Tag.Universal(segmentType))
                {
                    Fail(segment, rules, $"segments of a constructed {type} must be primitive {segmentType} (9.2)");
                }
                if (i < segments.Count - 1 && segment.Length != CerSegmentSize)
                {
                    Fail(segment, rules, $"every segment but the last must have 1000 contents octets, found {segment.Length} (9.2)");
                }
                if (bitString)
                {
                    var c = segment.Contents!;
                    if (c.Length == 0 || (i < segments.Count - 1 && c[0] != 0))
                    {
                        Fail(segment, rules, "only the last BIT STRING segment can have unused bits (8.6.4)");
                    }
                    if (i == segments.Count - 1)
                    {
                        CheckUnusedBits(segment, rules, c);
                    }
                    total += c.Length - 1;
                }
                else
                {
                    total += segment.Length;
                }
            }
            if (total <= CerSegmentSize)
            {
                Fail(node, rules, "strings of up to 1000 octets must be primitive (9.2)");
            }
            var last = segments[segments.Count - 1];
            if (last.Length == (bitString ? 1 : 0))
            {
                // The same value without this segment is the one way to write it.
                Fail(last, rules, "the last segment must not be empty (9.2)");
            }
        }

        /// <summary>
        /// 11.2.1: unused bits of a BIT STRING are zero.
        /// </summary>
        /// <summary>
        /// The characters of the string types with a fixed character set (X.680 41, X.690 8.23).
        /// Not a rule of DER or CER alone, but data asked to be strictly valid must not carry
        /// characters its type can't hold. The other string types (T61String, GeneralString...) depend
        /// on escape sequences and are not checked.
        /// </summary>
        private static void CheckCharacters(Node node, EncodingRules rules, UniversalTypes type)
        {
            Func<char, bool>? allowed;
            switch (type)
            {
                case UniversalTypes.Utf8String:
                case UniversalTypes.UniversalString:
                    allowed = null; // the reader rejects invalid encodings
                    break;
                case UniversalTypes.BmpString:
                    allowed = ch => !char.IsSurrogate(ch);
                    break;
                case UniversalTypes.NumericString:
                    allowed = ch => (ch >= '0' && ch <= '9') || ch == ' ';
                    break;
                case UniversalTypes.PrintableString:
                    allowed = Node.IsPrintable;
                    break;
                case UniversalTypes.IA5String:
                    allowed = ch => ch <= 0x7F;
                    break;
                case UniversalTypes.VisibleString:
                    allowed = ch => ch >= 0x20 && ch <= 0x7E;
                    break;
                default:
                    return;
            }

            string text;
            try
            {
                text = node.ReadString(type);
            }
            catch (Asn1ParseException)
            {
                Fail(node, rules, $"the contents are not a valid {type} (X.690 8.23)");
                return;
            }
            if (allowed == null)
            {
                return;
            }
            foreach (char ch in text)
            {
                if (!allowed(ch))
                {
                    Fail(node, rules, $"character 0x{(int)ch:X2} is not allowed in {type} (X.680 41)");
                }
            }
        }

        private static void CheckUnusedBits(Node node, EncodingRules rules, byte[] contents)
        {
            if (contents.Length == 0)
            {
                Fail(node, rules, "BIT STRING must have the unused bits octet (8.6.2)");
            }
            int unused = contents[0];
            if (unused > 7 || (contents.Length == 1 && unused != 0))
            {
                Fail(node, rules, $"invalid number of unused bits: {unused} (8.6.2)");
            }
            if (unused > 0 && (contents[contents.Length - 1] & ((1 << unused) - 1)) != 0)
            {
                Fail(node, rules, "the unused bits of a BIT STRING must be zero (11.2.1)");
            }
        }

        /// <summary>
        /// 11.8: YYMMDDHHMMSSZ.
        /// </summary>
        private static void CheckUtcTime(Node node, EncodingRules rules)
        {
            var text = node.ReadString(UniversalTypes.UtcTime);
            if (text.Length != 13 || text[12] != 'Z' || !AllDigits(text, 0, 12))
            {
                Fail(node, rules, $"UTCTime must be YYMMDDHHMMSSZ, found {text.ForMessage()} (11.8)");
            }
            node.ReadUtcTime(); // the date itself must be valid
        }

        /// <summary>
        /// 11.7: YYYYMMDDHHMMSS[.f]Z, fraction with a '.' and no trailing zeros.
        /// </summary>
        private static void CheckGeneralizedTime(Node node, EncodingRules rules)
        {
            var text = node.ReadString(UniversalTypes.GeneralizedTime);
            bool valid = text.Length >= 15 && text[text.Length - 1] == 'Z' && AllDigits(text, 0, 14);
            if (valid && text.Length > 15)
            {
                // ".digits" before the Z, at least one digit, the last one not zero.
                valid = text[14] == '.' &&
                        text.Length > 16 &&
                        AllDigits(text, 15, text.Length - 1) &&
                        text[text.Length - 2] != '0';
            }
            if (!valid)
            {
                Fail(node, rules, $"GeneralizedTime must be YYYYMMDDHHMMSS[.f]Z without trailing zeros, found {text.ForMessage()} (11.7)");
            }
            node.ReadGeneralizedTime(); // the date itself must be valid
        }

        /// <summary>
        /// 10.3 and 11.6: SET components in tag order, or SET OF components in encoding order.
        /// Without the schema SET and SET OF look the same, so either order is accepted.
        /// </summary>
        private static void CheckSetOrder(Node node, EncodingRules rules, byte[] data, int baseOffset)
        {
            var children = node.Nodes;
            if (children == null || children.Count < 2)
            {
                return;
            }

            var encodings = children.Select(c => RawEncoding(c, data, baseOffset)).ToList();
            bool byTag = true, byEncoding = true;
            for (int i = 1; i < children.Count && (byTag || byEncoding); i++)
            {
                int tagOrder = Encoder.CompareTags(children[i - 1].Tag, children[i].Tag);
                int encodingOrder = Encoder.CompareEncodings(encodings[i - 1], encodings[i]);
                if (tagOrder > 0 || (tagOrder == 0 && encodingOrder > 0)) byTag = false;
                if (encodingOrder > 0) byEncoding = false;
            }
            if (!byTag && !byEncoding)
            {
                Fail(node, rules, "SET components must be in tag order, SET OF components in encoding order (10.3, 11.6)");
            }
        }

        /// <summary>
        /// The bytes of a decoded node, as found in the data.
        /// </summary>
        private static byte[] RawEncoding(Node node, byte[] data, int baseOffset)
        {
            int start = node.Offset - baseOffset;
            int length = node.HeaderLength + node.Length + (node.IndefiniteLength ? 2 : 0);
            var ret = new byte[length];
            Array.Copy(data, start, ret, 0, length);
            return ret;
        }

        private static void Primitive(Node node, EncodingRules rules, string clause)
        {
            if (node.IsConstructed)
            {
                Fail(node, rules, $"{(UniversalTypes)node.TagNumber} must use the primitive form ({clause})");
            }
        }

        private static void Constructed(Node node, EncodingRules rules, string clause)
        {
            if (!node.IsConstructed)
            {
                Fail(node, rules, $"{(UniversalTypes)node.TagNumber} must use the constructed form ({clause})");
            }
        }

        private static bool AllDigits(string text, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (text[i] < '0' || text[i] > '9') return false;
            }
            return true;
        }

        private static void Fail(Node node, EncodingRules rules, string message) =>
            throw new Asn1ParseException($"Not valid {rules.ToString().ToUpperInvariant()}: {message} (offset {node.Offset}).");
    }
}
