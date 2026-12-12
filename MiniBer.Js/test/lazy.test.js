/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// DecodeOptions.Lazy: the inner nodes of a node are read when they are asked for, and data that is
// not valid is refused then, with the errors of decoding without the option.

import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import {
    Asn1ParseError, Asn1Schema, DecodeOptions, EncodingRules, Tag, UnexpectedEndOfStreamError, UniversalTypes, decode, encode,
} from "../dist/index.js";

const bytes = text => Uint8Array.from(text.split(" ").filter(h => h.length > 0), h => Number.parseInt(h, 16));
const lazy = (text, more = {}) => decode(bytes(text), { options: DecodeOptions.Lazy, ...more });

function thrown(action) {
    try {
        action();
    } catch (error) {
        return error;
    }
    assert.fail("Nothing was thrown.");
}

/** The same kind of error, with the same message. */
function same(actual, expected) {
    assert.equal(actual.constructor, expected.constructor);
    assert.equal(actual.message, expected.message);
}

// A SEQUENCE with an INTEGER and a SEQUENCE, whose INTEGER says it is longer than the data.
const brokenInside = "30 08 02 01 05 30 03 02 05 01";

test("lazy: the nodes are those of decoding without the option", () => {
    const data = new Uint8Array(readFileSync(new URL("../../MiniBer.UnitTests/TestData/SelfSigned.cer", import.meta.url)));
    const line = n => `${n.offset} ${n.tag} ${n.length} ${n.nodes?.length}`;
    const whole = decode(data);
    const later = decode(data, DecodeOptions.Lazy);
    const expected = [...whole.descendants()].map(line);
    assert.deepEqual([...later.descendants()].map(line), expected);
    assert.ok(expected.length > 50);

    // A node gives the same inner nodes every time.
    assert.equal(later.get(0).nodes, later.get(0).nodes);
    assert.equal(later.get(0).nodes.get(0).nodes.get(0), later.get(0).nodes.get(0).nodes.get(0));
    // The nodes are encoded and searched as the others.
    assert.deepEqual(encode(decode(data, DecodeOptions.Lazy)), data);
    assert.deepEqual(encode(decode(data, DecodeOptions.Lazy), EncodingRules.Ber), encode(whole, EncodingRules.Ber));
    const oid = Tag.universal(UniversalTypes.ObjectIdentifier);
    assert.equal(decode(data, DecodeOptions.Lazy).search(oid, true).length, whole.search(oid, true).length);
    assert.equal(decode(data, DecodeOptions.Lazy).searchPath(0, 0, 1).readInteger(), whole.searchPath(0, 0, 1).readInteger());
    // A node with another tag has the inner nodes of the node it is made from.
    assert.equal(decode(data, DecodeOptions.Lazy).get(0).implicit(Tag.context(3)).nodes.length, 3);
});

test("lazy: data that is not valid is refused when it is read, with the same error", () => {
    const expected = thrown(() => decode(bytes(brokenInside)));
    assert.ok(expected instanceof UnexpectedEndOfStreamError);

    // decode reads the first level, which is valid; so is the second.
    const nodes = lazy(brokenInside);
    assert.equal(nodes.length, 1);
    const inner = nodes.get(0).nodes;
    assert.equal(inner.length, 2);
    assert.equal(inner.get(0).readNumber(), 5);
    assert.deepEqual(inner.get(1).contents, bytes("02 05 01"));
    // The third is not: asking for it throws what decode throws, every time.
    for (let i = 0; i < 2; i++) {
        same(thrown(() => inner.get(1).nodes), expected);
    }
    // So does what reads the nodes: a search, encode with rules that write the nodes again.
    assert.ok(thrown(() => nodes.search(4, true)) instanceof UnexpectedEndOfStreamError);
    assert.ok(thrown(() => encode(nodes, EncodingRules.Der)) instanceof UnexpectedEndOfStreamError);

    // The messages have the offsets of the data, wherever the node is.
    const wrong = "30 0A 04 01 00 30 05 02 01 05 02 FF";
    const parse = thrown(() => decode(bytes(wrong)));
    assert.ok(parse instanceof Asn1ParseError);
    assert.match(parse.message, /\(offset 10\)/);
    same(thrown(() => lazy(wrong).get(0).nodes.get(1).nodes), parse);
    // With a part of a larger array, and without a copy of it.
    const padded = bytes("FF " + wrong + " FF").subarray(1, 13);
    same(thrown(() => decode(padded, DecodeOptions.Lazy | DecodeOptions.NoCopy).get(0).nodes.get(1).nodes), parse);
});

test("lazy: the first level is read by decode", () => {
    // The second value is cut short: that is in the first level.
    assert.ok(thrown(() => lazy("30 03 02 01 05 30 05 02")) instanceof UnexpectedEndOfStreamError);
    assert.equal(decode(new Uint8Array(0), DecodeOptions.Lazy).length, 0);
    // Primitive nodes, and constructed nodes without contents, have no inner nodes.
    const nodes = lazy("02 01 05 30 00");
    assert.equal(nodes.get(0).nodes, null);
    assert.equal(nodes.get(1).nodes, null);
    // The options that are in conflict are refused as always; headers alone have nothing to read later.
    assert.throws(() => decode(bytes("30 00"), DecodeOptions.Lazy | DecodeOptions.RequireDer | DecodeOptions.RequireCer), RangeError);
    assert.equal(decode(bytes("30 03 02 01"), DecodeOptions.Lazy | DecodeOptions.NoData).get(0).nodes, null);
});

test("lazy: an indefinite length is read to find where it ends", () => {
    const nodes = lazy("30 80 30 03 02 05 01 00 00");
    assert.equal(nodes.get(0).length, 5);
    assert.equal(nodes.get(0).nodes.length, 1);
    assert.ok(thrown(() => nodes.get(0).nodes.get(0).nodes) instanceof UnexpectedEndOfStreamError);
    assert.ok(thrown(() => lazy("30 80 02 01 05")) instanceof UnexpectedEndOfStreamError);
    // Inside a node that is read later, it is read with that node.
    assert.equal(lazy("30 09 30 80 30 03 02 01 05 00 00").get(0).nodes.get(0).nodes.get(0).nodes.get(0).readNumber(), 5);
});

test("lazy: the limits count what is read", () => {
    const deep = "30 07 30 05 30 03 02 01 05";
    const tooDeep = thrown(() => decode(bytes(deep), { maxDepth: 2 }));
    same(thrown(() => lazy(deep, { maxDepth: 2 }).get(0).nodes), tooDeep);
    assert.equal(lazy(deep, { maxDepth: 4 }).get(0).nodes.get(0).nodes.get(0).nodes.get(0).readNumber(), 5);

    // Number of nodes: those that are read. A list of four values, three nodes allowed.
    const list = "30 0C 02 01 01 02 01 02 02 01 03 02 01 04";
    const tooMany = thrown(() => decode(bytes(list), { maxNodes: 3 }));
    const later = lazy(list, { maxNodes: 3 });
    for (let i = 0; i < 2; i++) {
        same(thrown(() => later.get(0).nodes), tooMany);
    }
    assert.equal(lazy(list, { maxNodes: 5 }).get(0).nodes.length, 4);
    // Nodes that are not read are not counted: two lists of three, five nodes allowed.
    const two = lazy("30 09 02 01 01 02 01 02 02 01 03 30 09 02 01 01 02 01 02 02 01 03", { maxNodes: 5 });
    assert.equal(two.get(0).nodes.length, 3);
    assert.match(thrown(() => two.get(1).nodes).message, /Maximum number of nodes \(5\) exceeded/);
});

test("lazy: the strict rules are checked on what is read", () => {
    const der = DecodeOptions.RequireDer;
    // BOOLEAN TRUE as 0x01, in a SEQUENCE in a SEQUENCE: not DER, found when that level is read.
    const data = bytes("30 05 30 03 01 01 01");
    const nodes = decode(data, der | DecodeOptions.Lazy);
    assert.equal(nodes.get(0).nodes.length, 1);
    same(thrown(() => nodes.get(0).nodes.get(0).nodes), thrown(() => decode(data, der)));
    // What is wrong in the header of a node is found with the node: a length in the long form.
    const longForm = bytes("30 81 03 02 01 05");
    same(thrown(() => decode(longForm, der | DecodeOptions.Lazy)), thrown(() => decode(longForm, der)));
    // The order of a SET needs its inner nodes: they are read with it, and the reader goes on after it.
    const set = bytes("31 06 02 01 05 01 01 FF 02 01 07");
    same(thrown(() => decode(set, der | DecodeOptions.Lazy)), thrown(() => decode(set, der)));
    const ordered = decode(bytes("31 06 01 01 FF 02 01 05 02 01 07"), der | DecodeOptions.Lazy);
    assert.equal(ordered.length, 2);
    assert.equal(ordered.get(0).nodes.length, 2);
    assert.equal(ordered.get(1).readNumber(), 7);
});

test("lazy: with a schema the option has no effect", () => {
    const schema = Asn1Schema.parse("M DEFINITIONS ::= BEGIN A ::= SEQUENCE { n INTEGER, b SEQUENCE { x INTEGER } } END");
    assert.equal(schema.decode(bytes("30 08 02 01 05 30 03 02 01 07"), "M.A", DecodeOptions.Lazy).get("b").get("x").integer, 7n);
    same(thrown(() => schema.decode(bytes(brokenInside), "M.A", DecodeOptions.Lazy)), thrown(() => schema.decode(bytes(brokenInside), "M.A")));
    same(thrown(() => schema.decode(bytes(brokenInside), "M.A", { options: DecodeOptions.Lazy })), thrown(() => schema.decode(bytes(brokenInside), "M.A")));
});
