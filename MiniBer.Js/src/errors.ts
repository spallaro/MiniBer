/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

/** The data is not what it should be: not valid BER, or not a value of the type it is read as. */
export class Asn1ParseError extends Error {
    constructor(message?: string, options?: { cause?: unknown }) {
        super(message);
        this.name = "Asn1ParseError";
        if (options?.cause !== undefined) {
            (this as { cause?: unknown }).cause = options.cause;
        }
    }
}

/** The data ends before the value it began. */
export class UnexpectedEndOfStreamError extends Asn1ParseError {
    constructor() {
        super("Unexpected end of stream.");
        this.name = "UnexpectedEndOfStreamError";
    }
}
