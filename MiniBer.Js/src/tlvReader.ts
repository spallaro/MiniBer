/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Asn1ParseError, UnexpectedEndOfStreamError } from "./errors.js";
import { INT32_MAX, copyBytes, limitError, noBytes } from "./internal.js";
import { Node, Nodes, type LazyReader } from "./node.js";
import { checkContents, checkHeader, checkWithoutContents, rulesFromOptions } from "./strictRules.js";
import { Classes, ContentTypes, DecodeOptions, EncodingRules } from "./types.js";

// Reads TLV nodes from a byte buffer (X.690 8.1).
//
// The buffer is copied once: nested nodes are read on that copy, and the contents of a node are
// copied out of it only when Node.contents is requested.

interface Context {
    readonly data: Uint8Array;
    // With DecodeOptions.Lazy: what a node at each depth keeps to have its inner nodes read later.
    readonly levels: LazyReader[];
    readonly lazy: boolean;
    readonly baseOffset: number;
    readonly noData: boolean;
    readonly strict: EncodingRules | null;
    readonly maxDepth: number;
    readonly maxNodes: number;
    nodeCount: number;
    // With DecodeOptions.NoData: the indefinite lengths met, whose end-of-contents octets are to come.
    openIndefinite: number;
    pos: number;
}

/** The nodes read so far by a call, which goes on counting when the contents of a string are read. */
export interface NodeCounter {
    count: number;
}

/**
 * Reads all the nodes in data[start..start + count).
 * @param baseOffset Offset of data[start] on the original data.
 * @param depth The nesting level of the nodes read: 1, or one more than the node they are the contents of.
 * @param counter The nodes read so far, when the data is the contents of a node already read: the
 * limits are those of the whole. On return, with those read here.
 */
export function readNodes(data: Uint8Array | null | undefined, start: number, count: number, baseOffset: number,
    decodeOptions: DecodeOptions, maxDepth: number, maxNodes: number = INT32_MAX, depth = 1, counter?: NodeCounter): Nodes {
    if (!Number.isInteger(maxDepth) || maxDepth < 1) {
        throw new RangeError("Maximum depth must be at least 1.");
    }
    if (!Number.isInteger(maxNodes) || maxNodes < 1) {
        throw new RangeError("Maximum number of nodes must be at least 1.");
    }
    const strict = rulesFromOptions(decodeOptions); // conflicting options throw, also on empty data
    const nodes = Nodes._of([]);
    if (data == null) {
        return nodes;
    }
    if (!(data instanceof Uint8Array)) {
        throw new TypeError("data must be a Uint8Array.");
    }
    if (!Number.isInteger(start) || !Number.isInteger(count) || start < 0 || count < 0 || start > data.length - count) {
        throw new RangeError("The offset and the count are not a part of the data.");
    }
    if (count === 0) {
        return nodes;
    }
    if ((decodeOptions & DecodeOptions.NoCopy) === 0) {
        // One copy of the data, so nodes don't depend on the caller's array; nested nodes then
        // share it, and Node.contents copies only its own range on request.
        data = copyBytes(data, start, start + count);
        start = 0;
    }
    if (depth > maxDepth) {
        throw limitError(new Asn1ParseError(`Maximum nesting depth (${maxDepth}) exceeded (offset ${baseOffset}).`));
    }
    // Positions are indexes of the array; offsets are counted from the start of the range.
    const ctx: Context = {
        data,
        baseOffset: baseOffset - start,
        noData: (decodeOptions & DecodeOptions.NoData) !== 0,
        lazy: (decodeOptions & DecodeOptions.Lazy) !== 0,
        strict,
        maxDepth,
        maxNodes,
        nodeCount: counter?.count ?? 0,
        openIndefinite: 0,
        pos: start,
        levels: [],
    };
    readAll(ctx, start + count, depth, nodes);
    if (counter !== undefined) counter.count = ctx.nodeCount;
    return nodes;
}

/** What reads the inner nodes of the nodes at a depth, decoded with DecodeOptions.Lazy. */
function levelAt(ctx: Context, depth: number): LazyReader {
    while (ctx.levels.length < depth) {
        const level = ctx.levels.length + 1;
        ctx.levels.push({
            readInner(from: number, length: number): Nodes {
                // The first time the inner nodes are asked for. The reader may be in the middle of other
                // nodes (a check of the strict rules that needs the inner nodes): it goes on from where
                // it was.
                const pos = ctx.pos;
                const nodeCount = ctx.nodeCount;
                try {
                    const children = Nodes._of([]);
                    ctx.pos = from;
                    readAll(ctx, from + length, level + 1, children);
                    return children;
                } catch (ex) {
                    ctx.nodeCount = nodeCount;
                    throw ex;
                } finally {
                    ctx.pos = pos;
                }
            },
        });
    }
    return ctx.levels[depth - 1]!;
}

/** Reads all the nodes up to end. */
function readAll(ctx: Context, end: number, depth: number, nodes: Nodes): void {
    while (ctx.pos < end) {
        nodes._add(readNode(ctx, end, depth));
    }
}

/** Reads one node at the current position, moving past it. */
function readNode(ctx: Context, end: number, depth: number): Node {
    const data = ctx.data;
    if (ctx.nodeCount >= ctx.maxNodes) {
        throw limitError(new Asn1ParseError(`Maximum number of nodes (${ctx.maxNodes}) exceeded (offset ${ctx.baseOffset + ctx.pos}).`));
    }
    ctx.nodeCount++;
    const node = Node._make();
    node._offset = ctx.baseOffset + ctx.pos;
    const headerStart = ctx.pos;
    readIdentifier(ctx, end, node);
    const identifierCount = ctx.pos - headerStart;
    readLength(ctx, end, node);
    node._setHeader(data, headerStart, identifierCount, ctx.pos - headerStart - identifierCount);
    if (ctx.strict !== null) {
        checkHeader(node, ctx.strict);
    }
    const contentsStart = ctx.pos;
    if (ctx.noData) {
        // Source data contains only tags and lengths: nothing to skip.
        node._setContents(noBytes());
        node._noData = true;
        if (ctx.strict !== null) {
            // What identifier and length octets say by themselves.
            if (node._indefiniteLength && !node.isConstructed) {
                throw new Asn1ParseError(`Indefinite length is not allowed for a primitive encoding (offset ${node._offset}).`);
            }
            ctx.openIndefinite = checkWithoutContents(node, ctx.strict, ctx.openIndefinite);
        }
        return node;
    }
    if (node.isConstructed && depth >= ctx.maxDepth && (node._indefiniteLength || node._length > 0)) {
        throw limitError(new Asn1ParseError(`Maximum nesting depth (${ctx.maxDepth}) exceeded (offset ${node._offset}).`));
    }
    if (node._indefiniteLength) {
        // 8.1.3.2 a): indefinite form only for constructed encodings.
        if (!node.isConstructed) {
            throw new Asn1ParseError(`Indefinite length is not allowed for a primitive encoding (offset ${node._offset}).`);
        }
        // 8.1.5: contents are a sequence of TLVs, terminated by the end-of-contents octets (00 00).
        const children = Nodes._of([]);
        for (;;) {
            if (ctx.pos >= end) {
                throw new UnexpectedEndOfStreamError();
            }
            if (data[ctx.pos] === 0x00 && ctx.pos + 1 < end && data[ctx.pos + 1] === 0x00) {
                break;
            }
            children._add(readNode(ctx, end, depth + 1));
        }
        node._length = ctx.pos - contentsStart;
        node._setContentsRange(data, contentsStart, node._length);
        if (children.length > 0) {
            node._nodes = children;
        }
        // Skip end-of-contents octets.
        ctx.pos += 2;
        if (ctx.strict !== null) {
            checkContents(node, ctx.strict, data, ctx.baseOffset);
        }
        return node;
    }
    if (node._length > end - ctx.pos) {
        throw new UnexpectedEndOfStreamError();
    }
    node._setContentsRange(data, ctx.pos, node._length);
    const contentsEnd = ctx.pos + node._length;
    if (node.isConstructed && node._length > 0) {
        if (ctx.lazy) {
            // Read when Node.nodes is asked for: by the caller, or by a check of the strict rules that
            // needs them (the order of a SET, the segments of a string).
            node._setInnerToRead(levelAt(ctx, depth));
        } else {
            const children = Nodes._of([]);
            readAll(ctx, contentsEnd, depth + 1, children);
            node._nodes = children;
        }
    }
    ctx.pos = contentsEnd;
    if (ctx.strict !== null) {
        checkContents(node, ctx.strict, data, ctx.baseOffset);
    }
    return node;
}

/** 8.1.2: identifier octets. */
function readIdentifier(ctx: Context, end: number, node: Node): void {
    // The first byte contains:
    // - Bit 1 to 5: tag number (0x1F = the tag number spans multiple bytes).
    // - Bit 6: encoding (primitive or constructed).
    // - Bit 7 to 8: class.
    const first = readByte(ctx, end);
    node._contentType = (first & 0b00100000) !== 0 ? ContentTypes.Constructed : ContentTypes.Primitive;
    node._tagClass = (first >> 6) as Classes;
    node._tagNumber = first & 0b00011111;
    if (node._tagNumber !== 0b00011111) {
        return;
    }
    // 8.1.2.4.2: subsequent octets, base 128, bit 8 set on all but the last one.
    let tagNumber = 0;
    for (;;) {
        const b = readByte(ctx, end);
        if (tagNumber > (INT32_MAX >> 7)) {
            throw new Asn1ParseError(`Tag number too large (offset ${node._offset}).`);
        }
        tagNumber = tagNumber * 128 + (b & 0b01111111);
        if ((b & 0b10000000) === 0) {
            break;
        }
    }
    node._tagNumber = tagNumber;
}

/** 8.1.3: length octets. */
function readLength(ctx: Context, end: number, node: Node): void {
    const first = readByte(ctx, end);
    if (first < 0b10000000) {
        // 8.1.3.4: short form.
        node._length = first;
        return;
    }
    if (first === 0b10000000) {
        // 8.1.3.6: indefinite form. Length is computed once the end-of-contents octets are found.
        node._indefiniteLength = true;
        node._length = 0;
        return;
    }
    if (first === 0xff) {
        // 8.1.3.5 c): reserved value.
        throw new Asn1ParseError(`Invalid length octet 0xFF (offset ${node._offset}).`);
    }
    // 8.1.3.5: long form.
    const numBytes = first & 0b01111111;
    let length = 0;
    for (let i = 0; i < numBytes; i++) {
        const b = readByte(ctx, end);
        length = length * 256 + b;
        // Leading zero octets are allowed in BER, so check the value, not the octet count.
        if (length > INT32_MAX) {
            throw new Asn1ParseError(`Length too large (offset ${node._offset}).`);
        }
    }
    node._length = length;
}

function readByte(ctx: Context, end: number): number {
    if (ctx.pos >= end) {
        throw new UnexpectedEndOfStreamError();
    }
    return ctx.data[ctx.pos++]!;
}
