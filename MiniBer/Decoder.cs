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
            int maxDepth) =>
            TlvReader.Read(
                data: data,
                baseOffset: 0,
                decodeOptions: decodeOptions,
                maxDepth: maxDepth);

        /// <summary>
        /// Default maximum nesting level used by Decode() and Node.TryParseSubNodes().
        /// </summary>
        public static readonly int DefaultMaxDepth = 64;
    }
}
