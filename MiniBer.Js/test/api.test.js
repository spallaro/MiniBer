/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// What the shared test data can't say: the parts of the library that are its own in JavaScript.

import assert from "node:assert/strict";
import { test } from "node:test";
import {
    Asn1ParseError, Asn1Time, BitString, Classes, ContentTypes, DecodeOptions, EncodingRules, Node, Nodes, Tag,
    UnexpectedEndOfStreamError, UniversalTypes, decode, defaultMaxDepth, encode, maxEncodingDepth, noNodeLimit,
} from "../dist/index.js";

const bytes = (...values) => Uint8Array.from(values);

test("decode: nothing to decode gives no nodes", () => {
    assert.equal(decode(null).length, 0);
    assert.equal(decode(undefined).length, 0);
    assert.equal(decode(new Uint8Array(0)).length, 0);
    assert.throws(() => decode("3000"), TypeError);
});

test("decode: a node says what it is", () => {
    const node = decode(bytes(0x30, 0x06, 0x02, 0x01, 0x05, 0x0c, 0x01, 0x61)).get(0);
    assert.equal(node.tagClass, Classes.Universal);
    assert.equal(node.tagNumber, UniversalTypes.Sequence);
    assert.equal(node.contentType, ContentTypes.Constructed);
    assert.ok(node.isConstructed);
    assert.ok(node.tag.equals(Tag.sequence));
    assert.equal(node.offset, 0);
    assert.equal(node.length, 6);
    assert.equal(node.indefiniteLength, false);
    assert.deepEqual(node.identifierOctets, bytes(0x30));
    assert.deepEqual(node.lengthOctets, bytes(0x06));
    assert.deepEqual(node.contents, bytes(0x02, 0x01, 0x05, 0x0c, 0x01, 0x61));
    assert.equal(node.nodes.length, 2);
    assert.equal(node.nodes.get(0).readInteger(), 5n);
    assert.equal(node.nodes.get(0).readNumber(), 5);
    assert.equal(node.nodes.get(1).readString(), "a");
    assert.equal(node.nodes.get(1).offset, 5);
    assert.equal(node.nodes.get(2), undefined);
    assert.equal(node.nodes.get(0).nodes, null);
});

test("decode: the data is copied, unless NoCopy says not to", () => {
    const data = bytes(0x04, 0x02, 0xaa, 0xbb);
    const copied = decode(data).get(0);
    const shared = decode(data, DecodeOptions.NoCopy).get(0);
    data[2] = 0x11;
    assert.deepEqual(copied.contents, bytes(0xaa, 0xbb));
    assert.deepEqual(shared.contents, bytes(0x11, 0xbb));
});

test("decode: a part of a larger array is read as it is seen", () => {
    const whole = bytes(0xff, 0xff, 0x02, 0x01, 0x07, 0xff);
    const nodes = decode(whole.subarray(2, 5));
    assert.equal(nodes.length, 1);
    assert.equal(nodes.get(0).readInt32(), 7);
    assert.equal(nodes.get(0).offset, 0);
    assert.equal(decode(whole.subarray(2, 5), DecodeOptions.NoCopy).get(0).readInt32(), 7);
});

test("decode: limits on depth and on the number of nodes", () => {
    const nested = bytes(0x30, 0x04, 0x30, 0x02, 0x05, 0x00);
    assert.equal(defaultMaxDepth, 64);
    assert.equal(noNodeLimit, 2147483647);
    assert.equal(decode(nested, { maxDepth: 3 }).length, 1);
    assert.throws(() => decode(nested, { maxDepth: 1 }), { name: "Asn1ParseError", message: "Maximum nesting depth (1) exceeded (offset 0)." });
    assert.equal(decode(nested, { maxNodes: 3 }).length, 1);
    assert.throws(() => decode(nested, { maxNodes: 2 }), { name: "Asn1ParseError", message: "Maximum number of nodes (2) exceeded (offset 4)." });
    assert.throws(() => decode(nested, { maxDepth: 0 }), RangeError);
    assert.throws(() => decode(nested, { maxNodes: 0 }), RangeError);
    assert.throws(() => decode(nested, DecodeOptions.RequireDer | DecodeOptions.RequireCer), RangeError);
    assert.equal(decode(nested, { options: DecodeOptions.RequireDer, maxDepth: 3, maxNodes: 3 }).length, 1);
});

test("decode: errors are of their own kinds", () => {
    assert.throws(() => decode(bytes(0x30, 0x03, 0x02)), error =>
        error instanceof UnexpectedEndOfStreamError && error instanceof Asn1ParseError && error instanceof Error &&
        error.name === "UnexpectedEndOfStreamError" && error.message === "Unexpected end of stream.");
    assert.throws(() => decode(bytes(0x04, 0xff)), error =>
        error instanceof Asn1ParseError && !(error instanceof UnexpectedEndOfStreamError));
    assert.throws(() => decode(bytes(0x0c, 0x01, 0xff)).get(0).readString(), error =>
        error instanceof Asn1ParseError && error.cause !== undefined);
});

test("INTEGER: as a bigint, or as a number when it is one a number holds exactly", () => {
    const max = Node.integer(Number.MAX_SAFE_INTEGER);
    const min = Node.integer(Number.MIN_SAFE_INTEGER);
    assert.equal(max.readNumber(), Number.MAX_SAFE_INTEGER);
    assert.equal(min.readNumber(), Number.MIN_SAFE_INTEGER);
    assert.equal(max.readInteger(), 9007199254740991n);
    assert.equal(Node.integer(-1).readNumber(), -1);
    assert.equal(Node.integer(0n).readNumber(), 0);
    assert.throws(() => Node.integer(9007199254740992n).readNumber(), { message: "INTEGER 9007199254740992 doesn't fit a number (offset 0)." });
    assert.throws(() => Node.integer(-9007199254740992n).readNumber(), Asn1ParseError);
    assert.throws(() => Node.integer(2n ** 64n).readNumber(), { message: "INTEGER of 9 octets doesn't fit a number (offset 0)." });
    assert.throws(() => Node.integer(2n ** 4000n).readNumber(), Asn1ParseError);
    assert.equal(Node.integer(2n ** 63n - 1n).readInt64(), 9223372036854775807n);
    assert.equal(Node.integer(-(2n ** 63n)).readInt64(), -9223372036854775808n);
    assert.throws(() => Node.integer(2n ** 63n).readInt64(), Asn1ParseError);
    assert.equal(Node.integer(2n ** 4000n).readInteger(), 2n ** 4000n);
    assert.equal(Node.integer(-(2n ** 4000n) - 1n).readInteger(), -(2n ** 4000n) - 1n);
    // Redundant sign octets, as BER allows them, don't count.
    assert.equal(decode(bytes(0x02, 0x0a, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x05)).get(0).readNumber(), 5);
    assert.throws(() => Node.integer(1.5), RangeError);
    assert.throws(() => Node.integer(2 ** 53), RangeError);
    assert.throws(() => Node.integer("1"), RangeError);
    assert.throws(() => Node.enumerated(2 ** 31), RangeError);
});

test("values are read back as they were given", () => {
    assert.equal(Node.boolean(true).readBoolean(), true);
    assert.equal(Node.enumerated(-7).readEnumerated(), -7);
    assert.equal(Node.null().readNull(), undefined);
    assert.equal(Node.objectIdentifier("1.2.840.113549.1.1.11").readObjectIdentifier(), "1.2.840.113549.1.1.11");
    assert.equal(Node.relativeObjectIdentifier("8571.3.2").readRelativeObjectIdentifier(), "8571.3.2");
    assert.deepEqual(Node.octetString(bytes(1, 2, 3)).readOctetString(), bytes(1, 2, 3));
    assert.equal(Node.utf8String("perché 😀").readString(), "perché 😀");
    assert.equal(Node.printableString("Test").readString(), "Test");
    assert.equal(Node.ia5String("a@b").readString(), "a@b");
    assert.equal(Node.string(UniversalTypes.BmpString, "a€").readString(), "a€");
    assert.equal(Node.string(UniversalTypes.UniversalString, "a😀").readString(), "a😀");
    assert.equal(Node.utf8String("x").implicit(Tag.context(0)).readString(UniversalTypes.Utf8String), "x");
    assert.throws(() => Node.utf8String("x").implicit(Tag.context(0)).readString(), Asn1ParseError);
    for (const value of [0, 1, -1, 0.1, Math.PI, -1e300, 5e-324, Number.MAX_VALUE, Infinity, -Infinity]) {
        assert.equal(Node.real(value).readReal(), value);
    }
    assert.ok(Number.isNaN(Node.real(NaN).readReal()));
    assert.ok(Object.is(Node.real(-0).readReal(), -0));
    assert.ok(Object.is(Node.real(0).readReal(), 0));
});

test("BitString", () => {
    const bits = new BitString(bytes(0b10100000), 4);
    assert.equal(bits.length, 4);
    assert.equal(bits.get(0), true);
    assert.equal(bits.get(1), false);
    assert.equal(bits.toString(), "1010");
    assert.throws(() => bits.get(4), RangeError);
    assert.throws(() => new BitString(bytes(1), 8), RangeError);
    assert.throws(() => new BitString(bytes(), 1), RangeError);
    assert.throws(() => new BitString([1]), TypeError);
    const read = Node.bitString(bytes(0xff), 3).readBitString();
    assert.deepEqual(read.bytes, bytes(0xf8));
    assert.equal(read.unusedBits, 3);
    assert.equal(Node.bitString(bits).readBitString().toString(), "1010");
});

test("Tag", () => {
    assert.equal(Tag.context(3).toString(), "[3]");
    assert.equal(Tag.application(1).toString(), "[APPLICATION 1]");
    assert.equal(Tag.private(2).toString(), "[PRIVATE 2]");
    assert.equal(Tag.sequence.toString(), "[UNIVERSAL 16]");
    assert.ok(Tag.universal(UniversalTypes.Integer).equals(Tag.integer));
    assert.ok(!Tag.context(2).equals(Tag.integer));
    assert.ok(!Tag.integer.equals(null));
    assert.equal(new Tag(Classes.Private, 40).tagClass, Classes.Private);
    assert.throws(() => new Tag(Classes.Universal, -1), RangeError);
    assert.throws(() => new Tag(Classes.Universal, 1.5), RangeError);
});

test("Asn1Time", () => {
    const time = decode(bytes(0x18, 0x0f, ...Buffer.from("20261210083000Z", "latin1"))).get(0);
    const read = Node.string(UniversalTypes.GeneralizedTime, "20261210083000.1234567+0100").readGeneralizedTime();
    assert.equal(read.offsetMinutes, 60);
    assert.equal(read.date.toISOString(), "2026-12-10T07:30:00.123Z");
    assert.equal(read.fractionTicks, 1234567);
    assert.equal(read.toString(), "2026-12-10T07:30:00.1234567Z");
    assert.ok(time.readGeneralizedTime() instanceof Asn1Time);

    const date = new Date(Date.UTC(2026, 11, 10, 8, 30, 0, 250));
    const fromDate = Asn1Time.fromDate(date);
    assert.equal(fromDate.unixTicks, BigInt(date.getTime()) * 10000n);
    assert.equal(fromDate.toString(), "2026-12-10T08:30:00.25Z");
    assert.ok(fromDate.equals(new Asn1Time(fromDate.unixTicks, 120)));
    assert.ok(!fromDate.equals(new Asn1Time(fromDate.unixTicks + 1n)));
    assert.equal(Node.generalizedTime(date).readString(), "20261210083000.25Z");
    assert.equal(Node.utcTime(date).readString(), "261210083000Z");
    assert.equal(Node.utcTime(date).readUtcTime().date.getTime(), date.getTime() - 250);
    assert.equal(Node.generalizedTime(fromDate).readGeneralizedTime().unixTicks, fromDate.unixTicks);
    assert.equal(new Asn1Time(-1n).toString(), "1969-12-31T23:59:59.9999999Z");
    assert.equal(new Asn1Time(-621355968000000000n).toString(), "0001-01-01T00:00:00Z");
    assert.throws(() => new Asn1Time(-621355968000000001n), RangeError);
    assert.throws(() => new Asn1Time(0n, 900), RangeError);
    assert.throws(() => new Asn1Time(0), RangeError);
    assert.throws(() => Asn1Time.fromDate(new Date(NaN)), RangeError);
    assert.throws(() => Node.utcTime(new Date(Date.UTC(2050, 0, 1))), RangeError);
});

test("Nodes: to search, and to walk", () => {
    const nodes = decode(encode(Node.sequence(
        Node.integer(1),
        Node.sequence(Node.integer(2), Node.null().implicit(Tag.context(2))),
        Node.utf8String("x"))));
    const inner = nodes.get(0).nodes;
    assert.equal(inner.length, 3);
    assert.equal([...inner].length, 3);
    assert.equal(inner.toArray().length, 3);
    assert.equal(inner.search(2).length, 1);
    assert.equal(nodes.search(2).length, 0);
    assert.equal(nodes.search(2, true).length, 3);
    assert.equal(nodes.search(Tag.integer, true).length, 2);
    assert.equal(nodes.search(bytes(0x82), true).length, 1);
    assert.equal(nodes.search([0x02], true).length, 2);
    assert.throws(() => nodes.search("02"), TypeError);
    assert.equal(nodes.first(Tag.utf8String), null);
    assert.equal(nodes.first(Tag.utf8String, true).readString(), "x");
    assert.equal([...nodes.descendants()].length, 6);
    assert.equal(nodes.searchPath(0, 1, 0).readNumber(), 2);
    assert.equal(nodes.searchPath(0, 5), null);
    assert.equal(nodes.searchPath(0, 0, 0), null);
    assert.equal(nodes.searchPath(), null);
    assert.equal(Nodes.empty.length, 0);
});

test("nodes are built, and built again changed", () => {
    const first = Node.sequence([Node.integer(1), Node.boolean(false)]);
    assert.deepEqual(encode(first), bytes(0x30, 0x06, 0x02, 0x01, 0x01, 0x01, 0x01, 0x00));
    assert.deepEqual(encode([first, Node.null()]), bytes(0x30, 0x06, 0x02, 0x01, 0x01, 0x01, 0x01, 0x00, 0x05, 0x00));
    assert.deepEqual(encode(first, EncodingRules.Cer), bytes(0x30, 0x80, 0x02, 0x01, 0x01, 0x01, 0x01, 0x00, 0x00, 0x00));
    const changed = first.withNodes(first.nodes.get(0), Node.boolean(true));
    assert.deepEqual(encode(changed), bytes(0x30, 0x06, 0x02, 0x01, 0x01, 0x01, 0x01, 0xff));
    assert.equal(first.nodes.get(1).readBoolean(), false);
    assert.deepEqual(encode(Node.set(Node.integer(2), Node.boolean(true))), bytes(0x31, 0x06, 0x01, 0x01, 0xff, 0x02, 0x01, 0x02));
    assert.deepEqual(encode(Node.create(Tag.context(1), bytes(0xaa))), bytes(0x81, 0x01, 0xaa));
    assert.deepEqual(encode(Node.create(Tag.context(1), Node.null())), bytes(0xa1, 0x02, 0x05, 0x00));
    assert.deepEqual(encode(Node.null().explicit(Tag.application(3))), bytes(0x63, 0x02, 0x05, 0x00));

    // What a node was made of doesn't change with the array it was made from.
    const contents = bytes(1, 2);
    const octets = Node.octetString(contents);
    contents[0] = 9;
    assert.deepEqual(octets.contents, bytes(1, 2));

    assert.throws(() => Node.sequence(Node.null(), null), TypeError);
    assert.throws(() => Node.create("x", bytes()), TypeError);
    assert.throws(() => encode(null), TypeError);
    assert.throws(() => encode([Node.null(), undefined]), TypeError);
});

test("encode: a tree too deep is refused", () => {
    let node = Node.null();
    for (let i = 0; i < maxEncodingDepth - 1; i++) {
        node = node.explicit(Tag.context(0));
    }
    assert.equal(encode(node).length > maxEncodingDepth, true);
    assert.throws(() => node.explicit(Tag.context(0)), /Maximum encoding depth \(1024\) exceeded/);
});

test("contents that are an encoding themselves", () => {
    const outer = Node.octetString(encode(Node.sequence(Node.integer(5))));
    const inner = decode(encode(outer)).get(0).tryParseSubNodes();
    assert.equal(inner.length, 1);
    assert.equal(inner.get(0).offset, 2);
    assert.equal(inner.get(0).nodes.get(0).readNumber(), 5);
    assert.equal(outer.tryParseSubNodes().get(0).nodes.get(0).offset, 4);
    assert.equal(Node.octetString(bytes(0x30, 0x05)).tryParseSubNodes(), null);
    assert.throws(() => outer.tryParseSubNodes(DecodeOptions.RequireDer | DecodeOptions.RequireCer), RangeError);
});
