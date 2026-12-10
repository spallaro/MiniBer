/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import assert from "node:assert/strict";
import { test } from "node:test";
import {
    Asn1Choice, Asn1Element, Asn1Fields, Asn1ParseError, Asn1Schema, Asn1SchemaError, Asn1Time, Asn1TypeKind, BitString,
    DecodeOptions, EncodingRules, Node, decode,
} from "../dist/index.js";

const hex = bytes => Array.from(bytes, b => b.toString(16).toUpperCase().padStart(2, "0")).join(" ");
const bytes = text => Uint8Array.from(text.split(" ").filter(p => p.length > 0), p => Number.parseInt(p, 16));

const demo = Asn1Schema.parse(`
Demo DEFINITIONS EXPLICIT TAGS ::= BEGIN
  Flags ::= BIT STRING { read(0), write(1), exec(2) }
  Level ::= ENUMERATED { low(0), high(1) }
  Rec ::= SEQUENCE { id INTEGER { first(1) }, ok BOOLEAN DEFAULT FALSE, flags Flags DEFAULT '1'B, name [0] UTF8String OPTIONAL,
    when [1] IMPLICIT GeneralizedTime OPTIONAL, ..., extra [5] INTEGER OPTIONAL }
  Bag ::= SET { a INTEGER, b [0] IMPLICIT OCTET STRING, ship-to BOOLEAN DEFAULT TRUE }
  Many ::= SET OF INTEGER
  List ::= SEQUENCE OF UTF8String
  Text ::= PrintableString (SIZE (1..4) ^ FROM ("A".."Z"))
  Pick ::= CHOICE { i INTEGER, s IA5String, n NULL, ... }
  Algo ::= SEQUENCE { algorithm OBJECT IDENTIFIER, parameters ANY DEFINED BY algorithm OPTIONAL }
  Times ::= SEQUENCE { u UTCTime, g GeneralizedTime, d DATE OPTIONAL, t TIME-OF-DAY OPTIONAL, dt DATE-TIME OPTIONAL }
  Misc ::= SEQUENCE { level Level, real REAL OPTIONAL, oid OBJECT IDENTIFIER OPTIONAL, rel RELATIVE-OID OPTIONAL,
    data OCTET STRING OPTIONAL, nothing NULL OPTIONAL, pick Pick OPTIONAL }
  Boxed ::= SEQUENCE { inner OCTET STRING (CONTAINING Level) }
  limit INTEGER ::= 42
END`);

const table = Asn1Schema.parse(`
Tab DEFINITIONS IMPLICIT TAGS ::= BEGIN
  ATTR ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type } WITH SYNTAX { TYPE &Type ID &id }
  at-name ATTR ::= { TYPE UTF8String ID { 1 2 3 1 } }
  at-age ATTR ::= { TYPE INTEGER (0..150) ID { 1 2 3 2 } }
  Known ATTR ::= { at-name | at-age }
  Attribute ::= SEQUENCE { type ATTR.&id({Known}), values SET OF ATTR.&Type({Known}{@type}) }
  One ::= SEQUENCE { type ATTR.&id({Known}), value ATTR.&Type({Known}{@type}) }
  Wrapped ::= SEQUENCE { type ATTR.&id({Known}), value OCTET STRING (CONTAINING ATTR.&Type({Known}{@type})) }
  Outer ::= SEQUENCE { kind ATTR.&id({Known}), inner SEQUENCE { value ATTR.&Type({Known}{@kind}) } }
END`);

test("a schema gives its modules, types and values", () => {
    assert.equal(demo.modules.length, 1);
    assert.equal(demo.diagnostics.length, 0);
    assert.equal(demo.getModule("Demo").name, "Demo");
    assert.equal(demo.getType("Rec").kind, Asn1TypeKind.Sequence);
    assert.equal(demo.getType("Demo.Rec"), demo.getType("Rec"));
    assert.equal(demo.tryGetType("Nothing"), null);
    assert.throws(() => demo.getType("Nothing"), RangeError);
    assert.equal(demo.getValue("limit").value.number, 42n);
    assert.equal(demo.tryGetValue("nothing"), null);
    assert.equal(table.getClass("ATTR").fields.length, 2);
    assert.equal(table.getObject("at-age").get("id").value.objectIdentifier, "1.2.3.2");
    assert.equal(table.getObjectSet("Known").objects.length, 2);
    assert.equal(table.tryGetClass("NONE"), null);
    assert.equal(table.tryGetObject("none"), null);
    assert.equal(table.tryGetObjectSet("None"), null);
});

test("a module that is not valid throws Asn1SchemaError with the position", () => {
    assert.throws(() => Asn1Schema.parse("Bad DEFINITIONS ::= BEGIN A ::= SEQUENCE { a INTEGER, END"), ex =>
        ex instanceof Asn1SchemaError && ex.line === 1 && ex.column > 1 && ex.message.includes("line 1"));
    assert.throws(() => Asn1Schema.parse(""), Asn1SchemaError);
    assert.equal(Asn1Schema.parse().modules.length, 0);
});

test("values are encoded from plain objects and decoded back", () => {
    const when = Asn1Time.fromDate(new Date(Date.UTC(2026, 5, 10, 12, 30, 56)));
    const data = demo.encode("Rec", { id: 5, ok: true, flags: ["read", "exec"], name: "abc", when });
    assert.equal(hex(data),
        "30 22 02 01 05 01 01 FF 03 02 05 A0 A0 05 0C 03 61 62 63 81 0F 32 30 32 36 30 36 31 30 31 32 33 30 35 36 5A");
    const rec = demo.decode(data, "Rec", DecodeOptions.RequireDer);
    assert.equal(rec.kind, Asn1TypeKind.Sequence);
    assert.equal(rec.field("id").integer, 5n);
    assert.equal(rec.field("id").number, 5);
    assert.equal(rec.field("ok").boolean, true);
    assert.deepEqual(rec.field("flags").namedBits, ["read", "exec"]);
    assert.equal(rec.field("flags").bits.toString(), "101");
    assert.equal(rec.get("name").text, "abc");
    assert.equal(rec.get("when").time.unixTicks, when.unixTicks);
    assert.equal(rec.get("when").text, "20260610123056Z");
    assert.equal(rec.get("extra"), null);
    assert.equal(rec.get("name.nothing"), null);
    assert.equal(rec.node.offset, 0);
    assert.equal(rec.name, "Rec");
});

test("DEFAULT values are left out, and given back as defaults", () => {
    const data = demo.encode("Rec", { id: "first", ok: false, flags: new BitString(Uint8Array.of(0x80), 7) });
    assert.equal(hex(data), "30 03 02 01 01");
    const rec = demo.decode(data, "Rec");
    assert.equal(rec.field("id").namedValue, "first");
    assert.equal(rec.field("ok").isDefault, true);
    assert.equal(rec.field("ok").boolean, false);
    assert.equal(rec.field("ok").node, null);
    assert.equal(rec.field("flags").bits.toString(), "1");
    assert.match(rec.toString(), /id first\(1\)/);
});

test("member names are matched without hyphens and case", () => {
    // DER: the components of a SET in the order of their tags.
    const expected = "31 0A 01 01 00 02 01 01 80 02 AB CD";
    assert.equal(hex(demo.encode("Bag", { a: 1n, b: bytes("AB CD"), shipTo: false })), expected);
    assert.equal(hex(demo.encode("Bag", new Map([["ship-to", false], ["b", bytes("AB CD")], ["a", 1]]))), expected);
    assert.equal(hex(demo.encode("Bag", { a: 1, b: bytes("AB CD"), ship_to: true })), "31 07 02 01 01 80 02 AB CD");
    assert.throws(() => demo.encode("Bag", { a: 1, b: bytes("AB"), other: 1 }), /other is not a component/);
    assert.throws(() => demo.encode("Bag", { a: 1 }), /component b is missing/);
    assert.throws(() => demo.encode("Bag", 5), TypeError);
});

test("lists, SET OF in DER order, choices", () => {
    assert.equal(hex(demo.encode("Many", [3, 1, 2])), "31 09 02 01 01 02 01 02 02 01 03");
    assert.equal(hex(demo.encode("Many", new Set([2n, 1n]), EncodingRules.Der)), "31 06 02 01 01 02 01 02");
    assert.equal(hex(demo.encode("List", ["a", "b"])), "30 06 0C 01 61 0C 01 62");
    assert.throws(() => demo.encode("List", "ab"), TypeError);
    assert.throws(() => demo.encode("List", [1]), /List\[0\]: expected string, found number/);
    assert.equal(hex(demo.encode("Pick", new Asn1Choice("i", 7))), "02 01 07");
    assert.equal(hex(demo.encode("Pick", { s: "hi" })), "16 02 68 69");
    assert.equal(hex(demo.encode("Pick", { n: null })), "05 00");
    assert.throws(() => demo.encode("Pick", { z: 1 }), /z is not an alternative/);
    assert.throws(() => demo.encode("Pick", 7), TypeError);
    assert.throws(() => new Asn1Choice(1, 2), TypeError);
    const unknown = demo.decode(bytes("04 01 00"), "Pick");
    assert.equal(unknown.choice, null);
    assert.equal(unknown.chosen.name, "?");
    assert.equal(hex(demo.encodeElement(unknown)), "04 01 00");
    const picked = demo.decode(bytes("02 01 07"), "Pick");
    assert.equal(picked.choice, "i");
    assert.equal(picked.integer, 7n);
    assert.equal(picked.get("i").integer, 7n);
    assert.equal(picked.toString(), "i : 7");
});

test("the other types", () => {
    const value = {
        level: "high", real: 1.5, oid: "1.2.840.113549", rel: "5.6", data: bytes("01 02"), nothing: null,
        pick: new Asn1Choice("s", "x"),
    };
    const data = demo.encode("Misc", value);
    const misc = demo.decode(data, "Misc", DecodeOptions.RequireDer);
    assert.equal(misc.field("level").namedValue, "high");
    assert.equal(misc.field("level").number, 1);
    assert.equal(misc.field("real").real, 1.5);
    assert.equal(misc.field("oid").objectIdentifier, "1.2.840.113549");
    assert.equal(misc.field("rel").objectIdentifier, "5.6");
    assert.deepEqual(misc.field("data").bytes, bytes("01 02"));
    assert.equal(misc.field("nothing").value, null);
    assert.equal(misc.field("nothing").kind, Asn1TypeKind.Null);
    assert.equal(misc.field("pick").text, "x");
    assert.equal(hex(demo.encodeElement(misc)), hex(data));
    assert.equal(hex(demo.encode("Misc", { level: 0, real: Node.real(2) })), "30 08 0A 01 00 09 03 80 01 01");
    assert.throws(() => demo.encode("Misc", { level: "none" }), /none is not a named number/);
    assert.throws(() => demo.encode("Misc", { level: 1.5 }), TypeError);
    assert.throws(() => demo.encode("Misc", { level: 0, oid: "9.9" }), RangeError);
    assert.throws(() => demo.encode("Misc", { level: 0, oid: 5 }), TypeError);
    assert.throws(() => demo.encode("Misc", { level: 0, rel: 5 }), TypeError);
    assert.throws(() => demo.encode("Misc", { level: 0, data: "x" }), TypeError);
    assert.throws(() => demo.encode("Misc", { level: 0, real: "x" }), TypeError);
});

test("accessors of the wrong kind throw TypeError", () => {
    const misc = demo.decode(demo.encode("Misc", { level: 1, data: bytes("01") }), "Misc");
    const level = misc.field("level");
    assert.throws(() => level.boolean, /level is ENUMERATED .* not BOOLEAN/);
    assert.throws(() => level.text, TypeError);
    assert.throws(() => level.bytes, TypeError);
    assert.throws(() => level.real, TypeError);
    assert.throws(() => level.bits, TypeError);
    assert.throws(() => level.objectIdentifier, TypeError);
    assert.throws(() => level.time, TypeError);
    assert.throws(() => level.timeOfDay, TypeError);
    assert.throws(() => misc.field("data").integer, TypeError);
    assert.throws(() => misc.get(5), TypeError);
    const big = demo.decode(bytes("02 09 01 00 00 00 00 00 00 00 00"), "Pick");
    assert.equal(big.integer, 2n ** 64n);
    assert.throws(() => big.number, Asn1ParseError);
});

test("times", () => {
    const u = new Date(Date.UTC(2026, 11, 11, 8, 30, 0));
    const data = demo.encode("Times", { u, g: Asn1Time.fromDate(u), d: "2026-12-11", t: "08:30:15", dt: "2026-12-11T08:30:15" });
    const times = demo.decode(data, "Times");
    assert.equal(times.field("u").text, "261211083000Z");
    assert.equal(times.field("u").time.date.getTime(), u.getTime());
    assert.equal(times.field("g").text, "20261211083000Z");
    assert.equal(times.field("d").time.date.getTime(), Date.UTC(2026, 11, 11));
    assert.equal(times.field("t").timeOfDay, 8 * 3600 + 30 * 60 + 15);
    assert.equal(times.field("dt").time.date.getTime(), Date.UTC(2026, 11, 11, 8, 30, 15));
    assert.equal(hex(demo.encodeElement(times)), hex(data));
    const bad = demo.decode(demo.encode("Times", { u, g: u, d: "2026-13-41" }), "Times");
    assert.throws(() => bad.field("d").time, Asn1ParseError);
    assert.throws(() => demo.encode("Times", { u: 5, g: u }), TypeError);
    assert.equal(hex(demo.encode("Times", { u: "261211083000Z", g: u })).substring(0, 14), "30 20 17 0D 32");
});

test("constraints are checked when asked", () => {
    assert.equal(hex(demo.encode("Text", "AB", EncodingRules.Der, true)), "13 02 41 42");
    assert.equal(hex(demo.encode("Text", "ABCDE")), "13 05 41 42 43 44 45");
    assert.throws(() => demo.encode("Text", "ABCDE", EncodingRules.Der, true), ex =>
        ex instanceof RangeError && ex.message === 'Text: the size 5 is not allowed by the constraint (SIZE (1..4) ^ FROM ("A".."Z")).');
    assert.throws(() => demo.decode(bytes("13 02 41 62"), "Text", DecodeOptions.CheckConstraints), /the character 'b'/);
    assert.equal(demo.decode(bytes("13 02 41 62"), "Text", { options: DecodeOptions.None }).text, "Ab");
});

test("ANY DEFINED BY with a table of types", () => {
    const data = demo.encode("Algo", { algorithm: "1.2.3", parameters: Node.integer(7n) });
    assert.equal(hex(data), "30 07 06 02 2A 03 02 01 07");
    const plain = demo.decode(data, "Algo");
    assert.equal(plain.field("parameters").definedValue, null);
    assert.ok(plain.field("parameters").value instanceof Node);
    for (const definedBy of [{ "1.2.3": demo.getType("Level") }, new Map([["1.2.3", demo.getType("Level")]])]) {
        assert.throws(() => demo.decode(data, "Algo", { definedBy }), Asn1ParseError);
    }
    const typed = demo.decode(data, "Algo", { definedBy: { "1.2.3": demo.getType("Rec").components[0].type, "9.9": demo.getType("Level") } });
    assert.equal(typed.field("parameters").definedValue.integer, 7n);
    assert.match(typed.toString(), /-- 7/);
    assert.equal(hex(demo.encode("Algo", { algorithm: "1.2.3", parameters: bytes("02 01 07") })), hex(data));
    assert.equal(hex(demo.encodeElement(typed)), hex(data));
    assert.throws(() => demo.encode("Algo", { algorithm: "1.2.3", parameters: 7 }), TypeError);
    assert.throws(() => demo.encode("Algo", { algorithm: "1.2.3", parameters: bytes("02 01 07 05 00") }), RangeError);
});

test("open types are encoded and decoded with the type the object set gives", () => {
    const data = table.encode("Attribute", { type: "1.2.3.2", values: [40, 41] });
    assert.equal(hex(data), "30 0D 06 03 2A 03 02 31 06 02 01 28 02 01 29");
    const attribute = table.decode(data, "Attribute");
    assert.deepEqual(attribute.field("values").items.map(i => i.definedValue.integer), [40n, 41n]);
    assert.equal(hex(table.encodeElement(attribute)), hex(data));

    const one = table.encode("One", { type: "1.2.3.1", value: "abc" });
    assert.equal(hex(one), "30 0A 06 03 2A 03 01 0C 03 61 62 63");
    assert.equal(table.decode(one, "One").field("value").definedValue.text, "abc");
    assert.equal(hex(table.encode("One", { type: "1.2.3.1", value: Node.null() })), "30 07 06 03 2A 03 01 05 00");

    const wrapped = table.encode("Wrapped", { type: "1.2.3.2", value: 40 });
    assert.equal(hex(wrapped), "30 0A 06 03 2A 03 02 04 03 02 01 28");
    assert.equal(table.decode(wrapped, "Wrapped").field("value").definedValue.integer, 40n);

    const outer = table.encode("Outer", { kind: "1.2.3.2", inner: { value: 40 } });
    assert.equal(hex(outer), "30 0A 06 03 2A 03 02 30 03 02 01 28");
    assert.equal(table.decode(outer, "Outer").get("inner.value").definedValue.integer, 40n);

    assert.throws(() => table.encode("One", { type: "1.2.3.9", value: "abc" }), TypeError);
    assert.throws(() => table.decode(bytes("30 07 06 03 2A 03 09 05 00"), "One", DecodeOptions.CheckConstraints), /not of an object of the set Known/);
});

test("contents constraints", () => {
    const data = demo.encode("Boxed", { inner: "high" });
    assert.equal(hex(data), "30 05 04 03 0A 01 01");
    const boxed = demo.decode(data, "Boxed");
    assert.equal(boxed.field("inner").definedValue.namedValue, "high");
    assert.equal(hex(demo.encode("Boxed", { inner: bytes("0A 01 01") })), hex(data));
    assert.equal(hex(demo.encodeElement(boxed)), hex(data));
});

test("decoded elements are mixed with new values", () => {
    const rec = demo.decode(demo.encode("Rec", { id: 5, name: "abc" }), "Rec");
    const changed = demo.encode("Rec", { id: 6, name: rec.field("name") });
    assert.equal(hex(changed), "30 0A 02 01 06 A0 05 0C 03 61 62 63");
    const withUnknown = demo.decode(bytes("30 06 02 01 05 87 01 00"), "Rec");
    assert.equal(withUnknown.unknownExtensions.length, 1);
    assert.equal(hex(demo.encodeElement(withUnknown)), "30 06 02 01 05 87 01 00");
    const fields = new Asn1Fields([["id", 9]]);
    fields.unknownExtensions.push(Node.null());
    assert.equal(hex(demo.encode("Rec", fields)), "30 05 02 01 09 05 00");
    assert.throws(() => demo.encodeElement({}), TypeError);
});

test("nodes: toNode and decodeNode", () => {
    const node = demo.toNode("Many", [1]);
    assert.ok(node instanceof Node);
    assert.equal(demo.decodeNode(node, demo.getType("Many")).items[0].integer, 1n);
    const nodes = decode(bytes("31 03 02 01 05"));
    assert.equal(demo.decodeNode(nodes.get(0), "Many", DecodeOptions.RequireDer).items.length, 1);
    assert.throws(() => demo.decodeNode({}, "Many"), TypeError);
    assert.throws(() => demo.toNode(5, 1), TypeError);
    assert.throws(() => demo.decode(bytes(""), "Many"), /No value in the data/);
    assert.throws(() => demo.decode(bytes("05 00 05 00"), "Many"), /The data holds 2 values, one expected \(offset 2\)/);
    assert.throws(() => demo.decode(bytes("31 03 02 01 05"), "Many", { maxNodes: 1 }), Asn1ParseError);
    assert.ok(demo.decode(bytes("31 03 02 01 05"), "Many") instanceof Asn1Element);
});

test("bit strings from bytes, and without the zero bits at the end", () => {
    assert.equal(hex(demo.encode("Flags", Uint8Array.of(0xa0))), "03 02 05 A0");
    assert.equal(hex(demo.encode("Flags", [])), "03 01 00");
    assert.equal(hex(demo.encode("Flags", ["write"])), "03 02 06 40");
    assert.throws(() => demo.encode("Flags", ["fly"]), /fly is not a named bit/);
    assert.throws(() => demo.encode("Flags", 5), TypeError);
});
