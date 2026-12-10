/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { INT32_MAX } from "./internal.js";
import { Classes } from "./types.js";

// Builds identifier and length octets (X.690 8.1.2 and 8.1.3).

/** Identifier octets of a tag, in the shortest form (8.1.2). */
export function identifierOctets(tagClass: Classes, tagNumber: number, constructed: boolean): Uint8Array {
    const first = (tagClass << 6) | (constructed ? 0b00100000 : 0);
    if (tagNumber < 0b00011111) {
        return Uint8Array.of(first | tagNumber);
    }
    // 8.1.2.4: 0x1F, then the number in base 128, bit 8 set on all but the last octet.
    let groups = 1;
    for (let n = tagNumber >> 7; n > 0; n >>= 7) groups++;
    const ret = new Uint8Array(1 + groups);
    ret[0] = first | 0b00011111;
    for (let i = groups; i >= 1; i--) {
        ret[i] = (tagNumber & 0x7f) | (i === groups ? 0 : 0x80);
        tagNumber >>= 7;
    }
    return ret;
}

/** Definite length octets, in the shortest form (8.1.3.4 and 8.1.3.5). */
export function lengthOctets(length: number): Uint8Array {
    if (length < 0) {
        throw new RangeError("length can't be negative.");
    }
    if (length < 0x80) {
        return Uint8Array.of(length);
    }
    let count = 0;
    for (let n = length; n > 0; n >>= 8) count++;
    const ret = new Uint8Array(1 + count);
    ret[0] = 0x80 | count;
    for (let i = count; i >= 1; i--) {
        ret[i] = length & 0xff;
        length >>= 8;
    }
    return ret;
}

/** The value of definite length octets, or -1 if they are not a valid definite length. */
export function definiteLengthValue(octets: Uint8Array | null): number {
    if (octets === null || octets.length === 0) {
        return -1;
    }
    const first = octets[0]!;
    if (first < 0x80) {
        return octets.length === 1 ? first : -1;
    }
    if (first === 0x80 || first === 0xff || octets.length !== 1 + (first & 0x7f)) {
        return -1;
    }
    let value = 0;
    for (let i = 1; i < octets.length; i++) {
        value = value * 256 + octets[i]!;
        if (value > INT32_MAX) return -1;
    }
    return value;
}

/** True if the identifier octets encode the given class, number and form. */
export function identifierMatches(octets: Uint8Array | null, tagClass: Classes, tagNumber: number, constructed: boolean): boolean {
    if (octets === null || octets.length === 0) {
        return false;
    }
    const first = octets[0]!;
    if ((first >> 6) !== tagClass || ((first & 0b00100000) !== 0) !== constructed) {
        return false;
    }
    if ((first & 0b00011111) !== 0b00011111) {
        return octets.length === 1 && (first & 0b00011111) === tagNumber;
    }
    let number = 0;
    for (let i = 1; i < octets.length; i++) {
        const b = octets[i]!;
        number = number * 128 + (b & 0x7f);
        if (number > INT32_MAX) return false;
        const last = (b & 0x80) === 0;
        if (last !== (i === octets.length - 1)) return false;
    }
    return octets.length > 1 && number === tagNumber;
}
