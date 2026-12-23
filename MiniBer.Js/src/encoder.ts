/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Asn1ParseError } from "./errors.js";
import { ByteWriter, noBytes } from "./internal.js";
import { Node, Nodes } from "./node.js";
import { Tag } from "./tag.js";
import { definiteLengthValue, identifierMatches, identifierOctets, lengthOctets } from "./tlvWriter.js";
import { Classes, EncodingRules, UniversalTypes, isStringType } from "./types.js";

/** Maximum nesting level accepted by the encoder (protects from cycles in built trees). */
export const maxEncodingDepth = 1024;

/** CER segment size for strings (X.690 9.2). */
const CER_SEGMENT_SIZE = 1000;

/**
 * Encodes a node, or nodes one after another (e.g. the result of decode), with BER, DER or CER
 * (X.690). DER if no rules are given.
 *
 * The encoder applies the structural rules of each rule set: length form, primitive or constructed
 * strings, string segmentation, order of SET and SET OF components. It doesn't rewrite the contents
 * of primitive nodes (e.g. a BOOLEAN 0x01 or a non-minimal INTEGER decoded from BER stay as they
 * are): the factory methods of Node always produce canonical contents. Constructed nodes are
 * encoded from their nodes; when they have none, their contents are written as they are. Rules that
 * depend on the type (SET sorting, string forms) apply to universal nodes and to nodes built with
 * implicit(); a decoded implicitly tagged node keeps its form, as its type is unknown. Nodes
 * decoded with DecodeOptions.NoData are written as tag and declared length only.
 */
export function encode(nodes: Node | Iterable<Node>, rules: EncodingRules = EncodingRules.Der): Uint8Array {
    const output = new Output(256);
    if (nodes instanceof Node) {
        write(nodes, rules, output, 1);
    } else if (nodes != null && typeof (nodes as Iterable<Node>)[Symbol.iterator] === "function") {
        for (const node of nodes) {
            write(node, rules, output, 1);
        }
    } else {
        throw new TypeError("Encode a node, or a list of nodes.");
    }
    return output.toBytes();
}

/**
 * What an encoding is written to. It has a writer of its own for the headers of constructed nodes,
 * which are written when the inner nodes are done: one for the whole encoding, and of no other.
 */
class Output extends ByteWriter {
    readonly header = new ByteWriter(16);
}

function write(node: Node, rules: EncodingRules, output: Output, depth: number): void {
    if (!(node instanceof Node)) {
        throw new TypeError("A node collection contains a null node.");
    }
    if (depth > maxEncodingDepth) {
        throw new Error(`Maximum encoding depth (${maxEncodingDepth}) exceeded: the tree is too deep, or contains a cycle.`);
    }
    if (node._noData) {
        // DecodeOptions.NoData: only tag and length were in the data, so write only those.
        writeIdentifier(node, rules, node.isConstructed, output);
        if (node.indefiniteLength) {
            output.push(0x80);
        } else {
            writeHeaderLength(node, rules, node.length, output);
        }
        return;
    }
    if (rules !== EncodingRules.Ber && isUniversalString(node)) {
        writeCanonicalString(node, rules, output);
        return;
    }
    if (!node.isConstructed) {
        const contents = node.contents ?? noBytes();
        writeHeader(node, rules, false, contents.length, output);
        output.pushBytes(contents);
        return;
    }
    const indefinite = rules === EncodingRules.Cer || (rules === EncodingRules.Ber && node.indefiniteLength);
    if (indefinite) {
        writeIdentifier(node, rules, true, output);
        output.push(0x80);
        writeConstructedContents(node, rules, output, depth, true);
        output.push(0x00);
        output.push(0x00);
    } else {
        // The contents go straight into the output; the header, whose length octets depend on
        // them, is put in front afterwards. No buffer per node: the cost of a level is one move of
        // its contents, not a chain of copies.
        const start = output.length;
        writeConstructedContents(node, rules, output, depth);
        // One writer for all the headers of this encoding: a header is written when the inner nodes
        // are done.
        const header = output.header;
        header.truncate(0);
        writeHeader(node, rules, true, output.length - start, header);
        output.insertWriter(start, header);
    }
}

/**
 * Contents octets of a constructed node: the inner nodes encoded (SET components sorted for DER
 * and CER), or the raw contents if there are no inner nodes.
 * @internal
 */
export function constructedContents(node: Node, rules: EncodingRules, depth: number): Uint8Array {
    if (node.nodes === null) {
        return node.contents ?? noBytes();
    }
    const output = new Output(256);
    writeConstructedContents(node, rules, output, depth);
    return output.toBytes();
}

/**
 * Inside an indefinite length, a node written as 00 00 would be read as the end of the contents
 * (8.1.5): it is refused.
 */
function refuseEndOfContents(output: ByteWriter, start: number): void {
    if (output.length - start >= 2 && output.at(start) === 0x00 && output.at(start + 1) === 0x00) {
        throw new Asn1ParseError("A [UNIVERSAL 0] node without contents can't be written inside an indefinite length: its octets are the end-of-contents octets (8.1.5).");
    }
}

function writeConstructedContents(node: Node, rules: EncodingRules, output: Output, depth: number, indefinite = false): void {
    const children: Nodes | null = node.nodes;
    if (children === null) {
        output.pushBytes(node.contents ?? noBytes());
        return;
    }
    const sort = rules !== EncodingRules.Ber && node._effectiveUniversalType === UniversalTypes.Set;
    if (!sort) {
        for (const child of children) {
            const childStart = output.length;
            write(child, rules, output, depth + 1);
            if (indefinite) refuseEndOfContents(output, childStart);
        }
        return;
    }
    // A SET: the encodings of its components are needed one by one, to put them in order.
    const start = output.length;
    const encodings: Uint8Array[] = [];
    for (const child of children) {
        const childStart = output.length;
        write(child, rules, output, depth + 1);
        if (indefinite) refuseEndOfContents(output, childStart);
        encodings.push(output.copyFrom(childStart));
    }
    output.truncate(start);
    for (const encoding of sortSet(node, children.toArray(), encodings)) {
        output.pushBytes(encoding);
    }
}

/** DER and CER: strings are primitive (CER: split in 1000-octet segments when longer). */
function writeCanonicalString(node: Node, rules: EncodingRules, output: ByteWriter): void {
    const type = node._effectiveUniversalType!;
    const bitString = type === UniversalTypes.BitString;
    let data: Uint8Array;
    let unusedBits = 0;
    if (bitString) {
        const bits = node.readBitString();
        data = bits.bytes;
        unusedBits = bits.unusedBits;
    } else {
        data = node.isConstructed ? node.readOctetString() : (node.contents ?? noBytes());
    }
    // Contents octets as a primitive string: BIT STRING has the unused bits octet first.
    const primitiveLength = data.length + (bitString ? 1 : 0);
    if (rules === EncodingRules.Der || primitiveLength <= CER_SEGMENT_SIZE) {
        writeHeader(node, rules, false, primitiveLength, output);
        if (bitString) output.push(unusedBits);
        output.pushBytes(data);
        return;
    }
    // CER 9.2: constructed, indefinite length, segments of 1000 contents octets (for BIT STRING,
    // 999 data octets plus the unused bits octet). Segments are BIT STRINGs for a BIT STRING and
    // OCTET STRINGs for everything else, also under an implicit tag: character strings are encoded
    // as OCTET STRINGs (X.690 8.6.4, 8.7.3, 8.23.6).
    const segmentIdentifier = identifierOctets(
        Classes.Universal, bitString ? UniversalTypes.BitString : UniversalTypes.OctetString, false);
    const chunk = bitString ? CER_SEGMENT_SIZE - 1 : CER_SEGMENT_SIZE;
    writeIdentifier(node, rules, true, output);
    output.push(0x80);
    for (let offset = 0; offset < data.length; offset += chunk) {
        const size = Math.min(chunk, data.length - offset);
        const last = offset + size >= data.length;
        output.pushBytes(segmentIdentifier);
        output.pushBytes(lengthOctets(size + (bitString ? 1 : 0)));
        if (bitString) output.push(last ? unusedBits : 0);
        output.pushBytes(data.subarray(offset, offset + size));
    }
    output.push(0x00);
    output.push(0x00);
}

function writeHeader(node: Node, rules: EncodingRules, constructed: boolean, contentsLength: number, output: ByteWriter): void {
    writeIdentifier(node, rules, constructed, output);
    writeHeaderLength(node, rules, contentsLength, output);
}

function writeHeaderLength(node: Node, rules: EncodingRules, contentsLength: number, output: ByteWriter): void {
    // BER keeps the original length octets when they still give the right length (e.g. non-minimal ones).
    if (rules === EncodingRules.Ber && !node.indefiniteLength) {
        const original = node.lengthOctets;
        if (original !== null && definiteLengthValue(original) === contentsLength) {
            output.pushBytes(original);
            return;
        }
    }
    if (contentsLength >= 0 && contentsLength < 0x80) {
        // The short form, which most lengths have: one octet, without an array made for it.
        output.push(contentsLength);
        return;
    }
    output.pushBytes(lengthOctets(contentsLength));
}

function writeIdentifier(node: Node, rules: EncodingRules, constructed: boolean, output: ByteWriter): void {
    // BER keeps the original identifier octets when they still match (e.g. non-minimal tag numbers).
    if (rules === EncodingRules.Ber) {
        const original = node.identifierOctets;
        if (original !== null && identifierMatches(original, node.tagClass, node.tagNumber, constructed)) {
            output.pushBytes(original);
            return;
        }
    }
    if (node.tagNumber < 0b00011111) {
        // The short form, which most tags have: one octet, without an array made for it.
        output.push((node.tagClass << 6) | (constructed ? 0b00100000 : 0) | node.tagNumber);
        return;
    }
    output.pushBytes(identifierOctets(node.tagClass, node.tagNumber, constructed));
}

/** X.690 10.3 and 11.6: SET components in tag order, SET OF components in encoding order. */
function sortSet(set: Node, children: Node[], encodings: Uint8Array[]): Uint8Array[] {
    // A decoded node doesn't say whether it is a SET or a SET OF. If its components already are in
    // the order of their encodings, it is a valid SET OF (11.6): sorting it by tag would change
    // data that was right, e.g. a SET OF CHOICE, and break a signature over it.
    if (set._isDecoded && !set._isSetOf) {
        let inEncodingOrder = true;
        for (let i = 1; i < encodings.length && inEncodingOrder; i++) {
            inEncodingOrder = compareEncodings(encodings[i - 1]!, encodings[i]!) <= 0;
        }
        if (inEncodingOrder) {
            return encodings;
        }
    }
    const tags = children.map(c => c.tag);
    const indexes = encodings.map((_, i) => i);
    // Equal elements keep their order: the index is the original position.
    indexes.sort((a, b) => {
        let c = set._isSetOf ? 0 : compareTags(tags[a]!, tags[b]!);
        if (c === 0) c = compareEncodings(encodings[a]!, encodings[b]!);
        return c !== 0 ? c : a - b;
    });
    return indexes.map(i => encodings[i]!);
}

/**
 * Canonical order of tags (X.680 8.6): universal, application, context-specific, private; then by number.
 * @internal
 */
export function compareTags(a: Tag, b: Tag): number {
    return a.tagClass !== b.tagClass ? a.tagClass - b.tagClass : a.number - b.number;
}

/**
 * X.690 11.6: octet strings compared as if the shorter one were padded with trailing zeros.
 * @internal
 */
export function compareEncodings(a: Uint8Array, b: Uint8Array): number {
    const common = Math.min(a.length, b.length);
    for (let i = 0; i < common; i++) {
        if (a[i] !== b[i]) return a[i]! - b[i]!;
    }
    const longer = a.length > b.length ? a : b;
    for (let i = common; i < longer.length; i++) {
        if (longer[i] !== 0) return a.length > b.length ? 1 : -1;
    }
    return 0;
}

function isUniversalString(node: Node): boolean {
    const type = node._effectiveUniversalType;
    return type !== null && isStringType(type);
}
