/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Classes, UniversalTypes } from "../types.js";
import { Asn1TagMode, Asn1TypeKind } from "./model.js";
import type { Asn1Type } from "./model.js";

/*
 * How a value of an ASN.1 type is given as a plain JavaScript value: what Asn1Codec gives and takes,
 * and what the generated TypeScript types describe. One place, so that the two can't disagree.
 */

/** @internal */
export type ShapeKind =
    "boolean" | "number" | "bigint" | "real" | "text" | "oid" | "bytes" | "bits" | "time" | "null" | "node" |
    // OCTET STRING implicitly tagged as a string type (1988 modules, e.g. PKIX UTF8String).
    "octetText" |
    "enum" | "flags" | "list" | "struct" | "choice";

/** How the value in a component is given decoded, when its type is found only when decoding. @internal */
export type DecodedKind = "any" | "list" | "typed";

/** A component of a SEQUENCE or SET, or an alternative of a CHOICE. @internal */
export interface Member {
    /** The ASN.1 name; "" for the component without a name of a 1988 module. */
    readonly name: string;
    /** The name of the property. */
    readonly key: string;
    readonly type: Asn1Type;
    readonly optional: boolean;
    readonly hasDefault: boolean;
    /** The property with the value decoded, for a value whose type is found when decoding. */
    readonly decodedKey: string | null;
    readonly decodedKind: DecodedKind | null;
    /** For "typed": the type the schema says the string contains. */
    readonly decodedType: Asn1Type | null;
}

/** @internal */
export const unknownExtensionsKey = "unknownExtensions";
/** @internal */
export const unknownAlternativeKey = "unknownAlternative";

/** @internal */
export class Shape {
    readonly kind: ShapeKind;
    /** The type behind the references: for enum, flags, list, struct and choice. */
    readonly type: Asn1Type | null;
    /** For octetText: the universal type of the string. */
    readonly universal: number;

    constructor(kind: ShapeKind, type: Asn1Type | null = null, universal = 0) {
        this.kind = kind;
        this.type = type;
        this.universal = universal;
    }

    get members(): readonly Member[] {
        return membersOf(this.type!).members;
    }

    /** Components left out: more than one without a name in a type. */
    get skipped(): number {
        return membersOf(this.type!).skipped;
    }

    get item(): Shape {
        return shapeOf(this.type!.elementType);
    }

    get isExtensible(): boolean {
        return this.type!.isExtensible;
    }
}

/**
 * "ship-to" is "shipTo", "KDC-REQ" is "KDCREQ": the name without hyphens, each word after the first
 * with a capital letter.
 * @internal
 */
export function camel(name: string): string {
    return identifier(name, false);
}

/** "tbsCertificate" is "TbsCertificate", "id-shop" is "IdShop". @internal */
export function pascal(name: string): string {
    return identifier(name, true);
}

function identifier(name: string, upper: boolean): string {
    let text = "";
    for (const c of name) {
        if (/[A-Za-z0-9_]/.test(c)) {
            text += upper ? c.toUpperCase() : c;
            upper = false;
        } else {
            upper = true; // "-" and anything else start a new word
        }
    }
    if (text.length === 0) text = "unnamed";
    if (/[0-9]/.test(text[0]!)) text = "_" + text;
    return text;
}

/** A name not in the set, adding 2, 3... if needed; the result is added to the set. @internal */
export function unique(name: string, used: Set<string>): string {
    let candidate = name;
    for (let i = 2; used.has(candidate); i++) {
        candidate = name + i;
    }
    used.add(candidate);
    return candidate;
}

function isStringUniversal(number: number): boolean {
    switch (number as UniversalTypes) {
        case UniversalTypes.Utf8String:
        case UniversalTypes.NumericString:
        case UniversalTypes.PrintableString:
        case UniversalTypes.T61String:
        case UniversalTypes.VideotexString:
        case UniversalTypes.IA5String:
        case UniversalTypes.GraphicString:
        case UniversalTypes.VisibleString:
        case UniversalTypes.GeneralString:
        case UniversalTypes.UniversalString:
        case UniversalTypes.BmpString:
            return true;
        default:
            return false;
    }
}

const safeMinimum = BigInt(Number.MIN_SAFE_INTEGER);
const safeMaximum = BigInt(Number.MAX_SAFE_INTEGER);

/** True if every bit with a name can be given by its name. @internal */
function isFlags(t: Asn1Type): boolean {
    return t.namedNumbers.length > 0 && t.namedNumbers.every(n => n.number >= 0n && n.number <= 0x7fffffffn);
}

const shapes = new WeakMap<Asn1Type, Shape>();
const node = new Shape("node");

/**
 * The shape of the values at a position: a type, a component, an item of a SEQUENCE OF.
 * @internal
 */
export function shapeOf(position: Asn1Type | null): Shape {
    if (position === null) {
        return node;
    }
    let shape = shapes.get(position);
    if (shape === undefined) {
        shape = find(position);
        shapes.set(position, shape);
    }
    return shape;
}

function find(position: Asn1Type): Shape {
    let t: Asn1Type | null = position;
    let fitsNumber = false;
    let rangeSeen = false;
    let implicitString = 0;
    for (let guard = 0; ; guard++) {
        if (t === null || guard > 1000) {
            return node; // a type of a module that was not given
        }
        // An INTEGER is a number when a range says that it fits one: the first range found, from the position in.
        if (!rangeSeen && t.hasValueRange) {
            rangeSeen = true;
            fitsNumber = t.rangeMinimum !== null && t.rangeMaximum !== null &&
                t.rangeMinimum >= safeMinimum && t.rangeMaximum <= safeMaximum;
        }
        if (t.tag !== null && t.tag.tagClass === Classes.Universal && t.tagMode === Asn1TagMode.Implicit && isStringUniversal(t.tag.number)) {
            implicitString = t.tag.number;
        }
        if (t.kind !== Asn1TypeKind.Reference) {
            break;
        }
        t = t.target;
    }
    switch (t.kind) {
        case Asn1TypeKind.Boolean:
            return new Shape("boolean");
        case Asn1TypeKind.Integer:
            return new Shape(fitsNumber ? "number" : "bigint");
        case Asn1TypeKind.Null:
            return new Shape("null");
        case Asn1TypeKind.Real:
            return new Shape("real");
        case Asn1TypeKind.OctetString:
            return implicitString !== 0 ? new Shape("octetText", null, implicitString) : new Shape("bytes");
        case Asn1TypeKind.BitString:
            return isFlags(t) ? new Shape("flags", t) : new Shape("bits");
        case Asn1TypeKind.ObjectIdentifier:
        case Asn1TypeKind.RelativeOid:
            return new Shape("oid");
        case Asn1TypeKind.CharacterString:
            return new Shape("text");
        case Asn1TypeKind.Time:
            return t.universalType === UniversalTypes.UtcTime || t.universalType === UniversalTypes.GeneralizedTime
                ? new Shape("time")
                : new Shape("text"); // DATE, TIME-OF-DAY...: as written
        case Asn1TypeKind.Enumerated:
            return new Shape("enum", t);
        case Asn1TypeKind.Sequence:
        case Asn1TypeKind.Set:
            return new Shape("struct", t);
        case Asn1TypeKind.Choice:
            return new Shape("choice", t);
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf:
            return new Shape("list", t);
        default:
            return node; // ANY, open types, EXTERNAL, EMBEDDED PDV, CHARACTER STRING
    }
}

interface Members {
    members: Member[];
    skipped: number;
}

const allMembers = new WeakMap<Asn1Type, Members>();

function membersOf(t: Asn1Type): Members {
    let found = allMembers.get(t);
    if (found === undefined) {
        found = t.kind === Asn1TypeKind.Choice ? alternatives(t) : components(t);
        allMembers.set(t, found);
    }
    return found;
}

function components(t: Asn1Type): Members {
    const used = new Set<string>([unknownExtensionsKey]);
    const members: Member[] = [];
    let unnamedSeen = false;
    let skipped = 0;
    for (const c of t.components) {
        // 1988 syntax: a component without a name. One per type can be told apart (its name is ""):
        // it takes the name of its type.
        let baseName = c.name;
        if (c.name.length === 0) {
            if (unnamedSeen) {
                skipped++;
                continue;
            }
            unnamedSeen = true;
            const typeName = c.type.referenceName ?? "value";
            baseName = typeName[0]!.toLowerCase() + typeName.substring(1);
        }
        const key = unique(camel(baseName), used);
        const decoded = c.name.length > 0 ? decodedOf(c.type) : null;
        members.push({
            name: c.name,
            key,
            type: c.type,
            optional: c.isOptional || c.isExtensionAddition || c.defaultValue !== null,
            hasDefault: c.defaultValue !== null,
            decodedKey: decoded !== null ? unique(key + "Decoded", used) : null,
            decodedKind: decoded?.kind ?? null,
            decodedType: decoded?.type ?? null,
        });
    }
    return { members, skipped };
}

function alternatives(t: Asn1Type): Members {
    const used = new Set<string>([unknownAlternativeKey]);
    const members: Member[] = [];
    let skipped = 0;
    for (const c of t.components) {
        if (c.name.length === 0) {
            skipped++;
            continue;
        }
        members.push({
            name: c.name, key: unique(camel(c.name), used), type: c.type, optional: false, hasDefault: false,
            decodedKey: null, decodedKind: null, decodedType: null,
        });
    }
    return { members, skipped };
}

/** The open type of a position whose type is found in an object set: CLASS.&Type({Set}{@id}). */
function tableOf(type: Asn1Type | null): Asn1Type | null {
    for (let guard = 0; type !== null && guard < 1000; guard++) {
        if (type.kind === Asn1TypeKind.OpenType) {
            return type.objectSet !== null && type.atComponents !== null && type.atComponents.length > 0 && type.classField !== null
                ? type : null;
        }
        type = type.kind === Asn1TypeKind.Reference ? type.target : null;
    }
    return null;
}

function containedOf(type: Asn1Type | null): Asn1Type | null {
    for (let guard = 0; type !== null && guard < 1000; guard++) {
        if (type.contained !== null) return type.contained;
        type = type.kind === Asn1TypeKind.Reference ? type.target : null;
    }
    return null;
}

/**
 * A component whose value has a type found when decoding gets one more property, with the value
 * decoded: of that type when the schema says it (OCTET STRING (CONTAINING Type)), unknown when it
 * depends on the data (a type found in an object set).
 */
function decodedOf(position: Asn1Type): { kind: DecodedKind; type: Asn1Type | null } | null {
    const definition = position.resolve();
    const kind = definition?.kind;
    const contained = kind === Asn1TypeKind.OctetString || kind === Asn1TypeKind.BitString ? containedOf(position) : null;
    if (kind === Asn1TypeKind.OpenType && tableOf(position) !== null) {
        return { kind: "any", type: null };
    }
    if ((kind === Asn1TypeKind.SequenceOf || kind === Asn1TypeKind.SetOf) && tableOf(definition!.elementType) !== null) {
        return { kind: "list", type: null };
    }
    if (contained !== null && tableOf(contained) !== null) {
        return { kind: "any", type: null };
    }
    const inside = contained?.resolve()?.kind;
    if (contained !== null && inside !== undefined && inside !== Asn1TypeKind.OpenType && inside !== Asn1TypeKind.Any) {
        return { kind: "typed", type: contained };
    }
    return null;
}
