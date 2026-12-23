/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// MiniBer.UnitTests/TestData/NodeVectors.txt holds data to decode and nodes to build, each followed
// by what the .NET library makes of it: nodes, values, encodings, errors. The .NET tests check the
// file against the .NET library; here it is checked against this one, line by line. So the two
// libraries are proven to behave the same on all of it.

import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import {
    Asn1ParseError, Asn1Time, Classes, DecodeOptions, EncodingRules, Node, Tag, UnexpectedEndOfStreamError,
    UniversalTypes, decode, encode,
} from "../dist/index.js";

const file = new URL("../../MiniBer.UnitTests/TestData/NodeVectors.txt", import.meta.url);

// ---------------------------------------------------------------
// Cases.
// ---------------------------------------------------------------

/** Reads every node, also those DecodeOptions.Lazy leaves for later. */
function readAll(nodes) {
    let count = 0;
    for (const node of nodes.descendants()) {
        count += node.length >= 0 ? 1 : 0;
    }
    return count;
}

function decodeCase(data, output, more = DecodeOptions.None) {
    let nodes = null;
    try {
        const decoded = decode(data, more);
        readAll(decoded);
        nodes = decoded;
        output.push("none: " + nodes.length);
        dump(nodes, 1, true, output);
    } catch (error) {
        output.push("none: " + errorText(error));
    }
    if (nodes !== null) {
        encodings(nodes, output);
    }
    output.push("requireDer: " + strict(data, DecodeOptions.RequireDer | more));
    output.push("requireCer: " + strict(data, DecodeOptions.RequireCer | more));
    try {
        const headers = decode(data, DecodeOptions.NoData | more);
        output.push("noData: " + headers.length);
        dump(headers, 1, false, output);
        output.push("noData.ber: " + encoded(headers, EncodingRules.Ber));
    } catch (error) {
        output.push("noData: " + errorText(error));
    }
}

function buildCase(text, output) {
    let node;
    try {
        node = build(parse(text, { pos: 0 }));
    } catch {
        // Values the factory methods refuse: which error says so is not the same in every language.
        output.push("build: error");
        return;
    }
    output.push("node: 1");
    dump([node], 1, true, output);
    encodings([node], output);
}

function encodings(nodes, output) {
    output.push("ber: " + encoded(nodes, EncodingRules.Ber));
    output.push("der: " + encoded(nodes, EncodingRules.Der));
    output.push("cer: " + encoded(nodes, EncodingRules.Cer));
}

function encoded(nodes, rules) {
    try {
        return short(encode(nodes, rules));
    } catch (error) {
        return errorText(error);
    }
}

function strict(data, options) {
    try {
        const nodes = decode(data, options);
        readAll(nodes);
        return "ok " + nodes.length;
    } catch (error) {
        return errorText(error);
    }
}

function errorText(error) {
    if (error instanceof UnexpectedEndOfStreamError) return "error end";
    if (error instanceof Asn1ParseError) return "error parse: " + error.message;
    return "error other";
}

// ---------------------------------------------------------------
// Nodes, as text.
// ---------------------------------------------------------------

function dump(nodes, level, values, output) {
    for (const node of nodes) {
        let line = " ".repeat(level * 2);
        line += "@" + node.offset;
        line += " " + node.tag.toString();
        line += node.isConstructed ? " C " : " P ";
        line += node.length;
        if (node.indefiniteLength) line += " indefinite";
        line += " " + plain(node.identifierOctets) + "/" + plain(node.lengthOctets);
        line += " [" + node.toString() + "]";
        if (values) {
            line += value(node);
            if (!node.isConstructed && node.length > 0) {
                const inner = node.tryParseSubNodes();
                if (inner !== null) line += " sub=" + inner.length;
            }
        }
        output.push(line);
        if (node.nodes !== null) {
            dump(node.nodes, level + 1, values, output);
        }
    }
}

function value(node) {
    if (node.tagClass !== Classes.Universal) {
        return "";
    }
    try {
        switch (node.tagNumber) {
            case UniversalTypes.Boolean:
                return " = " + (node.readBoolean() ? "true" : "false");
            case UniversalTypes.Integer:
                return " = " + node.readInteger().toString() + " / " + int32(node);
            case UniversalTypes.Enumerated:
                return " = " + node.readEnumerated();
            case UniversalTypes.Null:
                node.readNull();
                return " = null";
            case UniversalTypes.BitString: {
                const bits = node.readBitString();
                return " = " + bits.unusedBits + ":" + short(bits.bytes);
            }
            case UniversalTypes.OctetString:
                return " = " + short(node.readOctetString());
            case UniversalTypes.ObjectIdentifier:
                return " = " + node.readObjectIdentifier();
            case UniversalTypes.RelativeOid:
                return " = " + node.readRelativeObjectIdentifier();
            case UniversalTypes.Real: {
                const real = node.readReal();
                if (Number.isNaN(real)) return " = NaN";
                const view = new DataView(new ArrayBuffer(8));
                view.setFloat64(0, real);
                return " = " + view.getBigUint64(0).toString(16).toUpperCase().padStart(16, "0");
            }
            case UniversalTypes.UtcTime:
                return " = " + time(node.readUtcTime());
            case UniversalTypes.GeneralizedTime:
                return " = " + time(node.readGeneralizedTime());
            case UniversalTypes.ObjectDescriptor:
            case UniversalTypes.Utf8String:
            case UniversalTypes.NumericString:
            case UniversalTypes.PrintableString:
            case UniversalTypes.T61String:
            case UniversalTypes.VideotexString:
            case UniversalTypes.IA5String:
            case UniversalTypes.GraphicString:
            case UniversalTypes.VisibleString:
            case UniversalTypes.GeneralString:
            case UniversalTypes.UniversalString:
            case UniversalTypes.BmpString:
                return " = " + quote(node.readString());
            default:
                return "";
        }
    } catch (error) {
        if (error instanceof Asn1ParseError) return " = ! " + error.message;
        throw error;
    }
}

function int32(node) {
    try {
        return String(node.readInt32());
    } catch (error) {
        if (error instanceof Asn1ParseError) return "! " + error.message;
        throw error;
    }
}

function time(value) {
    return value.unixTicks.toString() + "/" + value.offsetMinutes;
}

/** Text between quotes, with all but the printable ASCII characters as \uXXXX. */
function quote(text) {
    let ret = '"';
    const shown = Math.min(text.length, 64);
    for (let i = 0; i < shown; i++) {
        const ch = text.charCodeAt(i);
        ret += ch >= 0x20 && ch <= 0x7e && ch !== 0x22 && ch !== 0x5c
            ? text[i]
            : "\\u" + ch.toString(16).toUpperCase().padStart(4, "0");
    }
    ret += '"';
    if (text.length > shown) {
        const units = new Uint8Array(text.length * 2);
        for (let i = 0; i < text.length; i++) {
            units[i * 2] = text.charCodeAt(i) >> 8;
            units[i * 2 + 1] = text.charCodeAt(i) & 0xff;
        }
        ret += "... " + text.length + "#" + hash(units);
    }
    return ret;
}

function plain(bytes) {
    if (bytes === null) return "null";
    if (bytes.length === 0) return "-";
    let text = "";
    for (const b of bytes) text += b.toString(16).toUpperCase().padStart(2, "0");
    return text;
}

/** Bytes in hexadecimal; long ones as their beginning, their number and a hash of them all. */
function short(bytes) {
    if (bytes.length <= 48) {
        return plain(bytes);
    }
    return plain(bytes.subarray(0, 16)) + "... " + bytes.length + "#" + hash(bytes);
}

/** FNV-1a, 32 bits. */
function hash(bytes) {
    let h = 2166136261;
    for (const b of bytes) {
        h = Math.imul(h ^ b, 16777619) >>> 0;
    }
    return h.toString(16).toUpperCase().padStart(8, "0");
}

// ---------------------------------------------------------------
// Cases, read.
// ---------------------------------------------------------------

/** Bytes written as "0A", as "0A0B0C", as "0A*1000" (the same byte many times) or as "-" (none). */
function hex(tokens) {
    const bytes = [];
    for (const token of tokens) {
        if (token.length === 0 || token === "-") {
            continue;
        }
        const star = token.indexOf("*");
        if (star >= 0) {
            const value = parseInt(token.substring(0, star), 16);
            const count = parseInt(token.substring(star + 1), 10);
            for (let i = 0; i < count; i++) bytes.push(value);
            continue;
        }
        for (let i = 0; i < token.length; i += 2) {
            const value = parseInt(token.substring(i, i + 2), 16);
            if (Number.isNaN(value) || token.length % 2 !== 0) throw new Error("Not hexadecimal: " + token);
            bytes.push(value);
        }
    }
    return Uint8Array.from(bytes);
}

class Text {
    constructor(value) {
        this.value = value;
    }
}

/** An expression: a word, a text between quotes, or a list between parentheses. */
function parse(text, at) {
    while (text[at.pos] === " ") at.pos++;
    if (text[at.pos] === "(") {
        at.pos++;
        const list = [];
        for (;;) {
            while (text[at.pos] === " ") at.pos++;
            if (text[at.pos] === ")") {
                at.pos++;
                return list;
            }
            if (at.pos >= text.length) throw new Error("Unfinished expression.");
            list.push(parse(text, at));
        }
    }
    if (text[at.pos] === '"') {
        at.pos++;
        let value = "";
        while (text[at.pos] !== '"') {
            if (at.pos >= text.length) throw new Error("Unfinished text.");
            if (text[at.pos] === "\\") {
                value += String.fromCharCode(parseInt(text.substring(at.pos + 2, at.pos + 6), 16));
                at.pos += 6;
            } else {
                value += text[at.pos++];
            }
        }
        at.pos++;
        return new Text(value);
    }
    const start = at.pos;
    while (at.pos < text.length && text[at.pos] !== " " && text[at.pos] !== ")") at.pos++;
    return text.substring(start, at.pos);
}

function tagOf(item) {
    const number = parseInt(item.substring(1), 10);
    switch (item[0]) {
        case "U": return new Tag(Classes.Universal, number);
        case "A": return Tag.application(number);
        case "C": return Tag.context(number);
        default: return Tag.private(number);
    }
}

function whole(item) {
    if (!/^-?[0-9]+$/.test(item)) throw new Error("Not a number: " + item);
    return BigInt(item);
}

function build(list) {
    const rest = from => list.slice(from).map(build);
    const bytes = item => hex(item.split("."));
    switch (list[0]) {
        case "bool": return Node.boolean(list[1] === "true");
        case "int": return Node.integer(whole(list[1]));
        case "enum": return Node.enumerated(Number(whole(list[1])));
        case "null": return Node.null();
        case "bits": return Node.bitString(bytes(list[1]), Number(whole(list[2])));
        case "octets": return Node.octetString(bytes(list[1]));
        case "oid": return Node.objectIdentifier(list[1].value);
        case "reloid": return Node.relativeObjectIdentifier(list[1].value);
        case "str": {
            const type = UniversalTypes[list[1]];
            if (typeof type !== "number") throw new Error("Not a type: " + list[1]);
            return Node.string(type, list[2].value);
        }
        case "utc": return Node.utcTime(new Asn1Time(whole(list[1])));
        case "gentime": return Node.generalizedTime(new Asn1Time(whole(list[1])));
        case "real": {
            const view = new DataView(new ArrayBuffer(8));
            view.setBigUint64(0, BigInt("0x" + list[1]));
            return Node.real(view.getFloat64(0));
        }
        case "prim": return Node.create(tagOf(list[1]), bytes(list[2]));
        case "cons": return Node.create(tagOf(list[1]), rest(2));
        case "seq": return Node.sequence(rest(1));
        case "set": return Node.set(rest(1));
        case "setof": return Node.setOf(rest(1));
        case "implicit": return build(list[2]).implicit(tagOf(list[1]));
        case "explicit": return build(list[2]).explicit(tagOf(list[1]));
        case "withcontents": return build(list[1]).withContents(bytes(list[2]));
        case "withnodes": return build(list[1]).withNodes(rest(2));
        case "decode": {
            const node = decode(bytes(list[1])).get(0);
            if (node === undefined) throw new Error("No node.");
            return node;
        }
        default: throw new Error("Unknown operation " + list[0] + ".");
    }
}

// ---------------------------------------------------------------
// The file.
// ---------------------------------------------------------------

const lines = readFileSync(file, "latin1").replaceAll("\r\n", "\n").replace(/\n+$/, "").split("\n");

/** The cases of the file: each with its line number and the results that follow it. */
function cases() {
    const all = [];
    for (let i = 0; i < lines.length; i++) {
        const line = lines[i];
        if (line.startsWith("> ")) {
            all.push({ line: i + 1, text: line, expected: [] });
        } else if (!line.startsWith("#")) {
            all[all.length - 1].expected.push(line);
        }
    }
    return all;
}

function run(kind, prefix, action, atLeast = 100) {
    test(`${kind}: the same results as the .NET library`, () => {
        let count = 0;
        for (const item of cases()) {
            if (!item.text.startsWith(prefix)) continue;
            const actual = [];
            action(item.text.substring(prefix.length), actual);
            assert.deepEqual(actual, item.expected, `Line ${item.line}: ${item.text.substring(0, 200)}`);
            count++;
        }
        assert.ok(count > atLeast, `Only ${count} cases found.`);
    });
}

run("decode", "> decode ", (text, output) => decodeCase(hex(text.split(" ")), output));
run("build", "> build ", (text, output) => buildCase(text, output));
// The data decoded without the contents, with the strict rules: what the headers say by themselves.
run("headers", "> headers ", (text, output) => {
    const data = hex(text.split(" "));
    output.push("noData.der: " + strict(data, DecodeOptions.NoData | DecodeOptions.RequireDer));
    output.push("noData.cer: " + strict(data, DecodeOptions.NoData | DecodeOptions.RequireCer));
}, 40);
// A value whose contents are read as nodes, with limits on their nesting and on their number.
run("contents", "> contents ", (text, output) => {
    const parts = text.split(" ");
    const inner = decode(hex(parts.slice(2))).get(0).tryParseSubNodes(DecodeOptions.None, Number(parts[0]), Number(parts[1]));
    output.push("contents: " + (inner === null ? "no" : inner.length));
}, 5);

// With DecodeOptions.Lazy the nodes are read when they are asked for: once they are all read, they
// are the nodes of decoding without the option, and data that is not valid is refused with the
// same errors.
test("decode: lazily, the same nodes and the same errors", () => {
    const lines = readFileSync(file, "utf8").replace(/\r\n/g, "\n").split("\n").filter(l => l.startsWith("> decode "));
    let otherError = 0;
    for (const line of lines) {
        const data = hex(line.substring(9).split(" "));
        const whole = [];
        const lazy = [];
        decodeCase(data, whole);
        decodeCase(data, lazy, DecodeOptions.Lazy);
        assert.equal(lazy.filter(l => l.includes("error")).length, whole.filter(l => l.includes("error")).length, line);
        if (whole.join("\n") === lazy.join("\n")) {
            continue;
        }
        // Data with more than one thing wrong: which one is found first depends on the order the nodes
        // are read in, and reading lazily reads a level before the levels inside it.
        otherError++;
        for (let i = 0; i < whole.length; i++) {
            assert.ok(whole[i] === lazy[i] || (whole[i].includes(": error") && lazy[i].includes(": error")), `${line}\n${whole[i]}\n${lazy[i]}`);
        }
    }
    assert.ok(lines.length > 500);
    assert.equal(otherError, 10, "the cases the .NET library finds another error in");
});
