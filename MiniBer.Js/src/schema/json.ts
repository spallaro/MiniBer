/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { BitString } from "../bitString.js";
import { encode as encodeNodes } from "../encoder.js";
import { Asn1ParseError } from "../errors.js";
import { forMessage } from "../internal.js";
import { Node } from "../node.js";
import { DecodeOptions, EncodingRules } from "../types.js";
import {
    BuildFrame, TableShape, buildNode, decodeNode, identifyIn, maxContainedDepth, nodeFromText, plainContained, tableOfComponent, typeFromTable,
    typeOf,
} from "./codec.js";
import { Asn1Choice, Asn1Element } from "./element.js";
import { Asn1Component, Asn1Type, Asn1TypeKind } from "./model.js";
import type { Asn1Schema } from "./schema.js";

// JSON for the JSON Encoding Rules (X.697): a reader and a writer of their own, as in the .NET
// library, so that numbers of any size and the positions of the errors are the same.

/** @internal */
export enum JsonKinds { Null, True, False, Number, String, Array, Object }

/** @internal */
export class JsonValue {
    kind: JsonKinds = JsonKinds.Null;

    /** The text of a string, or a number as written. */
    text = "";

    readonly items: JsonValue[] = [];

    readonly members: [string, JsonValue][] = [];

    /** Where the value starts in the text, for error messages. */
    constructor(readonly position: number) {
    }

    describe(): string {
        switch (this.kind) {
            case JsonKinds.Null: return "null";
            case JsonKinds.True:
            case JsonKinds.False: return "a boolean";
            case JsonKinds.Number: return "a number";
            case JsonKinds.String: return "a string";
            case JsonKinds.Array: return "an array";
            default: return "an object";
        }
    }

    member(name: string): JsonValue | null {
        return this.members.find(m => m[0] === name)?.[1] ?? null;
    }
}

/** Levels of nesting read in JSON and in XML. @internal */
export const maxTextDepth = 64;

/**
 * The values a text can hold, the arrays and objects and what is in them: each one takes many times
 * the memory of its text.
 * @internal
 */
export const maxTextValues = 1000000;

/** The text between the quotes forMessage puts around it. @internal */
export function unquoted(text: string): string {
    let result = forMessage(text);
    if (result.startsWith('"')) result = result.substring(1);
    if (result.endsWith('"')) result = result.substring(0, result.length - 1);
    return result;
}

// ---------------------------------------------------------------
// Reader.
// ---------------------------------------------------------------

function jsonError(message: string, position: number): Asn1ParseError {
    return new Asn1ParseError(`Invalid JSON: ${message} (position ${position}).`);
}

function isDigitAt(text: string, index: number): boolean {
    const c = text.charCodeAt(index);
    return c >= 0x30 && c <= 0x39;
}

/**
 * The number written with digits alone (no sign, no spaces) in a part of a text, in base 10 or 16;
 * null if it is not one.
 * @internal
 */
export function tryNumber(text: string, start: number, count: number, numberBase: number): number | null {
    if (count <= 0 || count > 7) {
        return null;
    }
    let value = 0;
    for (let i = start; i < start + count; i++) {
        const c = text.charCodeAt(i);
        const digit = c >= 0x30 && c <= 0x39 ? c - 0x30
            : c >= 0x61 && c <= 0x66 ? c - 0x61 + 10
            : c >= 0x41 && c <= 0x46 ? c - 0x41 + 10
            : 16;
        if (digit >= numberBase) {
            return null;
        }
        value = value * numberBase + digit;
    }
    return value;
}

class JsonReader {
    private pos = 0;

    constructor(private readonly json: string) {
    }

    parse(): JsonValue {
        const value = this.read(1);
        this.skipWhiteSpace();
        if (this.pos !== this.json.length) {
            throw jsonError("text after the value", this.pos);
        }
        return value;
    }

    private skipWhiteSpace(): void {
        const json = this.json;
        while (this.pos < json.length) {
            const c = json.charCodeAt(this.pos);
            if (c !== 0x20 && c !== 0x09 && c !== 0x0d && c !== 0x0a) break;
            this.pos++;
        }
    }

    private at(ch: string): boolean {
        return this.pos < this.json.length && this.json[this.pos] === ch;
    }

    private count = 0;

    private read(depth: number): JsonValue {
        const json = this.json;
        if (depth > maxTextDepth) {
            throw jsonError(`more than ${maxTextDepth} levels of nesting`, this.pos);
        }
        this.skipWhiteSpace();
        if (++this.count > maxTextValues) {
            throw jsonError(`more than ${maxTextValues} values`, this.pos);
        }
        if (this.pos >= json.length) {
            throw jsonError("the text ends before a value", this.pos);
        }
        const value = new JsonValue(this.pos);
        const c = json[this.pos]!;
        switch (c) {
            case "{": {
                value.kind = JsonKinds.Object;
                this.pos++;
                this.skipWhiteSpace();
                if (this.at("}")) {
                    this.pos++;
                    return value;
                }
                const names = new Set<string>();
                for (;;) {
                    this.skipWhiteSpace();
                    if (!this.at('"')) {
                        throw jsonError("a member name expected", this.pos);
                    }
                    const namePosition = this.pos;
                    const name = this.readString();
                    if (names.has(name)) {
                        throw jsonError(`member "${unquoted(name)}" is repeated`, namePosition);
                    }
                    names.add(name);
                    this.skipWhiteSpace();
                    if (!this.at(":")) {
                        throw jsonError('":" expected', this.pos);
                    }
                    this.pos++;
                    value.members.push([name, this.read(depth + 1)]);
                    this.skipWhiteSpace();
                    if (this.at(",")) {
                        this.pos++;
                        continue;
                    }
                    if (this.at("}")) {
                        this.pos++;
                        return value;
                    }
                    throw jsonError('"," or "}" expected', this.pos);
                }
            }
            case "[": {
                value.kind = JsonKinds.Array;
                this.pos++;
                this.skipWhiteSpace();
                if (this.at("]")) {
                    this.pos++;
                    return value;
                }
                for (;;) {
                    value.items.push(this.read(depth + 1));
                    this.skipWhiteSpace();
                    if (this.at(",")) {
                        this.pos++;
                        continue;
                    }
                    if (this.at("]")) {
                        this.pos++;
                        return value;
                    }
                    throw jsonError('"," or "]" expected', this.pos);
                }
            }
            case '"':
                value.kind = JsonKinds.String;
                value.text = this.readString();
                return value;
            default:
                if (this.word("true")) value.kind = JsonKinds.True;
                else if (this.word("false")) value.kind = JsonKinds.False;
                else if (this.word("null")) value.kind = JsonKinds.Null;
                else if (c === "-" || (c >= "0" && c <= "9")) {
                    value.kind = JsonKinds.Number;
                    value.text = this.readNumber();
                } else {
                    throw jsonError("a value expected", this.pos);
                }
                return value;
        }
    }

    private word(word: string): boolean {
        if (!this.json.startsWith(word, this.pos)) {
            return false;
        }
        this.pos += word.length;
        return true;
    }

    /** RFC 8259 6: [-] int [frac] [exp], without leading zeros. */
    private readNumber(): string {
        const json = this.json;
        const start = this.pos;
        if (json[this.pos] === "-") this.pos++;
        const digits = this.pos;
        while (isDigitAt(json, this.pos)) this.pos++;
        if (this.pos === digits || (json[digits] === "0" && this.pos - digits > 1)) {
            throw jsonError("invalid number", start);
        }
        if (this.at(".")) {
            const fraction = ++this.pos;
            while (isDigitAt(json, this.pos)) this.pos++;
            if (this.pos === fraction) throw jsonError("invalid number", start);
        }
        if (this.at("e") || this.at("E")) {
            this.pos++;
            if (this.at("+") || this.at("-")) this.pos++;
            const exponent = this.pos;
            while (isDigitAt(json, this.pos)) this.pos++;
            if (this.pos === exponent) throw jsonError("invalid number", start);
        }
        return json.substring(start, this.pos);
    }

    private readString(): string {
        const json = this.json;
        const start = this.pos++;
        let text = "";
        for (;;) {
            if (this.pos >= json.length) {
                throw jsonError("string not closed", start);
            }
            const c = json[this.pos++]!;
            if (c === '"') {
                return text;
            }
            if (c.charCodeAt(0) < 0x20) {
                throw jsonError("control character in a string", this.pos - 1);
            }
            if (c !== "\\") {
                text += c;
                continue;
            }
            if (this.pos >= json.length) {
                throw jsonError("string not closed", start);
            }
            const escape = json[this.pos++]!;
            switch (escape) {
                case '"': text += '"'; break;
                case "\\": text += "\\"; break;
                case "/": text += "/"; break;
                case "b": text += "\b"; break;
                case "f": text += "\f"; break;
                case "n": text += "\n"; break;
                case "r": text += "\r"; break;
                case "t": text += "\t"; break;
                case "u": {
                    const unit = this.pos + 4 > json.length ? null : tryNumber(json, this.pos, 4, 16);
                    if (unit === null) {
                        throw jsonError("invalid \\u escape", this.pos - 2);
                    }
                    text += String.fromCharCode(unit);
                    this.pos += 4;
                    break;
                }
                default:
                    throw jsonError("invalid escape", this.pos - 2);
            }
        }
    }
}

/** @internal */
export function parseJson(json: string): JsonValue {
    return new JsonReader(json).parse();
}

// ---------------------------------------------------------------
// Writer.
// ---------------------------------------------------------------

class JsonWriter {
    private readonly parts: string[] = [];
    private level = 0;

    constructor(private readonly indented: boolean) {
    }

    toString(): string {
        return this.parts.join("");
    }

    raw(text: string): void {
        this.parts.push(text);
    }

    string(text: string): void {
        if (!toEscape.test(text)) {
            this.parts.push('"' + text + '"');
            return;
        }
        let out = '"';
        for (let i = 0; i < text.length; i++) {
            const c = text[i]!;
            switch (c) {
                case '"': out += '\\"'; break;
                case "\\": out += "\\\\"; break;
                case "\n": out += "\\n"; break;
                case "\r": out += "\\r"; break;
                case "\t": out += "\\t"; break;
                default: {
                    const code = c.charCodeAt(0);
                    out += code < 0x20 ? "\\u" + code.toString(16).toUpperCase().padStart(4, "0") : c;
                    break;
                }
            }
        }
        this.parts.push(out, '"');
    }

    open(bracket: string): void {
        this.parts.push(bracket);
        this.level++;
    }

    /** Before each member or item: the separator, and the line break when indented. */
    next(first: boolean): void {
        if (!first) this.parts.push(",");
        this.newLine();
    }

    name(name: string): void {
        this.string(name);
        this.parts.push(this.indented ? ": " : ":");
    }

    close(bracket: string, empty: boolean): void {
        this.level--;
        if (!empty) this.newLine();
        this.parts.push(bracket);
    }

    private newLine(): void {
        if (!this.indented) return;
        this.parts.push("\n", " ".repeat(this.level * 2));
    }
}

/** Upper-case hexadecimal digits, without spaces. @internal */
export function compactHex(bytes: Uint8Array): string {
    let text = "";
    for (let i = 0; i < bytes.length; i++) {
        text += hexOfByte[bytes[i]!];
    }
    return text;
}

// The two digits of each byte: made once, as bytes are written to text all the time.
const hexOfByte: string[] = Array.from({ length: 256 }, (_, b) => (b < 16 ? "0" : "") + b.toString(16).toUpperCase());

// What a JSON string can't have as it is: the quote, the backslash and the control characters.
const toEscape = /["\\\u0000-\u001f]/;

/**
 * A REAL as .NET writes a double: the shortest digits that give the number back, with an exponent
 * ("1E+20", "1E-05") from 17 digits before the point and from 4 zeros after it.
 * @internal
 */
export function realText(value: number): string {
    if (value === 0) {
        return "0";
    }
    const scientific = value.toExponential();
    const at = scientific.indexOf("e");
    const exponent = Number(scientific.substring(at + 1));
    const negative = scientific.startsWith("-");
    const digits = scientific.substring(negative ? 1 : 0, at).replace(".", "");
    let text: string;
    if (exponent >= 17 || exponent < -4) {
        const size = Math.abs(exponent);
        text = digits.charAt(0) + (digits.length > 1 ? "." + digits.substring(1) : "") +
            (exponent < 0 ? "E-" : "E+") + (size < 10 ? "0" : "") + size;
    } else if (exponent < 0) {
        text = "0." + "0".repeat(-exponent - 1) + digits;
    } else if (digits.length <= exponent + 1) {
        text = digits + "0".repeat(exponent + 1 - digits.length);
    } else {
        text = digits.substring(0, exponent + 1) + "." + digits.substring(exponent + 1);
    }
    return negative ? "-" + text : text;
}

/** The node of a value the schema has no type for: of an ANY, of an unknown alternative. @internal */
export function untypedNode(e: Asn1Element): Node | null {
    if (e.kind === Asn1TypeKind.Choice) {
        const chosen = e.chosen?.value;
        return chosen instanceof Node ? chosen : null;
    }
    return e.value instanceof Node ? e.value : e.node;
}

/**
 * The number of bits of a BIT STRING whose size a constraint fixes, "(SIZE (n))", written at the
 * position or at a type it refers to: such a value is a plain string of digits in JER.
 */
function fixedBitSize(type: Asn1Type | null): number | null {
    for (let guard = 0; type !== null && guard < 1000; guard++) {
        const text = type.constraint?.split(" ").join("");
        if (text !== undefined && text.startsWith("(SIZE(") && text.endsWith("))")) {
            const size = tryNumber(text, 6, text.length - 8, 10);
            if (size !== null) {
                return size;
            }
        }
        type = type.kind === Asn1TypeKind.Reference ? type.target : null;
    }
    return null;
}

function writeJson(w: JsonWriter, e: Asn1Element, position: Asn1Type): void {
    switch (e.kind) {
        case Asn1TypeKind.Sequence:
        case Asn1TypeKind.Set: {
            w.open("{");
            let first = true;
            for (const field of e.fields) {
                if (field.isDefault) continue;
                w.next(first);
                first = false;
                w.name(field.name);
                writeJson(w, field, field.type);
            }
            w.close("}", first);
            return;
        }
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf: {
            w.open("[");
            let first = true;
            for (const item of e.items) {
                w.next(first);
                first = false;
                writeJson(w, item, item.type);
            }
            w.close("]", first);
            return;
        }
        case Asn1TypeKind.Boolean:
            w.raw(e.boolean ? "true" : "false");
            return;
        case Asn1TypeKind.Integer:
            w.raw(e._integerText());
            return;
        case Asn1TypeKind.Enumerated:
            // The name of the item; an item of a later version has none: its number.
            if (e.namedValue !== null) w.string(e.namedValue);
            else w.raw(e._integerText());
            return;
        case Asn1TypeKind.Null:
            w.raw("null");
            return;
        case Asn1TypeKind.Real: {
            const real = e.real;
            if (Number.isNaN(real)) w.string("NaN");
            else if (real === Infinity) w.string("INF");
            else if (real === -Infinity) w.string("-INF");
            else if (Object.is(real, -0)) w.string("-0");
            else w.raw(realText(real));
            return;
        }
        case Asn1TypeKind.BitString: {
            const bits = e.bits;
            if (fixedBitSize(position) === bits.length) {
                w.string(compactHex(bits.bytes));
            } else {
                w.open("{");
                w.next(true);
                w.name("value");
                w.string(compactHex(bits.bytes));
                w.next(false);
                w.name("length");
                w.raw(bits.length.toString());
                w.close("}", false);
            }
            return;
        }
        case Asn1TypeKind.ObjectIdentifier:
        case Asn1TypeKind.RelativeOid:
            w.string(e.objectIdentifier);
            return;
        case Asn1TypeKind.CharacterString:
        case Asn1TypeKind.Time:
            w.string(e.text);
            return;
        default:
            break;
    }
    if (e.kind === Asn1TypeKind.Choice && e.choice !== null && e.chosen !== null) {
        w.open("{");
        w.next(true);
        w.name(e.choice);
        writeJson(w, e.chosen, e.chosen.type);
        w.close("}", false);
    } else if (e.kind === Asn1TypeKind.OctetString && e.definedValue === null) {
        w.string(compactHex(e.bytes));
    } else if ((e.kind === Asn1TypeKind.OctetString || e.kind === Asn1TypeKind.Any || e.kind === Asn1TypeKind.OpenType) &&
        e.definedValue !== null) {
        // OCTET STRING (CONTAINING Type), and an ANY or open type whose type was found: the value (X.697 24.2).
        writeJson(w, e.definedValue, e.definedValue.type);
    } else {
        // No type to write it with: the BER encoding of the value, as hexadecimal digits.
        const node = untypedNode(e);
        w.string(node === null ? "" : compactHex(encodeNodes(node, EncodingRules.Ber)));
    }
}

// ---------------------------------------------------------------
// From JSON to the values encode takes.
// ---------------------------------------------------------------

function expectedError(path: string, expected: string, found: JsonValue): Asn1ParseError {
    return new Asn1ParseError(`${path}: ${expected} expected, found ${found.describe()} (position ${found.position}).`);
}

function bytesOf(hex: string, path: string, at: JsonValue): Uint8Array {
    if (hex.length % 2 !== 0) {
        throw new Asn1ParseError(`${path}: an even number of hexadecimal digits expected (position ${at.position}).`);
    }
    const bytes = new Uint8Array(hex.length / 2);
    for (let i = 0; i < bytes.length; i++) {
        const octet = tryNumber(hex, i * 2, 2, 16);
        if (octet === null) {
            throw new Asn1ParseError(`${path}: hexadecimal digits expected (position ${at.position}).`);
        }
        bytes[i] = octet;
    }
    return bytes;
}

function integerOf(json: JsonValue, path: string): bigint {
    // An integer: no fraction, no exponent. At most 4096 digits: parsing is not linear.
    const text = json.text;
    if (json.kind !== JsonKinds.Number || text.includes(".") || text.includes("e") || text.includes("E") || text.length > 4096) {
        throw expectedError(path, "an integer", json);
    }
    return BigInt(text);
}

function bitsOf(bytes: Uint8Array, length: number, path: string, at: JsonValue): BitString {
    const unused = bytes.length * 8 - length;
    if (length < 0 || unused < 0 || unused > 7) {
        throw new Asn1ParseError(`${path}: ${length} bits don't match ${bytes.length} octets (position ${at.position}).`);
    }
    return new BitString(bytes, unused);
}

/**
 * True if a value of the type can be a JSON string: then a string is the value, and can't be told
 * from the hexadecimal digits of an encoding.
 */
function jsonIsString(type: Asn1Type): boolean {
    switch (type.resolve()?.kind) {
        case Asn1TypeKind.Sequence:
        case Asn1TypeKind.Set:
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf:
        case Asn1TypeKind.Choice:
        case Asn1TypeKind.Boolean:
        case Asn1TypeKind.Integer:
        case Asn1TypeKind.Null:
            return false;
        default:
            return true;
    }
}

class JsonToValues {
    // Contents constraints inside contents constraints, the levels being read.
    private containedLevels = 0;

    // The SEQUENCE and SET values being read, the innermost last, each with the components read so far.
    private readonly reading: BuildFrame[] = [];

    /** The value encode takes for the type, from its JSON form. */
    read(json: JsonValue, position: Asn1Type, path: string): unknown {
        let t: Asn1Type | null = position;
        for (let guard = 0; t !== null && t.kind === Asn1TypeKind.Reference; guard++) {
            if (guard > 1000) throw new Asn1ParseError(`${path}: references loop.`);
            t = t.target;
        }
        switch (t?.kind) {
            case Asn1TypeKind.Sequence:
            case Asn1TypeKind.Set:
                return this.fields(json, t, path);
            case Asn1TypeKind.SequenceOf:
            case Asn1TypeKind.SetOf: {
                if (json.kind !== JsonKinds.Array) throw expectedError(path, "an array", json);
                return json.items.map((item, i) => this.read(item, t.elementType!, `${path}[${i}]`));
            }
            case Asn1TypeKind.Choice: {
                if (json.kind !== JsonKinds.Object || json.members.length !== 1) {
                    throw expectedError(path, "an object with one member, the alternative,", json);
                }
                const [name, value] = json.members[0]!;
                const alternative = t.components.find(c => c.name === name);
                if (alternative === undefined) {
                    throw new Asn1ParseError(`${path}: ${forMessage(name)} is not an alternative of ${t} (position ${value.position}).`);
                }
                return new Asn1Choice(alternative.name, this.read(value, alternative.type, `${path}.${alternative.name}`));
            }
            case Asn1TypeKind.Boolean:
                if (json.kind === JsonKinds.True) return true;
                if (json.kind === JsonKinds.False) return false;
                throw expectedError(path, "true or false", json);
            case Asn1TypeKind.Integer:
                return integerOf(json, path);
            case Asn1TypeKind.Enumerated:
                // The name of an item; a number for an item of a later version.
                if (json.kind === JsonKinds.String) return json.text;
                if (json.kind === JsonKinds.Number) return integerOf(json, path);
                throw expectedError(path, "the name of an item", json);
            case Asn1TypeKind.Null:
                if (json.kind !== JsonKinds.Null) throw expectedError(path, "null", json);
                return null;
            case Asn1TypeKind.Real:
                if (json.kind === JsonKinds.Number) return Number(json.text);
                if (json.kind === JsonKinds.String) {
                    switch (json.text) {
                        case "INF": return Infinity;
                        case "-INF": return -Infinity;
                        case "NaN":
                        case "NAN": return Number.NaN;
                        case "-0": return -0;
                        default: break;
                    }
                }
                throw expectedError(path, 'a number, "INF", "-INF", "NaN" or "-0"', json);
            case Asn1TypeKind.BitString: {
                if (json.kind === JsonKinds.String) {
                    // The size is fixed by a constraint; without one, every digit counts.
                    const bytes = bytesOf(json.text, path, json);
                    return bitsOf(bytes, fixedBitSize(position) ?? bytes.length * 8, path, json);
                }
                const value = json.kind === JsonKinds.Object ? json.member("value") : null;
                const length = json.kind === JsonKinds.Object ? json.member("length") : null;
                const bitLength = length?.kind === JsonKinds.Number && length.text.length <= 10 && onlyDigits(length.text)
                    ? Number(length.text)
                    : null;
                if (value?.kind !== JsonKinds.String || bitLength === null || bitLength > 0x7fffffff || json.members.length !== 2) {
                    throw expectedError(path, 'hexadecimal digits, or an object with "value" and "length",', json);
                }
                return bitsOf(bytesOf(value.text, path, value), bitLength, path, json);
            }
            case Asn1TypeKind.OctetString: {
                const inside = this.containedLevels < maxContainedDepth ? plainContained(position) : null;
                if (inside !== null && (json.kind !== JsonKinds.String || jsonIsString(inside))) {
                    // OCTET STRING (CONTAINING Type): the value in it. A type can be the contents of
                    // itself: after the levels decoding reads, the value is the octets.
                    this.containedLevels++;
                    try {
                        return encodeNodes(nodeFromText(inside, this.read(json, inside, path), path, "JSON"), EncodingRules.Der);
                    } finally {
                        this.containedLevels--;
                    }
                }
                if (json.kind !== JsonKinds.String) throw expectedError(path, "hexadecimal digits", json);
                return bytesOf(json.text, path, json);
            }
            case Asn1TypeKind.ObjectIdentifier:
            case Asn1TypeKind.RelativeOid:
            case Asn1TypeKind.CharacterString:
            case Asn1TypeKind.Time:
                if (json.kind !== JsonKinds.String) throw expectedError(path, "a string", json);
                return json.text;
            default:
                // ANY, open types, types of modules not given: the BER encoding, as hexadecimal digits.
                if (json.kind !== JsonKinds.String) throw expectedError(path, "the hexadecimal digits of a BER encoding", json);
                return bytesOf(json.text, path, json);
        }
    }

    private fields(json: JsonValue, t: Asn1Type, path: string): Map<string, unknown> {
        if (json.kind !== JsonKinds.Object) throw expectedError(path, "an object", json);
        const fields = new Map<string, unknown>();
        this.reading.push({ type: t, values: fields });
        const fromTable: [Asn1Component, JsonValue][] = [];
        for (const [name, value] of json.members) {
            const component = t.components.find(c => c.name === name);
            if (component === undefined) {
                // A component of a later version of an extensible type: nothing to read it with.
                if (t.isExtensible) continue;
                throw new Asn1ParseError(`${path}: ${forMessage(name)} is not a component of ${t} (position ${value.position}).`);
            }
            if (tableOfComponent(component.type).open !== null) {
                // Its type is said by another component: read after the others.
                fromTable.push([component, value]);
                continue;
            }
            fields.set(component.name, this.read(value, component.type, `${path}.${component.name}`));
        }
        for (const [component, member] of fromTable) {
            const { open, shape } = tableOfComponent(component.type);
            const found = typeFromTable(open!, reference => identifyIn(this.reading, reference)).type;
            const memberPath = `${path}.${component.name}`;
            if (shape === TableShape.Items && found !== null && member.kind === JsonKinds.Array) {
                const elementType = component.type.resolve()!.elementType!;
                fields.set(component.name,
                    member.items.map((item, i) => this.ofFound(item, found, elementType, `${memberPath}[${i}]`, false)));
            } else {
                fields.set(component.name, this.ofFound(member, shape === TableShape.Items ? null : found, component.type, memberPath,
                    shape === TableShape.Contents));
            }
        }
        this.reading.pop();
        return fields;
    }

    /**
     * A value whose type was found in an object set: read with that type. Without one, or for a
     * string where the type has none, the hexadecimal digits of an encoding, as the position says.
     */
    private ofFound(json: JsonValue, found: Asn1Type | null, position: Asn1Type, path: string, contents: boolean): unknown {
        if (found === null || (json.kind === JsonKinds.String && !jsonIsString(found))) {
            return this.read(json, position, path);
        }
        const node = nodeFromText(found, this.read(json, found, path), path, "JSON");
        return contents ? encodeNodes(node, EncodingRules.Der) : node;
    }
}

function onlyDigits(text: string): boolean {
    if (text.length === 0) return false;
    for (let i = 0; i < text.length; i++) {
        if (!isDigitAt(text, i)) return false;
    }
    return true;
}

// ---------------------------------------------------------------
// What Asn1Schema offers.
// ---------------------------------------------------------------

/**
 * The element to write as text: the one given, or the value of a type, encoded and read back.
 * @internal
 */
export function elementOf(schema: Asn1Schema, first: Asn1Element | string | Asn1Type, value: unknown): Asn1Element {
    if (first instanceof Asn1Element) {
        return first;
    }
    const type = typeOf(schema, first);
    return decodeNode(schema, buildNode(schema, type, value), type, undefined);
}

/**
 * The value read from a text, as the element of its type.
 * @internal
 */
export function elementFromText(schema: Asn1Schema, type: Asn1Type, value: unknown, options: DecodeOptions, format: string): Asn1Element {
    let node: Node;
    try {
        node = buildNode(schema, type, value);
    } catch (ex) {
        if (!(ex instanceof RangeError || ex instanceof TypeError)) throw ex;
        // The values came from the text: an invalid one is an error of the data.
        throw new Asn1ParseError(`Invalid ${format} value: ${ex.message}`, { cause: ex });
    }
    return decodeNode(schema, node, type, options & DecodeOptions.CheckConstraints);
}

/** @internal */
export function toJson(element: Asn1Element, indented: boolean): string {
    const writer = new JsonWriter(indented);
    writeJson(writer, element, element.type);
    return writer.toString();
}

/** @internal */
export function fromJson(schema: Asn1Schema, json: string, type: string | Asn1Type, options: DecodeOptions): Asn1Element {
    if (typeof json !== "string") {
        throw new TypeError("The JSON must be a string.");
    }
    const resolved = typeOf(schema, type);
    const name = resolved.name ?? resolved.toString();
    const value = new JsonToValues().read(parseJson(json), resolved, name);
    return elementFromText(schema, resolved, value, options, "JSON");
}
