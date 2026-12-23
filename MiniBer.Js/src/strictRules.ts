/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { compareEncodings, compareTags } from "./encoder.js";
import { Asn1ParseError } from "./errors.js";
import { forMessage, hex2, noBytes } from "./internal.js";
import { Node, isPrintable } from "./node.js";
import { Classes, DecodeOptions, EncodingRules, UniversalTypes, enumName, isStringType } from "./types.js";

// Checks of the DER (X.690 10 and 11) and CER (X.690 9 and 11) restrictions, used by
// DecodeOptions.RequireDer and DecodeOptions.RequireCer.
//
// The BER rules that the lenient decoder doesn't enforce (short form for small tag numbers, form
// of the universal types, BOOLEAN/INTEGER/NULL lengths) are checked here as well, since DER and CER
// data must first of all be valid BER.

const CER_SEGMENT_SIZE = 1000;

/** The rules required by the options, or null for lenient decoding. */
export function rulesFromOptions(options: DecodeOptions): EncodingRules | null {
    const der = (options & DecodeOptions.RequireDer) !== 0;
    const cer = (options & DecodeOptions.RequireCer) !== 0;
    if (der && cer) {
        throw new RangeError("RequireDer and RequireCer can't be used together.");
    }
    return der ? EncodingRules.Der : cer ? EncodingRules.Cer : null;
}

/** Identifier and length octets. */
export function checkHeader(node: Node, rules: EncodingRules): void {
    if (node._identifierCount > 1) {
        if (node.tagNumber < 0b00011111) {
            fail(node, rules, "tag numbers below 31 must use a single identifier octet (8.1.2.2)");
        }
        if (node._identifierOctetAt(1) === 0x80) {
            fail(node, rules, "the tag number has a leading 0x80 octet (8.1.2.4.2 c)");
        }
    }
    if (node.indefiniteLength) {
        if (rules === EncodingRules.Der) {
            fail(node, rules, "lengths must use the definite form (10.1)");
        }
        return;
    }
    if (rules === EncodingRules.Cer && node.isConstructed) {
        fail(node, rules, "constructed encodings must use the indefinite length form (9.1)");
    }
    if (node._lengthOctetCount > 1 && (node.length < 0x80 || node._lengthOctetAt(1) === 0)) {
        fail(node, rules, `the length must use the minimum number of octets (${rules === EncodingRules.Der ? "10.1" : "9.1"})`);
    }
}

/**
 * Contents of a complete node (its inner nodes already checked).
 * @param data The decoded buffer.
 * @param baseOffset Offset of data[0] on the original data.
 */
export function checkContents(node: Node, rules: EncodingRules, data: Uint8Array, baseOffset: number): void {
    if (node.tagClass !== Classes.Universal) {
        // Without the schema, the type of a tagged node is unknown.
        return;
    }
    const type = node.tagNumber as UniversalTypes;
    switch (type) {
        case UniversalTypes.Boolean: {
            primitive(node, rules, "8.2.1");
            if (node.length !== 1) {
                fail(node, rules, "BOOLEAN must have one contents octet (8.2.1)");
            }
            const b = node.contents![0]!;
            if (b !== 0x00 && b !== 0xff) {
                fail(node, rules, `BOOLEAN TRUE must be 0xFF, found 0x${hex2(b)} (11.1)`);
            }
            break;
        }
        case UniversalTypes.Integer:
        case UniversalTypes.Enumerated:
            primitive(node, rules, "8.3.1");
            checkInteger(node, rules);
            break;
        case UniversalTypes.Null:
            primitive(node, rules, "8.8.1");
            if (node.length !== 0) {
                fail(node, rules, "NULL must have no contents (8.8.2)");
            }
            break;
        case UniversalTypes.ObjectIdentifier:
            primitive(node, rules, "8.19.1");
            node.readObjectIdentifier(); // no empty, truncated or 0x80-padded subidentifiers (8.19.2)
            break;
        case UniversalTypes.RelativeOid:
            primitive(node, rules, "8.20.1");
            node.readRelativeObjectIdentifier();
            break;
        case UniversalTypes.Real:
            primitive(node, rules, "8.5.1");
            checkReal(node, rules);
            break;
        case UniversalTypes.EndOfContents:
            // The reader consumes the end-of-contents of indefinite lengths: any other is out of place.
            fail(node, rules, "end-of-contents octets out of an indefinite-length encoding (8.1.5)");
            break;
        case UniversalTypes.Sequence:
            constructed(node, rules, "8.9.1");
            break;
        case UniversalTypes.Set:
            constructed(node, rules, "8.11.1");
            checkSetOrder(node, rules, data, baseOffset);
            break;
        case UniversalTypes.UtcTime:
            checkString(node, rules, type);
            checkUtcTime(node, rules);
            break;
        case UniversalTypes.GeneralizedTime:
            checkString(node, rules, type);
            checkGeneralizedTime(node, rules);
            break;
        case UniversalTypes.External:
            constructed(node, rules, "8.18.1");
            break;
        case UniversalTypes.EmbeddedPdv:
            constructed(node, rules, "8.17.1");
            break;
        case UniversalTypes.CharacterString:
            constructed(node, rules, "8.24.1");
            break;
        case UniversalTypes.Time:
        case UniversalTypes.Date:
        case UniversalTypes.TimeOfDay:
        case UniversalTypes.DateTime:
        case UniversalTypes.Duration:
            primitive(node, rules, "8.26");
            checkTimeText(node, rules, type, node.contents!);
            break;
        case UniversalTypes.OidIri:
        case UniversalTypes.RelativeOidIri:
            primitive(node, rules, type === UniversalTypes.OidIri ? "8.21.1" : "8.22.1");
            checkIri(node, rules, type);
            break;
        default:
            if (isStringType(type)) {
                checkString(node, rules, type);
                checkCharacters(node, rules, type);
            } else {
                fail(node, rules, `universal tag number ${node.tagNumber} is not assigned (X.680, table 1)`);
            }
            break;
    }
}

/**
 * With DecodeOptions.NoData the data holds identifier and length octets alone: what they say by
 * themselves is checked as when the contents are there (the form of the universal types, the
 * lengths that are fixed or can't be zero, end-of-contents octets out of place).
 * @param open How many indefinite lengths are waiting for their end-of-contents octets.
 * @returns How many are waiting after this node.
 */
export function checkWithoutContents(node: Node, rules: EncodingRules, open: number): number {
    if (node.indefiniteLength && node.isConstructed) {
        open++;
    }
    if (node.tagClass !== Classes.Universal) {
        return open;
    }
    const type = node.tagNumber as UniversalTypes;
    switch (type) {
        case UniversalTypes.Boolean:
            primitive(node, rules, "8.2.1");
            if (node.length !== 1) {
                fail(node, rules, "BOOLEAN must have one contents octet (8.2.1)");
            }
            break;
        case UniversalTypes.Integer:
        case UniversalTypes.Enumerated:
            primitive(node, rules, "8.3.1");
            if (node.length === 0) {
                fail(node, rules, "INTEGER must have at least one contents octet (8.3.1)");
            }
            break;
        case UniversalTypes.Null:
            primitive(node, rules, "8.8.1");
            if (node.length !== 0) {
                fail(node, rules, "NULL must have no contents (8.8.2)");
            }
            break;
        case UniversalTypes.ObjectIdentifier:
            primitive(node, rules, "8.19.1");
            if (node.length === 0) {
                node.readObjectIdentifier(); // the error of a value without contents
            }
            break;
        case UniversalTypes.RelativeOid:
            primitive(node, rules, "8.20.1");
            if (node.length === 0) {
                node.readRelativeObjectIdentifier();
            }
            break;
        case UniversalTypes.Real:
            primitive(node, rules, "8.5.1");
            break;
        case UniversalTypes.EndOfContents:
            // The two octets 00 00 that end an indefinite length; anything else is out of place.
            if (node.isConstructed || node.indefiniteLength || node.length !== 0 || node._lengthOctetCount !== 1 ||
                node._identifierCount !== 1 || open === 0) {
                fail(node, rules, "end-of-contents octets out of an indefinite-length encoding (8.1.5)");
            }
            open--;
            break;
        case UniversalTypes.Sequence:
            constructed(node, rules, "8.9.1");
            break;
        case UniversalTypes.Set:
            constructed(node, rules, "8.11.1");
            break;
        case UniversalTypes.External:
            constructed(node, rules, "8.18.1");
            break;
        case UniversalTypes.EmbeddedPdv:
            constructed(node, rules, "8.17.1");
            break;
        case UniversalTypes.CharacterString:
            constructed(node, rules, "8.24.1");
            break;
        case UniversalTypes.Time:
        case UniversalTypes.Date:
        case UniversalTypes.TimeOfDay:
        case UniversalTypes.DateTime:
        case UniversalTypes.Duration:
            primitive(node, rules, "8.26");
            if (node.length === 0) {
                checkTimeText(node, rules, type, noBytes());
            }
            break;
        case UniversalTypes.OidIri:
        case UniversalTypes.RelativeOidIri:
            primitive(node, rules, type === UniversalTypes.OidIri ? "8.21.1" : "8.22.1");
            break;
        default:
            if (!isStringType(type)) {
                fail(node, rules, `universal tag number ${node.tagNumber} is not assigned (X.680, table 1)`);
            }
            if (node.isConstructed) {
                if (rules === EncodingRules.Der) {
                    fail(node, rules, "strings must use the primitive form (10.2)");
                }
                break; // CER: the segments are not there to be counted
            }
            if (rules === EncodingRules.Cer && node.length > CER_SEGMENT_SIZE) {
                fail(node, rules, "strings longer than 1000 octets must be constructed (9.2)");
            }
            if (type === UniversalTypes.BitString && node.length === 0) {
                fail(node, rules, "BIT STRING must have the unused bits octet (8.6.2)");
            }
            break;
    }
    return open;
}

/**
 * X.690 8.26: TIME, DATE, TIME-OF-DAY, DATE-TIME and DURATION are the characters of their value
 * notation, which are visible ones and never none. The value itself is not read.
 */
function checkTimeText(node: Node, rules: EncodingRules, type: UniversalTypes, contents: Uint8Array): void {
    let valid = contents.length > 0;
    for (const b of contents) {
        valid &&= b >= 0x21 && b <= 0x7e;
    }
    if (!valid) {
        fail(node, rules, `the contents are not a valid ${enumName(UniversalTypes, type)} (X.690 8.26)`);
    }
}

const strictUtf8 = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });

/** X.690 8.21 and 8.22: OID-IRI and RELATIVE-OID-IRI are UTF-8 text. The value itself is not read. */
function checkIri(node: Node, rules: EncodingRules, type: UniversalTypes): void {
    try {
        strictUtf8.decode(node.contents!);
    } catch {
        fail(node, rules, `the contents are not a valid ${enumName(UniversalTypes, type)} (X.690 ${type === UniversalTypes.OidIri ? "8.21" : "8.22"})`);
    }
}

/**
 * X.690 11.3: a binary REAL uses base 2, no scaling factor, an odd mantissa and the exponent in
 * the fewest octets; a decimal one is written in one way alone (11.3.2).
 */
function checkReal(node: Node, rules: EncodingRules): void {
    const c = node.contents!;
    if (c.length === 0) {
        return; // zero
    }
    const first = c[0]!;
    if ((first & 0x80) === 0) {
        if ((first & 0x40) !== 0) {
            // Special values: one octet, checked when the value is read.
            node.readReal();
            return;
        }
        if (first !== 0x03) {
            fail(node, rules, "a decimal REAL must use the NR3 form (11.3.2)");
        }
        if (!isCanonicalDecimal(c)) {
            fail(node, rules, "a decimal REAL must be written as mantissa, \".E\" and exponent, with no digit, sign or space that can be left out (11.3.2)");
        }
        node.readReal();
        return;
    }
    if ((first & 0x30) !== 0) {
        fail(node, rules, "a binary REAL must use base 2 (11.3.1)");
    }
    if ((first & 0x0c) !== 0) {
        fail(node, rules, "a binary REAL must not use a scaling factor (11.3.1)");
    }
    node.readReal(); // the octets are all there
    const format = first & 0x03;
    const exponentStart = format === 3 ? 2 : 1;
    const exponentLength = format === 3 ? c[1]! : format + 1;
    // 8.5.7.4: one, two or three exponent octets have their own formats; the fourth only for more.
    const minimalFormat = format === 3 ? exponentLength > 3 : true;
    const minimalExponent = exponentLength === 1 ||
        !((c[exponentStart] === 0x00 && (c[exponentStart + 1]! & 0x80) === 0) ||
            (c[exponentStart] === 0xff && (c[exponentStart + 1]! & 0x80) !== 0));
    if (!minimalFormat || !minimalExponent) {
        fail(node, rules, "the exponent of a REAL must use the minimum number of octets (11.3.1)");
    }
    const mantissaStart = exponentStart + exponentLength;
    if (c[mantissaStart] === 0x00 || (c[c.length - 1]! & 0x01) === 0) {
        fail(node, rules, "the mantissa of a REAL must be odd, without leading zero octets (11.3.1)");
    }
}

/**
 * X.690 11.3.2: after the first octet, [-] digits ".E" exponent. The mantissa has no leading zeros
 * and doesn't end with 0 (zero is a REAL without contents); the exponent is "+0", or [-] digits
 * without leading zeros.
 */
function isCanonicalDecimal(c: Uint8Array): boolean {
    const isDigit = (index: number) => index < c.length && c[index]! >= 0x30 && c[index]! <= 0x39;
    let pos = 1;
    if (c[pos] === 0x2d) pos++;
    const mantissa = pos;
    while (isDigit(pos)) pos++;
    if (pos === mantissa || c[mantissa] === 0x30 || c[pos - 1] === 0x30) {
        return false;
    }
    if (pos + 1 >= c.length || c[pos] !== 0x2e || c[pos + 1] !== 0x45) {
        return false;
    }
    pos += 2;
    if (c.length - pos === 2 && c[pos] === 0x2b && c[pos + 1] === 0x30) {
        return true;
    }
    if (c[pos] === 0x2d) pos++;
    const exponent = pos;
    while (isDigit(pos)) pos++;
    return pos === c.length && pos > exponent && c[exponent] !== 0x30;
}

function checkInteger(node: Node, rules: EncodingRules): void {
    const c = node.contents!;
    if (c.length === 0) {
        fail(node, rules, "INTEGER must have at least one contents octet (8.3.1)");
    }
    if (c.length > 1 &&
        ((c[0] === 0x00 && (c[1]! & 0x80) === 0) ||
            (c[0] === 0xff && (c[1]! & 0x80) !== 0))) {
        fail(node, rules, "INTEGER must use the minimum number of octets (8.3.2)");
    }
}

/** Strings: primitive in DER; in CER primitive up to 1000 octets, otherwise 1000-octet segments. */
function checkString(node: Node, rules: EncodingRules, type: UniversalTypes): void {
    const bitString = type === UniversalTypes.BitString;
    if (!node.isConstructed) {
        if (rules === EncodingRules.Cer && node.length > CER_SEGMENT_SIZE) {
            fail(node, rules, "strings longer than 1000 octets must be constructed (9.2)");
        }
        if (bitString) {
            checkUnusedBits(node, rules, node.contents!);
        }
        return;
    }
    if (rules === EncodingRules.Der) {
        fail(node, rules, "strings must use the primitive form (10.2)");
    }
    // CER 9.2: primitive segments, 1000 octets each but the last. They are BIT STRINGs for a
    // BIT STRING and OCTET STRINGs for the other types (8.6.4, 8.7.3, 8.23.6).
    const segmentType = bitString ? UniversalTypes.BitString : UniversalTypes.OctetString;
    const segments = node.nodes?.toArray() ?? [];
    let total = bitString ? 1 : 0;
    for (let i = 0; i < segments.length; i++) {
        const segment = segments[i]!;
        if (segment.isConstructed || segment.tagClass !== Classes.Universal || segment.tagNumber !== segmentType) {
            fail(segment, rules,
                `segments of a constructed ${enumName(UniversalTypes, type)} must be primitive ${enumName(UniversalTypes, segmentType)} (9.2)`);
        }
        if (i < segments.length - 1 && segment.length !== CER_SEGMENT_SIZE) {
            fail(segment, rules, `every segment but the last must have 1000 contents octets, found ${segment.length} (9.2)`);
        }
        if (bitString) {
            const c = segment.contents!;
            if (c.length === 0 || (i < segments.length - 1 && c[0] !== 0)) {
                fail(segment, rules, "only the last BIT STRING segment can have unused bits (8.6.4)");
            }
            if (i === segments.length - 1) {
                checkUnusedBits(segment, rules, c);
            }
            total += c.length - 1;
        } else {
            total += segment.length;
        }
    }
    if (total <= CER_SEGMENT_SIZE) {
        fail(node, rules, "strings of up to 1000 octets must be primitive (9.2)");
    }
    const last = segments[segments.length - 1]!;
    if (last.length === (bitString ? 1 : 0)) {
        // The same value without this segment is the one way to write it.
        fail(last, rules, "the last segment must not be empty (9.2)");
    }
}

/**
 * The characters of the string types with a fixed character set (X.680 41, X.690 8.23). Not a rule
 * of DER or CER alone, but data asked to be strictly valid must not carry characters its type
 * can't hold. The other string types (T61String, GeneralString...) depend on escape sequences and
 * are not checked.
 */
function checkCharacters(node: Node, rules: EncodingRules, type: UniversalTypes): void {
    let allowed: ((ch: number) => boolean) | null;
    switch (type) {
        case UniversalTypes.Utf8String:
        case UniversalTypes.UniversalString:
            allowed = null; // the reader rejects invalid encodings
            break;
        case UniversalTypes.BmpString:
            allowed = ch => ch < 0xd800 || ch > 0xdfff;
            break;
        case UniversalTypes.NumericString:
            allowed = ch => (ch >= 0x30 && ch <= 0x39) || ch === 0x20;
            break;
        case UniversalTypes.PrintableString:
            allowed = isPrintable;
            break;
        case UniversalTypes.IA5String:
            allowed = ch => ch <= 0x7f;
            break;
        case UniversalTypes.VisibleString:
            allowed = ch => ch >= 0x20 && ch <= 0x7e;
            break;
        default:
            return;
    }
    let text: string;
    try {
        text = node.readString(type);
    } catch (error) {
        if (error instanceof Asn1ParseError) {
            fail(node, rules, `the contents are not a valid ${enumName(UniversalTypes, type)} (X.690 8.23)`);
        }
        throw error;
    }
    if (allowed === null) {
        return;
    }
    for (let i = 0; i < text.length; i++) {
        const ch = text.charCodeAt(i);
        if (!allowed(ch)) {
            fail(node, rules, `character 0x${hex2(ch)} is not allowed in ${enumName(UniversalTypes, type)} (X.680 41)`);
        }
    }
}

/** 11.2.1: unused bits of a BIT STRING are zero. */
function checkUnusedBits(node: Node, rules: EncodingRules, contents: Uint8Array): void {
    if (contents.length === 0) {
        fail(node, rules, "BIT STRING must have the unused bits octet (8.6.2)");
    }
    const unused = contents[0]!;
    if (unused > 7 || (contents.length === 1 && unused !== 0)) {
        fail(node, rules, `invalid number of unused bits: ${unused} (8.6.2)`);
    }
    if (unused > 0 && (contents[contents.length - 1]! & ((1 << unused) - 1)) !== 0) {
        fail(node, rules, "the unused bits of a BIT STRING must be zero (11.2.1)");
    }
}

/** 11.8: YYMMDDHHMMSSZ. */
function checkUtcTime(node: Node, rules: EncodingRules): void {
    const text = node.readString(UniversalTypes.UtcTime);
    if (text.length !== 13 || text[12] !== "Z" || !allDigits(text, 0, 12)) {
        fail(node, rules, `UTCTime must be YYMMDDHHMMSSZ, found ${forMessage(text)} (11.8)`);
    }
    node.readUtcTime(); // the date itself must be valid
}

/** 11.7: YYYYMMDDHHMMSS[.f]Z, fraction with a '.' and no trailing zeros. */
function checkGeneralizedTime(node: Node, rules: EncodingRules): void {
    const text = node.readString(UniversalTypes.GeneralizedTime);
    let valid = text.length >= 15 && text[text.length - 1] === "Z" && allDigits(text, 0, 14);
    if (valid && text.length > 15) {
        // ".digits" before the Z, at least one digit, the last one not zero.
        valid = text[14] === "." &&
            text.length > 16 &&
            allDigits(text, 15, text.length - 1) &&
            text[text.length - 2] !== "0";
    }
    if (!valid) {
        fail(node, rules, `GeneralizedTime must be YYYYMMDDHHMMSS[.f]Z without trailing zeros, found ${forMessage(text)} (11.7)`);
    }
    node.readGeneralizedTime(); // the date itself must be valid
}

/**
 * 10.3 and 11.6: SET components in tag order, or SET OF components in encoding order. Without the
 * schema SET and SET OF look the same, so either order is accepted.
 */
function checkSetOrder(node: Node, rules: EncodingRules, data: Uint8Array, baseOffset: number): void {
    const children = node.nodes?.toArray();
    if (children === undefined || children.length < 2) {
        return;
    }
    const encodings = children.map(c => rawEncoding(c, data, baseOffset));
    let byTag = true, byEncoding = true;
    for (let i = 1; i < children.length && (byTag || byEncoding); i++) {
        const tagOrder = compareTags(children[i - 1]!.tag, children[i]!.tag);
        const encodingOrder = compareEncodings(encodings[i - 1]!, encodings[i]!);
        if (tagOrder > 0 || (tagOrder === 0 && encodingOrder > 0)) byTag = false;
        if (encodingOrder > 0) byEncoding = false;
    }
    if (!byTag && !byEncoding) {
        fail(node, rules, "SET components must be in tag order, SET OF components in encoding order (10.3, 11.6)");
    }
}

/** The bytes of a decoded node, as found in the data. */
function rawEncoding(node: Node, data: Uint8Array, baseOffset: number): Uint8Array {
    const start = node.offset - baseOffset;
    const length = node._headerLength + node.length + (node.indefiniteLength ? 2 : 0);
    return data.subarray(start, start + length);
}

function primitive(node: Node, rules: EncodingRules, clause: string): void {
    if (node.isConstructed) {
        fail(node, rules, `${enumName(UniversalTypes, node.tagNumber)} must use the primitive form (${clause})`);
    }
}

function constructed(node: Node, rules: EncodingRules, clause: string): void {
    if (!node.isConstructed) {
        fail(node, rules, `${enumName(UniversalTypes, node.tagNumber)} must use the constructed form (${clause})`);
    }
}

function allDigits(text: string, start: number, end: number): boolean {
    for (let i = start; i < end; i++) {
        const c = text.charCodeAt(i);
        if (c < 0x30 || c > 0x39) return false;
    }
    return true;
}

function fail(node: Node, rules: EncodingRules, message: string): never {
    throw new Asn1ParseError(`Not valid ${enumName(EncodingRules, rules).toUpperCase()}: ${message} (offset ${node.offset}).`);
}
