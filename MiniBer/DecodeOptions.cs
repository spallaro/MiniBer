/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    [Flags]
    public enum DecodeOptions
    {
        /// <summary>
        /// No options.
        /// </summary>
        None = 0b00000000,
        /// <summary>
        /// Source TLV data doesn't include Values, only Tags and Lengths.
        /// </summary>
        NoData = 0b00000001,
        /// <summary>
        /// Data must follow the DER rules (X.690 10 and 11) that can be checked without the schema:
        /// data that breaks them throws Asn1ParseException. See the README for the checked rules.
        /// </summary>
        /// <remarks>
        /// Rules on contents (BOOLEAN, INTEGER, strings, times, SET order) are checked on universal
        /// nodes only: the type of an implicitly tagged node is unknown without the schema.
        /// Can't be combined with RequireCer.
        /// </remarks>
        RequireDer = 0b00000010,
        /// <summary>
        /// Data must follow the CER rules (X.690 9 and 11) that can be checked without the schema:
        /// data that breaks them throws Asn1ParseException. See the README for the checked rules.
        /// </summary>
        /// <remarks>
        /// Rules on contents (BOOLEAN, INTEGER, strings, times, SET order) are checked on universal
        /// nodes only: the type of an implicitly tagged node is unknown without the schema.
        /// Can't be combined with RequireDer.
        /// </remarks>
        RequireCer = 0b00000100,

        /// <summary>
        /// With a schema (Asn1Schema.Decode, generated classes): values must satisfy the constraints
        /// of their types that are value ranges, single values or sizes, and unions of them, e.g.
        /// INTEGER (1..10 | 20), OCTET STRING (SIZE (16)), SEQUENCE (SIZE (1..MAX)) OF. A value that
        /// doesn't throws Asn1ParseException.
        /// </summary>
        /// <remarks>
        /// Extensible constraints and the other kinds (permitted alphabets, inner subtyping, table
        /// and user-defined constraints) are not interpreted. Without a schema (Decoder.Decode) the
        /// option has no effect. Can be combined with RequireDer or RequireCer.
        /// </remarks>
        CheckConstraints = 0b00001000,
    }
}
