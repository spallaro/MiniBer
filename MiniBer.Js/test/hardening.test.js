/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import assert from "node:assert/strict";
import { test } from "node:test";
import { Asn1Schema, Asn1SchemaError, DecodeOptions, EncodingRules, Node, decode, encode } from "../dist/index.js";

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
