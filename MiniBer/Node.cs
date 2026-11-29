/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

namespace MiniBer
{
    public partial class Node
    {
        /// <summary>
        /// The elaborated tag number.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public int TagNumber { get; set; }

        /// <summary>
        /// The original identifier octets.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public List<byte>? IdentifierOctets
        {
            get => HeaderOctets(ref identifierOctets, identifierFromSource, headerStart, identifierCount);
            set
            {
                identifierOctets = value;
                identifierFromSource = false;
            }
        }

        /// <summary>
        /// Class of the node.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public Classes Class { get; set; }

        /// <summary>
        /// Tag of the node (Class and TagNumber).
        /// </summary>
        public Tag Tag => new(Class, TagNumber);

        /// <summary>
        /// Content type of the node.
        /// </summary>
        /// <remarks>See X.690 8.1.2.</remarks>
        public ContentTypes ContentType { get; set; }

        /// <summary>
        /// True if ContentType is Constructed.
        /// </summary>
        public bool IsConstructed => ContentType == ContentTypes.Constructed;

        /// <summary>
        /// Inner nodes of the node.
        /// </summary>
        /// <remarks>This property is available if ContentType is Constructed, or after a successful call to TryParseSubNodes().</remarks>
        public Nodes? Nodes { get; set; }

        /// <summary>
        /// Offset of the node (its first identifier octet) on the original data.
        /// </summary>
        public int Offset { get; internal set; }

        /// <summary>
        /// The calculated length of the contents.
        /// </summary>
        /// <remarks>See X.690 8.1.3.</remarks>
        public int Length { get; set; }

        /// <summary>
        /// Determines if Length was encoded in the indefinite form (first length octet 0x80).
        /// </summary>
        /// <remarks>
        /// See X.690 8.1.3.6. When true, Length is the length of the contents, without the end-of-contents octets.
        /// </remarks>
        public bool IndefiniteLength { get; internal set; }

        /// <summary>
        /// Same as IndefiniteLength.
        /// </summary>
        [Obsolete("Use IndefiniteLength.")]
        public bool IndefinitiveLength => IndefiniteLength;

        /// <summary>
        /// The original length octets.
        /// </summary>
        /// <remarks>See X.690 8.1.3.</remarks>
        public List<byte>? LengthOctets
        {
            get => HeaderOctets(ref lengthOctets, lengthFromSource, headerStart + identifierCount, lengthCount);
            set
            {
                lengthOctets = value;
                lengthFromSource = false;
            }
        }

        // Identifier and length octets of a decoded node stay in the decoded buffer: the lists are
        // built only when asked for. A decoded node is then a single object, not one plus two lists
        // and their arrays, which matters with data made of very many small values.
        private List<byte>? identifierOctets;
        private List<byte>? lengthOctets;
        private byte[]? headerSource;
        private int headerStart;
        private int identifierCount;
        private int lengthCount;
        private bool identifierFromSource;
        private bool lengthFromSource;

        private List<byte>? HeaderOctets(ref List<byte>? list, bool fromSource, int start, int count)
        {
            // Same pattern as Contents: built once, every reader gets the same list.
            var current = Volatile.Read(ref list);
            var src = headerSource;
            if (current != null || !fromSource || src == null)
            {
                return current;
            }
            var built = new List<byte>(count);
            for (int i = 0; i < count; i++)
            {
                built.Add(src[start + i]);
            }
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
            Volatile.Read(ref identifierOctets) is List<byte> list ? list[index] : headerSource![headerStart + index];

        internal byte LengthOctetAt(int index) =>
            Volatile.Read(ref lengthOctets) is List<byte> list ? list[index] : headerSource![headerStart + identifierCount + index];

        /// <summary>
        /// Same as LengthOctets.
        /// </summary>
        [Obsolete("Use LengthOctets.")]
        public List<byte>? LengthOctects
        {
            get => LengthOctets;
            set => LengthOctets = value;
        }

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
            set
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
        /// Try parse Contents to the Nodes property. Same as TryParseSubNodes(DecodeOptions.None).
        /// </summary>
        /// <returns>True if parse succeeded</returns>
        /// <remarks>
        /// Useful if ContentType is Primitive, and Data contains ASN.1 nodes.
        /// </remarks>
        public bool TryParseSubNodes() => TryParseSubNodes(decodeOptions: DecodeOptions.None);

        /// <summary>
        /// Try parse Contents to the Nodes property.
        /// </summary>
        /// <param name="decodeOptions">Options for the parsing process.</param>
        /// <returns>True if parse succeeded</returns>
        /// <remarks>
        /// Useful if ContentType is Primitive, and Data contains ASN.1 nodes.
        /// </remarks>
        public bool TryParseSubNodes(DecodeOptions decodeOptions)
        {
            try
            {
                // A decoded node: its contents are read where they are, in the buffer the node already
                // refers to (the decoder's own copy, or the caller's array with NoCopy), without
                // copying them again. Contents set by hand are copied, unless NoCopy says otherwise.
                var shared = Volatile.Read(ref contents) == null ? source : null;
                Nodes = shared != null
                    ? TlvReader.Read(shared, contentsStart, contentsLength, Offset + HeaderLength,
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
                // The contents are not TLVs: that is the answer, not an event to log. Untrusted data
                // could otherwise fill the trace listeners. Errors of the caller (invalid options)
                // are not caught.
                return false;
            }
        }
    }
}
