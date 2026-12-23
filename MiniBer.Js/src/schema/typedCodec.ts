/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { BitString } from "../bitString.js";
import { Asn1ParseError } from "../errors.js";
import { pushAll, shortened } from "../internal.js";
import { Node } from "../node.js";
import { Tag } from "../tag.js";
import { DecodeOptions, EncodingRules } from "../types.js";
import type { SchemaDecodeSettings } from "./codec.js";
import { Asn1Choice, Asn1Element, Asn1Fields } from "./element.js";
import { Asn1Type } from "./model.js";
import { Asn1Schema } from "./schema.js";
import { shapeOf, unknownAlternativeKey, unknownExtensionsKey } from "./shape.js";
import type { Member, Shape } from "./shape.js";

/**
 * Values of one ASN.1 type as plain JavaScript values: objects with a property for each component
 * of a SEQUENCE or SET, arrays, strings, numbers. The TypeScript types that generateTypeScript writes
 * for the modules describe these values, and each comes with its Asn1Codec.
 *
 * A SEQUENCE or SET is an object, its properties named after the components (ship-to is shipTo),
 * absent when the component is; a CHOICE an object with one property, the alternative; SEQUENCE OF
 * and SET OF an array; ENUMERATED the name of the item; a BIT STRING with named bits the names of the
 * bits set; an INTEGER a number when a range constraint says that it fits one, otherwise a bigint.
 */
export class Asn1Codec<T = unknown> {
    private readonly source: Asn1Schema | (() => Asn1Schema);
    private readonly typeName: string | Asn1Type;
    private found: Asn1Type | null = null;

    /**
     * @param schema The modules, or a function that gives them when they are first needed.
     * @param type The type, or its name ("Order", or "Module.Order").
     */
    constructor(schema: Asn1Schema | (() => Asn1Schema), type: string | Asn1Type) {
        if (!(schema instanceof Asn1Schema) && typeof schema !== "function") {
            throw new TypeError("The schema must be an Asn1Schema, or a function that gives one.");
        }
        if (typeof type !== "string" && !(type instanceof Asn1Type)) {
            throw new TypeError("The type must be an Asn1Type or the name of one.");
        }
        this.source = schema;
        this.typeName = type;
    }

    /** The modules. */
    get schema(): Asn1Schema {
        return typeof this.source === "function" ? this.source() : this.source;
    }

    /** The ASN.1 type. */
    get type(): Asn1Type {
        return this.found ??= typeof this.typeName === "string" ? this.schema.getType(this.typeName) : this.typeName;
    }

    /** Decodes BER, DER or CER data. */
    decode(data: Uint8Array, settings?: DecodeOptions | SchemaDecodeSettings): T {
        return this.fromElement(this.schema.decode(data, this.type, settings));
    }

    /** Encodes a value. */
    encode(value: T, rules: EncodingRules = EncodingRules.Der, checkConstraints = false): Uint8Array {
        return this.schema.encode(this.type, this.toValue(value), rules, checkConstraints);
    }

    /** The value as JSON, with the JSON Encoding Rules (X.697). */
    toJson(value: T, indented = false): string {
        return this.schema.toJson(this.type, this.toValue(value), indented);
    }

    /** Reads JSON written with the JSON Encoding Rules. */
    fromJson(json: string, options: DecodeOptions = DecodeOptions.None): T {
        return this.fromElement(this.schema.fromJson(json, this.type, options));
    }

    /** The value as XML, with the basic XML Encoding Rules (X.693). */
    toXml(value: T, indented = false): string {
        return this.schema.toXml(this.type, this.toValue(value), indented);
    }

    /** Reads XML written with the basic XML Encoding Rules. */
    fromXml(xml: string, options: DecodeOptions = DecodeOptions.None): T {
        return this.fromElement(this.schema.fromXml(xml, this.type, options));
    }

    /** The plain value of an element decoded as this type. */
    fromElement(element: Asn1Element): T {
        if (!(element instanceof Asn1Element)) {
            throw new TypeError("The element must be an Asn1Element.");
        }
        return toPlain(element, shapeOf(this.type)) as T;
    }

    /** A plain value in the form Asn1Schema.encode takes: its properties under the names of the components. */
    toValue(value: T): unknown {
        const type = this.type;
        return fromPlain(shapeOf(type), value, type.name ?? type.toString());
    }
}

function setOwn(target: Record<string, unknown>, key: string, value: unknown): void {
    // Not an assignment: "__proto__" must be a property like the others.
    Object.defineProperty(target, key, { value, writable: true, enumerable: true, configurable: true });
}

function toPlain(e: Asn1Element, shape: Shape): unknown {
    switch (shape.kind) {
        case "boolean":
            return e.boolean;
        case "number": {
            const value = e.integer;
            if (value < BigInt(Number.MIN_SAFE_INTEGER) || value > BigInt(Number.MAX_SAFE_INTEGER)) {
                throw new Asn1ParseError(`${e.name}: ${value} is out of the range of its type, and doesn't fit a number.`);
            }
            return Number(value);
        }
        case "bigint":
            return e.integer;
        case "real":
            return e.real;
        case "text":
            return e.text;
        case "oid":
            return e.objectIdentifier;
        case "bytes":
            return e.bytes;
        case "bits":
            return e.bits;
        case "time":
            return e.time;
        case "null":
            return null;
        case "octetText":
            return Node.create(Tag.universal(shape.universal), e.bytes).readString(shape.universal);
        case "enum":
            // The name of the item; the number of one of a later version, which only an extensible type lets through.
            return e.namedValue ?? e.integer;
        case "flags": {
            // The names of the bits set; a bit set that has no name, as its number.
            const bits = e.bits;
            const named = new Set(shape.type!.namedNumbers.map(n => Number(n.number)));
            const result: (string | number)[] = [...e.namedBits];
            for (let i = 0; i < bits.length; i++) {
                if (bits.get(i) && !named.has(i)) result.push(i);
            }
            return result;
        }
        case "list": {
            const item = shape.item;
            return e.items.map(x => toPlain(x, item));
        }
        case "struct": {
            const result: Record<string, unknown> = {};
            for (const m of shape.members) {
                const field = e.field(m.name);
                if (field === null) continue;
                // A DEFAULT the library can't give as a value (one of a NULL, or a value it can't read): left out.
                if (field.isDefault && field.value === null && field.node === null) continue;
                setOwn(result, m.key, toPlain(field, shapeOf(m.type)));
                if (m.decodedKey === null) continue;
                if (m.decodedKind === "list") {
                    setOwn(result, m.decodedKey, field.items.map(x => x.definedValue !== null ? plain(x.definedValue) : undefined));
                } else if (field.definedValue !== null) {
                    setOwn(result, m.decodedKey, m.decodedType !== null
                        ? toPlain(field.definedValue, shapeOf(m.decodedType))
                        : plain(field.definedValue));
                }
            }
            if (shape.isExtensible && e.unknownExtensions.length > 0) {
                setOwn(result, unknownExtensionsKey, [...e.unknownExtensions]);
            }
            return result;
        }
        case "choice": {
            const result: Record<string, unknown> = {};
            const m = shape.members.find(x => x.name === e.choice);
            if (m !== undefined && e.chosen !== null) {
                setOwn(result, m.key, toPlain(e.chosen, shapeOf(m.type)));
            } else if (e.chosen?.value instanceof Node) {
                setOwn(result, unknownAlternativeKey, e.chosen.value); // of a later version of the type
            } else {
                throw new Asn1ParseError(`${e.name}: no alternative chosen.`);
            }
            return result;
        }
        default:
            // ANY, open types, types of modules not given: as they are encoded.
            return e.value instanceof Node ? e.value : e.node;
    }
}

/** A value whose type was found when decoding. */
function plain(e: Asn1Element): unknown {
    return toPlain(e, shapeOf(e.type));
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
    if (typeof value !== "object" || value === null) return false;
    const prototype: unknown = Object.getPrototypeOf(value);
    return prototype === Object.prototype || prototype === null;
}

function fromPlain(shape: Shape, value: unknown, path: string): unknown {
    switch (shape.kind) {
        case "flags": {
            // Names alone are taken by the schema; with the numbers of bits without a name, the bits are made here.
            if (!Array.isArray(value) || !value.some(bit => typeof bit === "number")) return value;
            const type = shape.type!;
            const positions = value.map((bit: unknown) => {
                const position = typeof bit === "number" ? bit : Number(type.namedNumbers.find(n => n.name === bit)?.number ?? -1n);
                if (!Number.isInteger(position) || position < 0 || position > 0xffff) {
                    throw new RangeError(`${path}: ${String(bit)} is not a bit of ${type}.`);
                }
                return position;
            });
            const length = positions.reduce((most, position) => Math.max(most, position), -1) + 1;
            const data = new Uint8Array((length + 7) >> 3);
            for (const p of positions) data[p >> 3]! |= 0x80 >> (p % 8);
            return new BitString(data, data.length * 8 - length);
        }
        case "octetText":
            return typeof value === "string" ? Node.string(shape.universal, value).contents : value;
        case "list": {
            if (!Array.isArray(value)) return value;
            const item = shape.item;
            return value.map((x, i) => fromPlain(item, x, `${path}[${i}]`));
        }
        case "struct": {
            if (!isPlainObject(value)) return value; // a Map, a decoded element: as Asn1Schema.encode takes them
            const members = shape.members;
            const fields = new Asn1Fields();
            for (const [key, given] of Object.entries(value)) {
                if (given === undefined) continue;
                const m = members.find(x => x.key === key);
                if (m !== undefined) {
                    fields.set(m.name, fromPlain(shapeOf(m.type), given, `${path}.${m.key}`));
                } else if (key === unknownExtensionsKey && shape.isExtensible) {
                    if (!Array.isArray(given) || !given.every(x => x instanceof Node)) {
                        throw new TypeError(`${path}.${key}: expected an array of nodes.`);
                    }
                    pushAll(fields.unknownExtensions, given as Node[]);
                } else if (!members.some(x => x.decodedKey === key)) { // those are not used to encode
                    throw new RangeError(`${path}: ${key} is not a property of ${shape.type}.`);
                }
            }
            return fields;
        }
        case "choice": {
            if (!isPlainObject(value)) return value;
            const set = Object.entries(value).filter(pair => pair[1] !== undefined);
            if (set.length !== 1) {
                throw new RangeError(`${path}: expected an object with one property, the alternative chosen, found ${set.length}.`);
            }
            const [key, given] = set[0]!;
            const m: Member | undefined = shape.members.find(x => x.key === key);
            if (m !== undefined) {
                return new Asn1Choice(m.name, fromPlain(shapeOf(m.type), given, `${path}.${m.key}`));
            }
            if (key === unknownAlternativeKey && shape.isExtensible && given instanceof Node) {
                return given;
            }
            throw new RangeError(`${path}: ${shortened(key)} is not an alternative of ${shape.type}.`);
        }
        default:
            return value;
    }
}
