/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// Encoding rules of X.690.
    /// </summary>
    public enum EncodingRules
    {
        /// <summary>
        /// Basic Encoding Rules. Decoded nodes keep their original form (identifier octets,
        /// non-minimal or indefinite lengths, constructed strings), so unmodified data is
        /// encoded back byte for byte. Built nodes get minimal definite lengths and primitive
        /// strings, as in DER, but SET and SET OF components stay in the given order.
        /// </summary>
        Ber,
        /// <summary>
        /// Distinguished Encoding Rules (X.690 10 and 11): definite minimal lengths,
        /// primitive strings, SET and SET OF components sorted.
        /// </summary>
        Der,
        /// <summary>
        /// Canonical Encoding Rules (X.690 9 and 11): indefinite length for constructed
        /// encodings, strings longer than 1000 octets split in 1000-octet segments,
        /// SET and SET OF components sorted.
        /// </summary>
        Cer
    }
}
