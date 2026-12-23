/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// Encodes nodes to binary data, with BER, DER or CER (X.690).
    /// </summary>
    /// <remarks>
    /// The encoder applies the structural rules of each rule set: length form, primitive or
    /// constructed strings, string segmentation, order of SET and SET OF components. It doesn't
    /// rewrite the contents of primitive nodes (e.g. a BOOLEAN 0x01 or a non-minimal INTEGER
    /// decoded from BER stay as they are): the factory methods of Node always produce canonical contents.
    /// Constructed nodes are encoded from Nodes; when Nodes is null, Contents is written as is.
    /// Rules that depend on the type (SET sorting, string forms) apply to universal nodes and to nodes
    /// built with Implicit(); a decoded implicitly tagged node keeps its form, as its type is unknown.
    /// Nodes decoded with DecodeOptions.NoData are written as tag and declared length only.
    /// </remarks>
    public static class Encoder
    {
        /// <summary>
        /// Maximum nesting level accepted by the encoder (protects from cycles in built trees).
        /// </summary>
        public static readonly int MaxDepth = 1024;

        /// <summary>
        /// CER segment size for strings (X.690 9.2).
        /// </summary>
        private const int CerSegmentSize = 1000;

        /// <summary>
        /// Encodes a node.
        /// </summary>
        public static byte[] Encode(Node node, EncodingRules rules = EncodingRules.Der)
        {
            Ensure.NotNull(node, nameof(node));
            var output = new List<byte>();
            Write(node, rules, output, depth: 1);
            return [.. output];
        }

        /// <summary>
        /// Encodes a sequence of nodes, one after another (e.g. the result of Decoder.Decode).
        /// </summary>
        public static byte[] Encode(IEnumerable<Node> nodes, EncodingRules rules = EncodingRules.Der)
        {
            Ensure.NotNull(nodes, nameof(nodes));
            var output = new List<byte>();
            foreach (var node in nodes)
            {
                Write(node, rules, output, depth: 1);
            }
            return [.. output];
        }

        private static void Write(Node node, EncodingRules rules, List<byte> output, int depth)
        {
            if (node == null)
            {
                throw new ArgumentException("A node collection contains a null node.");
            }
            if (depth > MaxDepth)
            {
                throw new InvalidOperationException(
                    $"Maximum encoding depth ({MaxDepth}) exceeded: the tree is too deep, or contains a cycle.");
            }

            if (node.NoData)
            {
                // DecodeOptions.NoData: only tag and length were in the data, so write only those.
                WriteIdentifier(node, rules, node.IsConstructed, output);
                if (node.IndefiniteLength)
                {
                    output.Add(0x80);
                }
                else
                {
                    WriteHeaderLength(node, rules, node.Length, output);
                }
                return;
            }

            if (rules != EncodingRules.Ber && IsUniversalString(node))
            {
                WriteCanonicalString(node, rules, output);
                return;
            }

            if (!node.IsConstructed)
            {
                WriteHeader(node, rules, constructed: false, contentsLength: node.Contents?.Length ?? 0, output);
                output.AddRange(node.Contents ?? []);
                return;
            }

            bool indefinite =
                rules == EncodingRules.Cer ||
                (rules == EncodingRules.Ber && node.IndefiniteLength);

            if (indefinite)
            {
                WriteIdentifier(node, rules, constructed: true, output);
                output.Add(0x80);
                WriteConstructedContents(node, rules, output, depth, indefinite: true);
                output.Add(0x00);
                output.Add(0x00);
            }
            else
            {
                // The contents go straight into the output; the header, whose length octets depend on
                // them, is put in front afterwards. No buffer per node: the cost of a level is one
                // move of its contents, not a chain of copies.
                int start = output.Count;
                WriteConstructedContents(node, rules, output, depth);
                var header = new List<byte>(6);
                WriteHeader(node, rules, constructed: true, contentsLength: output.Count - start, header);
                output.InsertRange(start, header);
            }
        }

        /// <summary>
        /// Contents octets of a constructed node: the inner nodes encoded (SET components sorted
        /// for DER and CER), or the raw contents if there are no inner nodes.
        /// </summary>
        internal static byte[] ConstructedContents(Node node, EncodingRules rules, int depth)
        {
            if (node.Nodes == null)
            {
                return node.Contents ?? [];
            }
            var output = new List<byte>();
            WriteConstructedContents(node, rules, output, depth);
            return [.. output];
        }

        private static void WriteConstructedContents(Node node, EncodingRules rules, List<byte> output, int depth, bool indefinite = false)
        {
            if (node.Nodes == null)
            {
                output.AddRange(node.Contents ?? []);
                return;
            }

            bool sort = rules != EncodingRules.Ber && node.EffectiveUniversalType == UniversalTypes.Set;
            if (!sort)
            {
                foreach (var child in node.Nodes)
                {
                    int childStart = output.Count;
                    Write(child, rules, output, depth + 1);
                    if (indefinite)
                    {
                        RefuseEndOfContents(output, childStart);
                    }
                }
                return;
            }

            // A SET: the encodings of its components are needed one by one, to put them in order.
            int start = output.Count;
            var encodings = new List<byte[]>(node.Nodes.Count);
            foreach (var child in node.Nodes)
            {
                int childStart = output.Count;
                Write(child, rules, output, depth + 1);
                if (indefinite)
                {
                    RefuseEndOfContents(output, childStart);
                }
                var encoding = new byte[output.Count - childStart];
                output.CopyTo(childStart, encoding, 0, encoding.Length);
                encodings.Add(encoding);
            }
            SortSet(node, encodings);
            output.RemoveRange(start, output.Count - start);
            foreach (var encoding in encodings)
            {
                output.AddRange(encoding);
            }
        }

        /// <summary>
        /// Inside an indefinite length, a node written as 00 00 would be read as the end of the
        /// contents (8.1.5): it is refused.
        /// </summary>
        private static void RefuseEndOfContents(List<byte> output, int start)
        {
            if (output.Count - start >= 2 && output[start] == 0x00 && output[start + 1] == 0x00)
            {
                throw new Asn1ParseException(
                    "A [UNIVERSAL 0] node without contents can't be written inside an indefinite length: its octets are the end-of-contents octets (8.1.5).");
            }
        }

        /// <summary>
        /// DER and CER: strings are primitive (CER: split in 1000-octet segments when longer).
        /// </summary>
        private static void WriteCanonicalString(Node node, EncodingRules rules, List<byte> output)
        {
            var type = node.EffectiveUniversalType!.Value;
            bool bitString = type == UniversalTypes.BitString;

            byte[] data;
            int unusedBits = 0;
            if (bitString)
            {
                var bits = node.ReadBitString();
                data = bits.Bytes;
                unusedBits = bits.UnusedBits;
            }
            else
            {
                data = node.IsConstructed ? node.ReadOctetString() : (node.Contents ?? []);
            }

            // Contents octets as a primitive string: BIT STRING has the unused bits octet first.
            int primitiveLength = data.Length + (bitString ? 1 : 0);

            if (rules == EncodingRules.Der || primitiveLength <= CerSegmentSize)
            {
                WriteHeader(node, rules, constructed: false, contentsLength: primitiveLength, output);
                if (bitString) output.Add((byte)unusedBits);
                output.AddRange(data);
                return;
            }

            // CER 9.2: constructed, indefinite length, segments of 1000 contents octets
            // (for BIT STRING, 999 data octets plus the unused bits octet).
            // Segments are BIT STRINGs for a BIT STRING and OCTET STRINGs for everything else, also under
            // an implicit tag: character strings are encoded as OCTET STRINGs (X.690 8.6.4, 8.7.3, 8.23.6).
            var segmentIdentifier = TlvWriter.Identifier(
                Classes.Universal,
                (int)(bitString ? UniversalTypes.BitString : UniversalTypes.OctetString),
                constructed: false);
            int chunk = bitString ? CerSegmentSize - 1 : CerSegmentSize;

            WriteIdentifier(node, rules, constructed: true, output);
            output.Add(0x80);
            for (int offset = 0; offset < data.Length; offset += chunk)
            {
                int size = Math.Min(chunk, data.Length - offset);
                bool last = offset + size >= data.Length;
                output.AddRange(segmentIdentifier);
                output.AddRange(TlvWriter.Length(size + (bitString ? 1 : 0)));
                if (bitString) output.Add((byte)(last ? unusedBits : 0));
                output.AddRange(new ArraySegment<byte>(data, offset, size));
            }
            output.Add(0x00);
            output.Add(0x00);
        }

        private static void WriteHeader(Node node, EncodingRules rules, bool constructed, int contentsLength, List<byte> output)
        {
            WriteIdentifier(node, rules, constructed, output);
            WriteHeaderLength(node, rules, contentsLength, output);
        }

        private static void WriteHeaderLength(Node node, EncodingRules rules, int contentsLength, List<byte> output)
        {
            // BER keeps the original length octets when they still give the right length (e.g. non-minimal ones).
            if (rules == EncodingRules.Ber &&
                !node.IndefiniteLength &&
                TlvWriter.DefiniteLengthValue(node.LengthOctets) == contentsLength)
            {
                output.AddRange(node.LengthOctets!);
                return;
            }
            output.AddRange(TlvWriter.Length(contentsLength));
        }

        private static void WriteIdentifier(Node node, EncodingRules rules, bool constructed, List<byte> output)
        {
            if (node.TagNumber < 0)
            {
                throw new InvalidOperationException($"A node has a negative tag number ({node.TagNumber}).");
            }
            // BER keeps the original identifier octets when they still match (e.g. non-minimal tag numbers).
            if (rules == EncodingRules.Ber &&
                TlvWriter.IdentifierMatches(node.IdentifierOctets, node.Class, node.TagNumber, constructed))
            {
                output.AddRange(node.IdentifierOctets!);
                return;
            }
            output.AddRange(TlvWriter.Identifier(node.Class, node.TagNumber, constructed));
        }

        /// <summary>
        /// X.690 10.3 and 11.6: SET components in tag order, SET OF components in encoding order.
        /// </summary>
        private static void SortSet(Node set, List<byte[]> encodings)
        {
            var children = set.Nodes!;

            // A decoded node doesn't say whether it is a SET or a SET OF. If its components already
            // are in the order of their encodings, it is a valid SET OF (11.6): sorting it by tag
            // would change data that was right, e.g. a SET OF CHOICE, and break a signature over it.
            if (set.IsDecoded && !set.IsSetOf)
            {
                bool inEncodingOrder = true;
                for (int i = 1; i < encodings.Count && inEncodingOrder; i++)
                {
                    inEncodingOrder = CompareEncodings(encodings[i - 1], encodings[i]) <= 0;
                }
                if (inEncodingOrder)
                {
                    return;
                }
            }
            var indexes = Enumerable.Range(0, encodings.Count).ToArray();

            Comparison<int> comparison = set.IsSetOf
                ? (a, b) => CompareEncodings(encodings[a], encodings[b])
                : (a, b) =>
                {
                    int byTag = CompareTags(children[a].Tag, children[b].Tag);
                    return byTag != 0 ? byTag : CompareEncodings(encodings[a], encodings[b]);
                };

            // Stable sort, so equal elements keep their order: the index is the original position.
            Array.Sort(indexes, (x, y) =>
            {
                int c = comparison(x, y);
                return c != 0 ? c : x.CompareTo(y);
            });

            var copy = indexes.Select(i => encodings[i]).ToList();
            encodings.Clear();
            encodings.AddRange(copy);
        }

        /// <summary>
        /// Canonical order of tags (X.680 8.6): universal, application, context-specific, private; then by number.
        /// </summary>
        internal static int CompareTags(Tag a, Tag b)
        {
            int byClass = ((int)a.Class).CompareTo((int)b.Class);
            return byClass != 0 ? byClass : a.Number.CompareTo(b.Number);
        }

        /// <summary>
        /// X.690 11.6: octet strings compared as if the shorter one were padded with trailing zeros.
        /// </summary>
        internal static int CompareEncodings(byte[] a, byte[] b)
        {
            int common = Math.Min(a.Length, b.Length);
            for (int i = 0; i < common; i++)
            {
                if (a[i] != b[i]) return a[i].CompareTo(b[i]);
            }
            var longer = a.Length > b.Length ? a : b;
            for (int i = common; i < longer.Length; i++)
            {
                if (longer[i] != 0) return a.Length > b.Length ? 1 : -1;
            }
            return 0;
        }

        private static bool IsUniversalString(Node node)
        {
            var type = node.EffectiveUniversalType;
            return type != null && IsStringType(type.Value);
        }

        /// <summary>
        /// String types: primitive in DER, segmented in CER (X.690 9.2 and 10.2).
        /// </summary>
        internal static bool IsStringType(UniversalTypes type)
        {
            switch (type)
            {
                case UniversalTypes.BitString:
                case UniversalTypes.OctetString:
                case UniversalTypes.ObjectDescriptor:
                case UniversalTypes.Utf8String:
                case UniversalTypes.NumericString:
                case UniversalTypes.PrintableString:
                case UniversalTypes.T61String:
                case UniversalTypes.VideotexString:
                case UniversalTypes.IA5String:
                case UniversalTypes.UtcTime:
                case UniversalTypes.GeneralizedTime:
                case UniversalTypes.GraphicString:
                case UniversalTypes.VisibleString:
                case UniversalTypes.GeneralString:
                case UniversalTypes.UniversalString:
                case UniversalTypes.BmpString:
                    return true;
                default:
                    return false;
            }
        }
    }
}
