/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import assert from "node:assert/strict";
import { test } from "node:test";
import {
    Asn1Codec, Asn1ParseError, Asn1Schema, Asn1SchemaError, BitString, DecodeOptions, EncodingRules, Node, Tag, decode, encode,
} from "../dist/index.js";

const module = body => `M DEFINITIONS ::= BEGIN ${body} END`;

test("types and values without end are an error when the modules are read", () => {
    const cases = [
        ["B ::= SEQUENCE { b SEQUENCE { COMPONENTS OF B } }", /COMPONENTS OF refers back to the type itself/],
        ["B ::= SEQUENCE { b SEQUENCE OF SEQUENCE { COMPONENTS OF C } } C ::= SEQUENCE { COMPONENTS OF B }",
            /COMPONENTS OF refers back to the type itself/],
        ["A ::= SEQUENCE { a A DEFAULT {} }", /The DEFAULT of component a holds the component itself/],
        ["A ::= SEQUENCE { a A DEFAULT {}, b A DEFAULT {} }", /The DEFAULT of component a holds the component itself/],
        ["A ::= SEQUENCE { a B DEFAULT {} } B ::= SEQUENCE { b A DEFAULT {} }", /holds the component itself/],
        // 200,000 levels: the stack, before the levels were counted.
        ["T ::= " + "INSTANCE OF ".repeat(200000) + "X", /nested more than 100 levels/],
    ];
    for (const [body, message] of cases) {
        assert.throws(() => Asn1Schema.parse(module(body)), error =>
            error instanceof Asn1SchemaError && message.test(error.message) && error.moduleName === "M", body.slice(0, 60));
    }
});

test("COMPONENTS OF in a chain has a limit", () => {
    const chain = count => module(
        Array.from({ length: count }, (_, i) => `T${i} ::= SEQUENCE { COMPONENTS OF T${i + 1} }`).join(" ") +
        ` T${count} ::= SEQUENCE { a NULL }`);
    assert.deepEqual(Asn1Schema.parse(chain(100)).getType("T0").components.map(c => c.name), ["a"]);
    assert.throws(() => Asn1Schema.parse(chain(5000)), error =>
        error instanceof Asn1SchemaError && /COMPONENTS OF nested more than 100 levels/.test(error.message));
});

test("COMPONENTS OF inside another type is still read", () => {
    const schema = Asn1Schema.parse(module(
        "B ::= SEQUENCE { b P{B} OPTIONAL } P{T} ::= SEQUENCE { COMPONENTS OF T } " +
        "X ::= SEQUENCE { x B OPTIONAL, COMPONENTS OF Y } " +
        "Y ::= SEQUENCE { y SEQUENCE OF SEQUENCE { COMPONENTS OF Z } } " +
        "Z ::= SEQUENCE { z INTEGER DEFAULT 3, w Y OPTIONAL }"));
    assert.deepEqual(schema.getType("X").components.map(c => c.name), ["x", "y"]);
    assert.deepEqual(schema.getType("Y").components[0].type.elementType.components.map(c => c.name), ["z", "w"]);
});

test("a type that is its own contents is read for sixteen levels", () => {
    const schema = Asn1Schema.parse(module("A ::= OCTET STRING (CONTAINING A)"));
    // From JSON: the value in the value, for the levels decoding reads; then the octets.
    let expected = Uint8Array.of(0);
    for (let i = 0; i <= 16; i++) expected = encode(Node.octetString(expected));
    assert.deepEqual(schema.encodeElement(schema.fromJson('"00"', "A")), expected);
    // From plain values: the octets must be given at some level.
    assert.throws(() => schema.encode("A", []), TypeError);
    assert.deepEqual(schema.encode("A", Uint8Array.of(7)), Uint8Array.of(4, 1, 7));
});

test("an INTEGER of any length is read and written as it is", () => {
    const check = value => {
        const encoded = encode(Node.integer(value));
        const [node] = decode(encoded, { options: DecodeOptions.RequireDer }); // the fewest octets
        assert.equal(node.readInteger(), value);
    };
    for (let bits = 0; bits <= 300; bits++) {
        for (const d of [-2n, -1n, 0n, 1n, 2n]) {
            check((1n << BigInt(bits)) + d);
            check(-((1n << BigInt(bits)) + d));
        }
    }
    for (let i = -70000n; i <= 70000n; i += 7n) check(i);
    assert.deepEqual(encode(Node.integer(-129n)), Uint8Array.of(2, 2, 0xff, 0x7f));
    assert.deepEqual(encode(Node.integer(128n)), Uint8Array.of(2, 2, 0x00, 0x80));

    // 400,000 octets took a minute to read: the time grew with the square of the length.
    const large = -((1n << 3200000n) - 12345n);
    const started = Date.now();
    const data = encode(Node.integer(large), EncodingRules.Der);
    const schema = Asn1Schema.parse(module("T ::= INTEGER"));
    assert.equal(schema.decode(data, "T", DecodeOptions.RequireDer).value, large);
    assert.ok(Date.now() - started < 5000, `${Date.now() - started} ms`);
});

test("decoded nodes don't change when the data does, also when it is a Buffer", () => {
    // The slice of a Buffer is a view of the same memory, not a copy as that of a Uint8Array.
    for (const make of [bytes => Buffer.from(bytes), bytes => Uint8Array.from(bytes)]) {
        const data = make([0x30, 0x06, 0x01, 0x01, 0xff, 0x04, 0x01, 0x05]);
        const [node] = decode(data, DecodeOptions.RequireDer);
        const lazy = decode(data, DecodeOptions.Lazy).get(0);
        data.fill(7);
        assert.deepEqual(encode(node), Uint8Array.of(0x30, 0x06, 0x01, 0x01, 0xff, 0x04, 0x01, 0x05));
        assert.deepEqual(encode(lazy), Uint8Array.of(0x30, 0x06, 0x01, 0x01, 0xff, 0x04, 0x01, 0x05));
        assert.deepEqual(node.nodes.get(0).contents, Uint8Array.of(0xff));
        assert.deepEqual(node.identifierOctets, Uint8Array.of(0x30));
        assert.deepEqual(node.lengthOctets, Uint8Array.of(0x06));
        // Plain arrays, not Buffers: what a Buffer does differently is not passed on.
        assert.equal(Buffer.isBuffer(node.nodes.get(1).contents), false);
        assert.equal(Buffer.isBuffer(encode(node)), false);
    }

    // What is asked of a node is its own, also when the node is on the caller's data (NoCopy).
    const shared = Buffer.from([0x03, 0x02, 0x00, 0x80]);
    const [onData] = decode(shared, DecodeOptions.NoCopy);
    const contents = onData.contents;
    const bits = onData.readBitString();
    shared.fill(0);
    assert.deepEqual(contents, Uint8Array.of(0x00, 0x80));
    assert.deepEqual(bits.bytes, Uint8Array.of(0x80));
    assert.equal(Buffer.isBuffer(contents), false);

    // Nodes and values built from a Buffer.
    const given = Buffer.from([1, 2, 3]);
    const built = Node.create(Tag.context(0), given);
    const octets = Node.octetString(given);
    const schema = Asn1Schema.parse(module("F ::= BIT STRING { a(0), b(1) }"));
    const flags = Buffer.from([0x80, 0x00]);
    assert.deepEqual(schema.encode("F", new BitString(flags, 0)), Uint8Array.of(3, 2, 7, 0x80));
    assert.deepEqual([...flags], [0x80, 0x00]);
    given.fill(9);
    assert.deepEqual(built.contents, Uint8Array.of(1, 2, 3));
    assert.deepEqual(octets.contents, Uint8Array.of(1, 2, 3));
});

test("a decoded value that is not one of its type is an error of the data, not of the caller", () => {
    const schema = Asn1Schema.parse(module("P ::= PrintableString U ::= UTF8String S ::= SEQUENCE { p P, u U }"));
    // Decoding doesn't check the characters of a string: writing it again finds them.
    const printable = schema.decode(Uint8Array.of(0x13, 0x01, 0x00), "P");
    assert.throws(() => schema.encodeElement(printable), error =>
        error instanceof Asn1ParseError && /^P: .*U\+0000.* is not allowed in PrintableString/.test(error.message));
    const inside = schema.decode(Uint8Array.of(0x30, 0x06, 0x13, 0x01, 0x00, 0x0c, 0x01, 0x41), "S");
    assert.throws(() => schema.encodeElement(inside), error =>
        error instanceof Asn1ParseError && /^S\.p: /.test(error.message));

    // The same string given by the caller, a decoded value among the values the caller gives, and
    // one given for another type: the caller's.
    assert.throws(() => schema.encode("S", { p: inside.field("p"), u: "A" }), RangeError);
    assert.throws(() => schema.encode("P", "\0"), RangeError);
    assert.throws(() => schema.encode("S", { p: "\0", u: "A" }), RangeError);
    const text = schema.decode(Uint8Array.of(0x0c, 0x01, 0x2a), "U");
    assert.throws(() => schema.encode("P", text), RangeError);
    assert.throws(() => schema.encode("S", { p: text, u: "A" }), RangeError);

    // A character XML has no way to write: of the data in a decoded element, of the caller in a value.
    const control = schema.decode(Uint8Array.of(0x0c, 0x01, 0x01), "U");
    assert.throws(() => schema.toXml(control), error =>
        error instanceof Asn1ParseError && /^Character U\+0001 can't be written in XML/.test(error.message));
    assert.throws(() => schema.toXml(inside, true), Asn1ParseError);
    assert.throws(() => schema.toXml("U", "\u0001"), error =>
        error instanceof RangeError && error.name === "RangeError" && /^Character U\+0001 can't be written in XML\.$/.test(error.message));
    assert.equal(schema.toJson(control), '"\\u0001"');
    assert.deepEqual(schema.encodeElement(control), Uint8Array.of(0x0c, 0x01, 0x01));
});

test("an encoding started while another is written doesn't change it", () => {
    // The header of a constructed node is written apart, after its contents, by a writer that was
    // one for all the encodings: an encoding that started while a header was being written left
    // its own header there. Only something like this can start one: a node whose octets are asked
    // of a program.
    const other = Node.sequence([Node.octetString(new Uint8Array(200))]);
    const node = Node.sequence([Node.integer(5n)]);
    Object.defineProperty(node, "lengthOctets", {
        get() {
            encode(other, EncodingRules.Ber);
            return Uint8Array.of(0x03);
        },
    });
    assert.deepEqual(encode(node, EncodingRules.Ber), Uint8Array.of(0x30, 0x03, 0x02, 0x01, 0x05));
});

// ---------------------------------------------------------------
// Data and modules that take a time, or a memory, out of proportion to their size.
// ---------------------------------------------------------------

/**
 * Runs something that must take a time in proportion to what it is given: the bound is many times
 * what it takes, and far below what it took before.
 */
function within(seconds, action) {
    const start = performance.now();
    const result = action();
    const taken = (performance.now() - start) / 1000;
    assert.ok(taken < seconds, `${taken.toFixed(1)} s`);
    return result;
}

const range = (from, count) => Array.from({ length: count }, (_, i) => from + i);
const schemaError = text => error => error instanceof Asn1SchemaError && error.message.includes(text);
const parseError = text => error => error instanceof Asn1ParseError && error.message.includes(text);

test("components of a later version, however many, are written again", () => {
    const schema = Asn1Schema.parse(module("S ::= SEQUENCE { a NULL OPTIONAL, ... }"));
    const data = encode(Node.sequence(range(0, 300_000).map(() => Node.create(Tag.context(5), Uint8Array.of(1)))));
    const element = schema.decode(data, "S");
    assert.equal(element.unknownExtensions.length, 300_000);
    assert.deepEqual(schema.encodeElement(element), data);
    assert.deepEqual(schema.encode("S", element), data);
    assert.equal(schema.toJson(element), "{}");
    assert.equal(schema.toXml(element), "<S/>");
    const codec = new Asn1Codec(schema, "S");
    const value = codec.decode(data);
    assert.equal(value.unknownExtensions.length, 300_000);
    assert.deepEqual(codec.encode(value), data);
});

test("an INTEGER too long to be text is an error of the data, found at once", () => {
    const schema = Asn1Schema.parse(module("I ::= INTEGER  E ::= ENUMERATED { a(1), ... }  S ::= SEQUENCE { i I }"));
    const integer = octets => encode(Node.create(Tag.integer, new Uint8Array(octets).fill(0x7f)));
    const message = name => parseError(`${name}: the integer is too long to be written as text (more than 4096 characters).`);
    // 4096 characters are written, the sign among them, and read back.
    assert.equal(schema.toJson("I", 10n ** 4096n - 1n).length, 4096);
    assert.equal(schema.toXml("I", -(10n ** 4095n) + 1n).length, 4096 + 7);
    assert.equal(schema.fromJson(schema.toJson("I", 10n ** 4096n - 1n), "I").integer, 10n ** 4096n - 1n);
    assert.throws(() => schema.toJson("I", 10n ** 4096n), message("I"));
    assert.throws(() => schema.toXml("I", -(10n ** 4095n)), message("I"));
    assert.equal(schema.toJson(schema.decode(integer(1700), "I")).length, 4094);
    assert.throws(() => schema.toJson(schema.decode(integer(1701), "I")), message("I"));
    // A megabyte of INTEGER: its digits were written in a time that grows with the square of their number.
    within(5, () => {
        const large = schema.decode(integer(1_000_000), "I");
        assert.throws(() => schema.toJson(large), message("I"));
        assert.throws(() => schema.toXml(large), message("I"));
        const inside = schema.decode(encode(Node.sequence([Node.create(Tag.integer, new Uint8Array(1_000_000).fill(0x7f))])), "S");
        assert.throws(() => schema.toJson(inside), message("i"));
        const enumerated = schema.decode(encode(Node.create(Tag.enumerated, new Uint8Array(1_000_000).fill(0x7f))), "E");
        assert.throws(() => schema.toXml(enumerated), message("E"));
        // The octets are still the value, and are written as they are.
        assert.equal(schema.encodeElement(large).length, 1_000_005);
    });
});

test("the limits of a call hold in the contents of a string", () => {
    const schema = Asn1Schema.parse(module(
        "W ::= OCTET STRING (CONTAINING L)  L ::= SEQUENCE OF NULL  Deep ::= SEQUENCE { w OCTET STRING (CONTAINING Deep) OPTIONAL }"));
    const list = count => encode(Node.sequence(range(0, count).map(() => Node.null())));
    const data = encode(Node.octetString(list(3)));
    for (const options of [DecodeOptions.None, DecodeOptions.CheckConstraints, DecodeOptions.RequireDer]) {
        // One node for the string, four in it.
        assert.equal(schema.decode(data, "W", { options, maxNodes: 5 }).definedValue.items.length, 3);
        assert.throws(() => schema.decode(data, "W", { options, maxNodes: 4 }), parseError("W: Maximum number of nodes (4) exceeded (offset "));
        assert.equal(schema.decode(data, "W", { options, maxDepth: 3 }).definedValue.items.length, 3);
        assert.throws(() => schema.decode(data, "W", { options, maxDepth: 2 }), parseError("W: Maximum nesting depth (2) exceeded (offset "));
        assert.throws(() => schema.decode(data, "W", { options, maxDepth: 1 }), parseError("W: Maximum nesting depth (1) exceeded (offset 0)."));
    }
    // A string in the string in the string: every level counts.
    let deep = encode(Node.sequence([]));
    for (let i = 0; i < 10; i++) deep = encode(Node.sequence([Node.octetString(deep)]));
    assert.ok(schema.decode(deep, "Deep", { maxDepth: 21 }).field("w") !== null);
    assert.throws(() => schema.decode(deep, "Deep", { maxDepth: 20 }), parseError("Maximum nesting depth (20) exceeded"));
    assert.throws(() => schema.decode(deep, "Deep", { maxNodes: 20 }), parseError("Maximum number of nodes (20) exceeded"));

    // A megabyte of values in the contents: nothing is read beyond the limit.
    const many = encode(Node.octetString(list(500_000)));
    within(5, () => assert.throws(() => schema.decode(many, "W", { maxNodes: 1000 }), parseError("W: Maximum number of nodes (1000) exceeded")));

    // The nodes inside a node, read when asked, have the limits given.
    const node = decode(encode(Node.octetString(encode(Node.sequence([Node.sequence([Node.null()])]))))).get(0);
    assert.equal(node.tryParseSubNodes().length, 1);
    assert.equal(node.tryParseSubNodes(DecodeOptions.None, 3, 3).length, 1);
    assert.equal(node.tryParseSubNodes(DecodeOptions.None, 2, 3), null);
    assert.equal(node.tryParseSubNodes(DecodeOptions.None, 3, 2), null);
    assert.throws(() => node.tryParseSubNodes(DecodeOptions.None, 0, 3), RangeError);
    assert.throws(() => node.tryParseSubNodes(DecodeOptions.None, 3, 0), RangeError);
});

test("an arc of an OBJECT IDENTIFIER with too many digits is refused before it is read", () => {
    const largest = (2n ** 448n - 1n).toString();
    const beyond = (2n ** 448n).toString();
    assert.equal(Node.objectIdentifier(`1.2.${largest}`).contents.length, 65);
    assert.throws(() => Node.objectIdentifier(`1.2.${beyond}`), /^RangeError: OBJECT IDENTIFIER arc too large \(maximum 64 octets\)\.$/);
    assert.throws(() => Node.relativeObjectIdentifier(beyond), /^RangeError: RELATIVE-OID arc too large \(maximum 64 octets\)\.$/);
    // A megabyte of digits took minutes to be read as a number.
    within(5, () => {
        assert.throws(() => Node.objectIdentifier("1.2." + "9".repeat(1_000_000)), /arc too large/);
        assert.throws(() => Node.relativeObjectIdentifier("9".repeat(1_000_000)), /arc too large/);
    });
    const schema = Asn1Schema.parse(module("O ::= OBJECT IDENTIFIER"));
    assert.throws(() => schema.fromJson(`"1.2.${beyond}"`, "O"), parseError("Invalid JSON value: O: OBJECT IDENTIFIER arc too large"));
    // In a module too.
    assert.throws(() => Asn1Schema.parse(module(`v OBJECT IDENTIFIER ::= { 1 2 ${beyond} }`)), schemaError("OBJECT IDENTIFIER arc too large (maximum 64 octets)."));
    assert.throws(() => Asn1Schema.parse(module(`v RELATIVE-OID ::= { ${beyond} }`)), schemaError("RELATIVE-OID arc too large (maximum 64 octets)."));
    assert.ok(Asn1Schema.parse(module(`v OBJECT IDENTIFIER ::= { 1 2 ${largest} }`)).getValue("v").value.objectIdentifier.endsWith(largest));
});

test("error messages with a text given for a value quote its first characters", () => {
    const long = "x".repeat(100_000);
    const shortened = "x".repeat(64) + "...";
    const schema = Asn1Schema.parse(module(
        "S ::= SEQUENCE { a NULL }  C ::= CHOICE { a NULL }  E ::= ENUMERATED { a }  B ::= BIT STRING { a(0) }"));
    const messages = [
        [() => Node.objectIdentifier(long), `Invalid OBJECT IDENTIFIER "${shortened}".`],
        [() => Node.relativeObjectIdentifier(long), `Invalid RELATIVE-OID "${shortened}".`],
        [() => schema.encode("S", { [long]: null }), `S: ${shortened} is not a component of `],
        [() => schema.encode("C", { [long]: null }), `C: ${shortened} is not an alternative of `],
        [() => schema.encode("E", long), `E: ${shortened} is not a named number of `],
        [() => schema.encode("B", [long]), `B: ${shortened} is not a named bit of `],
    ];
    for (const [action, text] of messages) {
        assert.throws(action, error => error instanceof RangeError && error.message.includes(text) && error.message.length < 300, text);
    }
});

test("DER and CER: a component equal to its DEFAULT is an error, whatever its type", () => {
    const schema = Asn1Schema.parse(module(`
        S ::= SEQUENCE {
            n [0] NULL DEFAULT NULL,
            u [1] UTCTime DEFAULT "250101120000Z",
            g [2] GeneralizedTime DEFAULT "20250101120000Z",
            r [3] RELATIVE-OID DEFAULT { 1 2 },
            o [4] OCTET STRING DEFAULT '0000000100000010'B,
            ok BOOLEAN }`));
    const ascii = text => Uint8Array.from(text, c => c.charCodeAt(0));
    const present = [
        Node.create(Tag.context(0), Node.null()),
        Node.create(Tag.context(1), Node.create(Tag.universal(23), ascii("250101120000Z"))),
        Node.create(Tag.context(2), Node.create(Tag.universal(24), ascii("20250101120000Z"))),
        Node.create(Tag.context(3), Node.relativeObjectIdentifier("1.2")),
        Node.create(Tag.context(4), Node.octetString(Uint8Array.of(1, 2))),
        // The same time, written in another way (BER takes it).
        Node.create(Tag.context(1), Node.create(Tag.universal(23), ascii("2501011300+0100"))),
    ];
    for (const node of present) {
        const data = encode(Node.sequence([node, Node.boolean(true)]), EncodingRules.Ber);
        const element = schema.decode(data, "S");
        assert.deepEqual(schema.encodeElement(element), Uint8Array.of(0x30, 0x03, 0x01, 0x01, 0xff), node.tag.toString());
    }
    for (const node of present.slice(0, 5)) {
        const data = encode(Node.sequence([node, Node.boolean(true)]));
        assert.throws(() => schema.decode(data, "S", DecodeOptions.RequireDer), Asn1ParseError, node.tag.toString());
        assert.throws(() => schema.decode(data, "S", DecodeOptions.RequireCer), Asn1ParseError, node.tag.toString());
    }
    // Given as values: left out as well.
    assert.deepEqual(
        schema.encode("S", { n: null, u: new Date(Date.UTC(2025, 0, 1, 12)), g: "20250101120000Z", r: "1.2", o: Uint8Array.of(1, 2), ok: true }),
        Uint8Array.of(0x30, 0x03, 0x01, 0x01, 0xff));
});

test("more values in a text than a value can have are refused", { timeout: 120_000 }, () => {
    const schema = Asn1Schema.parse(module("L ::= SEQUENCE OF BOOLEAN  T ::= SEQUENCE { t T OPTIONAL }  O ::= OCTET STRING"));
    within(30, () => {
        // A million values: the array and what is in it.
        assert.equal(schema.fromJson("[" + "true,".repeat(999_998) + "true]", "L").items.length, 999_999);
        assert.throws(() => schema.fromJson("[" + "true,".repeat(999_999) + "true]", "L"),
            parseError("Invalid JSON: more than 1000000 values (position 4999996)."));
        assert.equal(schema.fromXml("<L>" + "<true/>".repeat(999_999) + "</L>", "L").items.length, 999_999);
        assert.throws(() => schema.fromXml("<L>" + "<true/>".repeat(1_000_000) + "</L>", "L"),
            parseError("Invalid XML: more than 1000000 elements (line 1, position 6999998)."));
    });
    // Elements one in the other are refused where the 65th level starts, however many they are.
    within(5, () => assert.throws(() => schema.fromXml("<T>" + "<t>".repeat(100_000) + "</t>".repeat(100_000) + "</T>", "T"),
        parseError("Invalid XML: more than 64 levels of nesting (line 1, position 197).")));
    // Sixteen megabytes of hexadecimal digits, with white space among them.
    within(15, () => {
        assert.equal(schema.fromXml("<O>" + "0A ".repeat(5_600_000) + "</O>", "O").bytes.length, 5_600_000);
        assert.throws(() => schema.fromXml("<O>" + "0A ".repeat(5_600_000) + "0</O>", "O"), parseError("an even number of hexadecimal digits expected"));
        assert.throws(() => schema.fromXml("<O>" + "0A ".repeat(5_600_000) + "0G</O>", "O"), parseError("O: hexadecimal digits expected"));
    });
});

test("COMPONENTS OF that double have a limit", () => {
    // Each type includes the one before twice: a million components at the twentieth.
    const doubling = count => module("A0 ::= SEQUENCE { a INTEGER OPTIONAL } " +
        range(1, count).map(i => `A${i} ::= SEQUENCE { COMPONENTS OF A${i - 1}, COMPONENTS OF A${i - 1} } `).join(""));
    within(10, () => {
        assert.throws(() => Asn1Schema.parse(doubling(20)), schemaError("A type with COMPONENTS OF can't have more than 10000 components."));
        assert.throws(() => Asn1Schema.parse(doubling(40)), schemaError("can't have more than 10000 components"));
    });
    // Within the limit: 8192 components.
    assert.equal(Asn1Schema.parse(doubling(13)).getType("A13").components.length, 8192);

    // 10,000 are read, one more is not; a type without COMPONENTS OF has no limit.
    const many = count => module(
        `A ::= SEQUENCE { ${range(0, count).map(i => `a${i} NULL`).join(", ")} } B ::= SEQUENCE { COMPONENTS OF A }`);
    assert.equal(Asn1Schema.parse(many(10_000)).getType("B").components.length, 10_000);
    assert.throws(() => Asn1Schema.parse(many(10_001)), Asn1SchemaError);
    assert.equal(Asn1Schema.parse(many(10_001).replace("COMPONENTS OF A", "b NULL")).getType("A").components.length, 10_001);
});

test("parameterized types that never end are refused soon", () => {
    // Each use gives a longer type for the parameter.
    within(5, () => assert.throws(() => Asn1Schema.parse(module("P{X} ::= SEQUENCE { a P{SEQUENCE OF X} OPTIONAL } T ::= P{INTEGER}")),
        schemaError("Parameterized types used one in the other for more than 16 levels: P{...} never ends.")));
    // Each type gives the next one the parameter twice: 2^24 times in the last.
    const twice = count => module("P0{T} ::= SEQUENCE { a T } " +
        range(1, count).map(i => `P${i}{T} ::= P${i - 1}{SEQUENCE { a T, b T }} `).join("") + `U ::= P${count}{INTEGER}`);
    within(5, () => assert.throws(() => Asn1Schema.parse(twice(24)), schemaError("for more than 16 levels")));
    within(5, () => assert.ok(Asn1Schema.parse(twice(15)).getType("U")));
    assert.throws(() => Asn1Schema.parse(twice(16)), Asn1SchemaError);
});

test("many components without a name take a time in proportion", () => {
    for (const count of [2000, 20_000]) {
        within(5, () => {
            const type = Asn1Schema.parse(module(`T ::= SEQUENCE { ${"INTEGER, ".repeat(count - 1)}INTEGER }`)).getType("T");
            assert.equal(type.components.length, count);
            assert.equal(type.components[0].name, "");
            assert.equal(type.components[1].name, "integer");
            assert.equal(type.components[2].name, "integer2");
            assert.equal(type.components[count - 1].name, `integer${count - 1}`);
        });
    }
    // A name written is not given again.
    const mixed = Asn1Schema.parse(module("T ::= SEQUENCE { integer2 NULL, INTEGER, INTEGER, INTEGER, integer BOOLEAN, INTEGER }")).getType("T");
    assert.deepEqual(mixed.components.map(c => c.name), ["integer2", "", "integer3", "integer4", "integer", "integer5"]);
});

test("long chains of object sets and of values take a time in proportion", { timeout: 120_000 }, () => {
    // Each object set includes the one before, and lists all its objects: the sets of a chain hold
    // a number of objects that grows with the square of its length.
    const objectClass = "C ::= CLASS { &id INTEGER UNIQUE, &Type } WITH SYNTAX { &Type IDENTIFIED BY &id } ";
    const sets = count => module(objectClass + "S0 C ::= { { NULL IDENTIFIED BY 0 } } " +
        range(1, count).map(i => `S${i} C ::= { S${i - 1} | { NULL IDENTIFIED BY ${i} } } `).join(""));
    within(20, () => {
        assert.equal(Asn1Schema.parse(sets(1000)).getObjectSet("S1000").objects.length, 1001);
        assert.throws(() => Asn1Schema.parse(sets(2000)), schemaError("The object sets hold more than 1000000 objects in all."));
        assert.throws(() => Asn1Schema.parse(sets(20_000)), schemaError("The object sets hold more than 1000000 objects in all."));
    });

    // The same set written twice is one object in the set, however many the others are.
    const objects = (from, count) => range(from, count).map(i => `{ NULL IDENTIFIED BY ${i} }`).join(" | ");
    const twice = within(10, () => Asn1Schema.parse(module(objectClass +
        `A C ::= { ${objects(0, 3000)} } B C ::= { ${objects(1000, 3000)} } U C ::= { A | B }  I C ::= { A ^ B }  E C ::= { A EXCEPT B }`)));
    assert.equal(twice.getObjectSet("U").objects.length, 4000);
    assert.equal(twice.getObjectSet("I").objects.length, 2000);
    assert.equal(twice.getObjectSet("E").objects.length, 1000);

    // Each OBJECT IDENTIFIER value starts with the one before, and is written whole.
    const values = count => module("v0 OBJECT IDENTIFIER ::= { 1 2 } " +
        range(1, count).map(i => `v${i} OBJECT IDENTIFIER ::= { v${i - 1} 1 } `).join(""));
    within(10, () => {
        assert.equal(Asn1Schema.parse(values(254)).getValue("v254").value.objectIdentifier.split(".").length, 256);
        assert.throws(() => Asn1Schema.parse(values(16_000)), schemaError("An OBJECT IDENTIFIER value of more than 256 components is not supported."));
    });

    // The last one first: each is read inside the one that includes it.
    const reversed = count => range(1, count).reverse();
    within(20, () => {
        assert.throws(() => Asn1Schema.parse(module(objectClass +
            reversed(100_000).map(i => `S${i} C ::= { S${i - 1} | { NULL IDENTIFIED BY ${i} } } `).join("") + "S0 C ::= { { NULL IDENTIFIED BY 0 } } ")),
            schemaError("Object sets that include other object sets, more than 100 levels"));
        assert.throws(() => Asn1Schema.parse(module(
            reversed(100_000).map(i => `v${i} OBJECT IDENTIFIER ::= { v${i - 1} 1 } `).join("") + "v0 OBJECT IDENTIFIER ::= { 1 2 }")), Asn1SchemaError);
    });
    // A hundred levels are read.
    assert.equal(Asn1Schema.parse(module(objectClass +
        reversed(99).map(i => `S${i} C ::= { S${i - 1} | { NULL IDENTIFIED BY ${i} } } `).join("") + "S0 C ::= { { NULL IDENTIFIED BY 0 } } "))
        .getObjectSet("S99").objects.length, 100);
});

test("digits are those of ASCII, and numbers have an end", () => {
    // An Arabic-Indic three.
    for (const text of ["a INTEGER ::= \u0663", "a INTEGER ::= 1\u0663", "T ::= [\u0663] INTEGER", "T ::= INTEGER { a(\u0663) }",
        "T ::= INTEGER (0..\u0663)  a T ::= 1", "a OBJECT IDENTIFIER ::= { 1 \u0663 }"]) {
        assert.throws(() => Asn1Schema.parse(module(text)), schemaError("Unexpected character '\u0663'."), text);
    }
    // In XML too: the number of an item of a later version.
    const later = Asn1Schema.parse(module("E ::= ENUMERATED { a(1), ... }"));
    assert.equal(later.fromXml("<E>7</E>", "E").integer, 7n);
    assert.throws(() => later.fromXml("<E>\u0663</E>", "E"), Asn1ParseError);

    // 4096 digits are read; a megabyte of digits is not.
    assert.equal(Asn1Schema.parse(module(`a INTEGER ::= ${"7".repeat(4096)}`)).getValue("a").value.number.toString().length, 4096);
    within(5, () => assert.throws(() => Asn1Schema.parse(module(`a INTEGER ::= ${"7".repeat(1_000_000)}`)),
        schemaError("A number of more than 4096 digits is not supported.")));

    // The number of a named bit is its place: a value with it set has all the octets before it.
    for (const number of ["1048576", "2000000000", "4294967296", "99999999999", "-1"]) {
        assert.throws(() => Asn1Schema.parse(module(`T ::= BIT STRING { a(${number}) }`)),
            schemaError("a: the number of a named bit must be from 0 to 1048575."), number);
    }
    assert.throws(() => Asn1Schema.parse(module("n INTEGER ::= 1048576 T ::= BIT STRING { a(n) }")), Asn1SchemaError);
    // The last bit allowed: 131,072 octets. The named numbers of an INTEGER have no limit.
    const schema = Asn1Schema.parse(module("T ::= BIT STRING { a(1048575) }  N ::= INTEGER { big(2000000000) }"));
    assert.equal(schema.fromXml("<T><a/></T>", "T").bits.bytes.length, 131_072);
    assert.equal(schema.fromXml("<N><big/></N>", "N").integer, 2_000_000_000n);
});

test("a constraint that includes the type it is written for is an error", () => {
    for (const text of [
        "D ::= INTEGER (D)",
        "D ::= INTEGER (D) (D)",
        "D ::= INTEGER (0..5 | D)",
        "D ::= INTEGER (INCLUDES D)",
        "D ::= INTEGER (E)  E ::= D",
        "D ::= E (D)  E ::= INTEGER",
        "T ::= SEQUENCE { a INTEGER (1..3) (A) }  A ::= B  B ::= INTEGER (A)",
    ]) {
        assert.throws(() => Asn1Schema.parse(module(text)), schemaError("includes the type it is written for."), text);
    }
    assert.throws(() => Asn1Schema.parse(module(`D ::= INTEGER (${"0 | ".repeat(100)}D)`)), error =>
        error instanceof Asn1SchemaError && error.message.length < 200);

    // Another type is included, or the type is in the constraint for something else.
    const schema = Asn1Schema.parse(module(
        "Small ::= INTEGER (0..9)  D ::= INTEGER (Small)  L ::= SEQUENCE (SIZE (0..2)) OF L  " +
        "S ::= SEQUENCE { a INTEGER, b S OPTIONAL } (WITH COMPONENTS { a (0..5) })"));
    assert.equal(schema.decode(Uint8Array.of(2, 1, 5), "D", DecodeOptions.CheckConstraints).integer, 5n);
    assert.throws(() => schema.decode(Uint8Array.of(2, 1, 10), "D", DecodeOptions.CheckConstraints), Asn1ParseError);
});

test("constraints that include the same type many times are tested once", () => {
    // Each type includes the next one twice: 2^60 tests, when every one was made again.
    const schema = Asn1Schema.parse(module(
        range(0, 60).map(i => `A${i} ::= INTEGER (A${i + 1} | A${i + 1}) `).join("") + "A60 ::= INTEGER (0..5)  " +
        range(0, 60).map(i => `B${i} ::= INTEGER (B${i + 1}) (B${i + 1}) `).join("") + "B60 ::= INTEGER (0..5)  " +
        "Loop ::= INTEGER (Loop2 | Loop2)  Loop2 ::= INTEGER (Loop | Loop)"));
    const integer = (value, type) => schema.decode(Uint8Array.of(2, 1, value), type, DecodeOptions.CheckConstraints).integer;
    within(5, () => {
        // 50 levels are followed: beyond them the constraint is not decided, and the value is taken.
        assert.equal(integer(5, "A20"), 5n);
        assert.throws(() => integer(6, "A20"), Asn1ParseError);
        assert.throws(() => integer(6, "B20"), Asn1ParseError);
        assert.equal(integer(6, "A0"), 6n);
        assert.equal(integer(6, "B0"), 6n);
        assert.equal(integer(6, "Loop"), 6n);
    });
});

test("CHOICE types of the same CHOICE many times find their tags once", () => {
    // Each CHOICE has the next one twice: its first tags were found again for each.
    const schema = Asn1Schema.parse(module(
        range(0, 40).map(i => `C${i} ::= CHOICE { a C${i + 1}, b C${i + 1} } `).join("") +
        "C40 ::= CHOICE { a INTEGER, b BOOLEAN }  T ::= SEQUENCE { c C0 OPTIONAL, n NULL }"));
    within(5, () => {
        assert.equal(schema.decode(Uint8Array.of(0x30, 2, 5, 0), "T").field("c"), null);
        assert.notEqual(schema.decode(Uint8Array.of(0x30, 5, 2, 1, 5, 5, 0), "T").field("c"), null);
        assert.notEqual(schema.decode(Uint8Array.of(0x30, 5, 1, 1, 0xff, 5, 0), "T").field("c"), null);
    });
});
