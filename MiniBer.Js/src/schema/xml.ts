/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { BitString } from "../bitString.js";
import { encode as encodeNodes } from "../encoder.js";
import { Asn1ParseError } from "../errors.js";
import { DecodeOptions, EncodingRules, UniversalTypes, enumName } from "../types.js";
import { BuildFrame, TableShape, identifyIn, nodeFromText, plainContained, tableOfComponent, typeFromTable, typeOf } from "./codec.js";
import { Asn1Choice, Asn1Element } from "./element.js";
import { compactHex, elementFromText, maxTextDepth, maxTextValues, realText, unquoted, untypedNode } from "./json.js";
import { isDigit, isWhiteSpace } from "./lexer.js";
import { Asn1Component, Asn1Type, Asn1TypeKind } from "./model.js";
import type { Asn1Schema } from "./schema.js";

// XML for the basic XML Encoding Rules (X.693, BASIC-XER).

// ---------------------------------------------------------------
// A reader of XML: elements and text. No DTD, no entities but the five of XML and the character
// references: the text is not trusted. Attributes, comments and processing instructions are skipped.
// ---------------------------------------------------------------

/** @internal */
export class XmlElement {
    readonly children: (XmlElement | string)[] = [];

    constructor(
        /** The name, without the prefix of a namespace. */
        readonly name: string,
        readonly line: number,
        readonly position: number) {
    }

    get hasElements(): boolean {
        return this.children.some(c => typeof c !== "string");
    }

    elements(): XmlElement[] {
        return this.children.filter((c): c is XmlElement => typeof c !== "string");
    }

    /** The text in the element and in the elements inside it. */
    get value(): string {
        let text = "";
        const pending: (XmlElement | string)[] = [this];
        while (pending.length > 0) {
            const next = pending.pop()!;
            if (typeof next === "string") {
                text += next;
            } else {
                for (let i = next.children.length - 1; i >= 0; i--) pending.push(next.children[i]!);
            }
        }
        return text;
    }
}

function isNameStart(code: number): boolean {
    return code >= 0x41 && code <= 0x5a || code >= 0x61 && code <= 0x7a || code === 0x5f || code === 0x3a || code >= 0x80;
}

function isNameChar(code: number): boolean {
    return isNameStart(code) || code >= 0x30 && code <= 0x39 || code === 0x2d || code === 0x2e;
}

function isXmlSpace(code: number): boolean {
    return code === 0x20 || code === 0x09 || code === 0x0a || code === 0x0d;
}

class XmlReader {
    private pos = 0;
    private readonly lineStarts: number[] = [0];

    constructor(private readonly xml: string) {
        for (let i = 0; i < xml.length; i++) {
            const c = xml.charCodeAt(i);
            if (c === 0x0a || c === 0x0d && xml.charCodeAt(i + 1) !== 0x0a) this.lineStarts.push(i + 1);
        }
    }

    private error(message: string, at = this.pos): Asn1ParseError {
        const [line, position] = this.where(at);
        return new Asn1ParseError(`Invalid XML: ${message} (line ${line}, position ${position}).`);
    }

    private where(offset: number): [number, number] {
        let low = 0;
        let high = this.lineStarts.length - 1;
        while (low < high) {
            const middle = (low + high + 1) >> 1;
            if (this.lineStarts[middle]! <= offset) low = middle;
            else high = middle - 1;
        }
        return [low + 1, offset - this.lineStarts[low]! + 1];
    }

    private skipSpace(): void {
        while (this.pos < this.xml.length && isXmlSpace(this.xml.charCodeAt(this.pos))) this.pos++;
    }

    private skipTo(end: string, what: string): string {
        const at = this.xml.indexOf(end, this.pos);
        if (at < 0) {
            throw this.error(`${what} not closed`);
        }
        const text = this.xml.substring(this.pos, at);
        this.pos = at + end.length;
        return text;
    }

    /** Comments, processing instructions and white space, outside the root element. */
    private misc(): void {
        for (;;) {
            this.skipSpace();
            if (this.xml.startsWith("<!--", this.pos)) {
                this.pos += 4;
                this.skipTo("-->", "comment");
            } else if (this.xml.startsWith("<?", this.pos)) {
                this.processingInstruction();
            } else {
                return;
            }
        }
    }

    /**
     * A processing instruction, skipped. The XML declaration is one only as the very first thing of
     * the document (XML 2.8), and no other can have its name, in any case of the letters (2.6).
     */
    private processingInstruction(): void {
        const at = this.pos;
        this.pos += 2;
        const target = this.name();
        if (target.toLowerCase() === "xml" && (at !== 0 || target !== "xml")) {
            throw this.error("an XML declaration is allowed only at the start of the document", at);
        }
        if (target === "xml") {
            this.declaration();
            return;
        }
        this.skipTo("?>", "processing instruction");
    }

    /**
     * The XML declaration, after its name (XML 2.8): the version, which is 1.0, then the encoding
     * and standalone, each one optional, in this order. The encoding is not looked at: the text is
     * characters already.
     */
    private declaration(): void {
        const xml = this.xml;
        const expected = ["version", "encoding", "standalone"];
        let next = 0;
        for (;;) {
            const space = this.pos;
            this.skipSpace();
            if (xml.startsWith("?>", this.pos)) {
                if (next === 0) throw this.error("the XML declaration has no version");
                this.pos += 2;
                return;
            }
            if (this.pos === space) {
                throw this.error(next === 0 ? "the XML declaration has no version" : "white space or \"?>\" expected in the XML declaration");
            }
            const at = this.pos;
            let length = 0;
            while (isNameChar(xml.charCodeAt(at + length))) length++;
            const name = xml.substring(at, at + length);
            const index = expected.indexOf(name, next);
            if (index < 0 || index === 0 && next !== 0) {
                throw this.error(next === 0
                    ? "the XML declaration must start with the version"
                    : "version, encoding and standalone, once and in this order, expected in the XML declaration", at);
            }
            if (next === 0 && index !== 0) {
                throw this.error("the XML declaration must start with the version", at);
            }
            this.pos += length;
            this.skipSpace();
            if (xml[this.pos] !== "=") throw this.error('"=" expected in the XML declaration');
            this.pos++;
            this.skipSpace();
            const quote = xml[this.pos];
            const end = quote === '"' || quote === "'" ? xml.indexOf(quote, this.pos + 1) : -1;
            const close = xml.indexOf("?>", this.pos);
            if (end < 0 || close >= 0 && end > close) {
                throw this.error("a value in quotes expected in the XML declaration");
            }
            const value = xml.substring(this.pos + 1, end);
            if (index === 0 && value !== "1.0") {
                throw this.error("the version of XML must be 1.0", this.pos);
            }
            if (index === 2 && value !== "yes" && value !== "no") {
                throw this.error('standalone must be "yes" or "no"', this.pos);
            }
            this.pos = end + 1;
            next = index + 1;
        }
    }

    private name(): string {
        const start = this.pos;
        if (this.pos >= this.xml.length || !isNameStart(this.xml.charCodeAt(this.pos))) {
            throw this.error("a name expected");
        }
        while (this.pos < this.xml.length && isNameChar(this.xml.charCodeAt(this.pos))) this.pos++;
        return this.xml.substring(start, this.pos);
    }

    parse(): XmlElement {
        const xml = this.xml;
        this.misc();
        if (xml.startsWith("<!DOCTYPE", this.pos)) {
            throw this.error("a DTD is not allowed");
        }
        if (this.pos + 1 >= xml.length || xml[this.pos] !== "<" || !isNameStart(xml.charCodeAt(this.pos + 1))) {
            throw this.error("an element expected");
        }
        let root: XmlElement | null = null;
        let elements = 0;
        const open: { element: XmlElement; qualified: string }[] = [];
        let text = "";
        const flush = () => {
            if (text.length > 0) {
                open[open.length - 1]!.element.children.push(text);
                text = "";
            }
        };
        do {
            if (this.pos >= xml.length) {
                throw this.error(`element <${unquoted(open[open.length - 1]!.qualified)}> not closed`);
            }
            const c = xml.charCodeAt(this.pos);
            if (c !== 0x3c) {
                if (c === 0x26) {
                    text += this.reference();
                } else if (c === 0x0d) {
                    // XML 2.11: a line break is one line feed.
                    text += "\n";
                    this.pos += xml.charCodeAt(this.pos + 1) === 0x0a ? 2 : 1;
                } else if (c < 0x20 && c !== 0x09 && c !== 0x0a || c === 0xfffe || c === 0xffff) {
                    throw this.error("character not allowed");
                } else if (c === 0x5d && xml.startsWith("]]>", this.pos)) {
                    // XML 2.4: the end of a CDATA section can't be in text.
                    throw this.error('"]]>" is not allowed in text');
                } else {
                    // The characters that are only text, up to one that is not: in one piece.
                    const start = this.pos++;
                    for (; this.pos < xml.length; this.pos++) {
                        const d = xml.charCodeAt(this.pos);
                        if (d === 0x3c || d === 0x26 || d === 0x5d || d < 0x20 && d !== 0x09 && d !== 0x0a || d >= 0xfffe) break;
                    }
                    text += xml.substring(start, this.pos);
                }
                continue;
            }
            if (xml.startsWith("<!--", this.pos)) {
                this.pos += 4;
                this.skipTo("-->", "comment");
            } else if (xml.startsWith("<![CDATA[", this.pos)) {
                this.pos += 9;
                text += this.skipTo("]]>", "CDATA section").split("\r\n").join("\n").split("\r").join("\n");
            } else if (xml.startsWith("<?", this.pos)) {
                this.processingInstruction();
            } else if (xml.startsWith("</", this.pos)) {
                const at = this.pos;
                this.pos += 2;
                const qualified = this.name();
                this.skipSpace();
                if (xml[this.pos] !== ">") throw this.error('">" expected');
                this.pos++;
                const top = open[open.length - 1]!;
                if (qualified !== top.qualified) {
                    throw this.error(`</${unquoted(top.qualified)}> expected, found </${unquoted(qualified)}>`, at);
                }
                flush();
                open.pop();
            } else {
                this.pos++;
                const [line, position] = this.where(this.pos);
                // The limits, before anything is built from the text: an element takes many times
                // the memory of its text. The values nest for 64 levels (the check is where they are
                // read, and says where); the last can hold an empty element, as <true/>.
                if (open.length > maxTextDepth) {
                    throw new Asn1ParseError(
                        `Invalid XML: more than ${maxTextDepth} levels of nesting (line ${line}, position ${position}).`);
                }
                if (++elements > maxTextValues) {
                    throw new Asn1ParseError(
                        `Invalid XML: more than ${maxTextValues} elements (line ${line}, position ${position}).`);
                }
                const qualified = this.name();
                const element = new XmlElement(qualified.substring(qualified.lastIndexOf(":") + 1), line, position);
                const empty = this.attributes();
                if (root === null) {
                    root = element;
                } else {
                    flush();
                    open[open.length - 1]!.element.children.push(element);
                }
                if (!empty) {
                    open.push({ element, qualified });
                }
            }
        } while (open.length > 0);
        this.misc();
        if (this.pos < xml.length) {
            throw this.error("text after the element");
        }
        return root!;
    }

    /** The attributes of a start tag, skipped, up to its end. True if the tag is of an empty element. */
    private attributes(): boolean {
        const xml = this.xml;
        for (;;) {
            const before = this.pos;
            this.skipSpace();
            if (xml.startsWith("/>", this.pos)) {
                this.pos += 2;
                return true;
            }
            if (xml[this.pos] === ">") {
                this.pos++;
                return false;
            }
            if (this.pos === before) {
                throw this.error('white space, ">" or "/>" expected');
            }
            this.name();
            this.skipSpace();
            if (xml[this.pos] !== "=") throw this.error('"=" expected');
            this.pos++;
            this.skipSpace();
            const quote = xml[this.pos];
            if (quote !== '"' && quote !== "'") throw this.error("a quoted value expected");
            const end = xml.indexOf(quote, this.pos + 1);
            if (end < 0 || xml.substring(this.pos + 1, end).includes("<")) throw this.error("attribute value not closed");
            this.pos = end + 1;
        }
    }

    /** "&name;", "&#n;" or "&#xn;". */
    private reference(): string {
        const xml = this.xml;
        const end = xml.indexOf(";", this.pos);
        const name = end < 0 || end - this.pos > 12 ? "" : xml.substring(this.pos + 1, end);
        let text: string | null = null;
        switch (name) {
            case "amp": text = "&"; break;
            case "lt": text = "<"; break;
            case "gt": text = ">"; break;
            case "quot": text = '"'; break;
            case "apos": text = "'"; break;
            default: {
                const hex = name.startsWith("#x");
                const digits = name.startsWith("#") ? name.substring(hex ? 2 : 1) : "";
                let code = digits.length === 0 ? -1 : 0;
                for (let i = 0; i < digits.length && code >= 0; i++) {
                    const digit = Number.parseInt(digits[i]!, hex ? 16 : 10);
                    code = Number.isNaN(digit) ? -1 : code * (hex ? 16 : 10) + digit;
                }
                const allowed = code === 0x09 || code === 0x0a || code === 0x0d || code >= 0x20 && code <= 0xd7ff ||
                    code >= 0xe000 && code <= 0xfffd || code >= 0x10000 && code <= 0x10ffff;
                if (allowed) text = String.fromCodePoint(code);
                break;
            }
        }
        if (text === null) {
            throw this.error("reference not allowed");
        }
        this.pos = end + 1;
        return text;
    }
}

/** @internal */
export function parseXml(xml: string): XmlElement {
    return new XmlReader(xml).parse();
}

// ---------------------------------------------------------------
// Names.
// ---------------------------------------------------------------

/**
 * The element name of a type (X.693 8.1 and X.680 table 5): the name of the type it is or refers to,
 * or the name of the built-in type, with an underscore for the space.
 */
/**
 * The element name of a component: its name. The one component of a type that has none (1988) can't be
 * an element without a name: it is named after its type, as a value that stands alone.
 */
function xmlNameOfNamed(name: string, type: Asn1Type): string {
    return name.length > 0 ? name : xmlNameOf(type);
}

function xmlNameOf(type: Asn1Type): string {
    if (type.name !== null) {
        return type.name;
    }
    if (type.kind === Asn1TypeKind.Reference && type.referenceName !== null && type.target !== null && type.target.name !== null) {
        return type.target.name;
    }
    const t = type.kind === Asn1TypeKind.Reference ? type.resolve() ?? type : type;
    switch (t.kind) {
        case Asn1TypeKind.Boolean: return "BOOLEAN";
        case Asn1TypeKind.Integer: return "INTEGER";
        case Asn1TypeKind.Enumerated: return "ENUMERATED";
        case Asn1TypeKind.Real: return "REAL";
        case Asn1TypeKind.Null: return "NULL";
        case Asn1TypeKind.BitString: return "BIT_STRING";
        case Asn1TypeKind.OctetString: return "OCTET_STRING";
        case Asn1TypeKind.ObjectIdentifier: return "OBJECT_IDENTIFIER";
        case Asn1TypeKind.RelativeOid: return "RELATIVE_OID";
        case Asn1TypeKind.Sequence: return "SEQUENCE";
        case Asn1TypeKind.Set: return "SET";
        case Asn1TypeKind.SequenceOf: return "SEQUENCE_OF";
        case Asn1TypeKind.SetOf: return "SET_OF";
        case Asn1TypeKind.Choice: return "CHOICE";
        case Asn1TypeKind.CharacterString:
        case Asn1TypeKind.Time:
            switch (t.universalType) {
                case UniversalTypes.Utf8String: return "UTF8String";
                case UniversalTypes.BmpString: return "BMPString";
                case UniversalTypes.UtcTime: return "UTCTime";
                case UniversalTypes.Date: return "DATE";
                case UniversalTypes.TimeOfDay: return "TIME_OF_DAY";
                case UniversalTypes.DateTime: return "DATE_TIME";
                case UniversalTypes.Duration: return "DURATION";
                case UniversalTypes.Time: return "TIME";
                case null: return "STRING";
                default: return enumName(UniversalTypes, t.universalType);
            }
        case Asn1TypeKind.Any: return "ANY";
        default: return "OPEN_TYPE";
    }
}

/**
 * X.693 8.3.2: in a SEQUENCE OF or SET OF, a BOOLEAN, an ENUMERATED, a NULL and a CHOICE have no
 * element of their own: their value already is one (true, an item, NULL, the alternative).
 */
function itemIsItsOwnElement(itemType: Asn1Type | null): boolean {
    const kind = itemType?.resolve()?.kind;
    return kind === Asn1TypeKind.Boolean || kind === Asn1TypeKind.Enumerated || kind === Asn1TypeKind.Null ||
        kind === Asn1TypeKind.Choice;
}

// ---------------------------------------------------------------
// Writer.
// ---------------------------------------------------------------

function xmlText(text: string): string {
    let out = "";
    for (let i = 0; i < text.length; i++) {
        const c = text[i]!;
        switch (c) {
            case "&": out += "&amp;"; break;
            case "<": out += "&lt;"; break;
            case ">": out += "&gt;"; break;
            // Kept as they are by a reader only if written this way.
            case "\r": out += "&#13;"; break;
            default: {
                const code = c.charCodeAt(0);
                if (code < 0x20 && c !== "\t" && c !== "\n" || code === 0xfffe || code === 0xffff) {
                    throw new RangeError(`Character U+${code.toString(16).toUpperCase().padStart(4, "0")} can't be written in XML.`);
                }
                out += c;
                break;
            }
        }
    }
    return out;
}

function indent(indented: boolean, level: number): string {
    return indented ? "\n" + " ".repeat(level * 2) : "";
}

/** <name>value</name>, or <name/> for a value without contents. */
function writeElement(name: string, e: Asn1Element, indented: boolean, level: number): string {
    const [contents, nested] = writeValue(e, indented, level + 1);
    if (contents.length === 0) {
        return `<${name}/>`;
    }
    return `<${name}>${contents}${nested ? indent(indented, level) : ""}</${name}>`;
}

/** The contents of an element, and whether they are elements on lines of their own. */
function writeValue(e: Asn1Element, indented: boolean, level: number): [string, boolean] {
    switch (e.kind) {
        case Asn1TypeKind.Sequence:
        case Asn1TypeKind.Set: {
            let out = "";
            let any = false;
            for (const field of e.fields) {
                if (field.isDefault) continue;
                out += indent(indented, level) + writeElement(xmlNameOfNamed(field.name, field.type), field, indented, level);
                any = true;
            }
            return [out, any];
        }
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf: {
            const list = e.definition;
            const own = itemIsItsOwnElement(list?.elementType ?? null);
            const itemName = list?.elementName ?? null;
            let out = "";
            for (const item of e.items) {
                // The alternative of a CHOICE starts its own line.
                if (!(own && item.kind === Asn1TypeKind.Choice)) {
                    out += indent(indented, level);
                }
                if (own && item.kind === Asn1TypeKind.Null) {
                    out += "<NULL/>"; // alone, a NULL has no contents to stand for it
                } else if (own) {
                    out += writeValue(item, indented, level)[0];
                } else {
                    out += writeElement(itemName ?? xmlNameOf(item.type), item, indented, level);
                }
            }
            return [out, e.items.length > 0];
        }
        case Asn1TypeKind.Boolean:
            return [e.boolean ? "<true/>" : "<false/>", false];
        case Asn1TypeKind.Integer:
        case Asn1TypeKind.Enumerated:
            // A named number or an item, as an empty element (X.680 19.9); any other value as a number.
            return [e.namedValue !== null ? `<${e.namedValue}/>` : e._integerText(), false];
        case Asn1TypeKind.Null:
            return ["", false];
        case Asn1TypeKind.Real: {
            const real = e.real;
            if (Number.isNaN(real)) return ["<NOT-A-NUMBER/>", false];
            if (real === Infinity) return ["<PLUS-INFINITY/>", false];
            if (real === -Infinity) return ["<MINUS-INFINITY/>", false];
            return [Object.is(real, -0) ? "-0" : realText(real), false];
        }
        case Asn1TypeKind.BitString:
            return [e.bits.toString(), false];
        case Asn1TypeKind.ObjectIdentifier:
        case Asn1TypeKind.RelativeOid:
            return [e.objectIdentifier, false];
        case Asn1TypeKind.CharacterString:
        case Asn1TypeKind.Time:
            return [xmlText(e.text), false];
        default:
            break;
    }
    if (e.kind === Asn1TypeKind.Choice && e.choice !== null && e.chosen !== null) {
        return [indent(indented, level) + writeElement(xmlNameOfNamed(e.choice, e.chosen.type), e.chosen, indented, level), true];
    }
    if (e.kind === Asn1TypeKind.OctetString && e.definedValue === null) {
        return [compactHex(e.bytes), false];
    }
    if ((e.kind === Asn1TypeKind.OctetString || e.kind === Asn1TypeKind.Any || e.kind === Asn1TypeKind.OpenType) &&
        e.definedValue !== null) {
        // OCTET STRING (CONTAINING Type), and an ANY or open type whose type was found: the value, as an element.
        const inner = e.definedValue;
        return [indent(indented, level) + writeElement(xmlNameOf(inner.type), inner, indented, level), true];
    }
    // No type to write it with: the BER encoding of the value, as hexadecimal digits.
    const node = untypedNode(e);
    return [node === null ? "" : compactHex(encodeNodes(node, EncodingRules.Ber)), false];
}

// ---------------------------------------------------------------
// From XML to the values encode takes.
// ---------------------------------------------------------------

function xmlError(at: XmlElement, path: string, message: string): Asn1ParseError {
    return new Asn1ParseError(`${path}: ${message} (line ${at.line}, position ${at.position}).`);
}

function trim(text: string): string {
    let start = 0;
    let end = text.length;
    while (start < end && isWhiteSpace(text[start])) start++;
    while (end > start && isWhiteSpace(text[end - 1])) end--;
    return text.substring(start, end);
}

/** The text of an element that holds no elements, without the white space around it. */
function textOf(element: XmlElement, path: string, what: string): string {
    if (element.hasElements) {
        throw xmlError(element, path, `${what} expected, found elements`);
    }
    return trim(element.value);
}

/** The single element inside an element, or null if it holds only text. */
function onlyChild(element: XmlElement, path: string): XmlElement | null {
    let only: XmlElement | null = null;
    for (const child of element.elements()) {
        if (only !== null) {
            throw xmlError(child, path, "one element expected, found more");
        }
        only = child;
    }
    if (only !== null && element.children.some(c => typeof c === "string" && trim(c).length > 0)) {
        throw xmlError(element, path, "an element or text expected, found both");
    }
    return only;
}

function hexOf(element: XmlElement, path: string): Uint8Array {
    // The digits, without the white space among them: in one pass over the text.
    const text = textOf(element, path, "hexadecimal digits");
    const bytes = new Uint8Array(text.length >> 1);
    let digits = 0;
    let high = 0;
    let valid = true;
    for (let i = 0; i < text.length; i++) {
        const c = text.charCodeAt(i);
        const digit = c >= 0x30 && c <= 0x39 ? c - 0x30
            : c >= 0x61 && c <= 0x66 ? c - 0x61 + 10
            : c >= 0x41 && c <= 0x46 ? c - 0x41 + 10
            : -1;
        if (digit < 0) {
            if (c === 0x20 || c === 0x0a || c === 0x0d || c === 0x09 || isWhiteSpace(text[i])) {
                continue;
            }
            valid = false;
        }
        if (digits % 2 === 0) high = digit;
        else bytes[digits >> 1] = high << 4 | digit & 0xf;
        digits++;
    }
    if (digits % 2 !== 0) {
        throw xmlError(element, path, "an even number of hexadecimal digits expected");
    }
    if (!valid) {
        throw xmlError(element, path, "hexadecimal digits expected");
    }
    return bytes.subarray(0, digits >> 1);
}

function digitsFrom(text: string, start: number): number {
    let pos = start;
    while (pos < text.length && text.charCodeAt(pos) >= 0x30 && text.charCodeAt(pos) <= 0x39) pos++;
    return pos;
}

function integerOf(element: XmlElement, text: string, path: string): bigint {
    // At most 4096 digits: parsing is not linear.
    const start = text.startsWith("-") || text.startsWith("+") ? 1 : 0;
    if (text.length === 0 || text.length > 4096 || start === text.length || digitsFrom(text, start) !== text.length) {
        throw xmlError(element, path, "an integer expected");
    }
    return BigInt(text);
}

/** A number as .NET reads one: a sign, digits with a point, an exponent. Null if it is not one. */
function numberOf(text: string): number | null {
    if (text === "Infinity" || text === "+Infinity") return Infinity;
    if (text === "-Infinity") return -Infinity;
    let pos = text.startsWith("-") || text.startsWith("+") ? 1 : 0;
    const whole = digitsFrom(text, pos);
    let digits = whole - pos;
    pos = whole;
    if (text[pos] === ".") {
        const fraction = digitsFrom(text, pos + 1);
        digits += fraction - pos - 1;
        pos = fraction;
    }
    if (digits === 0) return null;
    if (text[pos] === "e" || text[pos] === "E") {
        pos++;
        if (text[pos] === "-" || text[pos] === "+") pos++;
        const exponent = digitsFrom(text, pos);
        if (exponent === pos) return null;
        pos = exponent;
    }
    return pos === text.length ? Number(text) : null;
}

class XmlToValues {
    // The SEQUENCE and SET values being read, the innermost last, each with the components read so far.
    private readonly reading: BuildFrame[] = [];

    /** The value encode takes for the type, from the contents of its element. */
    read(element: XmlElement, position: Asn1Type, path: string, depth: number): unknown {
        if (depth > maxTextDepth) {
            throw xmlError(element, path, `more than ${maxTextDepth} levels of nesting`);
        }
        let t: Asn1Type | null = position;
        for (let guard = 0; t !== null && t.kind === Asn1TypeKind.Reference; guard++) {
            if (guard > 1000) throw new Asn1ParseError(`${path}: references loop.`);
            t = t.target;
        }
        switch (t?.kind) {
            case Asn1TypeKind.Sequence:
            case Asn1TypeKind.Set:
                return this.fields(element, t, path, depth);
            case Asn1TypeKind.SequenceOf:
            case Asn1TypeKind.SetOf: {
                const own = itemIsItsOwnElement(t.elementType);
                const items: unknown[] = [];
                for (const child of element.elements()) {
                    const itemPath = `${path}[${items.length}]`;
                    items.push(own
                        ? this.item(child, t.elementType!, itemPath, depth + 1)
                        : this.read(child, t.elementType!, itemPath, depth + 1));
                }
                return items;
            }
            case Asn1TypeKind.Choice: {
                const chosen = onlyChild(element, path);
                if (chosen === null) throw xmlError(element, path, "the element of an alternative expected");
                return this.item(chosen, t, path, depth);
            }
            case Asn1TypeKind.Boolean: {
                // <true/> and <false/>; the text "true" and "false" of later editions is read too.
                const word = onlyChild(element, path)?.name ?? trim(element.value);
                if (word === "true" || word === "1") return true;
                if (word === "false" || word === "0") return false;
                throw xmlError(element, path, "<true/> or <false/> expected");
            }
            case Asn1TypeKind.Integer: {
                // A number, or the name of a named number as an empty element.
                const named = onlyChild(element, path);
                return named !== null ? named.name : integerOf(element, trim(element.value), path);
            }
            case Asn1TypeKind.Enumerated: {
                // The item as an empty element, or as text; a number for an item of a later version.
                const item = onlyChild(element, path)?.name ?? trim(element.value);
                return item.length > 0 && (isDigit(item[0]) || item.startsWith("-")) ? integerOf(element, item, path) : item;
            }
            case Asn1TypeKind.Null:
                // Empty; <NULL/> inside it is read too.
                if (trim(element.value).length > 0 || element.elements().some(c => c.name !== "NULL")) {
                    throw xmlError(element, path, "an empty element expected");
                }
                return null;
            case Asn1TypeKind.Real: {
                const real = onlyChild(element, path)?.name ?? trim(element.value);
                switch (real) {
                    case "PLUS-INFINITY":
                    case "INF": return Infinity;
                    case "MINUS-INFINITY":
                    case "-INF": return -Infinity;
                    case "NOT-A-NUMBER":
                    case "NaN": return Number.NaN;
                    case "-0": return -0;
                    default: break;
                }
                const number = real.length <= 400 ? numberOf(real) : null;
                if (number === null) throw xmlError(element, path, "a number expected");
                return number;
            }
            case Asn1TypeKind.BitString: {
                if (element.hasElements) {
                    // Named bits, as empty elements: the bits that are set.
                    return element.elements().map(c => c.name);
                }
                let bits = "";
                for (const c of element.value) {
                    if (isWhiteSpace(c)) continue;
                    if (c !== "0" && c !== "1") throw xmlError(element, path, "binary digits expected");
                    bits += c;
                }
                const bytes = new Uint8Array((bits.length + 7) >> 3);
                for (let i = 0; i < bits.length; i++) {
                    if (bits[i] === "1") bytes[i >> 3]! |= 0x80 >> (i % 8);
                }
                return new BitString(bytes, bytes.length * 8 - bits.length);
            }
            case Asn1TypeKind.OctetString: {
                const inside = element.hasElements ? plainContained(position) : null;
                // OCTET STRING (CONTAINING Type): the value in it, as an element.
                return inside !== null ? this.ofFound(element, inside, position, path, depth, true) : hexOf(element, path);
            }
            case Asn1TypeKind.ObjectIdentifier:
            case Asn1TypeKind.RelativeOid:
            case Asn1TypeKind.Time:
                return textOf(element, path, "text");
            case Asn1TypeKind.CharacterString:
                // Every character counts, white space included.
                if (element.hasElements) throw xmlError(element, path, "text expected, found elements");
                return element.value;
            default:
                // ANY, open types, types of modules not given: the BER encoding, as hexadecimal digits.
                return hexOf(element, path);
        }
    }

    private fields(element: XmlElement, t: Asn1Type, path: string, depth: number): Map<string, unknown> {
        const fields = new Map<string, unknown>();
        this.reading.push({ type: t, values: fields });
        const fromTable: [Asn1Component, XmlElement][] = [];
        for (const child of element.elements()) {
            const name = child.name;
            const component = t.components.find(c => xmlNameOfNamed(c.name, c.type) === name);
            if (component === undefined) {
                // A component of a later version of an extensible type: nothing to read it with.
                if (t.isExtensible) continue;
                throw xmlError(child, path, `<${unquoted(name)}> is not a component of ${t}`);
            }
            if (fields.has(component.name) || fromTable.some(f => f[0] === component)) {
                throw xmlError(child, path, `<${name}> is repeated`);
            }
            if (tableOfComponent(component.type).open !== null) {
                // Its type is said by another component: read after the others.
                fromTable.push([component, child]);
                continue;
            }
            fields.set(component.name, this.read(child, component.type, `${path}.${name}`, depth + 1));
        }
        for (const [component, child] of fromTable) {
            const { open, shape } = tableOfComponent(component.type);
            const found = typeFromTable(open!, reference => identifyIn(this.reading, reference)).type;
            const childPath = `${path}.${component.name}`;
            if (shape === TableShape.Items && found !== null) {
                const elementType = component.type.resolve()!.elementType!;
                fields.set(component.name, child.elements()
                    .map((item, i) => this.ofFound(item, found, elementType, `${childPath}[${i}]`, depth + 2, false)));
            } else {
                fields.set(component.name, this.ofFound(child, shape === TableShape.Items ? null : found, component.type, childPath,
                    depth + 1, shape === TableShape.Contents));
            }
        }
        this.reading.pop();
        return fields;
    }

    /**
     * A value whose type was found: the element inside, read with that type. Without a type, or with
     * digits in place of an element, the hexadecimal digits of an encoding, as the position says.
     */
    private ofFound(element: XmlElement, found: Asn1Type | null, position: Asn1Type, path: string, depth: number,
        contents: boolean): unknown {
        const inner = found !== null && element.hasElements ? onlyChild(element, path) : null;
        if (found === null || inner === null) {
            return found !== null && contents ? hexOf(element, path) : this.read(element, position, path, depth);
        }
        const node = nodeFromText(found, this.read(inner, found, path, depth + 1), path, "XML");
        return contents ? encodeNodes(node, EncodingRules.Der) : node;
    }

    /**
     * A value that is its own element: an item of a SEQUENCE OF BOOLEAN, ENUMERATED, NULL or CHOICE,
     * and the alternative of a CHOICE.
     */
    private item(element: XmlElement, itemType: Asn1Type, path: string, depth: number): unknown {
        const t = itemType.resolve();
        const name = element.name;
        switch (t?.kind) {
            case Asn1TypeKind.Boolean:
                if (name === "true") return true;
                if (name === "false") return false;
                throw xmlError(element, path, "<true/> or <false/> expected");
            case Asn1TypeKind.Enumerated:
                return name;
            case Asn1TypeKind.Null:
                if (name !== "NULL") throw xmlError(element, path, "<NULL/> expected");
                return null;
            case Asn1TypeKind.Choice: {
                const alternative = t.components.find(c => xmlNameOfNamed(c.name, c.type) === name);
                if (alternative === undefined) {
                    throw xmlError(element, path, `<${unquoted(name)}> is not an alternative of ${t}`);
                }
                return new Asn1Choice(alternative.name, this.read(element, alternative.type, `${path}.${alternative.name}`, depth + 1));
            }
            default:
                return this.read(element, itemType, path, depth);
        }
    }
}

// ---------------------------------------------------------------
// What Asn1Schema offers.
// ---------------------------------------------------------------

/**
 * @param fromData The element was given by the caller as it was decoded: what can't be written is
 * in the data, not in values given by the caller.
 * @internal
 */
export function toXml(element: Asn1Element, indented: boolean): string {
    return writeElement(xmlNameOf(element.type), element, indented, 0);
}

/** @internal */
export function fromXml(schema: Asn1Schema, xml: string, type: string | Asn1Type, options: DecodeOptions): Asn1Element {
    if (typeof xml !== "string") {
        throw new TypeError("The XML must be a string.");
    }
    const resolved = typeOf(schema, type);
    const root = parseXml(xml);
    const name = xmlNameOf(resolved);
    if (root.name !== name) {
        throw xmlError(root, name, `element <${name}> expected, found <${unquoted(root.name)}>`);
    }
    const value = new XmlToValues().read(root, resolved, name, 1);
    return elementFromText(schema, resolved, value, options, "XML");
}
