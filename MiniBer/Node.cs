/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

namespace MiniBer
{
    public partial class Node
    {
        // Nodes come from the decoder and from the factory methods (Node.Create, Node.Sequence...),
        // and don't change afterwards: what they say about themselves is always consistent.
        internal Node()
        {
        }

        /// <summary>
        /// The elaborated tag number.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public int TagNumber { get; internal set; }

        // A node is kept small, because data can be made of very many of them: what it says about itself
        // is in a few bytes, and what is asked for seldom (the octets of its header as lists, the type
        // it was implicitly tagged from) is in an object of its own, made when needed.
        private byte tagClass;
        private byte contentType;
        private byte flags;

        private const byte IndefiniteFlag = 0x01;
        private const byte NoDataFlag = 0x02;
        private const byte SetOfFlag = 0x04;
        // The header, and the contents, are a range of the decoded buffer.
        private const byte HeaderFromSourceFlag = 0x08;
        private const byte ContentsFromSourceFlag = 0x10;

        private bool Has(byte flag) => (flags & flag) != 0;

        private void Set(byte flag, bool value) => flags = (byte)(value ? flags | flag : flags & ~flag);

        private sealed class Seldom
        {
            public IReadOnlyList<byte>? IdentifierOctets;
            public IReadOnlyList<byte>? LengthOctets;
            public UniversalTypes? ImplicitBaseType;
        }

        private Seldom? seldom;

        // For the nodes that are being built: a decoded node makes it with SeldomOfDecoded.
        private Seldom SeldomToSet => seldom ??= new Seldom();

        /// <summary>
        /// The original identifier octets.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public IReadOnlyList<byte>? IdentifierOctets
        {
            get => Has(HeaderFromSourceFlag)
                ? HeaderOctets(ref SeldomOfDecoded().IdentifierOctets, headerStart, IdentifierCount)
                : seldom?.IdentifierOctets;
            internal set => SeldomToSet.IdentifierOctets = value;
        }

        /// <summary>
        /// Class of the node.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public Classes Class
        {
            get => (Classes)tagClass;
            internal set => tagClass = (byte)value;
        }

        /// <summary>
        /// Tag of the node (Class and TagNumber).
        /// </summary>
        public Tag Tag => new(Class, TagNumber);

        /// <summary>
        /// Content type of the node.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public ContentTypes ContentType
        {
            get => (ContentTypes)contentType;
            internal set => contentType = (byte)value;
        }

        /// <summary>
        /// True if ContentType is Constructed.
        /// </summary>
        public bool IsConstructed => ContentType == ContentTypes.Constructed;

        /// <summary>
        /// Inner nodes of the node.
        /// </summary>
        /// <remarks>
        /// Null for a primitive node, and for a constructed node without contents. A node decoded with
        /// <see cref="DecodeOptions.Lazy"/> reads its inner nodes the first time they are asked for: that is
        /// when contents that are not valid throw <see cref="Asn1ParseException"/> or
        /// <see cref="UnexpectedEndOfStreamException"/>, as decoding the data without the option does.
        /// </remarks>
        public Nodes? Nodes
        {
            get
            {
                object? inner = Volatile.Read(ref children);
                return inner == null || inner is Nodes ? (Nodes?)inner : TlvReader.ReadInner(this, inner, ContentsStart, Length);
            }
            internal set => Volatile.Write(ref children, value);
        }

        // The inner nodes; or, for a node decoded with DecodeOptions.Lazy whose inner nodes have not been
        // read yet, what the reader needs to read them (the same object for all the nodes of a decode
        // that are at the same depth: a node is no larger for it).
        private object? children;

        /// <summary>The inner nodes are in the contents, to be read when they are asked for.</summary>
        internal void SetInnerToRead(object reader) => Volatile.Write(ref children, reader);

        /// <summary>The inner nodes, if they are already read: reading them is not started.</summary>
        internal bool TryGetInnerRead(out Nodes? nodes)
        {
            object? inner = Volatile.Read(ref children);
            nodes = inner as Nodes;
            return inner == null || nodes != null;
        }

        /// <summary>
        /// Offset of the node (its first identifier octet) on the original data.
        /// </summary>
        public int Offset { get; internal set; }

        /// <summary>
        /// The calculated length of the contents.
        /// </summary>
        /// <remarks>See X.690 8.1.3.</remarks>
        public int Length { get; internal set; }

        /// <summary>
        /// Determines if Length was encoded in the indefinite form (first length octet 0x80).
        /// </summary>
        /// <remarks>
        /// See X.690 8.1.3.6. When true, Length is the length of the contents, without the end-of-contents octets.
        /// </remarks>
        public bool IndefiniteLength
        {
            get => Has(IndefiniteFlag);
            internal set => Set(IndefiniteFlag, value);
        }

        /// <summary>
        /// The original length octets.
        /// </summary>
        /// <remarks>See X.690 8.1.3.</remarks>
        public IReadOnlyList<byte>? LengthOctets
        {
            get => Has(HeaderFromSourceFlag)
                ? HeaderOctets(ref SeldomOfDecoded().LengthOctets, headerStart + IdentifierCount, LengthOctetCount)
                : seldom?.LengthOctets;
            internal set => SeldomToSet.LengthOctets = value;
        }

        // Identifier and length octets of a decoded node stay in the decoded buffer: the lists are
        // built only when asked for, and how many they are is read from the octets themselves. A decoded
        // node is then a single object, not one plus two lists and their arrays.
        private byte[]? source;
        private int headerStart;

        private Seldom SeldomOfDecoded()
        {
            // Same pattern as Contents: made once, every reader gets the same one.
            var current = Volatile.Read(ref seldom);
            if (current != null)
            {
                return current;
            }
            var made = new Seldom();
            return Interlocked.CompareExchange(ref seldom, made, null) ?? made;
        }

        private IReadOnlyList<byte> HeaderOctets(ref IReadOnlyList<byte>? list, int start, int count)
        {
            // Built once, every reader gets the same list.
            var current = Volatile.Read(ref list);
            if (current != null)
            {
                return current;
            }
            var octets = new byte[count];
            Array.Copy(source!, start, octets, 0, count);
            IReadOnlyList<byte> built = new System.Collections.ObjectModel.ReadOnlyCollection<byte>(octets);
            return Interlocked.CompareExchange(ref list, built, null) ?? built;
        }

        /// <summary>
        /// Sets identifier and length octets as a range of the decoded buffer, without copying them.
        /// </summary>
        internal void SetHeader(byte[] data, int start)
        {
            source = data;
            headerStart = start;
            flags |= HeaderFromSourceFlag;
        }

        /// <summary>
        /// True for decoded nodes; false for nodes built with the factory methods.
        /// </summary>
        internal bool IsDecoded => Has(HeaderFromSourceFlag);

        /// <summary>
        /// Number of identifier octets, without building the list.
        /// </summary>
        internal int IdentifierCount
        {
            get
            {
                if (!Has(HeaderFromSourceFlag))
                {
                    return seldom?.IdentifierOctets?.Count ?? 0;
                }
                // 8.1.2.4: with tag number 31 in the first octet, the others follow, up to the first
                // one without bit 8.
                var data = source!;
                int pos = headerStart;
                if ((data[pos] & 0b00011111) == 0b00011111)
                {
                    do
                    {
                        pos++;
                    }
                    while ((data[pos] & 0b10000000) != 0);
                }
                return pos - headerStart + 1;
            }
        }

        /// <summary>
        /// Number of length octets, without building the list.
        /// </summary>
        internal int LengthOctetCount
        {
            get
            {
                if (!Has(HeaderFromSourceFlag))
                {
                    return seldom?.LengthOctets?.Count ?? 0;
                }
                // 8.1.3: the short form and the indefinite form are one octet; the long form says in
                // the first how many follow.
                byte first = source![headerStart + IdentifierCount];
                return first <= 0b10000000 ? 1 : 1 + (first & 0b01111111);
            }
        }

        internal byte IdentifierOctetAt(int index) =>
            Has(HeaderFromSourceFlag) ? source![headerStart + index] : seldom!.IdentifierOctets![index];

        internal byte LengthOctetAt(int index) =>
            Has(HeaderFromSourceFlag) ? source![headerStart + IdentifierCount + index] : seldom!.LengthOctets![index];

        // Contents are copied from the decoded buffer only when requested.
        private byte[]? contents;

        // Where the contents of a decoded node start in the decoded buffer: after the header.
        private int ContentsStart => headerStart + IdentifierCount + LengthOctetCount;

        /// <summary>
        /// Data contents.
        /// </summary>
        /// <remarks>See X.690 8.1.4.</remarks>
        public byte[]? Contents
        {
            get
            {
                // Safe for concurrent readers: the copy is filled before being published,
                // and every reader gets the same array.
                var current = Volatile.Read(ref contents);
                if (current != null)
                {
                    return current;
                }
                if (!Has(ContentsFromSourceFlag))
                {
                    return null;
                }
                var copy = new byte[Length];
                Array.Copy(source!, ContentsStart, copy, 0, copy.Length);
                return Interlocked.CompareExchange(ref contents, copy, null) ?? copy;
            }
            internal set
            {
                contents = value;
                flags = (byte)(flags & ~ContentsFromSourceFlag);
            }
        }

        /// <summary>
        /// The contents are in the decoded buffer, after the header, for Length octets: they are not copied.
        /// </summary>
        internal void SetContentsFromSource()
        {
            contents = null;
            flags |= ContentsFromSourceFlag;
        }

        /// <summary>
        /// True for nodes decoded with DecodeOptions.NoData: Length was declared, but the
        /// contents were not in the data.
        /// </summary>
        internal bool NoData
        {
            get => Has(NoDataFlag);
            set => Set(NoDataFlag, value);
        }

        /// <summary>
        /// True for nodes built with SetOf(): DER and CER sort their components by encoding,
        /// instead of by tag (X.690 11.6 and 10.3).
        /// </summary>
        internal bool IsSetOf
        {
            get => Has(SetOfFlag);
            private set => Set(SetOfFlag, value);
        }

        /// <summary>
        /// For nodes built with Implicit(): the universal type of the original node, so the
        /// encoder can apply its rules (SET sorting, string segmentation) under the new tag.
        /// Null for decoded nodes, whose base type is unknown without a schema.
        /// </summary>
        internal UniversalTypes? ImplicitBaseType
        {
            get => Volatile.Read(ref seldom)?.ImplicitBaseType;
            private set
            {
                if (value != null || seldom != null)
                {
                    SeldomToSet.ImplicitBaseType = value;
                }
            }
        }

        /// <summary>
        /// Number of identifier and length octets.
        /// </summary>
        internal int HeaderLength => IdentifierCount + LengthOctetCount;

        /// <summary>
        /// Returns a string that represents the current object.
        /// </summary>
        /// <returns>A string that represents the current object.</returns>
        public override string ToString() =>
            $"0x{TagNumber:X2} ({IdentifierOctets?.ToHexString()}): Class={Class}, ContentType={ContentType}, Length={Length}";

        /// <summary>
        /// Tries to read the contents as nodes: some types carry a whole encoding in a primitive
        /// value, e.g. the OCTET STRING of an X.509 extension. Same as
        /// TryParseSubNodes(DecodeOptions.None, out nodes).
        /// </summary>
        /// <param name="nodes">The nodes found in the contents; null if they are not valid TLVs.</param>
        /// <returns>True if the contents are valid TLVs.</returns>
        public bool TryParseSubNodes(out Nodes? nodes) => TryParseSubNodes(DecodeOptions.None, out nodes);

        /// <summary>
        /// Tries to read the contents as nodes. The node itself is not changed.
        /// </summary>
        /// <param name="decodeOptions">Options for the parsing process.</param>
        /// <param name="nodes">The nodes found in the contents; null if they are not valid TLVs.</param>
        /// <returns>True if the contents are valid TLVs.</returns>
        public bool TryParseSubNodes(DecodeOptions decodeOptions, out Nodes? nodes) =>
            TryParseSubNodes(decodeOptions, Decoder.DefaultMaxDepth, Decoder.NoNodeLimit, out nodes);

        /// <summary>
        /// Tries to read the contents as nodes, with limits on their nesting and on their number (see
        /// Decoder.Decode). The node itself is not changed.
        /// </summary>
        /// <param name="decodeOptions">Options for the parsing process.</param>
        /// <param name="maxDepth">Maximum nesting level of the nodes read (those the contents are made of
        /// are level 1).</param>
        /// <param name="maxNodes">Maximum number of nodes read, inner nodes included; Decoder.NoNodeLimit
        /// for no limit. The limits of the decode the node came from are not known here: give them again.</param>
        /// <param name="nodes">The nodes found in the contents; null if they are not valid TLVs, or are
        /// beyond the limits.</param>
        /// <returns>True if the contents are valid TLVs within the limits.</returns>
        public bool TryParseSubNodes(DecodeOptions decodeOptions, int maxDepth, int maxNodes, out Nodes? nodes)
        {
            try
            {
                // A decoded node: its contents are read where they are, in the buffer the node already
                // refers to (the decoder's own copy, or the caller's array with NoCopy), without
                // copying them again.
                nodes = Has(ContentsFromSourceFlag)
                    ? TlvReader.Read(source!, ContentsStart, Length, Offset + HeaderLength,
                        decodeOptions | DecodeOptions.NoCopy, maxDepth, maxNodes)
                    : TlvReader.Read(
                        data: Contents,
                        baseOffset: Offset + HeaderLength,
                        decodeOptions: decodeOptions,
                        maxDepth: maxDepth,
                        maxNodes: maxNodes);
                return true;
            }
            catch (Asn1ParseException)
            {
                // The contents are not TLVs: that is the answer, not an event to log. Errors of the
                // caller (invalid options) are not caught.
                nodes = null;
                return false;
            }
        }
    }
}
