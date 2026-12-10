/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

/** The value of a BIT STRING (X.690 8.6). */
export class BitString {
    /** The bits, packed: the first bit is the most significant bit of bytes[0]. */
    readonly bytes: Uint8Array;

    /** Number of unused bits (0 to 7) at the end of the last byte. */
    readonly unusedBits: number;

    constructor(bytes: Uint8Array, unusedBits = 0) {
        if (!(bytes instanceof Uint8Array)) {
            throw new TypeError("bytes must be a Uint8Array.");
        }
        if (!Number.isInteger(unusedBits) || unusedBits < 0 || unusedBits > 7 || (bytes.length === 0 && unusedBits !== 0)) {
            throw new RangeError("unusedBits must be 0 to 7, and 0 for no bytes.");
        }
        this.bytes = bytes;
        this.unusedBits = unusedBits;
    }

    /** Number of bits. */
    get length(): number {
        return this.bytes.length * 8 - this.unusedBits;
    }

    /** The bit at the given index (0 = first bit). */
    get(index: number): boolean {
        if (!Number.isInteger(index) || index < 0 || index >= this.length) {
            throw new RangeError("index is not a bit of the string.");
        }
        return (this.bytes[index >> 3]! & (0x80 >> (index & 7))) !== 0;
    }

    /** The bits as a string of '0' and '1'. */
    toString(): string {
        let text = "";
        const length = this.length;
        for (let i = 0; i < length; i++) {
            text += (this.bytes[i >> 3]! & (0x80 >> (i & 7))) !== 0 ? "1" : "0";
        }
        return text;
    }
}
