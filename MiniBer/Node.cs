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

        /// <summary>
        /// The original identifier octets.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public IReadOnlyList<byte>? IdentifierOctets
        {
            get => HeaderOctets(ref identifierOctets, identifierFromSource, headerStart, identifierCount);
            internal set
            {
                identifierOctets = value;
                identifierFromSource = false;
            }
        }

        /// <summary>
        /// Class of the node.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public Classes Class { get; internal set; }

        /// <summary>
        /// Tag of the node (Class and TagNumber).
        /// </summary>
        public Tag Tag => new(Class, TagNumber);

        /// <summary>
        /// Content type of the node.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public ContentTypes ContentType { get; internal set; }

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
                return inner == null || inner is Nodes ? (Nodes?)inner : TlvReader.ReadInner(this, inner, contentsStart, contentsLength);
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
        public bool IndefiniteLength { get; internal set; }

        /// <summary>
        /// The original length octets.
        /// </summary>
        /// <remarks>See X.690 8.1.3.</remarks>
        public IReadOnlyList<byte>? LengthOctets
        {
            get => HeaderOctets(ref lengthOctets, lengthFromSource, headerStart + identifierCount, lengthCount);
            internal set
            {
                lengthOctets = value;
                lengthFromSource = false;
            }
        }

        // Identifier and length octets of a decoded node stay in the decoded buffer: the lists are
        // built only when asked for. A decoded node is then a single object, not one plus two lists
        // and their arrays, which matters with data made of very many small values.
        private IReadOnlyList<byte>? identifierOctets;
        private IReadOnlyList<byte>? lengthOctets;
        private byte[]? headerSource;
        private int headerStart;
        private int identifierCount;
        private int lengthCount;
        private bool identifierFromSource;
        private bool lengthFromSource;

        private IReadOnlyList<byte>? HeaderOctets(ref IReadOnlyList<byte>? list, bool fromSource, int start, int count)
        {
            // Same pattern as Contents: built once, every reader gets the same list.
            var current = Volatile.Read(ref list);
            var src = headerSource;
            if (current != null || !fromSource || src == null)
            {
                return current;
            }
            var octets = new byte[count];
            Array.Copy(src, start, octets, 0, count);
            IReadOnlyList<byte> built = new System.Collections.ObjectModel.ReadOnlyCollection<byte>(octets);
            return Interlocked.CompareExchange(ref list, built, null) ?? built;
        }

        /// <summary>
        /// Sets the identifier and length octets as a range of the decoded buffer, without copying it.
        /// </summary>
        internal void SetHeader(byte[] data, int start, int identifierOctetCount, int lengthOctetCount)
        {
            headerSource = data;
            headerStart = start;
            identifierCount = identifierOctetCount;
            lengthCount = lengthOctetCount;
            identifierOctets = null;
            lengthOctets = null;
            identifierFromSource = true;
            lengthFromSource = true;
        }

        /// <summary>
        /// True for a node read from data by the decoder (not built with the factory methods).
        /// </summary>
        internal bool IsDecoded => headerSource != null;

        /// <summary>
        /// Number of identifier octets, without building the list.
        /// </summary>
        internal int IdentifierCount =>
            Volatile.Read(ref identifierOctets)?.Count ?? (identifierFromSource ? identifierCount : 0);

        /// <summary>
        /// Number of length octets, without building the list.
        /// </summary>
        internal int LengthOctetCount =>
            Volatile.Read(ref lengthOctets)?.Count ?? (lengthFromSource ? lengthCount : 0);

        internal byte IdentifierOctetAt(int index) =>
            Volatile.Read(ref identifierOctets) is IReadOnlyList<byte> list ? list[index] : headerSource![headerStart + index];

        internal byte LengthOctetAt(int index) =>
            Volatile.Read(ref lengthOctets) is IReadOnlyList<byte> list ? list[index] : headerSource![headerStart + identifierCount + index];

        // Contents are copied from the decoded buffer only when requested.
        private byte[]? contents;
        private byte[]? source;
        private int contentsStart;
        private int contentsLength;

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
                var src = source;
                if (src == null)
                {
                    return null;
                }
                var copy = new byte[contentsLength];
                Array.Copy(src, contentsStart, copy, 0, contentsLength);
                return Interlocked.CompareExchange(ref contents, copy, null) ?? copy;
            }
            internal set
            {
                contents = value;
                source = null;
            }
        }

        /// <summary>
        /// Sets the contents as a range of the decoded buffer, without copying it.
        /// </summary>
        internal void SetContents(byte[] data, int start, int length)
        {
            contents = null;
            source = data;
            contentsStart = start;
            contentsLength = length;
        }

        /// <summary>
        /// True for nodes decoded with DecodeOptions.NoData: Length was declared, but the
        /// contents were not in the data.
        /// </summary>
        internal bool NoData { get; set; }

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
        public bool TryParseSubNodes(DecodeOptions decodeOptions, out Nodes? nodes)
        {
            try
            {
                // A decoded node: its contents are read where they are, in the buffer the node already
                // refers to (the decoder's own copy, or the caller's array with NoCopy), without
                // copying them again.
                nodes = source != null
                    ? TlvReader.Read(source, contentsStart, contentsLength, Offset + HeaderLength,
                        decodeOptions | DecodeOptions.NoCopy, Decoder.DefaultMaxDepth)
                    : TlvReader.Read(
                        data: Contents,
                        baseOffset: Offset + HeaderLength,
                        decodeOptions: decodeOptions,
                        maxDepth: Decoder.DefaultMaxDepth);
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
