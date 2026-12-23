/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { BitString } from "../bitString.js";
import { Asn1ParseError } from "../errors.js";
import { forMessage, pushAll } from "../internal.js";
import { Node, integerContents } from "../node.js";
import { Asn1Time, buildTime } from "../time.js";
import { UniversalTypes, enumName } from "../types.js";
import { Asn1Type, Asn1TypeKind } from "./model.js";

/**
 * A value decoded with a schema: its type, its value, and the node it came from.
 *
 * Value accessors (boolean, integer, text, bytes...) throw TypeError when the element is not of that
 * kind. On a CHOICE element they read the chosen alternative, so element.get("notAfter").time works
 * whether notAfter is a UTCTime or a GeneralizedTime.
 */
/**
 * The characters an INTEGER can have as JSON or XML, written or read: its digits, and the minus
 * sign of a negative one.
 * @internal
 */
export const maxIntegerDigits = 4096;

const maxIntegerTextOctets = 1702;

export class Asn1Element {
    /** The component name, or the type name for the outermost element. */
    readonly name: string;

    /** The type as written at this position (it can be a reference, it has the tag). */
    readonly type: Asn1Type;

    /** The definition behind references, or null if it can't be resolved (import from a module not given). */
    readonly definition: Asn1Type | null;

    /** The node the element was decoded from (with its tags); null for DEFAULT values not in the data. */
    readonly node: Node | null;

    /** True if the component was absent and the element holds its DEFAULT value. */
    readonly isDefault: boolean = false;

    /**
     * The value: boolean, bigint, string, Uint8Array, BitString, Asn1Time, Node (ANY and open types),
     * or null (NULL, constructed types, DEFAULT values that can't be represented).
     */
    readonly value: boolean | bigint | string | Uint8Array | BitString | Asn1Time | Node | null = null;

    /** INTEGER named number or ENUMERATED item of the value, if it has one. */
    readonly namedValue: string | null = null;

    /** Names of the named bits set in a BIT STRING. */
    readonly namedBits: readonly string[] = [];

    /** Components of a SEQUENCE or SET that are present (or have a DEFAULT), in definition order. */
    readonly fields: readonly Asn1Element[] = [];

    /** Elements of a SEQUENCE OF or SET OF. */
    readonly items: readonly Asn1Element[] = [];

    /** The name of the chosen alternative of a CHOICE (null for an unknown extension alternative). */
    readonly choice: string | null = null;

    /** The chosen alternative of a CHOICE. */
    readonly chosen: Asn1Element | null = null;

    /**
     * The value decoded with the type found for it, if any: for ANY DEFINED BY and open types, the
     * type registered for the identifying component (the definedBy table) or the one the object set
     * of the schema gives for it; for an OCTET STRING or BIT STRING with a contents constraint
     * (CONTAINING), the value encoded in the string.
     */
    readonly definedValue: Asn1Element | null = null;

    /** Components of an extensible SEQUENCE or SET that the schema doesn't know (later versions), as nodes. */
    readonly unknownExtensions: readonly Node[] = [];

    // The type of the contents constraint, when it depends on another component of the SEQUENCE.
    /** @internal */ _containedType: Asn1Type | null = null;

    // The nesting level, in the data, of the node the value was read from (inside its explicit tags).
    /** @internal */ _depth = 1;

    // UTCTime and GeneralizedTime, as written.
    /** @internal */ _timeText: string | null = null;

    /** @internal */
    constructor(name: string, type: Asn1Type, definition: Asn1Type | null, node: Node | null) {
        this.name = name;
        this.type = type;
        this.definition = definition;
        this.node = node;
    }

    /** The kind of definition; OpenType if it can't be resolved. */
    get kind(): Asn1TypeKind {
        return this.definition?.kind ?? Asn1TypeKind.OpenType;
    }

    /** The field with the given name, or null if absent (SEQUENCE, SET; on a CHOICE, of the chosen alternative). */
    field(name: string): Asn1Element | null {
        const target = this.kind === Asn1TypeKind.Choice ? this.chosen : this;
        return target?.fields.find(f => f.name === name) ?? null;
    }

    /**
     * The element at a path of field names separated by dots, e.g. "tbsCertificate.validity.notAfter".
     * A CHOICE in the path can be crossed by naming its alternative or not. Null if any part is absent.
     */
    get(path: string): Asn1Element | null {
        if (typeof path !== "string") {
            throw new TypeError("The path must be a string.");
        }
        let current: Asn1Element | null = this;
        for (const part of path.split(".")) {
            if (current === null) return null;
            if (current.kind === Asn1TypeKind.Choice && current.choice === part) {
                current = current.chosen;
                continue;
            }
            current = current.field(part);
        }
        return current;
    }

    /** The value of a BOOLEAN. */
    get boolean(): boolean {
        const read = this.read();
        if (typeof read.value !== "boolean" || read.kind !== Asn1TypeKind.Boolean) {
            throw this.notA("BOOLEAN");
        }
        return read.value;
    }

    /** The value of an INTEGER or of an ENUMERATED. */
    get integer(): bigint {
        const value = this.read().value;
        if (typeof value !== "bigint") {
            throw this.notA("INTEGER or ENUMERATED");
        }
        return value;
    }

    /**
     * The INTEGER or ENUMERATED as decimal digits, for JSON and XML. Writing the digits of a number
     * takes a time that grows with the square of its length: a number that the readers would not
     * take back is an error of the data, found before writing it.
     * @throws Asn1ParseError The number takes more than 4096 characters.
     * @internal
     */
    _integerText(): string {
        const value = this.integer;
        // No number of more octets is that short (256^1701 > 10^4096): the hexadecimal digits are
        // written in a time that grows with their number.
        if (value.toString(16).length <= maxIntegerTextOctets * 2) {
            const text = value.toString();
            if (text.length <= maxIntegerDigits) {
                return text;
            }
        }
        throw new Asn1ParseError(
            `${this.name}: the integer is too long to be written as text (more than ${maxIntegerDigits} characters).`);
    }

    /**
     * The value of an INTEGER or of an ENUMERATED as a number. The value came from the data, so one
     * that is not a safe integer is an error of the data: Asn1ParseError. The value is not written:
     * it can be huge.
     */
    get number(): number {
        const value = this.integer;
        if (value < BigInt(Number.MIN_SAFE_INTEGER) || value > BigInt(Number.MAX_SAFE_INTEGER)) {
            const node = this.read().node;
            throw new Asn1ParseError(node !== null
                ? `${this.name}: the value doesn't fit a safe integer (offset ${node.offset}).`
                : `${this.name}: the value doesn't fit a safe integer.`);
        }
        return Number(value);
    }

    /** Character strings and times (as written). */
    get text(): string {
        const read = this.read();
        const text = typeof read.value === "string" ? read.value : read._timeText;
        if (text === null) {
            throw this.notA("character string");
        }
        return text;
    }

    /** The value of an OCTET STRING. */
    get bytes(): Uint8Array {
        const value = this.read().value;
        if (!(value instanceof Uint8Array)) {
            throw this.notA("OCTET STRING");
        }
        return value;
    }

    /** The value of a REAL, as a number (see Node.readReal). value stays the node of the REAL. */
    get real(): number {
        const read = this.read();
        if (read.kind !== Asn1TypeKind.Real || !(read.value instanceof Node)) {
            throw this.notA("REAL");
        }
        return read.value.readReal();
    }

    /** The value of a BIT STRING. */
    get bits(): BitString {
        const value = this.read().value;
        if (!(value instanceof BitString)) {
            throw this.notA("BIT STRING");
        }
        return value;
    }

    /** The value of an OBJECT IDENTIFIER or of a RELATIVE-OID, dotted. */
    get objectIdentifier(): string {
        const read = this.read();
        if (read.kind !== Asn1TypeKind.ObjectIdentifier && read.kind !== Asn1TypeKind.RelativeOid || typeof read.value !== "string") {
            throw this.notA("OBJECT IDENTIFIER");
        }
        return read.value;
    }

    /**
     * The value of a UTCTime or GeneralizedTime; also of a DATE (at midnight) and of a DATE-TIME,
     * which have no time zone and are given with offset 0.
     */
    get time(): Asn1Time {
        const read = this.read();
        if (read.value instanceof Asn1Time) {
            return read.value;
        }
        const time = read.dateDigits(UniversalTypes.Date, 8) ?? read.dateDigits(UniversalTypes.DateTime, 14);
        if (time === null) {
            throw this.notA("UTCTime, GeneralizedTime, DATE or DATE-TIME");
        }
        return time;
    }

    /** The value of a TIME-OF-DAY, as the seconds elapsed since midnight. */
    get timeOfDay(): number {
        const time = this.read().dateDigits(UniversalTypes.TimeOfDay, 6);
        if (time === null) {
            throw this.notA("TIME-OF-DAY");
        }
        const date = time.date;
        return date.getUTCHours() * 3600 + date.getUTCMinutes() * 60 + date.getUTCSeconds();
    }

    /**
     * DATE, TIME-OF-DAY and DATE-TIME are kept as text in value. Their digits are read with or
     * without the separators of the value notation ("1985-11-06" or "19851106"): encoders differ.
     */
    private dateDigits(type: UniversalTypes, digits: number): Asn1Time | null {
        const text = this.value;
        if (this.kind !== Asn1TypeKind.Time || this.definition?.universalType !== type || typeof text !== "string") {
            return null;
        }
        const compact = text.split("-").join("").split(":").join("").split("T").join("");
        let allDigits = compact.length === digits;
        for (const c of compact) {
            if (c < "0" || c > "9") allDigits = false;
        }
        const part = (start: number, length: number) => Number(compact.substring(start, start + length));
        let value: Asn1Time | null = null;
        if (allDigits) {
            value = digits === 6
                ? buildTime(1, 1, 1, part(0, 2), part(2, 2), part(4, 2), 0n, 0)
                : buildTime(part(0, 4), part(4, 2), part(6, 2), digits === 14 ? part(8, 2) : 0, digits === 14 ? part(10, 2) : 0,
                    digits === 14 ? part(12, 2) : 0, 0n, 0);
        }
        if (value === null) {
            // The text came from the data.
            throw new Asn1ParseError(this.node !== null
                ? `${this.name}: invalid ${this.definition} value ${forMessage(text)} (offset ${this.node.offset}).`
                : `${this.name}: invalid ${this.definition} value ${forMessage(text)}.`);
        }
        return value;
    }

    private read(): Asn1Element {
        return this.kind === Asn1TypeKind.Choice && this.chosen !== null ? this.chosen.read() : this;
    }

    private notA(what: string): TypeError {
        const described = this.read().definition?.toString() ?? "of an unknown type";
        return new TypeError(`${this.name} is ${described}, not ${what}.`);
    }

    /** The value in ASN.1-like notation (for debugging). */
    toString(): string {
        const parts: string[] = [];
        this.write(parts, 0);
        return parts.join("");
    }

    private write(sb: string[], indent: number): void {
        switch (this.kind) {
            case Asn1TypeKind.Sequence:
            case Asn1TypeKind.Set:
                sb.push("{");
                for (let i = 0; i < this.fields.length; i++) {
                    sb.push(i === 0 ? "\n" : ",\n", " ".repeat((indent + 1) * 2), this.fields[i]!.name, " ");
                    this.fields[i]!.write(sb, indent + 1);
                }
                sb.push("\n", " ".repeat(indent * 2), "}");
                break;
            case Asn1TypeKind.SequenceOf:
            case Asn1TypeKind.SetOf:
                sb.push("{");
                for (let i = 0; i < this.items.length; i++) {
                    sb.push(i === 0 ? " " : ", ");
                    this.items[i]!.write(sb, indent);
                }
                sb.push(" }");
                break;
            case Asn1TypeKind.Choice:
                sb.push(this.choice ?? "?", " : ");
                if (this.chosen !== null) this.chosen.write(sb, indent);
                break;
            default:
                sb.push(this.valueText());
                if (this.definedValue !== null) {
                    sb.push(" -- ");
                    this.definedValue.write(sb, indent);
                }
                break;
        }
    }

    private valueText(): string {
        const value = this.value;
        if (value === null) {
            return this.kind === Asn1TypeKind.Null ? "NULL" : this.isDefault ? "(default)" : "-";
        }
        if (typeof value === "boolean") {
            return value ? "TRUE" : "FALSE";
        }
        if (typeof value === "bigint") {
            // Writing a number in decimal takes time quadratic in its size, and the size comes from
            // the data: beyond 64 octets, only the size is written.
            const size = integerContents(value).length;
            if (size > 64) {
                return `<INTEGER, ${size} bytes>`;
            }
            return this.namedValue !== null ? `${this.namedValue}(${value})` : value.toString();
        }
        if (typeof value === "string") {
            return this.kind === Asn1TypeKind.ObjectIdentifier || this.kind === Asn1TypeKind.RelativeOid ? value : `"${value}"`;
        }
        if (value instanceof Uint8Array) {
            return `'${Array.from(value, b => b.toString(16).toUpperCase().padStart(2, "0")).join("")}'H`;
        }
        if (value instanceof BitString) {
            return `'${value}'B`;
        }
        if (value instanceof Asn1Time) {
            return `"${this._timeText ?? ""}"`;
        }
        return `<${value.tag}, ${value.length} bytes>`;
    }
}

/**
 * A SEQUENCE or SET value for Asn1Schema.encode: field names and values, plus components of later
 * versions (kept from decoding) to be written after the known ones.
 */
export class Asn1Fields extends Map<string, unknown> {
    /** Components unknown to the schema, encoded as they are after the known components. */
    readonly unknownExtensions: Node[] = [];

    /** @internal */
    static _from(element: Asn1Element): Asn1Fields {
        const fields = new Asn1Fields();
        for (const f of element.fields) {
            if (!f.isDefault) fields.set(f.name, f);
        }
        pushAll(fields.unknownExtensions, element.unknownExtensions);
        return fields;
    }
}

/** A CHOICE value for Asn1Schema.encode: the name of the alternative and its value. */
export class Asn1Choice {
    readonly alternative: string;
    readonly value: unknown;

    constructor(alternative: string, value: unknown) {
        if (typeof alternative !== "string") {
            throw new TypeError("The alternative must be a string.");
        }
        this.alternative = alternative;
        this.value = value;
    }
}

/** The name of a kind as the messages write it: BOOLEAN for Boolean. @internal */
export function kindName(kind: Asn1TypeKind): string {
    return enumName(Asn1TypeKind, kind).toUpperCase();
}
