/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// Options for the decoder. They are flags: several can be given together, as in
    /// <c>DecodeOptions.RequireDer | DecodeOptions.NoCopy</c>. All can be combined, except
    /// <see cref="RequireDer"/> with <see cref="RequireCer"/>, which throws ArgumentException.
    /// </summary>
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
        /// of their types (X.680 49 to 51): single values and ranges, SIZE, permitted alphabets (FROM),
        /// inner subtyping (WITH COMPONENT, WITH COMPONENTS), contained subtypes, and their unions,
        /// intersections and exclusions. A value that doesn't throws Asn1ParseException.
        /// </summary>
        /// <remarks>
        /// Only a definite violation rejects a value. What can't be decided is accepted: values outside
        /// the root of an extensible constraint, PATTERN, user-defined, contents and table constraints.
        /// Without a schema (Decoder.Decode) the option has no effect. Can be combined with RequireDer
        /// or RequireCer.
        /// </remarks>
        CheckConstraints = 0b00001000,

        /// <summary>
        /// The data is read where it is, without the copy the decoder otherwise makes of it: the nodes
        /// refer to the given array, so it must not change while they are used.
        /// </summary>
        /// <remarks>
        /// For large data, or data decoded very often, that the caller owns and leaves alone. Without
        /// this option the nodes never depend on the array given to the decoder.
        /// </remarks>
        NoCopy = 0b00010000,

        /// <summary>
        /// The inner nodes of a node are read the first time <see cref="Node.Nodes"/> is asked for,
        /// not when the data is decoded: decoding large data costs what is looked at, not all of it.
        /// </summary>
        /// <remarks>
        /// Data that is not valid is found when the part that is not valid is read: the exceptions are
        /// those of decoding without the option (<see cref="Asn1ParseException"/>,
        /// <see cref="UnexpectedEndOfStreamException"/>), thrown by <see cref="Node.Nodes"/> and by what
        /// reads it (searches, the encoder) instead of by the decoder. A part that is never read is never
        /// checked, also with RequireDer and RequireCer, and its nodes are not counted in the maximum number
        /// of nodes. The nodes of an indefinite-length encoding are read with it, to find where it ends.
        /// Decoding with a schema reads every node it needs at once: there the option has no effect.
        /// </remarks>
        Lazy = 0b00100000,
    }
}
