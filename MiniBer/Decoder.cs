/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    public class Decoder
    {
        /// <summary>
        /// Decodes provided data.
        /// </summary>
        /// <param name="data">The data to be decoded.</param>
        /// <returns>The decoded nodes.</returns>
        public static Nodes Decode(
            byte[]? data) => Decode(
                data: data,
                decodeOptions: DecodeOptions.None);

        /// <summary>
        /// Decodes provided data.
        /// </summary>
        /// <param name="data">The data to be decoded.</param>
        /// <param name="decodeOptions">Options for the decode process.</param>
        /// <returns>The decoded nodes.</returns>
        public static Nodes Decode(
            byte[]? data,
            DecodeOptions decodeOptions) => Decode(
                data: data,
                decodeOptions: decodeOptions,
                maxDepth: DefaultMaxDepth);

        /// <summary>
        /// Decodes provided data.
        /// </summary>
        /// <param name="data">The data to be decoded.</param>
        /// <param name="decodeOptions">Options for the decode process.</param>
        /// <param name="maxDepth">Maximum nesting level of the nodes (top-level nodes are level 1).
        /// Deeper data throws Asn1ParseException, instead of exhausting the stack.</param>
        /// <returns>The decoded nodes.</returns>
        public static Nodes Decode(
            byte[]? data,
            DecodeOptions decodeOptions,
            int maxDepth) => Decode(
                data: data,
                decodeOptions: decodeOptions,
                maxDepth: maxDepth,
                maxNodes: NoNodeLimit);

        /// <summary>
        /// Decodes provided data.
        /// </summary>
        /// <param name="data">The data to be decoded.</param>
        /// <param name="decodeOptions">Options for the decode process.</param>
        /// <param name="maxDepth">Maximum nesting level of the nodes (top-level nodes are level 1).</param>
        /// <param name="maxNodes">Maximum number of nodes, inner nodes included. Data with more throws
        /// Asn1ParseException. A node takes about 120 bytes whatever its size, so data made of very
        /// many empty values takes much more memory than its size: this bounds it. NoNodeLimit for
        /// no limit.</param>
        /// <returns>The decoded nodes.</returns>
        public static Nodes Decode(
            byte[]? data,
            DecodeOptions decodeOptions,
            int maxDepth,
            int maxNodes) =>
            TlvReader.Read(
                data: data,
                baseOffset: 0,
                decodeOptions: decodeOptions,
                maxDepth: maxDepth,
                maxNodes: maxNodes);

        /// <summary>
        /// Decodes a part of an array. Offsets of the nodes are counted from the start of that part.
        /// </summary>
        /// <param name="data">The array. The part to be decoded is copied, unless decodeOptions has NoCopy.</param>
        /// <param name="offset">Index of the first byte to decode.</param>
        /// <param name="count">Number of bytes to decode.</param>
        /// <param name="decodeOptions">Options for the decode process.</param>
        /// <returns>The decoded nodes.</returns>
        public static Nodes Decode(
            byte[] data,
            int offset,
            int count,
            DecodeOptions decodeOptions) => Decode(
                data: data,
                offset: offset,
                count: count,
                decodeOptions: decodeOptions,
                maxDepth: DefaultMaxDepth,
                maxNodes: NoNodeLimit);

        /// <summary>
        /// Decodes a part of an array, with limits on the nesting and on the number of nodes.
        /// </summary>
        public static Nodes Decode(
            byte[] data,
            int offset,
            int count,
            DecodeOptions decodeOptions,
            int maxDepth,
            int maxNodes) =>
            TlvReader.Read(
                data: data ?? throw new ArgumentNullException(nameof(data)),
                start: offset,
                count: count,
                baseOffset: 0,
                decodeOptions: decodeOptions,
                maxDepth: maxDepth,
                maxNodes: maxNodes);

#if NET6_0_OR_GREATER
        /// <summary>
        /// Decodes a block of memory.
        /// </summary>
        /// <param name="data">The data to be decoded. It is copied, unless decodeOptions has NoCopy and
        /// the memory is an array (memory of another kind is always copied).</param>
        /// <param name="decodeOptions">Options for the decode process.</param>
        /// <returns>The decoded nodes.</returns>
        public static Nodes Decode(
            ReadOnlyMemory<byte> data,
            DecodeOptions decodeOptions) => Decode(
                data: data,
                decodeOptions: decodeOptions,
                maxDepth: DefaultMaxDepth,
                maxNodes: NoNodeLimit);

        /// <summary>
        /// Decodes a block of memory, with limits on the nesting and on the number of nodes.
        /// </summary>
        public static Nodes Decode(
            ReadOnlyMemory<byte> data,
            DecodeOptions decodeOptions,
            int maxDepth,
            int maxNodes)
        {
            if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray(data, out var segment))
            {
                return TlvReader.Read(segment.Array, segment.Offset, segment.Count, 0, decodeOptions, maxDepth, maxNodes);
            }
            // Not an array (native or pooled memory): the nodes need one, so this copy is the decoder's.
            return Decode(data.ToArray(), decodeOptions | DecodeOptions.NoCopy, maxDepth, maxNodes);
        }
#endif

        /// <summary>
        /// The value of maxNodes for no limit on the number of nodes: the default.
        /// </summary>
        public static readonly int NoNodeLimit = int.MaxValue;

        /// <summary>
        /// Default maximum nesting level used by Decode() and Node.TryParseSubNodes().
        /// </summary>
        public static readonly int DefaultMaxDepth = 64;
    }
}
