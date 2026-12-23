/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { BitString } from "./bitString.js";
import { constructedContents } from "./encoder.js";
import { Asn1ParseError } from "./errors.js";
import { ByteWriter, DEFAULT_MAX_DEPTH, forMessage, hex2, hexOf, noBytes, sameBytes } from "./internal.js";
import { Tag } from "./tag.js";
import { Asn1Time, buildTime, fractionDigits, pad } from "./time.js";
import { identifierOctets, lengthOctets } from "./tlvWriter.js";
import { readNodes } from "./tlvReader.js";
import { Classes, ContentTypes, DecodeOptions, EncodingRules, UniversalTypes, enumName, isStringType } from "./types.js";

const utf8Decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });

/** @internal What reads the inner nodes of a node decoded with DecodeOptions.Lazy. */
export interface LazyReader {
    readInner(start: number, length: number): Nodes;
}
const utf8Encoder = new TextEncoder();

/**
 * A value of the data: tag, length and contents, and the nodes inside it if it is constructed.
 *
 * Nodes come from the decoder and from the factory methods (Node.create, Node.sequence...), and
 * don't change afterwards: what they say about themselves is always consistent. The readers
 * (readInteger, readString...) don't check the tag of the node, so they work on implicitly tagged
 * values too; invalid contents throw Asn1ParseError.
 */
export class Node {
    /** @internal */ _tagNumber = 0;
    /** @internal */ _tagClass: Classes = Classes.Universal;
    /** @internal */ _contentType: ContentTypes = ContentTypes.Primitive;
    // The inner nodes; or, for a node decoded with DecodeOptions.Lazy whose inner nodes have not been
    // read yet, what reads them (the same object for all the nodes of a decode that are at the same
    // depth: a node is no larger for it).
    private inner: Nodes | LazyReader | null = null;
    /** @internal */ _offset = 0;
    /** @internal */ _length = 0;
    /** @internal */ _indefiniteLength = false;
    /** @internal */ _noData = false;
    /** @internal */ _isSetOf = false;
    /** @internal */ _implicitBaseType: UniversalTypes | null = null;

    // Identifier and length octets of a decoded node stay in the decoded buffer: the arrays are
    // made only when asked for. So are the contents.
    private identifier: Uint8Array | null = null;
    private lengthBytes: Uint8Array | null = null;
    private headerSource: Uint8Array | null = null;
    private headerStart = 0;
    private identifierCount = 0;
    private lengthCount = 0;
    private contentBytes: Uint8Array | null = null;
    private source: Uint8Array | null = null;
    private contentsStart = 0;
    private contentsLength = 0;

    private constructor() {
    }

    /** @internal */
    static _make(): Node {
        return new Node();
    }

    /** The tag number (X.690 8.1.2). */
    get tagNumber(): number {
        return this._tagNumber;
    }

    /** Class of the node (X.690 8.1.2). */
    get tagClass(): Classes {
        return this._tagClass;
    }

    /** Tag of the node: class and number. */
    get tag(): Tag {
        return new Tag(this._tagClass, this._tagNumber);
    }

    /** Whether the encoding is primitive or constructed (X.690 8.1.2). */
    get contentType(): ContentTypes {
        return this._contentType;
    }

    /** True if contentType is Constructed. */
    get isConstructed(): boolean {
        return this._contentType === ContentTypes.Constructed;
    }

    /**
     * Inner nodes: null for a primitive node, and for a constructed node without contents. A node
     * decoded with DecodeOptions.Lazy reads its inner nodes the first time they are asked for: that
     * is when contents that are not valid throw Asn1ParseError or UnexpectedEndOfStreamError, as
     * decoding the data without the option does.
     */
    get nodes(): Nodes | null {
        return this._nodes;
    }

    /** @internal */
    get _nodes(): Nodes | null {
        const inner = this.inner;
        if (inner === null || inner instanceof Nodes) {
            return inner;
        }
        // Nothing is kept of contents that are not valid: asking again throws again.
        const read = inner.readInner(this.contentsStart, this.contentsLength);
        this.inner = read;
        return read;
    }

    /** @internal */
    set _nodes(value: Nodes | null) {
        this.inner = value;
    }

    /** @internal The inner nodes are in the contents, to be read when they are asked for. */
    _setInnerToRead(reader: LazyReader): void {
        this.inner = reader;
    }

    /** Offset of the node (its first identifier octet) on the original data. */
    get offset(): number {
        return this._offset;
    }

    /** Length of the contents (X.690 8.1.3). */
    get length(): number {
        return this._length;
    }

    /**
     * Whether the length was encoded in the indefinite form (first length octet 0x80, X.690
     * 8.1.3.6). When true, length is the length of the contents, without the end-of-contents octets.
     */
    get indefiniteLength(): boolean {
        return this._indefiniteLength;
    }

    /** The original identifier octets (X.690 8.1.2). Not to be changed. */
    get identifierOctets(): Uint8Array | null {
        if (this.identifier === null && this.headerSource !== null) {
            this.identifier = this.headerSource.slice(this.headerStart, this.headerStart + this.identifierCount);
        }
        return this.identifier;
    }

    /** The original length octets (X.690 8.1.3). Not to be changed. */
    get lengthOctets(): Uint8Array | null {
        if (this.lengthBytes === null && this.headerSource !== null) {
            const start = this.headerStart + this.identifierCount;
            this.lengthBytes = this.headerSource.slice(start, start + this.lengthCount);
        }
        return this.lengthBytes;
    }

    /** The contents octets (X.690 8.1.4): copied out of the decoded data the first time they are asked for. */
    get contents(): Uint8Array | null {
        if (this.contentBytes === null && this.source !== null) {
            this.contentBytes = this.source.slice(this.contentsStart, this.contentsStart + this.contentsLength);
        }
        return this.contentBytes;
    }

    // ---------------------------------------------------------------
    // What the other modules of the library set and ask.
    // ---------------------------------------------------------------

    /** Sets the identifier and length octets as a range of the decoded buffer, without copying it. @internal */
    _setHeader(data: Uint8Array, start: number, identifierOctetCount: number, lengthOctetCount: number): void {
        this.headerSource = data;
        this.headerStart = start;
        this.identifierCount = identifierOctetCount;
        this.lengthCount = lengthOctetCount;
        this.identifier = null;
        this.lengthBytes = null;
    }

    /** Sets the identifier and length octets of a node that is built. @internal */
    _setOctets(identifier: Uint8Array, length: Uint8Array | null): void {
        this.identifier = identifier;
        this.lengthBytes = length;
    }

    /** Sets the contents as a range of the decoded buffer, without copying it. @internal */
    _setContentsRange(data: Uint8Array, start: number, length: number): void {
        this.contentBytes = null;
        this.source = data;
        this.contentsStart = start;
        this.contentsLength = length;
    }

    /** @internal */
    _setContents(contents: Uint8Array | null): void {
        this.contentBytes = contents;
        this.source = null;
    }

    /** True for a node read from data by the decoder (not built with the factory methods). @internal */
    get _isDecoded(): boolean {
        return this.headerSource !== null;
    }

    /** Number of identifier octets, without making the array. @internal */
    get _identifierCount(): number {
        return this.identifier?.length ?? (this.headerSource !== null ? this.identifierCount : 0);
    }

    /** Number of length octets, without making the array. @internal */
    get _lengthOctetCount(): number {
        return this.lengthBytes?.length ?? (this.headerSource !== null ? this.lengthCount : 0);
    }

    /** @internal */
    _identifierOctetAt(index: number): number {
        return this.identifier !== null ? this.identifier[index]! : this.headerSource![this.headerStart + index]!;
    }

    /** @internal */
    _lengthOctetAt(index: number): number {
        return this.lengthBytes !== null
            ? this.lengthBytes[index]!
            : this.headerSource![this.headerStart + this.identifierCount + index]!;
    }

    /** Number of identifier and length octets. @internal */
    get _headerLength(): number {
        return this._identifierCount + this._lengthOctetCount;
    }

    /**
     * The universal type whose encoding rules apply to this node: its own tag if universal,
     * otherwise the type it was implicitly tagged from (if known).
     * @internal
     */
    get _effectiveUniversalType(): UniversalTypes | null {
        return this._tagClass === Classes.Universal ? (this._tagNumber as UniversalTypes) : this._implicitBaseType;
    }

    /** @internal */
    _error(message: string): Asn1ParseError {
        return new Asn1ParseError(`${message.charAt(0).toUpperCase()}${message.substring(1)} (offset ${this._offset}).`);
    }

    toString(): string {
        const octets = this.identifierOctets;
        return `0x${hex2(this._tagNumber)} (${octets === null ? "" : hexOf(octets)}): ` +
            `Class=${enumName(Classes, this._tagClass)}, ContentType=${enumName(ContentTypes, this._contentType)}, Length=${this._length}`;
    }

    /**
     * Tries to read the contents as nodes: some types carry a whole encoding in a primitive value,
     * e.g. the OCTET STRING of an X.509 extension. The node itself is not changed.
     * @returns The nodes found in the contents; null if the contents are not valid TLVs.
     */
    tryParseSubNodes(decodeOptions: DecodeOptions = DecodeOptions.None): Nodes | null {
        try {
            // A decoded node: its contents are read where they are, in the buffer the node already
            // refers to, without copying them again.
            return this.source !== null
                ? readNodes(this.source, this.contentsStart, this.contentsLength, this._offset + this._headerLength,
                    decodeOptions | DecodeOptions.NoCopy, DEFAULT_MAX_DEPTH)
                : readNodes(this.contents, 0, this.contents?.length ?? 0, this._offset + this._headerLength,
                    decodeOptions, DEFAULT_MAX_DEPTH);
        } catch (error) {
            // The contents are not TLVs: that is the answer. Errors of the caller (invalid options)
            // are not caught.
            if (error instanceof Asn1ParseError) {
                return null;
            }
            throw error;
        }
    }

    // ---------------------------------------------------------------
    // Readers of the contents of universal types (X.690 8.2 to 8.26).
    // ---------------------------------------------------------------

    /** Reads a BOOLEAN (8.2): any non-zero octet is true. */
    readBoolean(): boolean {
        const c = this.primitiveContents("BOOLEAN");
        if (c.length !== 1) {
            throw this._error(`BOOLEAN must have 1 content octet, found ${c.length}`);
        }
        return c[0] !== 0;
    }

    /** Reads an INTEGER (8.3), of any size. */
    readInteger(): bigint {
        const c = this.primitiveContents("INTEGER");
        if (c.length === 0) {
            throw this._error("INTEGER must have at least 1 content octet");
        }
        return twosComplement(c, 0);
    }

    /** Reads an INTEGER (8.3) that must fit 32 bits with a sign. */
    readInt32(): number {
        const value = this.readInt64();
        if (value < -2147483648n || value > 2147483647n) {
            throw this._error(`INTEGER ${value} doesn't fit an Int32`);
        }
        return Number(value);
    }

    /** Reads an INTEGER (8.3) that must fit 64 bits with a sign. */
    readInt64(): bigint {
        const c = this.primitiveContents("INTEGER");
        const start = this.significantStart(c);
        // Checked before building the value: a huge INTEGER is never converted nor formatted.
        if (c.length - start > 8) {
            throw this._error(`INTEGER of ${c.length - start} octets doesn't fit an Int64`);
        }
        return twosComplement(c, start);
    }

    /**
     * Reads an INTEGER (8.3) as a number: it must be one a number holds exactly, from
     * Number.MIN_SAFE_INTEGER to Number.MAX_SAFE_INTEGER.
     */
    readNumber(): number {
        const c = this.primitiveContents("INTEGER");
        const start = this.significantStart(c);
        if (c.length - start > 7) {
            throw this._error(`INTEGER of ${c.length - start} octets doesn't fit a number`);
        }
        const value = twosComplement(c, start);
        if (value < BigInt(Number.MIN_SAFE_INTEGER) || value > BigInt(Number.MAX_SAFE_INTEGER)) {
            throw this._error(`INTEGER ${value} doesn't fit a number`);
        }
        return Number(value);
    }

    // Where the contents of an INTEGER begin, without the redundant sign octets BER allows.
    private significantStart(c: Uint8Array): number {
        if (c.length === 0) {
            throw this._error("INTEGER must have at least 1 content octet");
        }
        let start = 0;
        while (start < c.length - 1 &&
            ((c[start] === 0x00 && (c[start + 1]! & 0x80) === 0) ||
                (c[start] === 0xff && (c[start + 1]! & 0x80) !== 0))) {
            start++;
        }
        return start;
    }

    /** Reads an ENUMERATED (8.4), encoded as an INTEGER. */
    readEnumerated(): number {
        return this.readInt32();
    }

    /** Reads a NULL (8.8): contents must be empty. */
    readNull(): void {
        const c = this.primitiveContents("NULL");
        if (c.length !== 0) {
            throw this._error(`NULL must have no contents, found ${c.length} octets`);
        }
    }

    /** Reads a BIT STRING (8.6), primitive or constructed (BER segments). */
    readBitString(): BitString {
        if (!this.isConstructed) {
            return bitStringSegment(this.primitiveContents("BIT STRING"), this);
        }
        // 8.6.4: constructed form, segments of primitive BIT STRINGs; only the last one may have unused bits.
        const segments = this.primitiveSegments(UniversalTypes.BitString, null);
        const bytes = new ByteWriter();
        let unusedBits = 0;
        for (let i = 0; i < segments.length; i++) {
            const segment = bitStringSegment(segments[i]!.contents ?? noBytes(), segments[i]!);
            if (segment.unusedBits !== 0 && i !== segments.length - 1) {
                throw segments[i]!._error("only the last segment of a constructed BIT STRING can have unused bits");
            }
            bytes.pushBytes(segment.bytes);
            unusedBits = segment.unusedBits;
        }
        return new BitString(bytes.toBytes(), unusedBits);
    }

    /** Reads an OCTET STRING (8.7), primitive or constructed (BER segments, concatenated). */
    readOctetString(): Uint8Array {
        return this.segmentedContents(this._effectiveUniversalType);
    }

    /** Reads an OBJECT IDENTIFIER (8.19), in dotted notation (e.g. "1.2.840.113549"). */
    readObjectIdentifier(): string {
        return this.readOid(false);
    }

    /** Reads a RELATIVE-OID (8.20), in dotted notation (e.g. "8571.3.2"). */
    readRelativeObjectIdentifier(): string {
        return this.readOid(true);
    }

    /**
     * Maximum length of one OBJECT IDENTIFIER subidentifier (64 octets = 448 bits; a 128-bit UUID
     * arc takes 19). Longer ones throw, so a crafted value can't cost quadratic time.
     */
    static readonly maxOidSubidentifierOctets = 64;

    private readOid(relative: boolean): string {
        const typeName = relative ? "RELATIVE-OID" : "OBJECT IDENTIFIER";
        const c = this.primitiveContents(typeName);
        if (c.length === 0) {
            throw this._error(`${typeName} must have at least 1 content octet`);
        }
        let text = "";
        let i = 0;
        let first = true;
        while (i < c.length) {
            // 8.19.2: subidentifier, base 128, bit 8 set on all but the last octet, no leading 0x80.
            if (c[i] === 0x80) {
                throw this._error(`${typeName} subidentifier with a leading 0x80 octet`);
            }
            // Find the end of the subidentifier first, so its size is checked before decoding it.
            const start = i;
            while (i < c.length && (c[i]! & 0x80) !== 0) {
                i++;
            }
            if (i >= c.length) {
                throw this._error(`${typeName} ends inside a subidentifier`);
            }
            i++;
            const octets = i - start;
            if (octets > Node.maxOidSubidentifierOctets) {
                throw this._error(`${typeName} subidentifier of ${octets} octets is too long (maximum ${Node.maxOidSubidentifierOctets})`);
            }
            // Up to 7 octets (49 bits) fit a number exactly; longer ones (e.g. 128-bit UUID arcs) use bigint.
            let value: bigint;
            if (octets <= 7) {
                let small = 0;
                for (let j = start; j < i; j++) small = small * 128 + (c[j]! & 0x7f);
                value = BigInt(small);
            } else {
                value = 0n;
                for (let j = start; j < i; j++) value = (value << 7n) | BigInt(c[j]! & 0x7f);
            }
            if (first && !relative) {
                // 8.19.4: the first subidentifier encodes the first two arcs.
                if (value < 40n) {
                    text += `0.${value}`;
                } else if (value < 80n) {
                    text += `1.${value - 40n}`;
                } else {
                    text += `2.${value - 80n}`;
                }
            } else {
                if (!first) text += ".";
                text += value.toString();
            }
            first = false;
        }
        return text;
    }

    /**
     * Reads a character string: decoded as the given universal string type (useful for implicitly
     * tagged strings), or according to the universal tag of this node if none is given.
     *
     * One-octet types (IA5String, PrintableString, VisibleString, NumericString, T61String,
     * VideotexString, GraphicString, GeneralString, ObjectDescriptor, UTCTime, GeneralizedTime) are
     * decoded octet by octet as ISO 8859-1; this is exact for the ASCII-based types and an
     * approximation for T61String/VideotexString.
     */
    readString(stringType?: UniversalTypes): string {
        if (stringType === undefined) {
            if (this._tagClass !== Classes.Universal) {
                throw this._error(`${this.tag} is not a universal string type: use readString(UniversalTypes)`);
            }
            stringType = this._tagNumber as UniversalTypes;
        }
        const c = this.segmentedContents(stringType);
        switch (stringType) {
            case UniversalTypes.Utf8String:
                try {
                    return utf8Decoder.decode(c);
                } catch (error) {
                    throw this.invalidString(stringType, error);
                }
            case UniversalTypes.BmpString:
                if (c.length % 2 !== 0) throw this._error("BMPString length must be a multiple of 2");
                return this.utf16(c, stringType);
            case UniversalTypes.UniversalString:
                if (c.length % 4 !== 0) throw this._error("UniversalString length must be a multiple of 4");
                return this.utf32(c, stringType);
            case UniversalTypes.NumericString:
            case UniversalTypes.PrintableString:
            case UniversalTypes.IA5String:
            case UniversalTypes.VisibleString:
            case UniversalTypes.T61String:
            case UniversalTypes.VideotexString:
            case UniversalTypes.GraphicString:
            case UniversalTypes.GeneralString:
            case UniversalTypes.ObjectDescriptor:
            case UniversalTypes.UtcTime:
            case UniversalTypes.GeneralizedTime:
                return latin1(c, 0, c.length);
            default:
                throw this._error(`${enumName(UniversalTypes, stringType)} is not a character string type`);
        }
    }

    private invalidString(stringType: UniversalTypes, cause?: unknown): Asn1ParseError {
        return new Asn1ParseError(`Invalid ${enumName(UniversalTypes, stringType)} contents (offset ${this._offset}).`, { cause });
    }

    // UTF-16, big-endian: a surrogate without its pair is not text.
    private utf16(c: Uint8Array, stringType: UniversalTypes): string {
        const units = new Array<number>(c.length / 2);
        for (let i = 0; i < units.length; i++) {
            units[i] = (c[i * 2]! << 8) | c[i * 2 + 1]!;
        }
        for (let i = 0; i < units.length; i++) {
            const unit = units[i]!;
            if (unit >= 0xd800 && unit <= 0xdbff) {
                const next = units[i + 1];
                if (next === undefined || next < 0xdc00 || next > 0xdfff) throw this.invalidString(stringType);
                i++;
            } else if (unit >= 0xdc00 && unit <= 0xdfff) {
                throw this.invalidString(stringType);
            }
        }
        return fromCodeUnits(units);
    }

    // UTF-32, big-endian: only the characters of Unicode, and no surrogates.
    private utf32(c: Uint8Array, stringType: UniversalTypes): string {
        let text = "";
        for (let i = 0; i < c.length; i += 4) {
            const point = c[i]! * 0x1000000 + ((c[i + 1]! << 16) | (c[i + 2]! << 8) | c[i + 3]!);
            if (point > 0x10ffff || (point >= 0xd800 && point <= 0xdfff)) {
                throw this.invalidString(stringType);
            }
            text += String.fromCodePoint(point);
        }
        return text;
    }

    /**
     * Reads a UTCTime (X.680 47): YYMMDDhhmm[ss] followed by Z or a ±hhmm offset. Years 50-99 are
     * 1950-1999, 00-49 are 2000-2049 (RFC 5280 4.1.2.5.1).
     */
    readUtcTime(): Asn1Time {
        const p = new TimeParser(this.readString(UniversalTypes.UtcTime), this);
        const yy = p.digits(2);
        const year = yy < 50 ? 2000 + yy : 1900 + yy;
        const month = p.digits(2);
        const day = p.digits(2);
        const hour = p.digits(2);
        const minute = p.digits(2);
        const second = p.hasDigit ? p.digits(2) : 0;
        const offset = p.zone(true);
        p.end();
        return p.build(year, month, day, hour, minute, second, 0n, offset);
    }

    /**
     * Reads a GeneralizedTime (X.680 46): YYYYMMDDhh[mm[ss]][.fraction] optionally followed by Z or
     * a ±hh[mm] offset. A fraction applies to the last unit present. A value without Z or offset is
     * local time of an unknown zone: it is returned with offset 0.
     */
    readGeneralizedTime(): Asn1Time {
        const p = new TimeParser(this.readString(UniversalTypes.GeneralizedTime), this);
        const year = p.digits(4);
        const month = p.digits(2);
        const day = p.digits(2);
        const hour = p.digits(2);
        let minute = 0, second = 0;
        let unit = 36_000_000_000n; // an hour, in ticks
        if (p.hasDigit) {
            minute = p.digits(2);
            unit = 600_000_000n;
            if (p.hasDigit) {
                second = p.digits(2);
                unit = 10_000_000n;
            }
        }
        const fraction = p.fraction(unit);
        const offset = p.zone(false);
        p.end();
        return p.build(year, month, day, hour, minute, second, fraction, offset);
    }

    /** Contents of a type that must be primitive. */
    private primitiveContents(typeName: string): Uint8Array {
        if (this.isConstructed) {
            throw this._error(`${typeName} must use the primitive encoding`);
        }
        return this.contents ?? noBytes();
    }

    /** Contents of a string type: primitive, or constructed with primitive segments (8.7.3, 8.23.6). */
    private segmentedContents(stringType: UniversalTypes | null): Uint8Array {
        if (!this.isConstructed) {
            return this.contents ?? noBytes();
        }
        const bytes = new ByteWriter();
        for (const segment of this.primitiveSegments(UniversalTypes.OctetString, stringType)) {
            bytes.pushBytes(segment.contents ?? noBytes());
        }
        return bytes.toBytes();
    }

    /**
     * Primitive segments of a constructed string, in order (segments can be nested in BER).
     *
     * X.690 8.6.4, 8.7.3: the segments of a BIT STRING are BIT STRINGs, those of an OCTET STRING are
     * OCTET STRINGs; character strings are encoded as OCTET STRINGs (8.23.6). Segments carrying the
     * tag of the character string type itself are accepted too: some encoders write them. Anything
     * else is not a segment.
     */
    private primitiveSegments(segmentType: UniversalTypes, stringType: UniversalTypes | null): Node[] {
        const segmentTag = Tag.universal(segmentType);
        const own = stringType !== null && stringType !== UniversalTypes.BitString && isStringType(stringType)
            ? Tag.universal(stringType)
            : segmentTag;
        const ret: Node[] = [];
        for (const node of this._nodes?.descendants() ?? []) {
            const tag = node.tag;
            if (!tag.equals(segmentTag) && !tag.equals(own)) {
                throw node._error(`${tag} can't be a segment of a constructed ${enumName(UniversalTypes, stringType ?? segmentType)}`);
            }
            if (!node.isConstructed) {
                ret.push(node);
            }
        }
        return ret;
    }

    // ---------------------------------------------------------------
    // REAL values (X.690 8.5).
    // ---------------------------------------------------------------

    /**
     * Reads a REAL: the binary encodings in base 2, 8 and 16, the decimal ones (ISO 6093 NR1, NR2
     * and NR3) and the special values (infinities, NaN, minus zero). Values with more precision or
     * range than a number are rounded, to zero or to infinity at the extremes.
     */
    readReal(): number {
        const c = this.primitiveContents("REAL");
        if (c.length === 0) {
            return 0.0; // 8.5.2: plus zero
        }
        const first = c[0]!;
        if ((first & 0x80) !== 0) {
            return this.binaryReal(c);
        }
        if ((first & 0x40) !== 0) {
            // 8.5.9: special values, in one octet.
            if (c.length !== 1) {
                throw this._error("a special REAL value must have 1 content octet");
            }
            switch (first) {
                case 0x40: return Number.POSITIVE_INFINITY;
                case 0x41: return Number.NEGATIVE_INFINITY;
                case 0x42: return Number.NaN;
                case 0x43: return -0.0;
                default: throw this._error(`invalid special REAL value 0x${hex2(first)}`);
            }
        }
        // 8.5.8: decimal, a character string after the first octet (1, 2 or 3: the ISO 6093 form).
        if (first < 1 || first > 3) {
            throw this._error(`invalid decimal REAL form 0x${hex2(first)}`);
        }
        // ISO 6093 allows a comma as the decimal mark, and leading spaces.
        const text = trimWhiteSpace(latin1(c, 1, c.length)).replaceAll(",", ".");
        const value = text.length === 0 || text.length > 400 ? null : parseDecimal(text);
        if (value === null) {
            throw this._error("invalid decimal REAL value");
        }
        return value;
    }

    /**
     * 8.5.7: sign, base, scaling factor and exponent format in the first octet; then the exponent
     * (two's complement) and the mantissa N (unsigned): S × N × 2^F × B^E.
     */
    private binaryReal(c: Uint8Array): number {
        const first = c[0]!;
        const negative = (first & 0x40) !== 0;
        let baseBits: number;
        switch ((first >> 4) & 0x03) {
            case 0: baseBits = 1; break; // base 2
            case 1: baseBits = 3; break; // base 8
            case 2: baseBits = 4; break; // base 16
            default: throw this._error("reserved REAL base");
        }
        const scale = (first >> 2) & 0x03;
        let pos = 1;
        let exponentLength = (first & 0x03) + 1;
        if (exponentLength === 4) {
            if (c.length < 2) {
                throw this._error("REAL ends before its exponent");
            }
            exponentLength = c[1]!;
            pos = 2;
            if (exponentLength === 0) {
                throw this._error("REAL exponent of no octets");
            }
        }
        if (c.length < pos + exponentLength + 1) {
            throw this._error("REAL ends before its mantissa");
        }
        // An exponent beyond these bounds gives zero or infinity whatever the mantissa (which is
        // limited by the size of the data): no need for more than this.
        const limit = 2 ** 40;
        let exponent = (c[pos]! & 0x80) !== 0 ? -1 : 0;
        for (let i = 0; i < exponentLength; i++) {
            exponent = exponent * 256 + c[pos + i]!;
            if (exponent > limit) exponent = limit;
            if (exponent < -limit) exponent = -limit;
        }
        pos += exponentLength;

        // The mantissa, big-endian; only its 64 most significant bits matter for a number.
        let start = pos;
        while (start < c.length - 1 && c[start] === 0) start++;
        let mantissa = 0n;
        let dropped = 0;
        for (let i = start; i < c.length; i++) {
            if (mantissa >> 56n === 0n) {
                mantissa = (mantissa << 8n) | BigInt(c[i]!);
            } else {
                dropped += 8;
            }
        }
        if (mantissa === 0n) {
            return negative ? -0.0 : 0.0;
        }
        const power = exponent * baseBits + scale + dropped;
        const value = scaleByPowerOfTwo(Number(mantissa), power);
        return negative ? -value : value;
    }

    // ---------------------------------------------------------------
    // Factory methods: nodes with canonical (DER) contents, ready for the encoder.
    //
    // A built node looks like a node decoded from DER: identifierOctets, lengthOctets, length and
    // contents are set (for constructed nodes, contents is the DER encoding of the inner nodes,
    // computed when the node is created).
    // ---------------------------------------------------------------

    /** A primitive node with the given tag and contents. */
    static create(tag: Tag, contents: Uint8Array): Node;
    /** A constructed node with the given tag and inner nodes. */
    static create(tag: Tag, nodes: Iterable<Node>): Node;
    /** A constructed node with the given tag and inner nodes. */
    static create(tag: Tag, ...nodes: Node[]): Node;
    static create(tag: Tag, ...rest: unknown[]): Node {
        if (!(tag instanceof Tag)) {
            throw new TypeError("tag must be a Tag.");
        }
        if (rest.length === 1 && rest[0] instanceof Uint8Array) {
            return Node.createPrimitive(tag, rest[0]);
        }
        return Node.createConstructed(tag, innerNodes(rest), false);
    }

    private static createPrimitive(tag: Tag, contents: Uint8Array): Node {
        const node = new Node();
        node._tagClass = tag.tagClass;
        node._tagNumber = tag.number;
        node._contentType = ContentTypes.Primitive;
        // A copy: the node must not change when the caller's array does.
        node.contentBytes = contents.slice();
        node._length = contents.length;
        node._setOctets(identifierOctets(tag.tagClass, tag.number, false), lengthOctets(contents.length));
        return node;
    }

    private static createConstructed(tag: Tag, nodes: Iterable<Node>, isSetOf: boolean): Node {
        if (nodes == null || typeof (nodes as Iterable<Node>)[Symbol.iterator] !== "function") {
            throw new TypeError("nodes must be nodes, or a list of them.");
        }
        const children = [...nodes];
        if (children.some(n => !(n instanceof Node))) {
            throw new TypeError("Inner nodes can't be null.");
        }
        const node = new Node();
        node._tagClass = tag.tagClass;
        node._tagNumber = tag.number;
        node._contentType = ContentTypes.Constructed;
        node._nodes = Nodes._of(children);
        node._isSetOf = isSetOf;
        // Snapshot of the DER contents (SET components already sorted).
        const contents = constructedContents(node, EncodingRules.Der, 1);
        node.contentBytes = contents;
        node._length = contents.length;
        node._setOctets(identifierOctets(tag.tagClass, tag.number, true), lengthOctets(contents.length));
        return node;
    }

    /** SEQUENCE (and SEQUENCE OF) of the given nodes, in the given order. */
    static sequence(nodes: Iterable<Node>): Node;
    static sequence(...nodes: Node[]): Node;
    static sequence(...rest: unknown[]): Node {
        return Node.createConstructed(Tag.sequence, innerNodes(rest), false);
    }

    /** SET of the given nodes: DER and CER encode them in tag order. */
    static set(nodes: Iterable<Node>): Node;
    static set(...nodes: Node[]): Node;
    static set(...rest: unknown[]): Node {
        return Node.createConstructed(Tag.set, innerNodes(rest), false);
    }

    /** SET OF the given nodes: DER and CER encode them in the order of their encodings. */
    static setOf(nodes: Iterable<Node>): Node;
    static setOf(...nodes: Node[]): Node;
    static setOf(...rest: unknown[]): Node {
        return Node.createConstructed(Tag.set, innerNodes(rest), true);
    }

    /**
     * A copy of this node with its tag replaced ([n] IMPLICIT): same contents, same form. The copy
     * shares contents and nodes with this node.
     */
    implicit(tag: Tag): Node {
        const node = new Node();
        node._tagClass = tag.tagClass;
        node._tagNumber = tag.number;
        node._contentType = this._contentType;
        node._nodes = this._nodes;
        node.contentBytes = this.contents;
        node._length = this._length;
        const length = this.lengthOctets;
        node._setOctets(identifierOctets(tag.tagClass, tag.number, this.isConstructed), length === null ? null : length.slice());
        node._indefiniteLength = this._indefiniteLength;
        node._isSetOf = this._isSetOf;
        node._implicitBaseType = this._effectiveUniversalType;
        return node;
    }

    /** A constructed node with the given tag, wrapping this node ([n] EXPLICIT). */
    explicit(tag: Tag): Node {
        return Node.createConstructed(tag, [this], false);
    }

    /** A primitive node with the same tag and the given contents. */
    withContents(contents: Uint8Array): Node {
        if (!(contents instanceof Uint8Array)) {
            throw new TypeError("contents must be a Uint8Array.");
        }
        const node = Node.createPrimitive(this.tag, contents);
        node._implicitBaseType = this._implicitBaseType;
        return node;
    }

    /**
     * A constructed node with the same tag and the given inner nodes: the way to replace, add or
     * remove a node inside a tree. Length and contents are those of the new inner nodes.
     */
    withNodes(nodes: Iterable<Node>): Node;
    withNodes(...nodes: Node[]): Node;
    withNodes(...rest: unknown[]): Node {
        const node = Node.createConstructed(this.tag, innerNodes(rest), this._isSetOf);
        node._implicitBaseType = this._implicitBaseType;
        return node;
    }

    /** BOOLEAN: TRUE is 0xFF, FALSE is 0x00 (X.690 11.1). */
    static boolean(value: boolean): Node {
        return Node.createPrimitive(Tag.boolean, Uint8Array.of(value ? 0xff : 0x00));
    }

    /** INTEGER, in the minimum number of octets (X.690 8.3). A number must be a whole one that a number holds exactly. */
    static integer(value: bigint | number): Node {
        return Node.createPrimitive(Tag.integer, integerContents(toBigInt(value)));
    }

    /** ENUMERATED (X.690 8.4). */
    static enumerated(value: number): Node {
        if (!Number.isInteger(value) || value < -2147483648 || value > 2147483647) {
            throw new RangeError("An ENUMERATED value must be a whole number of 32 bits.");
        }
        return Node.createPrimitive(Tag.enumerated, integerContents(BigInt(value)));
    }

    /** NULL. */
    static null(): Node {
        return Node.createPrimitive(Tag.null, noBytes());
    }

    /** BIT STRING. Unused bits are written as zeros (X.690 11.2.1). */
    static bitString(value: BitString): Node;
    static bitString(bytes: Uint8Array, unusedBits?: number): Node;
    static bitString(value: BitString | Uint8Array, unusedBits = 0): Node {
        const bits = value instanceof BitString ? value : new BitString(value, unusedBits);
        const contents = new Uint8Array(bits.bytes.length + 1);
        contents[0] = bits.unusedBits;
        contents.set(bits.bytes, 1);
        if (bits.unusedBits > 0) {
            contents[contents.length - 1]! &= 0xff << bits.unusedBits;
        }
        return Node.createPrimitive(Tag.bitString, contents);
    }

    /** OCTET STRING. */
    static octetString(value: Uint8Array): Node {
        if (!(value instanceof Uint8Array)) {
            throw new TypeError("value must be a Uint8Array.");
        }
        return Node.createPrimitive(Tag.octetString, value);
    }

    /** OBJECT IDENTIFIER, from dotted notation (e.g. "1.2.840.113549"). */
    static objectIdentifier(value: string): Node {
        return Node.createPrimitive(Tag.objectIdentifier, oidContents(value, false));
    }

    /** RELATIVE-OID, from dotted notation (e.g. "8571.3.2"). */
    static relativeObjectIdentifier(value: string): Node {
        return Node.createPrimitive(Tag.universal(UniversalTypes.RelativeOid), oidContents(value, true));
    }

    /** UTF8String. */
    static utf8String(value: string): Node {
        return Node.string(UniversalTypes.Utf8String, value);
    }

    /** PrintableString (A-Z a-z 0-9 space ' ( ) + , - . / : = ?). */
    static printableString(value: string): Node {
        return Node.string(UniversalTypes.PrintableString, value);
    }

    /** IA5String (ASCII). */
    static ia5String(value: string): Node {
        return Node.string(UniversalTypes.IA5String, value);
    }

    /**
     * A character string of the given universal type. The one-octet types are written as ISO
     * 8859-1, like readString() reads them; NumericString, PrintableString, IA5String and
     * VisibleString are checked against their character sets.
     */
    static string(stringType: UniversalTypes, value: string): Node {
        if (typeof value !== "string") {
            throw new TypeError("value must be a string.");
        }
        return Node.createPrimitive(Tag.universal(stringType), stringContents(stringType, value));
    }

    /** UTCTime, in the DER form YYMMDDhhmmssZ (converted to UTC). Years 1950 to 2049 only. */
    static utcTime(value: Date | Asn1Time): Node {
        const utc = (value instanceof Asn1Time ? value : Asn1Time.fromDate(value)).date;
        const year = utc.getUTCFullYear();
        if (year < 1950 || year > 2049) {
            throw new RangeError("UTCTime covers years 1950 to 2049: use GeneralizedTime.");
        }
        return Node.string(UniversalTypes.UtcTime, pad(year % 100, 2) + monthToSecond(utc) + "Z");
    }

    /**
     * GeneralizedTime, in the DER form YYYYMMDDhhmmss[.f]Z (converted to UTC, fraction without
     * trailing zeros, X.690 11.7).
     */
    static generalizedTime(value: Date | Asn1Time): Node {
        const time = value instanceof Asn1Time ? value : Asn1Time.fromDate(value);
        const utc = time.date;
        let text = pad(utc.getUTCFullYear(), 4) + monthToSecond(utc);
        const fraction = time.fractionTicks;
        if (fraction !== 0) {
            text += "." + fractionDigits(fraction);
        }
        return Node.string(UniversalTypes.GeneralizedTime, text + "Z");
    }

    /**
     * REAL, in the form DER and CER require (X.690 11.3): base 2, with an odd mantissa and the
     * exponent in the fewest octets; zero has no contents, infinities, NaN and minus zero have
     * their special octet.
     */
    static real(value: number): Node {
        if (typeof value !== "number") {
            throw new TypeError("value must be a number.");
        }
        const tag = Tag.universal(UniversalTypes.Real);
        if (Number.isNaN(value)) return Node.createPrimitive(tag, Uint8Array.of(0x42));
        if (value === Number.POSITIVE_INFINITY) return Node.createPrimitive(tag, Uint8Array.of(0x40));
        if (value === Number.NEGATIVE_INFINITY) return Node.createPrimitive(tag, Uint8Array.of(0x41));
        const view = new DataView(new ArrayBuffer(8));
        view.setFloat64(0, value);
        const bits = view.getBigUint64(0);
        const negative = bits >> 63n !== 0n;
        if (value === 0) {
            return Node.createPrimitive(tag, negative ? Uint8Array.of(0x43) : noBytes());
        }
        // IEEE 754: 1 sign bit, 11 exponent bits, 52 fraction bits.
        const biased = Number((bits >> 52n) & 0x7ffn);
        let mantissa = bits & 0xfffffffffffffn;
        let exponent: number;
        if (biased === 0) {
            exponent = -1074; // subnormal
        } else {
            mantissa |= 1n << 52n;
            exponent = biased - 1075;
        }
        // 11.3.1: the mantissa is odd.
        while ((mantissa & 1n) === 0n) {
            mantissa >>= 1n;
            exponent++;
        }
        const exponentOctets = integerContents(BigInt(exponent)); // two's complement, minimal: 1 or 2 octets
        const contents = new ByteWriter(12);
        contents.push(0x80 | (negative ? 0x40 : 0) | (exponentOctets.length - 1));
        contents.pushBytes(exponentOctets);
        let mantissaOctets = 0;
        for (let m = mantissa; m !== 0n; m >>= 8n) mantissaOctets++;
        for (let i = mantissaOctets - 1; i >= 0; i--) {
            contents.push(Number((mantissa >> BigInt(8 * i)) & 0xffn));
        }
        return Node.createPrimitive(tag, contents.toBytes());
    }
}

/**
 * A read-only list of nodes: what the decoder returns, and the inner nodes of a constructed node.
 * Nodes don't change once made: to change a tree, build a new one with the factory methods of
 * Node, or with Node.withNodes and Node.withContents.
 */
export class Nodes implements Iterable<Node> {
    private readonly items: Node[];

    private constructor(items: Node[]) {
        this.items = items;
    }

    /** @internal */
    static _of(items: Node[]): Nodes {
        return new Nodes(items);
    }

    /** An empty list. */
    static readonly empty = new Nodes([]);

    /** @internal */
    _add(node: Node): void {
        this.items.push(node);
    }

    /** Number of nodes (inner nodes not counted). */
    get length(): number {
        return this.items.length;
    }

    /** The node at the given position; undefined if there is none. */
    get(index: number): Node | undefined {
        return this.items[index];
    }

    /** The nodes as an array: a copy, to do with as one likes. */
    toArray(): Node[] {
        return this.items.slice();
    }

    [Symbol.iterator](): IterableIterator<Node> {
        return this.items[Symbol.iterator]();
    }

    /**
     * The nodes with a tag number, whatever their class; or with given identifier octets; or with a
     * tag (class and number). Also among the inner nodes if recursive.
     */
    search(tagNumber: number, recursive?: boolean): Nodes;
    search(identifierOctets: Uint8Array | readonly number[], recursive?: boolean): Nodes;
    search(tag: Tag, recursive?: boolean): Nodes;
    search(what: number | Uint8Array | readonly number[] | Tag, recursive = false): Nodes {
        let wanted: (node: Node) => boolean;
        if (typeof what === "number") {
            wanted = n => n.tagNumber === what;
        } else if (what instanceof Tag) {
            wanted = n => n.tagClass === what.tagClass && n.tagNumber === what.number;
        } else if (what instanceof Uint8Array || Array.isArray(what)) {
            wanted = n => {
                const octets = n.identifierOctets;
                return octets !== null && sameBytes(octets, what as ArrayLike<number>);
            };
        } else {
            throw new TypeError("Search for a tag number, identifier octets or a Tag.");
        }
        const found: Node[] = [];
        for (const node of this.scope(recursive)) {
            if (wanted(node)) found.push(node);
        }
        return new Nodes(found);
    }

    /** The first node with the given tag, or null. */
    first(tag: Tag, recursive = false): Node | null {
        for (const node of this.scope(recursive)) {
            if (node.tagClass === tag.tagClass && node.tagNumber === tag.number) return node;
        }
        return null;
    }

    /** All the nodes and their inner nodes, depth-first in document order. */
    *descendants(): IterableIterator<Node> {
        // Explicit stack: no recursion, whatever the depth.
        const stack: { items: Node[]; next: number }[] = [{ items: this.items, next: 0 }];
        while (stack.length > 0) {
            const current = stack[stack.length - 1]!;
            if (current.next >= current.items.length) {
                stack.pop();
                continue;
            }
            const node = current.items[current.next++]!;
            yield node;
            const inner = node.nodes;
            if (inner !== null && inner.items.length > 0) {
                stack.push({ items: inner.items, next: 0 });
            }
        }
    }

    /**
     * Searches a node on a path of indexes: searchPath(4, 0, 0) is get(4).nodes.get(0).nodes.get(0).
     * @returns The node, or null if the path is empty or an index doesn't exist.
     */
    searchPath(...path: number[]): Node | null {
        let node: Node | null = null;
        let current: Nodes | null = this;
        for (const index of path) {
            if (current === null || !Number.isInteger(index) || index < 0 || index >= current.items.length) {
                return null;
            }
            node = current.items[index]!;
            current = node.nodes;
        }
        return node;
    }

    private scope(recursive: boolean): Iterable<Node> {
        return recursive ? this.descendants() : this.items;
    }
}

// ---------------------------------------------------------------
// Contents.
// ---------------------------------------------------------------

// The nodes given to a method that takes them one by one or as one list.
function innerNodes(rest: unknown[]): Iterable<Node> {
    if (rest.length === 1 && !(rest[0] instanceof Node)) {
        return rest[0] as Iterable<Node>;
    }
    return rest as Node[];
}

function toBigInt(value: bigint | number): bigint {
    if (typeof value === "bigint") {
        return value;
    }
    if (typeof value !== "number" || !Number.isSafeInteger(value)) {
        throw new RangeError("An INTEGER value must be a bigint, or a whole number that a number holds exactly.");
    }
    return BigInt(value);
}

const hexOfOctet: readonly string[] = Array.from({ length: 256 }, (_, octet) => octet.toString(16).padStart(2, "0"));

/** Big-endian two's complement, from a position to the end. */
function twosComplement(c: Uint8Array, start: number): bigint {
    let value = 0n;
    if (c.length - start <= 16) {
        for (let i = start; i < c.length; i++) {
            value = (value << 8n) | BigInt(c[i]!);
        }
    } else {
        // A shift for every octet takes a time that grows with the square of the length: a long
        // value is read from its hexadecimal digits, all at once.
        const digits: string[] = ["0x"];
        for (let i = start; i < c.length; i++) {
            digits.push(hexOfOctet[c[i]!]!);
        }
        value = BigInt(digits.join(""));
    }
    return (c[start]! & 0x80) !== 0 ? value - (1n << BigInt(8 * (c.length - start))) : value;
}

/**
 * The contents of an INTEGER: big-endian two's complement, in the fewest octets.
 * @internal
 */
export function integerContents(value: bigint): Uint8Array {
    // The octets are taken from the hexadecimal digits, all at once: a shift for every octet takes
    // a time that grows with the square of the length. A negative value is the complement of
    // -value - 1, which has the same number of octets.
    const negative = value < 0n;
    let digits = (negative ? -value - 1n : value).toString(16);
    if (digits.length % 2 !== 0) digits = "0" + digits;
    // An octet more when the first bit is set: it is the bit of the sign.
    const extra = hexDigit(digits.charCodeAt(0)) >= 8 ? 1 : 0;
    const ret = new Uint8Array(extra + digits.length / 2);
    for (let i = 0; i < digits.length; i += 2) {
        ret[extra + i / 2] = (hexDigit(digits.charCodeAt(i)) << 4) | hexDigit(digits.charCodeAt(i + 1));
    }
    if (negative) {
        for (let i = 0; i < ret.length; i++) ret[i] = ret[i]! ^ 0xff;
    }
    return ret;
}

/** The value of a hexadecimal digit as BigInt.toString(16) writes it: 0-9, a-f. */
function hexDigit(code: number): number {
    return code <= 0x39 ? code - 0x30 : code - 0x57;
}

function bitStringSegment(c: Uint8Array, node: Node): BitString {
    if (c.length === 0) {
        throw node._error("BIT STRING must have at least the unused bits octet");
    }
    const unusedBits = c[0]!;
    if (unusedBits > 7 || (c.length === 1 && unusedBits !== 0)) {
        throw node._error(`invalid BIT STRING unused bits: ${unusedBits}`);
    }
    return new BitString(c.slice(1), unusedBits);
}

function oidContents(value: string, relative: boolean): Uint8Array {
    if (typeof value !== "string") {
        throw new TypeError("value must be a string.");
    }
    const typeName = relative ? "RELATIVE-OID" : "OBJECT IDENTIFIER";
    const invalid = () => new RangeError(`Invalid ${typeName} "${value}".`);
    const parts = value.split(".");
    const arcs: bigint[] = [];
    for (const part of parts) {
        if (!/^[0-9]+$/.test(part) || (part.length > 1 && part[0] === "0")) {
            throw invalid();
        }
        arcs.push(BigInt(part));
    }
    let subidentifiers: bigint[];
    if (relative) {
        subidentifiers = arcs;
    } else {
        // X.660: first arc 0, 1 or 2; under 0 and 1, the second arc is at most 39.
        if (arcs.length < 2 || arcs[0]! > 2n || (arcs[0]! < 2n && arcs[1]! > 39n)) {
            throw invalid();
        }
        subidentifiers = [arcs[0]! * 40n + arcs[1]!, ...arcs.slice(2)];
    }
    const ret = new ByteWriter();
    for (const sub of subidentifiers) {
        const groups: number[] = [];
        let v = sub;
        do {
            groups.push(Number(v & 0x7fn));
            v >>= 7n;
        } while (v > 0n);
        if (groups.length > Node.maxOidSubidentifierOctets) {
            throw new RangeError(`${typeName} arc too large (maximum ${Node.maxOidSubidentifierOctets} octets).`);
        }
        for (let i = groups.length - 1; i >= 0; i--) {
            ret.push(groups[i]! | (i > 0 ? 0x80 : 0));
        }
    }
    return ret.toBytes();
}

function stringContents(stringType: UniversalTypes, value: string): Uint8Array {
    switch (stringType) {
        case UniversalTypes.Utf8String:
            // The encoder would write U+FFFD in its place, changing the text silently.
            if (hasUnpairedSurrogate(value)) {
                throw new RangeError("UTF8String can't hold an unpaired surrogate.");
            }
            return utf8Encoder.encode(value);
        case UniversalTypes.BmpString: {
            // BMPString is UCS-2: no characters outside the Basic Multilingual Plane.
            const ret = new Uint8Array(value.length * 2);
            for (let i = 0; i < value.length; i++) {
                const unit = value.charCodeAt(i);
                if (unit >= 0xd800 && unit <= 0xdfff) {
                    throw new RangeError("BMPString can't hold characters outside the Basic Multilingual Plane.");
                }
                ret[i * 2] = unit >> 8;
                ret[i * 2 + 1] = unit & 0xff;
            }
            return ret;
        }
        case UniversalTypes.UniversalString: {
            if (hasUnpairedSurrogate(value)) {
                throw new RangeError("UniversalString can't hold an unpaired surrogate.");
            }
            const ret = new ByteWriter(value.length * 4);
            for (const character of value) {
                const point = character.codePointAt(0)!;
                ret.push(0);
                ret.push(point >> 16);
                ret.push((point >> 8) & 0xff);
                ret.push(point & 0xff);
            }
            return ret.toBytes();
        }
        case UniversalTypes.NumericString:
            return oneOctet(stringType, value, ch => (ch >= 0x30 && ch <= 0x39) || ch === 0x20);
        case UniversalTypes.PrintableString:
            return oneOctet(stringType, value, isPrintable);
        case UniversalTypes.IA5String:
            return oneOctet(stringType, value, ch => ch <= 0x7f);
        case UniversalTypes.VisibleString:
        case UniversalTypes.UtcTime:
        case UniversalTypes.GeneralizedTime:
            return oneOctet(stringType, value, ch => ch >= 0x20 && ch <= 0x7e);
        case UniversalTypes.T61String:
        case UniversalTypes.VideotexString:
        case UniversalTypes.GraphicString:
        case UniversalTypes.GeneralString:
        case UniversalTypes.ObjectDescriptor:
            return oneOctet(stringType, value, ch => ch <= 0xff);
        default:
            throw new RangeError(`${enumName(UniversalTypes, stringType)} is not a character string type.`);
    }
}

function hasUnpairedSurrogate(value: string): boolean {
    for (let i = 0; i < value.length; i++) {
        const unit = value.charCodeAt(i);
        if (unit >= 0xd800 && unit <= 0xdbff) {
            const next = value.charCodeAt(i + 1);
            if (!(next >= 0xdc00 && next <= 0xdfff)) return true;
            i++;
        } else if (unit >= 0xdc00 && unit <= 0xdfff) {
            return true;
        }
    }
    return false;
}

/**
 * Whether a character (its code) is one of PrintableString.
 * @internal
 */
export function isPrintable(ch: number): boolean {
    return (ch >= 0x41 && ch <= 0x5a) ||
        (ch >= 0x61 && ch <= 0x7a) ||
        (ch >= 0x30 && ch <= 0x39) ||
        (ch < 0x80 && " '()+,-./:=?".includes(String.fromCharCode(ch)));
}

function oneOctet(stringType: UniversalTypes, value: string, allowed: (ch: number) => boolean): Uint8Array {
    const ret = new Uint8Array(value.length);
    for (let i = 0; i < value.length; i++) {
        const ch = value.charCodeAt(i);
        if (!allowed(ch)) {
            throw new RangeError(
                `Character '${value[i]}' (U+${ch.toString(16).toUpperCase().padStart(4, "0")}) is not allowed in ${enumName(UniversalTypes, stringType)}.`);
        }
        ret[i] = ch;
    }
    return ret;
}

// A string of the given code units, made in pieces: too many arguments at once are refused.
function fromCodeUnits(units: ArrayLike<number>): string {
    const piece = 8192;
    let text = "";
    for (let i = 0; i < units.length; i += piece) {
        text += String.fromCharCode.apply(null, Array.prototype.slice.call(units, i, i + piece) as number[]);
    }
    return text;
}

// ISO 8859-1: every octet is the character with that code.
function latin1(c: Uint8Array, start: number, end: number): string {
    return fromCodeUnits(c.subarray(start, end));
}

// The characters .NET takes for white space among the first 256.
function isWhiteSpace(ch: number): boolean {
    return (ch >= 0x09 && ch <= 0x0d) || ch === 0x20 || ch === 0x85 || ch === 0xa0;
}

function trimWhiteSpace(text: string): string {
    let start = 0, end = text.length;
    while (start < end && isWhiteSpace(text.charCodeAt(start))) start++;
    while (end > start && isWhiteSpace(text.charCodeAt(end - 1))) end--;
    return text.substring(start, end);
}

// A decimal number: a sign, digits with a point somewhere, an exponent. Null if the text is not one.
function parseDecimal(text: string): number | null {
    if (isDecimal(text)) {
        return Number(text);
    }
    // The names .NET takes for the values that are not numbers.
    switch (text.toLowerCase()) {
        case "infinity": case "+infinity": return Number.POSITIVE_INFINITY;
        case "-infinity": return Number.NEGATIVE_INFINITY;
        case "nan": case "+nan": case "-nan": return Number.NaN;
        default: return null;
    }
}

// Whether the text is a sign, digits with a point somewhere among them, and an exponent; the
// digits are the only part that must be there.
function isDecimal(text: string): boolean {
    const isDigit = (index: number) => {
        const ch = text.charCodeAt(index);
        return ch >= 0x30 && ch <= 0x39;
    };
    const isSign = (index: number) => text[index] === "+" || text[index] === "-";
    let pos = 0;
    if (isSign(pos)) pos++;
    let digits = 0;
    while (isDigit(pos)) { pos++; digits++; }
    if (text[pos] === ".") {
        pos++;
        while (isDigit(pos)) { pos++; digits++; }
    }
    if (digits === 0) return false;
    if (text[pos] === "e" || text[pos] === "E") {
        pos++;
        if (isSign(pos)) pos++;
        if (!isDigit(pos)) return false;
        while (isDigit(pos)) pos++;
    }
    return pos === text.length;
}

function scaleByPowerOfTwo(value: number, power: number): number {
    // In steps, so that the intermediate value doesn't overflow early.
    if (power > 4000) return Number.POSITIVE_INFINITY;
    if (power < -4000) return 0.0;
    while (power > 500) {
        value *= 2 ** 500;
        power -= 500;
    }
    while (power < -500) {
        value *= 2 ** -500;
        power += 500;
    }
    return value * 2 ** power;
}

function monthToSecond(utc: Date): string {
    return pad(utc.getUTCMonth() + 1, 2) + pad(utc.getUTCDate(), 2) +
        pad(utc.getUTCHours(), 2) + pad(utc.getUTCMinutes(), 2) + pad(utc.getUTCSeconds(), 2);
}

class TimeParser {
    private pos = 0;

    constructor(private readonly text: string, private readonly node: Node) {
    }

    get hasDigit(): boolean {
        const c = this.text.charCodeAt(this.pos);
        return this.pos < this.text.length && c >= 0x30 && c <= 0x39;
    }

    digits(count: number): number {
        let value = 0;
        for (let i = 0; i < count; i++) {
            if (!this.hasDigit) throw this.invalid();
            value = value * 10 + (this.text.charCodeAt(this.pos++) - 0x30);
        }
        return value;
    }

    /** The fraction of a unit, in ticks. */
    fraction(unitTicks: bigint): bigint {
        const mark = this.text[this.pos];
        if (this.pos >= this.text.length || (mark !== "." && mark !== ",")) return 0n;
        this.pos++;
        if (!this.hasDigit) throw this.invalid();
        const start = this.pos;
        while (this.hasDigit) this.pos++;
        // As precise as a .NET decimal: the digits after the 28th change nothing.
        const digits = this.text.substring(start, Math.min(this.pos, start + 28));
        return unitTicks * BigInt(digits) / 10n ** BigInt(digits.length);
    }

    /** The offset from UTC, in minutes; null if there is none. */
    zone(required: boolean): number | null {
        if (this.pos >= this.text.length) {
            if (required) throw this.invalid();
            return null;
        }
        const c = this.text[this.pos];
        if (c === "Z") {
            this.pos++;
            return 0;
        }
        if (c !== "+" && c !== "-") throw this.invalid();
        this.pos++;
        const hours = this.digits(2);
        const minutes = this.hasDigit ? this.digits(2) : 0;
        if (hours > 14 || minutes > 59) throw this.invalid();
        const offset = hours * 60 + minutes;
        return c === "-" ? -offset : offset;
    }

    end(): void {
        if (this.pos !== this.text.length) throw this.invalid();
    }

    build(year: number, month: number, day: number, hour: number, minute: number, second: number,
        fractionTicks: bigint, offsetMinutes: number | null): Asn1Time {
        // hour 24 is not accepted (X.680 allows it only for the end of a day in some profiles).
        const time = buildTime(year, month, day, hour, minute, second, fractionTicks, offsetMinutes);
        if (time === null) throw this.invalid();
        return time;
    }

    private invalid(): Asn1ParseError {
        return new Asn1ParseError(`Invalid time value ${forMessage(this.text)} (offset ${this.node.offset}).`);
    }
}
