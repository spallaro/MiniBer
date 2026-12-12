/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

/** The class of a tag (X.690 8.1.2). */
export enum Classes {
    /** Types defined by ASN.1 itself, such as BOOLEAN, INTEGER, SEQUENCE and OCTET STRING. */
    Universal = 0b00,
    /** Types defined by an application or a protocol. */
    Application = 0b01,
    /** Tags whose meaning depends on where they are in a larger structure. */
    ContextSpecific = 0b10,
    /** Tags defined by one organization, with no standard meaning. */
    Private = 0b11,
}

/** The form of an encoding (X.690 8.1.2). */
export enum ContentTypes {
    /** The contents are the octets of the value. */
    Primitive = 0b0,
    /** The contents are other encodings. */
    Constructed = 0b1,
}

/** Tag numbers of the universal class (X.680 8.4, table 1). */
export enum UniversalTypes {
    EndOfContents = 0,
    Boolean = 1,
    Integer = 2,
    BitString = 3,
    OctetString = 4,
    Null = 5,
    ObjectIdentifier = 6,
    ObjectDescriptor = 7,
    External = 8,
    Real = 9,
    Enumerated = 10,
    EmbeddedPdv = 11,
    Utf8String = 12,
    RelativeOid = 13,
    Time = 14,
    Sequence = 16,
    Set = 17,
    NumericString = 18,
    PrintableString = 19,
    T61String = 20,
    VideotexString = 21,
    IA5String = 22,
    UtcTime = 23,
    GeneralizedTime = 24,
    GraphicString = 25,
    VisibleString = 26,
    GeneralString = 27,
    UniversalString = 28,
    CharacterString = 29,
    BmpString = 30,
    Date = 31,
    TimeOfDay = 32,
    DateTime = 33,
    Duration = 34,
    OidIri = 35,
    RelativeOidIri = 36,
}

/** Encoding rules of X.690. */
export enum EncodingRules {
    /**
     * Basic Encoding Rules. Decoded nodes keep their original form (identifier octets, non-minimal
     * or indefinite lengths, constructed strings), so unmodified data is encoded back byte for
     * byte. Built nodes get minimal definite lengths and primitive strings, as in DER, but SET and
     * SET OF components stay in the given order.
     */
    Ber = 0,
    /**
     * Distinguished Encoding Rules (X.690 10 and 11): definite minimal lengths, primitive strings,
     * SET and SET OF components sorted.
     */
    Der = 1,
    /**
     * Canonical Encoding Rules (X.690 9 and 11): indefinite length for constructed encodings,
     * strings longer than 1000 octets split in 1000-octet segments, SET and SET OF components sorted.
     */
    Cer = 2,
}

/** Options for the decoder: flags, to be combined with `|`. */
export enum DecodeOptions {
    /** No options. */
    None = 0b00000000,
    /** The data has only tags and lengths, without the values. */
    NoData = 0b00000001,
    /**
     * The data must follow the DER rules (X.690 10 and 11) that can be checked without a schema:
     * data that breaks them throws Asn1ParseError. The rules on contents are checked on universal
     * nodes only. Can't be combined with RequireCer.
     */
    RequireDer = 0b00000010,
    /**
     * The data must follow the CER rules (X.690 9 and 11) that can be checked without a schema:
     * data that breaks them throws Asn1ParseError. The rules on contents are checked on universal
     * nodes only. Can't be combined with RequireDer.
     */
    RequireCer = 0b00000100,
    /** With a schema: values must satisfy the constraints of their types. Without one, no effect. */
    CheckConstraints = 0b00001000,
    /**
     * The data is read where it is, without the copy the decoder otherwise makes of it: the nodes
     * refer to the given array, so it must not change while they are used.
     */
    NoCopy = 0b00010000,
    /**
     * The inner nodes of a node are read the first time Node.nodes is asked for, not when the data is
     * decoded: decoding large data costs what is looked at, not all of it. Data that is not valid is
     * found when the part that is not valid is read: the errors are those of decoding without the
     * option (Asn1ParseError, UnexpectedEndOfStreamError), thrown by Node.nodes and by what reads it
     * (searches, encode) instead of by decode. A part that is never read is never checked, also with
     * RequireDer and RequireCer, and its nodes are not counted in maxNodes. The nodes of an
     * indefinite-length encoding are read with it, to find where it ends. Decoding with a schema reads
     * every node it needs at once: there the option has no effect.
     */
    Lazy = 0b00100000,
}

/**
 * The name of a value of an enum, as it is written in messages; its number if it has no name.
 * @internal
 */
export function enumName(names: Record<number, string>, value: number): string {
    return names[value] ?? String(value);
}

/**
 * String types: primitive in DER, segmented in CER (X.690 9.2 and 10.2).
 * @internal
 */
export function isStringType(type: UniversalTypes): boolean {
    switch (type) {
        case UniversalTypes.BitString:
        case UniversalTypes.OctetString:
        case UniversalTypes.ObjectDescriptor:
        case UniversalTypes.Utf8String:
        case UniversalTypes.NumericString:
        case UniversalTypes.PrintableString:
        case UniversalTypes.T61String:
        case UniversalTypes.VideotexString:
        case UniversalTypes.IA5String:
        case UniversalTypes.UtcTime:
        case UniversalTypes.GeneralizedTime:
        case UniversalTypes.GraphicString:
        case UniversalTypes.VisibleString:
        case UniversalTypes.GeneralString:
        case UniversalTypes.UniversalString:
        case UniversalTypes.BmpString:
            return true;
        default:
            return false;
    }
}
