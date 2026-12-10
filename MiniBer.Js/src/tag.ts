/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Classes, UniversalTypes } from "./types.js";

/**
 * An ASN.1 tag: class and number. The primitive/constructed bit is part of the encoding, not of
 * the tag: see Node.contentType.
 */
export class Tag {
    /** Class of the tag. */
    readonly tagClass: Classes;

    /** Number of the tag. */
    readonly number: number;

    constructor(tagClass: Classes, number: number) {
        if (!Number.isInteger(number) || number < 0) {
            throw new RangeError("Tag number can't be negative.");
        }
        this.tagClass = tagClass;
        this.number = number;
    }

    /** A tag of the universal class. */
    static universal(type: UniversalTypes): Tag {
        return new Tag(Classes.Universal, type);
    }

    /** A tag of the application class. */
    static application(number: number): Tag {
        return new Tag(Classes.Application, number);
    }

    /** A tag of the context-specific class, written [number] in ASN.1. */
    static context(number: number): Tag {
        return new Tag(Classes.ContextSpecific, number);
    }

    /** A tag of the private class. */
    static private(number: number): Tag {
        return new Tag(Classes.Private, number);
    }

    static readonly boolean = Tag.universal(UniversalTypes.Boolean);
    static readonly integer = Tag.universal(UniversalTypes.Integer);
    static readonly bitString = Tag.universal(UniversalTypes.BitString);
    static readonly octetString = Tag.universal(UniversalTypes.OctetString);
    static readonly null = Tag.universal(UniversalTypes.Null);
    static readonly objectIdentifier = Tag.universal(UniversalTypes.ObjectIdentifier);
    static readonly enumerated = Tag.universal(UniversalTypes.Enumerated);
    static readonly utf8String = Tag.universal(UniversalTypes.Utf8String);
    static readonly sequence = Tag.universal(UniversalTypes.Sequence);
    static readonly set = Tag.universal(UniversalTypes.Set);
    static readonly printableString = Tag.universal(UniversalTypes.PrintableString);
    static readonly ia5String = Tag.universal(UniversalTypes.IA5String);
    static readonly utcTime = Tag.universal(UniversalTypes.UtcTime);
    static readonly generalizedTime = Tag.universal(UniversalTypes.GeneralizedTime);
    static readonly bmpString = Tag.universal(UniversalTypes.BmpString);

    /** Whether the other tag has the same class and number. */
    equals(other: Tag | null | undefined): boolean {
        return other != null && this.tagClass === other.tagClass && this.number === other.number;
    }

    /** ASN.1 notation, e.g. "[UNIVERSAL 16]", "[APPLICATION 1]", "[3]", "[PRIVATE 2]". */
    toString(): string {
        switch (this.tagClass) {
            case Classes.Universal: return `[UNIVERSAL ${this.number}]`;
            case Classes.Application: return `[APPLICATION ${this.number}]`;
            case Classes.ContextSpecific: return `[${this.number}]`;
            default: return `[PRIVATE ${this.number}]`;
        }
    }
}
