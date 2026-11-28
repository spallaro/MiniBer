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
        public List<byte>? IdentifierOctets { get; set; }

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
        public List<byte>? LengthOctets { get; set; }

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
        internal int HeaderLength => (IdentifierOctets?.Count ?? 0) + (LengthOctets?.Count ?? 0);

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
                Nodes = TlvReader.Read(
                    data: Contents,
                    baseOffset: Offset + HeaderLength,
                    decodeOptions: decodeOptions,
                    maxDepth: Decoder.DefaultMaxDepth);
                return true;
            }
            catch (Exception ex)
            {
                ex.Trace();
            }
            return false;
        }
    }
}
