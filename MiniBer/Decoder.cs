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
        /// The value of maxNodes for no limit on the number of nodes: the default.
        /// </summary>
        public static readonly int NoNodeLimit = int.MaxValue;

        /// <summary>
        /// Default maximum nesting level used by Decode() and Node.TryParseSubNodes().
        /// </summary>
        public static readonly int DefaultMaxDepth = 64;
    }
}
