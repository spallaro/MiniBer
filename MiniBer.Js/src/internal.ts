/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// What the modules of the library share and its users don't see.

/** The largest length and tag number: those of a 32-bit signed integer, as in the .NET library. */
export const INT32_MAX = 0x7fffffff;

/** Maximum nesting level of constructed nodes the decoder accepts, when none is given. */
export const DEFAULT_MAX_DEPTH = 64;

const EMPTY = new Uint8Array(0);

/** An array of no bytes. */
export function noBytes(): Uint8Array {
    return EMPTY;
}

/** The bytes in hexadecimal, two digits each, with a space between them. */
export function hexOf(bytes: Uint8Array | null): string {
    if (bytes === null) {
        return "NULL";
    }
    let text = "";
    for (let i = 0; i < bytes.length; i++) {
        if (i > 0) text += " ";
        text += hex2(bytes[i]!);
    }
    return text;
}

/** A byte as two hexadecimal digits. */
export function hex2(value: number): string {
    return value.toString(16).toUpperCase().padStart(2, "0");
}

/**
 * Text taken from the data, for an error message: at most 40 characters, and only printable ASCII.
 * The data is not trusted: it must not make a message of any size, nor put line breaks or control
 * characters into a log.
 */
export function forMessage(text: string): string {
    const max = 40;
    let ret = '"';
    for (let i = 0; i < text.length && i < max; i++) {
        const c = text.charCodeAt(i);
        ret += c >= 0x20 && c <= 0x7e && c !== 0x22 ? text[i] : "?";
    }
    ret += '"';
    if (text.length > max) {
        ret += `... (${text.length} characters)`;
    }
    return ret;
}

/**
 * A copy of bytes, or of a part of them: a Uint8Array with memory of its own. Not data.slice(): the
 * slice of a Node Buffer, which is a Uint8Array, is a view of the same memory, and what
 * Uint8Array.prototype.slice gives for one is another Buffer.
 */
export function copyBytes(data: Uint8Array, start?: number, end?: number): Uint8Array {
    const part = Uint8Array.prototype.subarray.call(data, start, end);
    const copy = new Uint8Array(part.length);
    copy.set(part);
    return copy;
}

/**
 * A text that came from outside, as an error message holds it: its first 64 characters, then "..."
 * if there are more (63, when the 64th is the first half of a surrogate pair). A message is never
 * as long as the data that caused it.
 */
export function shortened(text: string, max = 64): string {
    if (text.length <= max) {
        return text;
    }
    const last = text.charCodeAt(max - 1);
    return text.substring(0, last >= 0xd800 && last <= 0xdbff ? max - 1 : max) + "...";
}

/** Adds items to an array one by one: they can be more than the arguments a function takes. */
export function pushAll<T>(target: T[], items: Iterable<T>): void {
    for (const item of items) target.push(item);
}

const limitErrors = new WeakSet<object>();

/**
 * Marks an error as one of data beyond a limit of the call (nesting depth, number of nodes): not
 * something to take as contents that are not nodes.
 */
export function limitError<T extends object>(error: T): T {
    limitErrors.add(error);
    return error;
}

/** Whether the error is of data beyond a limit of the call. */
export function isLimitError(error: unknown): boolean {
    return typeof error === "object" && error !== null && limitErrors.has(error);
}

/** Whether two arrays have the same bytes. */
export function sameBytes(a: Uint8Array, b: ArrayLike<number>): boolean {
    if (a.length !== b.length) return false;
    for (let i = 0; i < a.length; i++) {
        if (a[i] !== b[i]) return false;
    }
    return true;
}

/** Bytes that are written one after another, with room made as it is needed. */
export class ByteWriter {
    private buffer: Uint8Array;
    private count = 0;

    constructor(capacity = 64) {
        this.buffer = new Uint8Array(capacity);
    }

    /** Number of bytes written. */
    get length(): number {
        return this.count;
    }

    /** The byte written at the given position. */
    at(position: number): number {
        return this.buffer[position]!;
    }

    private reserve(more: number): void {
        const needed = this.count + more;
        if (needed <= this.buffer.length) return;
        let capacity = this.buffer.length * 2;
        while (capacity < needed) capacity *= 2;
        const grown = new Uint8Array(capacity);
        grown.set(this.buffer.subarray(0, this.count));
        this.buffer = grown;
    }

    push(value: number): void {
        this.reserve(1);
        this.buffer[this.count++] = value;
    }

    pushBytes(bytes: Uint8Array): void {
        this.reserve(bytes.length);
        this.buffer.set(bytes, this.count);
        this.count += bytes.length;
    }

    /** Puts bytes at a position, moving what is after it. */
    insert(position: number, bytes: Uint8Array): void {
        this.reserve(bytes.length);
        this.buffer.copyWithin(position + bytes.length, position, this.count);
        this.buffer.set(bytes, position);
        this.count += bytes.length;
    }

    /** Puts the bytes of another writer at a position, moving what is after it. */
    insertWriter(position: number, other: ByteWriter): void {
        this.insert(position, other.buffer.subarray(0, other.count));
    }

    /** A copy of the bytes from a position to the end. */
    copyFrom(position: number): Uint8Array {
        return this.buffer.slice(position, this.count);
    }

    /** Drops the bytes from a position to the end. */
    truncate(position: number): void {
        this.count = position;
    }

    /** A copy of all the bytes. */
    toBytes(): Uint8Array {
        return this.buffer.slice(0, this.count);
    }
}
