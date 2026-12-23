/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { BitString } from "../bitString.js";
import { decode as decodeNodes } from "../decoder.js";
import type { DecodeSettings } from "../decoder.js";
import { compareEncodings, compareTags, encode as encodeNodes } from "../encoder.js";
import { Asn1ParseError } from "../errors.js";
import { Asn1SchemaError } from "./errors.js";
import { INT32_MAX, DEFAULT_MAX_DEPTH, copyBytes, isLimitError, limitError, pushAll, sameBytes, shortened } from "../internal.js";
import { Node, integerContents } from "../node.js";
import { checkContents, rulesFromOptions } from "../strictRules.js";
import { readNodes } from "../tlvReader.js";
import { Tag } from "../tag.js";
import { Asn1Time } from "../time.js";
import { DecodeOptions, EncodingRules, UniversalTypes, enumName } from "../types.js";
import { Answer, Asn1Constraint, Context, parseConstraint, valueOf } from "./constraint.js";
import type { Contained } from "./constraint.js";
import { Asn1Choice, Asn1Element, Asn1Fields } from "./element.js";
import {
    Asn1AtReference, Asn1ClassField, Asn1Component, Asn1FieldKind, Asn1Module, Asn1TagMode, Asn1Type, Asn1TypeKind,
    Asn1Value, Asn1ValueKind, isStructuredDefault,
} from "./model.js";
import type { Asn1Schema } from "./schema.js";

// Decoding and encoding of values with the types of the schema.

/** Types for ANY DEFINED BY, by the value of the identifying component (dotted OBJECT IDENTIFIER, or INTEGER). */
export type DefinedByTable = ReadonlyMap<string, Asn1Type> | Readonly<Record<string, Asn1Type>>;

type Mutable<T> = { -readonly [K in keyof T]: T[K] };

function mutable(element: Asn1Element): Mutable<Asn1Element> {
    return element;
}

function rulesName(rules: EncodingRules): string {
    return enumName(EncodingRules, rules).toUpperCase();
}

function isOfKind(kind: Asn1TypeKind): boolean {
    return kind === Asn1TypeKind.SequenceOf || kind === Asn1TypeKind.SetOf;
}

// ---------------------------------------------------------------
// Constraints.
// ---------------------------------------------------------------

/** The constraint of a type, parsed the first time it is needed. */
function constraintOf(schema: Asn1Schema, type: Asn1Type): Asn1Constraint {
    if (type.constraintCache !== null) {
        return type.constraintCache as Asn1Constraint;
    }
    // A name in the constraint is a named number of the type (INTEGER { low(0) } (low..5)) or an item
    // of the ENUMERATED, before being a value of the module.
    const named = type.resolve()?.namedNumbers ?? [];
    const parsed = parseConstraint(type.constraint ?? "", type.module,
        (name, module) => named.find(n => n.name === name)?.number ?? constantOf(schema, name, module));
    type.constraintCache = parsed;
    return parsed;
}

/** The value a name stands for in a constraint: an INTEGER, or an OBJECT IDENTIFIER (dotted). */
function constantOf(schema: Asn1Schema, name: string, module: Asn1Module): bigint | string | null {
    let found = module.values.get(name) ?? null;
    if (found === null) {
        const from = module.imports.get(name);
        found = from !== undefined ? schema.tryGetValue(`${from}.${name}`) : null;
    }
    if (found === null) {
        return null;
    }
    return found.value.number ?? found.value.objectIdentifier;
}

function newConstraintContext(schema: Asn1Schema): Context {
    return new Context(
        (name, module) => findTypeFrom(schema, name, module),
        (type, value, context) => testConstraintsOf(schema, type, value, context));
}

function findTypeFrom(schema: Asn1Schema, name: string, module: Asn1Module): Asn1Type | null {
    if (!name.includes(".")) {
        const local = module.types.get(name);
        if (local !== undefined) {
            return local;
        }
        const from = module.imports.get(name);
        if (from !== undefined) {
            name = `${from}.${name}`;
        }
    }
    return schema.tryGetType(name);
}

/** A contained subtype: the constraints of the type and of the types it refers to. */
function testConstraintsOf(schema: Asn1Schema, type: Asn1Type, value: unknown, context: Context): Answer {
    if (context.depth > 50) {
        return Answer.Unknown; // types that contain each other
    }
    // The same type can be included many times over, by the types that include it: the answer for a
    // value is found once in a test. One that is being found is not known yet.
    const known = context.known(type, value);
    if (known !== undefined) {
        return known;
    }
    context.remember(type, value, Answer.Unknown);
    context.depth++;
    let result = Answer.Yes;
    let t: Asn1Type | null = type;
    for (let guard = 0; t !== null && guard < 1000; guard++) {
        if (t.constraint !== null) {
            const answer = constraintOf(schema, t).test(value, false, context);
            if (answer === Answer.No) {
                result = answer;
                break;
            }
            if (answer === Answer.Unknown) result = answer;
        }
        t = t.kind === Asn1TypeKind.Reference ? t.target : null;
    }
    context.depth--;
    context.remember(type, value, result);
    return result;
}

/**
 * A constraint that includes the type it is written for, as in D ::= INTEGER (D), says nothing
 * about its values: an error when the modules are read. The type can be named in the constraint by
 * another name too (D ::= INTEGER (E) with E ::= D). Two types that include each other, each in
 * its own constraint, are not an error: their constraints are not decided.
 * @internal
 */
export function checkContainedSubtypes(schema: Asn1Schema, types: Iterable<Asn1Type>): void {
    for (const type of types) {
        const included: Contained[] = [];
        constraintOf(schema, type).addContained?.(included);
        for (const contained of included) {
            // Through the references, to the type the name stands for.
            let named = findTypeFrom(schema, contained.typeName, contained.module);
            for (let guard = 0; named !== null && guard < 1000; guard++) {
                if (named === type) {
                    throw new Asn1SchemaError(
                        `The constraint ${shortened(type.constraint!)} includes the type it is written for.`,
                        type.module.name, type.line, type.column);
                }
                named = named.kind === Asn1TypeKind.Reference ? named.target : null;
            }
        }
    }
}

// ---------------------------------------------------------------
// Table and contents constraints (X.682 10 and 11).
// ---------------------------------------------------------------

/**
 * The open type of a position whose type is found in an object set, by the value of another
 * component: CLASS.&Type({ObjectSet}{@component}). Null if the position is not one.
 */
function tableOf(type: Asn1Type | null): Asn1Type | null {
    for (let guard = 0; type !== null && guard < 1000; guard++) {
        if (type.kind === Asn1TypeKind.OpenType) {
            return type.objectSet !== null && type.atComponents !== null && type.atComponents.length > 0 && type.classField !== null
                ? type
                : null;
        }
        type = type.kind === Asn1TypeKind.Reference ? type.target : null;
    }
    return null;
}

/** The type of the contents constraint of a position, written there or at a reference behind it. */
function containedOf(type: Asn1Type | null): Asn1Type | null {
    for (let guard = 0; type !== null && guard < 1000; guard++) {
        if (type.contained !== null) {
            return type.contained;
        }
        type = type.kind === Asn1TypeKind.Reference ? type.target : null;
    }
    return null;
}

/** An identifying component: its value (or the element that holds it) and its type. */
interface Identified {
    key: unknown;
    type: Asn1Type | null;
}

const notIdentified: Identified = { key: null, type: null };

/**
 * The type the object set gives for the values of the identifying components.
 * @param open From tableOf.
 * @param identify For an identifying component: its value (an OBJECT IDENTIFIER or an INTEGER, or
 * the element that holds it) and its type, or nothing.
 * @returns The type, or null; unknown is true if the set has no object for the values, and is not
 * extensible.
 * @internal
 */
export function typeFromTable(open: Asn1Type, identify: (reference: Asn1AtReference) => Identified): { type: Asn1Type | null; unknown: boolean } {
    const set = open.objectSet!;
    const conditions: { field: Asn1ClassField; key: unknown }[] = [];
    for (const reference of open.atComponents!) {
        const identified = identify(reference);
        let key = identified.key;
        if (key instanceof Asn1Element) key = key.value;
        if (key === null || key === undefined) {
            return { type: null, unknown: false };
        }
        // The field the identifying component is of (EXTENSION.&id); for one component alone,
        // otherwise the UNIQUE field of the class.
        let keyField: Asn1ClassField | null = null;
        let identifying = identified.type;
        for (let guard = 0; identifying !== null && keyField === null && guard < 1000; guard++) {
            keyField = identifying.classField;
            identifying = identifying.kind === Asn1TypeKind.Reference ? identifying.target : null;
        }
        if (keyField === null || keyField.kind !== Asn1FieldKind.FixedTypeValue || set.class.getField(keyField.name) !== keyField) {
            keyField = open.atComponents!.length === 1 ? set.class.fields.find(f => f.isUnique) ?? null : null;
        }
        if (keyField === null) {
            return { type: null, unknown: false };
        }
        conditions.push({ field: keyField, key });
    }
    const found = set.objects.find(item => conditions.every(condition => {
        const value = item.get(condition.field.name)?.value ?? null;
        const key = condition.key;
        if (typeof key === "string") {
            return value !== null && value.objectIdentifier === key;
        }
        if (typeof key === "bigint") {
            return value !== null && value.number === key;
        }
        return typeof key === "number" && Number.isInteger(key) && value !== null && value.number === BigInt(key);
    }));
    if (found === undefined) {
        return { type: null, unknown: !set.isExtensible };
    }
    // The type the object gives for the field; for a value of that type (CLASS.&value), the same.
    const field = open.classField!;
    const typeField = field.kind === Asn1FieldKind.Type ? field.name : field.typeField;
    return { type: typeField !== null ? found.get(typeField)?.type ?? null : null, unknown: false };
}

/** A SEQUENCE or SET being built, with the values given for its components. @internal */
export interface BuildFrame {
    type: Asn1Type;
    values: Map<string, unknown>;
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
    if (typeof value !== "object" || value === null) {
        return false;
    }
    const prototype: unknown = Object.getPrototypeOf(value);
    return prototype === Object.prototype || prototype === null;
}

/** The name and value pairs of a Map or of a plain object; null for anything else. */
function pairsOf(value: unknown): [string, unknown][] | null {
    if (value instanceof Map) {
        return [...(value as Map<string, unknown>)];
    }
    return isPlainObject(value) ? Object.entries(value) : null;
}

/**
 * An identifying component among values given as objects (to encode): the SEQUENCE or SET types
 * being built, the innermost last, each with its values.
 * @internal
 */
export function identifyIn(frames: BuildFrame[], reference: Asn1AtReference): Identified {
    // "@.a" is of the innermost type, one more dot one level out; "@a" is searched from the innermost out.
    const first = reference.levels >= 1 ? frames.length - reference.levels : frames.length - 1;
    const last = reference.levels >= 1 ? first : 0;
    for (let i = first; i >= last && i >= 0; i--) {
        const frame = frames[i]!;
        const component = frame.type.components.find(c => c.name === reference.path[0]);
        if (component === undefined || !frame.values.has(reference.path[0]!)) {
            continue;
        }
        let value = frame.values.get(reference.path[0]!);
        let type = component.type;
        for (let k = 1; k < reference.path.length && value !== null && value !== undefined; k++) {
            const name = reference.path[k]!;
            const inner = type.resolve()?.components.find(c => c.name === name);
            if (value instanceof Asn1Element) {
                value = value.field(name);
            } else {
                value = pairsOf(value)?.find(p => p[0] === name)?.[1] ?? null;
            }
            if (inner === undefined) {
                value = null;
                break;
            }
            type = inner.type;
        }
        if (value !== null && value !== undefined) {
            return { key: value, type };
        }
    }
    return notIdentified;
}

/**
 * The type of a contents constraint that needs nothing else to be known: OCTET STRING (CONTAINING
 * Type), with a type that is not open.
 * @internal
 */
export function plainContained(position: Asn1Type): Asn1Type | null {
    const contained = containedOf(position);
    if (contained === null || tableOf(contained) !== null) {
        return null;
    }
    const kind = contained.resolve()?.kind;
    return kind === undefined || kind === Asn1TypeKind.OpenType || kind === Asn1TypeKind.Any ? null : contained;
}

/** How a component holds the values whose type an object set gives. @internal */
export enum TableShape {
    /** The component is the open type. */
    Value,
    /** An OCTET STRING, with the value encoded in it. */
    Contents,
    /** A SEQUENCE OF or SET OF the open type. */
    Items,
}

/**
 * The open type that says, with another component, the type of the values of a component; null if
 * the component is not one of these.
 * @internal
 */
export function tableOfComponent(type: Asn1Type): { open: Asn1Type | null; shape: TableShape } {
    const definition = type.resolve();
    switch (definition?.kind) {
        case Asn1TypeKind.OctetString:
            return { open: tableOf(containedOf(type)), shape: TableShape.Contents };
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf:
            return { open: tableOf(definition.elementType), shape: TableShape.Items };
        default:
            return { open: definition?.kind === Asn1TypeKind.OpenType ? tableOf(type) : null, shape: TableShape.Value };
    }
}

// ---------------------------------------------------------------
// Shared helpers.
// ---------------------------------------------------------------

function tagKey(tag: Tag): number {
    return tag.number * 256 + tag.tagClass;
}

/** Tags a value of the type can start with; null means any tag (ANY, open types, unresolved). */
function firstTags(type: Asn1Type | null, depth: number): Set<number> | null {
    // Through the references, to the type that has a tag or says what it is.
    for (let guard = 0; type !== null && type.tag === null && type.kind === Asn1TypeKind.Reference; guard++) {
        if (guard > 1000) return null;
        type = type.target;
    }
    if (type === null || depth > 200) return null;
    if (type.tag !== null) return new Set([tagKey(type.tag)]);
    switch (type.kind) {
        case Asn1TypeKind.Choice: {
            const all = new Set<number>();
            for (const c of type.components) {
                // Found once for each type: an alternative can be the type of many others.
                const tags = cachedFirstTags(c.type, depth + 1);
                if (tags === null) return null;
                for (const tag of tags) all.add(tag);
            }
            return all;
        }
        case Asn1TypeKind.Any:
        case Asn1TypeKind.OpenType:
            return null;
        default:
            return type.universalType !== null ? new Set([tagKey(Tag.universal(type.universalType))]) : null;
    }
}

const anyTag = Symbol("any tag");

/** firstTags, computed once per type: decoding asks it for every component of every value. */
function cachedFirstTags(type: Asn1Type, depth = 0): Set<number> | null {
    let cached = type.firstTagsCache;
    if (cached === null) {
        cached = firstTags(type, depth) ?? anyTag;
        type.firstTagsCache = cached;
    }
    return cached === anyTag ? null : cached as Set<number>;
}

function canStart(type: Asn1Type, node: Node): boolean {
    const tags = cachedFirstTags(type);
    return tags === null || tags.has(tagKey(node.tag));
}

type DefaultValue = boolean | bigint | string | Uint8Array | BitString | null;

/**
 * The node of the DEFAULT of a component whose type is one of isStructuredDefault (null if the value
 * can't be read as one of its type).
 */
function defaultNodeOf(c: Asn1Component): Node | null {
    if (c.defaultNode === undefined) {
        c.defaultNode = null;
        try {
            const input = c.defaultValue === null ? notAValue : defaultInput(c.type, c.defaultValue, 0);
            if (input !== notAValue) {
                c.defaultNode = new SchemaEncoder().build(c.type, input, c.name);
            }
        } catch (error) {
            // Not a value of the type: the component has no value when it is absent.
            if (!(error instanceof RangeError || error instanceof TypeError)) throw error;
        }
    }
    return c.defaultNode;
}

function sameEncoding(a: Node, b: Node): boolean {
    return sameBytes(encodeNodes(a, EncodingRules.Der), encodeNodes(b, EncodingRules.Der));
}

/**
 * The DEFAULT of a UTCTime or GeneralizedTime component, as the time it is: the same time can be
 * written in more than one way. Null for the other types, and for a text that is not a time.
 */
function defaultTimeOf(c: Asn1Component): Asn1Time | null {
    const definition = c.type.resolve();
    if (definition?.kind !== Asn1TypeKind.Time || c.defaultValue?.kind !== Asn1ValueKind.String) {
        return null;
    }
    return timeOf(definition, c.defaultValue.text);
}

function timeOf(definition: Asn1Type, text: string): Asn1Time | null {
    if (definition.universalType !== UniversalTypes.UtcTime && definition.universalType !== UniversalTypes.GeneralizedTime) {
        return null;
    }
    try {
        const node = Node.create(Tag.universal(definition.universalType), Node.string(UniversalTypes.VisibleString, text).contents!);
        return definition.universalType === UniversalTypes.UtcTime ? node.readUtcTime() : node.readGeneralizedTime();
    } catch (ex) {
        if (!(ex instanceof RangeError || ex instanceof TypeError || ex instanceof Asn1ParseError)) throw ex;
        return null;
    }
}

/**
 * X.690 11.5: true if a value is the DEFAULT of its component, whatever the type: the two are
 * written in the same way, or are the same time.
 * @param node The value, with its tags.
 * @param time The value, if it is a time.
 */
function isTheDefault(c: Asn1Component, node: Node, time: Asn1Time | null): boolean {
    const sameAs = defaultNodeOf(c);
    if (sameAs !== null && sameEncoding(sameAs, node)) {
        return true;
    }
    const written = time !== null ? defaultTimeOf(c) : null;
    return written !== null && time!.unixTicks === written.unixTicks;
}

/** The time a value given for a UTCTime or GeneralizedTime is, to compare with the DEFAULT. */
function timeGiven(definition: Asn1Type | null, value: unknown): Asn1Time | null {
    if (definition?.kind !== Asn1TypeKind.Time) {
        return null;
    }
    if (value instanceof Asn1Element) value = value.value;
    if (value instanceof Asn1Time) return value;
    if (value instanceof Date) {
        try {
            return Asn1Time.fromDate(value);
        } catch (ex) {
            if (!(ex instanceof RangeError || ex instanceof TypeError)) throw ex;
            return null;
        }
    }
    return typeof value === "string" ? timeOf(definition, value) : null;
}

const notAValue = Symbol("not a value");

// Values inside values, and references to values, are not followed further than this.
const maxDefaultDepth = 32;

/** A value written in a module, as the value the encoder takes for the type (notAValue if it is not one). */
function defaultInput(position: Asn1Type, value: Asn1Value, depth: number): unknown {
    const t = position.resolve();
    if (t === null || depth > maxDefaultDepth) return notAValue;

    const isName = value.kind === Asn1ValueKind.Identifier;
    if (isName && (t.kind === Asn1TypeKind.Integer || t.kind === Asn1TypeKind.Enumerated) &&
        t.namedNumbers.some(n => n.name === value.text)) {
        return value.text;
    }
    if (isName && value.referenced !== null) {
        return defaultInput(position, value.referenced.value, depth + 1);
    }
    switch (t.kind) {
        case Asn1TypeKind.Real:
            return realInput(value);
        case Asn1TypeKind.Null:
            return value.kind === Asn1ValueKind.Null ? null : notAValue;
        case Asn1TypeKind.Sequence:
        case Asn1TypeKind.Set: {
            // { name value, name value }
            if (value.kind !== Asn1ValueKind.Braces || value.elements.length % 2 !== 0) return notAValue;
            const fields = new Map<string, unknown>();
            for (let i = 0; i < value.elements.length; i += 2) {
                const name = value.elements[i]!;
                const c = name.kind === Asn1ValueKind.Identifier ? t.components.find(x => x.name === name.text) : undefined;
                const field = c === undefined || fields.has(c.name) ? notAValue : defaultInput(c.type, value.elements[i + 1]!, depth + 1);
                if (c === undefined || field === notAValue) return notAValue;
                fields.set(c.name, field);
            }
            return fields;
        }
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf: {
            if (value.kind !== Asn1ValueKind.Braces || t.elementType === null) return notAValue;
            const items: unknown[] = [];
            for (const item of value.elements) {
                const one = defaultInput(t.elementType, item, depth + 1);
                if (one === notAValue) return notAValue;
                items.push(one);
            }
            return items;
        }
        case Asn1TypeKind.Choice: {
            const alternative = value.kind === Asn1ValueKind.Choice ? t.components.find(x => x.name === value.text) : undefined;
            const chosen = alternative === undefined ? notAValue : defaultInput(alternative.type, value.elements[0]!, depth + 1);
            return alternative === undefined || chosen === notAValue ? notAValue : new Asn1Choice(alternative.name, chosen);
        }
        default: {
            if (t.kind === Asn1TypeKind.Time && value.kind === Asn1ValueKind.String) {
                return value.text; // as written
            }
            if (t.kind === Asn1TypeKind.RelativeOid && value.objectIdentifier !== null) {
                return value.objectIdentifier;
            }
            if (t.kind === Asn1TypeKind.OctetString && value.kind === Asn1ValueKind.BinaryString && value.text.length % 8 === 0) {
                const octets = new Uint8Array(value.text.length / 8);
                for (let i = 0; i < octets.length; i++) octets[i] = Number.parseInt(value.text.substring(i * 8, i * 8 + 8), 2);
                return octets;
            }
            if ((t.kind === Asn1TypeKind.ObjectIdentifier || t.kind === Asn1TypeKind.RelativeOid) && value.objectIdentifier === null) {
                // Inside another value: the numbers alone.
                return value.kind === Asn1ValueKind.Braces && value.elements.length >= (t.kind === Asn1TypeKind.RelativeOid ? 1 : 2) &&
                    value.elements.every(e => e.number !== null)
                    ? value.elements.map(e => e.number!.toString()).join(".")
                    : notAValue;
            }
            const simple = defaultValueOf(t, value).value;
            return simple === null ? notAValue : simple;
        }
    }
}

/**
 * X.680 21.6: a REAL as a number, as PLUS-INFINITY, MINUS-INFINITY or NOT-A-NUMBER, or as
 * { mantissa m, base b, exponent e } with base 2 or 10.
 */
function realInput(value: Asn1Value): unknown {
    switch (value.kind) {
        case Asn1ValueKind.Integer:
            return value.number === null ? notAValue : Number(value.number);
        case Asn1ValueKind.Real:
            return Number(value.text);
        case Asn1ValueKind.Special:
            return value.text === "PLUS-INFINITY" ? Infinity : value.text === "MINUS-INFINITY" ? -Infinity : notAValue;
        case Asn1ValueKind.Identifier:
            return value.text === "NOT-A-NUMBER" ? Number.NaN : notAValue;
        case Asn1ValueKind.Braces: {
            if (value.elements.length !== 6) return notAValue;
            const part = (index: number, name: string) => {
                const word = value.elements[index]!;
                return word.kind === Asn1ValueKind.Identifier && word.text === name ? value.elements[index + 1]!.number : null;
            };
            const mantissa = part(0, "mantissa");
            const numberBase = part(2, "base");
            const exponent = part(4, "exponent");
            if (mantissa === null || numberBase === null || exponent === null || exponent > 100000n || exponent < -100000n) {
                return notAValue;
            }
            return numberBase === 10n ? Number(`${mantissa}E${exponent}`)
                : numberBase === 2n ? Number(mantissa) * Math.pow(2, Number(exponent))
                : notAValue;
        }
        default:
            return notAValue;
    }
}

/** The value of a DEFAULT, as the decoder would give it (null if it can't be represented). */
function defaultValueOf(type: Asn1Type | null, value: Asn1Value): { value: DefaultValue; named: string | null } {
    const plain = (result: DefaultValue) => ({ value: result, named: null });
    switch (type?.kind) {
        case Asn1TypeKind.Boolean:
            return plain(value.kind === Asn1ValueKind.Boolean ? value.text === "TRUE" : null);
        case Asn1TypeKind.Integer:
        case Asn1TypeKind.Enumerated: {
            const n = value.number;
            return n !== null ? { value: n, named: type.namedNumbers.find(x => x.number === n)?.name ?? null } : plain(null);
        }
        case Asn1TypeKind.ObjectIdentifier:
            return plain(value.objectIdentifier);
        case Asn1TypeKind.BitString: {
            if (value.kind === Asn1ValueKind.HexString) {
                return plain(new BitString(hexBytes(value.text), value.text.length % 2 * 4));
            }
            if (value.kind === Asn1ValueKind.Braces) {
                // { read, write }: the bits with those names (X.680 22.13), up to the last one.
                const positions: number[] = [];
                for (const item of value.elements) {
                    const bit = item.kind === Asn1ValueKind.Identifier ? type.namedNumbers.find(x => x.name === item.text) : undefined;
                    if (bit === undefined || bit.number < 0n || bit.number > maxDefaultBit) return plain(null);
                    positions.push(Number(bit.number));
                }
                const last = positions.reduce((most, position) => Math.max(most, position), -Infinity);
                const named = new Uint8Array(positions.length === 0 ? 0 : (last >> 3) + 1);
                for (const position of positions) {
                    named[position >> 3]! |= 0x80 >> (position % 8);
                }
                return plain(new BitString(named, positions.length === 0 ? 0 : 7 - last % 8));
            }
            if (value.kind !== Asn1ValueKind.BinaryString) {
                return plain(null);
            }
            const bits = value.text;
            const bytes = new Uint8Array((bits.length + 7) >> 3);
            for (let i = 0; i < bits.length; i++) {
                if (bits[i] === "1") bytes[i >> 3]! |= 0x80 >> (i % 8);
            }
            return plain(new BitString(bytes, (8 - bits.length % 8) % 8));
        }
        case Asn1TypeKind.OctetString: {
            if (value.kind !== Asn1ValueKind.HexString) {
                return plain(null);
            }
            return plain(hexBytes(value.text));
        }
        case Asn1TypeKind.CharacterString:
            return plain(value.kind === Asn1ValueKind.String ? value.text : null);
        default:
            return plain(null);
    }
}

// A named bit of a DEFAULT written by names is not looked for further than this.
const maxDefaultBit = 65535n;

/** The bytes of 'hex digits'H: an odd digit at the end is the high half of a byte. */
function hexBytes(digits: string): Uint8Array {
    const hex = digits.length % 2 === 0 ? digits : digits + "0";
    const bytes = new Uint8Array(hex.length / 2);
    for (let i = 0; i < bytes.length; i++) {
        bytes[i] = Number.parseInt(hex.substring(i * 2, i * 2 + 2), 16);
    }
    return bytes;
}

/** The names of the bits that are set, among those the type names. */
function namedBitsOf(type: Asn1Type, bits: BitString): string[] {
    return type.namedNumbers
        .filter(x => x.number >= 0n && x.number < BigInt(bits.length) && bits.get(Number(x.number)))
        .map(x => x.name);
}

function withoutZerosAtEnd(bits: string): string {
    let end = bits.length;
    while (end > 0 && bits[end - 1] === "0") end--;
    return bits.substring(0, end);
}

/**
 * @param namedBits The type is a BIT STRING with named bits: trailing zero bits don't change its
 * value (X.680 22.7). Without named bits, they do.
 */
function sameValue(a: unknown, b: unknown, namedBits: boolean): boolean {
    if (typeof a === "boolean" || typeof a === "bigint" || typeof a === "string") {
        return a === b;
    }
    if (a instanceof Uint8Array) {
        return b instanceof Uint8Array && sameBytes(a, b);
    }
    if (a instanceof BitString) {
        return b instanceof BitString && (namedBits
            ? withoutZerosAtEnd(a.toString()) === withoutZerosAtEnd(b.toString())
            : a.toString() === b.toString());
    }
    return false;
}

function hasNamedBits(type: Asn1Type): boolean {
    return (type.resolve()?.namedNumbers.length ?? 0) > 0;
}

function hasSizeConstraint(type: Asn1Type | null): boolean {
    for (let guard = 0; type !== null && guard < 1000; guard++) {
        if (type.constraint?.includes("SIZE") === true) return true;
        type = type.kind === Asn1TypeKind.Reference ? type.target : null;
    }
    return false;
}

// ---------------------------------------------------------------
// Decoder.
// ---------------------------------------------------------------

/** Contents constraints inside contents constraints: the levels the data can ask for. */
export const maxContainedDepth = 16;

// What a node without nodes inside is read as: never changed.
const noNodes: readonly Node[] = [];

function childrenOf(n: Node): readonly Node[] {
    return n.nodes?.toArray() ?? noNodes;
}

function decodeError(path: string, message: string, at: Node): Asn1ParseError {
    return new Asn1ParseError(`${path}: ${message} (offset ${at.offset}).`);
}

function guardRead(path: string, action: () => void): void {
    try {
        action();
    } catch (ex) {
        if (!(ex instanceof Asn1ParseError)) throw ex;
        throw new Asn1ParseError(`${path}: ${ex.message}`, { cause: ex });
    }
}

/** A SEQUENCE or SET being decoded, with the components decoded so far. */
interface DecodeFrame {
    type: Asn1Type;
    fields: Asn1Element[];
}

/** @internal */
export class SchemaDecoder {
    private containedDepth = 0;

    // The limits of the call, and the nodes read so far: they hold for the nodes read from the
    // contents of a string as well.
    /** @internal */ _maxDepth = DEFAULT_MAX_DEPTH;
    /** @internal */ _maxNodes = INT32_MAX;
    /** @internal */ readonly _counter = { count: 0 };

    // The nesting level of the node given to decode: 1 for the outermost.
    private depth = 1;

    // The SEQUENCE and SET values being decoded, the innermost last, each with the components decoded so far.
    private readonly frames: DecodeFrame[] = [];

    constructor(
        private readonly schema: Asn1Schema,
        private readonly strict: EncodingRules | null,
        private readonly definedBy: DefinedByTable | null,
        private readonly checkConstraints: boolean,
        // The components whose DEFAULT value is being read, the innermost last.
        private readonly readingDefaults: readonly Asn1Component[] = []) {
    }

    decode(position: Asn1Type, node: Node, name: string, path: string): Asn1Element {
        const element = this.decodeValue(position, node, name, path);
        const contained = element.kind === Asn1TypeKind.OctetString || element.kind === Asn1TypeKind.BitString
            ? containedOf(position)
            : null;
        if (contained !== null) {
            if (tableOf(contained) !== null) {
                element._containedType = contained; // found with another component: see resolveTables
            } else if (plainContained(position) !== null) {
                this.decodeContained(element, contained, path);
            }
        }
        return element;
    }

    /**
     * OCTET STRING (CONTAINING Type), BIT STRING (CONTAINING Type): the value encoded in the string.
     * Contents that are not a value of the type are an error only when the constraints are checked;
     * otherwise the string is left as it is.
     */
    private decodeContained(element: Asn1Element, type: Asn1Type, path: string): void {
        const value = element.value;
        const contents = value instanceof Uint8Array ? value
            : value instanceof BitString && value.unusedBits === 0 ? value.bytes
            : null;
        if (contents === null || element.node === null) {
            return;
        }
        if (this.containedDepth >= maxContainedDepth) {
            if (this.checkConstraints) {
                throw decodeError(path, `contents constraints nested more than ${maxContainedDepth} levels`, element.node);
            }
            return;
        }
        this.containedDepth++;
        try {
            const options = this.strict === EncodingRules.Der ? DecodeOptions.RequireDer
                : this.strict === EncodingRules.Cer ? DecodeOptions.RequireCer
                : DecodeOptions.None;
            // The nodes in the contents are one level inside the string, and count with the others.
            const nodes = readNodes(contents, 0, contents.length, 0, options, this._maxDepth, this._maxNodes,
                element._depth + 1, this._counter);
            if (nodes.length !== 1) {
                throw decodeError(path, `the contents must be one value of ${type}, found ${nodes.length}`, element.node);
            }
            this.depth = element._depth + 1;
            mutable(element).definedValue = this.decode(type, nodes.get(0)!, element.name, path);
        } catch (ex) {
            if (!(ex instanceof Asn1ParseError)) throw ex;
            if (isLimitError(ex)) {
                // Beyond the limits of the call: an error of the data in every mode.
                throw ex.message.startsWith(path) ? ex : limitError(new Asn1ParseError(`${path}: ${ex.message}`, { cause: ex }));
            }
            if (!this.checkConstraints) {
                mutable(element).definedValue = null;
            } else if (ex.message.startsWith(path)) {
                throw ex;
            } else {
                throw decodeError(path, `the contents are not a value of ${type}: ${withoutDotsAtEnd(ex.message)}`, element.node);
            }
        } finally {
            this.containedDepth--;
        }
    }

    /**
     * Table constraints: the values whose type the object set gives, for the value of another
     * component of the same SEQUENCE or SET.
     */
    private resolveTables(fields: Asn1Element[], path: string): void {
        for (const field of fields) {
            if (field.definedValue !== null || field.node === null) {
                continue;
            }
            if (field.kind === Asn1TypeKind.OpenType) {
                const open = tableOf(field.type);
                const type = open !== null ? this.fromTable(open, field, path) : null;
                if (type !== null) {
                    this.decodeOpen(field, type, `${path}.${field.name}`);
                }
            } else if (field._containedType !== null) {
                const type = this.fromTable(tableOf(field._containedType)!, field, path);
                if (type !== null) {
                    this.decodeContained(field, type, `${path}.${field.name}`);
                }
            } else if (isOfKind(field.kind)) {
                const element = tableOf(field.definition!.elementType);
                const itemType = element !== null ? this.fromTable(element, field, path) : null;
                if (itemType !== null) {
                    // values SET OF ATTRIBUTE.&Type({Set}{@type})
                    for (let i = 0; i < field.items.length; i++) {
                        this.decodeOpen(field.items[i]!, itemType, `${path}.${field.name}[${i}]`);
                    }
                }
            }
        }
    }

    private fromTable(open: Asn1Type, field: Asn1Element, path: string): Asn1Type | null {
        const found = typeFromTable(open, reference => this.identify(reference));
        if (found.unknown && this.checkConstraints) {
            const set = open.objectSet!;
            throw decodeError(`${path}.${field.name}`,
                `the value of ${open.atComponents!.join(", ")} is not of an object of the set ${set.name ?? set.toString()}`,
                field.node!);
        }
        return found.type;
    }

    /**
     * An identifying component among the values decoded so far: of the innermost SEQUENCE or SET
     * ("@.a"), of one further out ("@..a"), or the nearest that has it ("@a").
     */
    private identify(reference: Asn1AtReference): Identified {
        const frames = this.frames;
        const first = reference.levels >= 1 ? frames.length - reference.levels : frames.length - 1;
        const last = reference.levels >= 1 ? first : 0;
        for (let i = first; i >= last && i >= 0; i--) {
            let element = frames[i]!.fields.find(f => f.name === reference.path[0]) ?? null;
            for (let k = 1; k < reference.path.length && element !== null; k++) {
                element = element.field(reference.path[k]!);
            }
            if (element !== null) {
                return { key: element, type: element.type };
            }
        }
        return notIdentified;
    }

    /**
     * An open type, with the type found for it. A value that is not of the type is an error only when
     * the constraints are checked; otherwise it stays a node.
     */
    private decodeOpen(element: Asn1Element, type: Asn1Type, path: string): void {
        const value = element.value;
        if (!(value instanceof Node) || element.definedValue !== null) {
            return;
        }
        try {
            this.depth = element._depth;
            mutable(element).definedValue = this.decode(type, value, element.name, path);
        } catch (ex) {
            if (!(ex instanceof Asn1ParseError) || this.checkConstraints || isLimitError(ex)) throw ex;
            mutable(element).definedValue = null;
        }
    }

    private decodeValue(position: Asn1Type, node: Node, name: string, path: string): Asn1Element {
        // Tags of the position and of the references behind it, outermost first.
        let t: Asn1Type | null = position;
        let n = node;
        let level = this.depth; // of n: one more at every explicit tag
        let matched = false; // the outermost tag of the next level was replaced by an implicit tag
        let ranges: Asn1Type[] | null = null; // value ranges written at the position or at a reference behind it
        let constrained: Asn1Type[] | null = null; // the same, for DecodeOptions.CheckConstraints
        for (let guard = 0; ; guard++) {
            if (guard > 1000) throw decodeError(path, "references loop", node);
            if (t !== null && t.hasValueRange && this.strict !== null) {
                (ranges ??= []).push(t);
            }
            if (this.checkConstraints && t !== null && t.constraint !== null) {
                (constrained ??= []).push(t);
            }
            if (t === null) {
                // Import from a module that was not given.
                const unresolved = new Asn1Element(name, position, null, node);
                mutable(unresolved).value = n;
                return unresolved;
            }
            const tag = t.tag;
            if (tag !== null) {
                if (!matched && !n.tag.equals(tag)) {
                    throw decodeError(path, `expected ${tag}, found ${n.tag}`, n);
                }
                if (t.tagMode === Asn1TagMode.Explicit) {
                    if (!n.isConstructed || n.nodes?.length !== 1) {
                        throw decodeError(path, `the explicit tag ${tag} must hold exactly one value`, n);
                    }
                    n = n.nodes.get(0)!;
                    level++;
                    matched = false;
                } else {
                    matched = true;
                }
            }
            if (t.kind !== Asn1TypeKind.Reference) break;
            t = t.target;
        }
        const definition = t;
        const element = new Asn1Element(name, position, definition, node);
        element._depth = level;
        if (definition.kind === Asn1TypeKind.Choice) {
            this.decodeChoice(element, definition, n, path);
            this.checkAgainstConstraints(constrained, element, path, n);
            return element;
        }
        if (definition.kind === Asn1TypeKind.Any || definition.kind === Asn1TypeKind.OpenType) {
            mutable(element).value = n;
            return element;
        }
        const universal = definition.universalType;
        if (!matched && universal !== null && !n.tag.equals(Tag.universal(universal))) {
            throw decodeError(path, `expected ${Tag.universal(universal)} (${definition}), found ${n.tag}`, n);
        }
        const constructedKind = definition.kind === Asn1TypeKind.Sequence || definition.kind === Asn1TypeKind.Set ||
            isOfKind(definition.kind);
        const strict = this.strict;
        if (matched && strict !== null && universal !== null && !constructedKind) {
            // The decoder couldn't check an implicitly tagged value: check it as its base type.
            const base = n.implicit(Tag.universal(universal));
            guardRead(path, () => checkContents(base, strict, new Uint8Array(0), 0));
        }
        if (constructedKind && !n.isConstructed) {
            // X.690 8.9.1, 8.10.1, 8.11.1, 8.12.1: always constructed, in every encoding rule.
            throw decodeError(path, `${definition} must use the constructed form`, n);
        }
        switch (definition.kind) {
            case Asn1TypeKind.Sequence:
                this.decodeSequence(element, definition, n, path);
                break;
            case Asn1TypeKind.Set:
                this.decodeSet(element, definition, n, path);
                break;
            case Asn1TypeKind.SequenceOf:
            case Asn1TypeKind.SetOf:
                this.decodeOf(element, definition, n, path);
                break;
            default: {
                const value = n;
                guardRead(path, () => readPrimitive(element, definition, value));
                checkEnumerated(definition, element, path, n);
                this.checkValueRanges(ranges, definition, element, path, n);
                this.checkNamedBits(position, definition, element, path, n);
                break;
            }
        }
        this.checkAgainstConstraints(constrained, element, path, n);
        return element;
    }

    /**
     * Strict decoding: an INTEGER must be within its value range constraints (X.680 51.4). Like the
     * character sets, not a rule of DER or CER alone, but checked when strictly valid data is asked for.
     */
    private checkValueRanges(ranges: Asn1Type[] | null, t: Asn1Type, element: Asn1Element, path: string, n: Node): void {
        const value = element.value;
        if (ranges === null || this.strict === null || t.kind !== Asn1TypeKind.Integer || typeof value !== "bigint") {
            return;
        }
        for (const range of ranges) {
            if (range.rangeMinimum !== null && value < range.rangeMinimum || range.rangeMaximum !== null && value > range.rangeMaximum) {
                throw decodeError(path,
                    `Not valid ${rulesName(this.strict)}: the INTEGER is out of the range ${range.constraint} (X.680 51.4)`, n);
            }
        }
    }

    /**
     * DecodeOptions.CheckConstraints: the value against the constraints written at the position and
     * at the references behind it (X.680 49 to 51). Only a definite "no" rejects it.
     */
    private checkAgainstConstraints(constrained: Asn1Type[] | null, element: Asn1Element, path: string, n: Node): void {
        if (constrained === null) {
            return;
        }
        const value = valueOf(element);
        for (const type of constrained) {
            const context = newConstraintContext(this.schema);
            if (constraintOf(this.schema, type).test(value, false, context) === Answer.No) {
                const what = context.reason ?? (element.kind === Asn1TypeKind.Integer ? "the INTEGER" : "the value");
                throw decodeError(path, `${what} is not allowed by the constraint ${type.constraint}`, n);
            }
        }
    }

    /**
     * X.690 11.2.2: in DER and CER a BIT STRING with named bits has no trailing zero bits. Not
     * checked with a SIZE constraint, whose lower bound can require them.
     */
    private checkNamedBits(position: Asn1Type, t: Asn1Type, element: Asn1Element, path: string, n: Node): void {
        const bits = element.value;
        if (this.strict !== null && t.kind === Asn1TypeKind.BitString && t.namedNumbers.length > 0 &&
            bits instanceof BitString && bits.length > 0 && !bits.get(bits.length - 1) && !hasSizeConstraint(position)) {
            throw decodeError(path,
                `Not valid ${rulesName(this.strict)}: a BIT STRING with named bits must not end with zero bits (11.2.2)`, n);
        }
    }

    private decodeChoice(element: Asn1Element, t: Asn1Type, n: Node, path: string): void {
        for (const c of t.components) {
            if (canStart(c.type, n)) {
                mutable(element).choice = c.name;
                this.depth = element._depth; // the alternative is the same node
                mutable(element).chosen = this.decode(c.type, n, c.name, `${path}.${c.name}`);
                return;
            }
        }
        if (t.isExtensible) {
            // An alternative added in a later version.
            const unknown = new Asn1Element("?", t, null, n);
            mutable(unknown).value = n;
            mutable(element).chosen = unknown;
            return;
        }
        throw decodeError(path, `${n.tag} is not an alternative of ${t}`, n);
    }

    private decodeSequence(element: Asn1Element, t: Asn1Type, n: Node, path: string): void {
        const fields: Asn1Element[] = [];
        this.frames.push({ type: t, fields });
        try {
            this.decodeSequenceFields(element, t, n, path, fields);
        } finally {
            this.frames.pop();
        }
    }

    private decodeSequenceFields(element: Asn1Element, t: Asn1Type, n: Node, path: string, fields: Asn1Element[]): void {
        const children = childrenOf(n);
        const unknown: Node[] = [];
        let i = 0;
        const components = t.components;
        for (let k = 0; k < components.length; k++) {
            const c = components[k]!;
            // Elements of later versions (extensible types) before a known component are skipped.
            while (t.isExtensible && i < children.length && !canStart(c.type, children[i]!) &&
                !components.slice(k).some(later => canStart(later.type, children[i]!))) {
                unknown.push(children[i++]!);
            }
            if (i < children.length && canStart(c.type, children[i]!)) {
                this.depth = element._depth + 1;
                const field = this.decode(c.type, children[i]!, c.name, `${path}.${c.name}`);
                this.checkNotDefault(c, field, path, children[i]!);
                fields.push(field);
                i++;
            } else if (c.canBeAbsent) {
                if (c.defaultValue !== null) fields.push(defaultElement(c, this.schema, this.readingDefaults));
            } else {
                throw decodeError(path, i < children.length
                    ? `component ${c.name} (${c.type}) expected, found ${children[i]!.tag}`
                    : `component ${c.name} (${c.type}) is missing`, i < children.length ? children[i]! : n);
            }
        }
        for (; i < children.length; i++) {
            if (!t.isExtensible) {
                throw decodeError(path, `unexpected ${children[i]!.tag} after the last component`, children[i]!);
            }
            unknown.push(children[i]!);
        }
        mutable(element).fields = fields;
        mutable(element).unknownExtensions = unknown;
        this.resolveDefinedBy(fields, path);
        this.resolveTables(fields, path);
    }

    private decodeSet(element: Asn1Element, t: Asn1Type, n: Node, path: string): void {
        const decoded: Asn1Element[] = [];
        this.frames.push({ type: t, fields: decoded });
        try {
            this.decodeSetFields(element, t, n, path, decoded);
        } finally {
            this.frames.pop();
        }
    }

    private decodeSetFields(element: Asn1Element, t: Asn1Type, n: Node, path: string, decoded: Asn1Element[]): void {
        const children = childrenOf(n);
        const found = new Map<Asn1Component, Asn1Element>();
        const unknown: Node[] = [];
        for (const child of children) {
            const c = t.components.find(x => !found.has(x) && canStart(x.type, child));
            if (c === undefined) {
                if (!t.isExtensible) throw decodeError(path, `${child.tag} is not a component of ${t}`, child);
                unknown.push(child);
                continue;
            }
            this.depth = element._depth + 1;
            const field = this.decode(c.type, child, c.name, `${path}.${c.name}`);
            this.checkNotDefault(c, field, path, child);
            found.set(c, field);
            decoded.push(field);
        }
        // X.690 10.3: DER and CER put SET components in tag order.
        if (this.strict !== null) {
            for (let i = 1; i < children.length; i++) {
                if (compareTags(children[i - 1]!.tag, children[i]!.tag) > 0) {
                    throw decodeError(path, `Not valid ${rulesName(this.strict)}: SET components must be in tag order (10.3)`,
                        children[i]!);
                }
            }
        }
        const fields: Asn1Element[] = [];
        for (const c of t.components) {
            const field = found.get(c);
            if (field !== undefined) fields.push(field);
            else if (c.defaultValue !== null) fields.push(defaultElement(c, this.schema, this.readingDefaults));
            else if (!c.canBeAbsent) throw decodeError(path, `component ${c.name} (${c.type}) is missing`, n);
        }
        decoded.length = 0;
        pushAll(decoded, fields); // with the DEFAULT values, in the order of the definition
        mutable(element).fields = fields;
        mutable(element).unknownExtensions = unknown;
        this.resolveDefinedBy(fields, path);
        this.resolveTables(fields, path);
    }

    private decodeOf(element: Asn1Element, t: Asn1Type, n: Node, path: string): void {
        const children = childrenOf(n);
        const itemName = t.elementName ?? t.elementType?.name ?? t.elementType?.referenceName ?? "item";
        const items: Asn1Element[] = [];
        for (let i = 0; i < children.length; i++) {
            this.depth = element._depth + 1;
            items.push(this.decode(t.elementType!, children[i]!, itemName, `${path}[${i}]`));
        }
        // X.690 11.6: DER and CER put SET OF components in the order of their encodings.
        if (t.kind === Asn1TypeKind.SetOf && this.strict !== null) {
            for (let i = 1; i < children.length; i++) {
                if (compareEncodings(encodeNodes(children[i - 1]!, EncodingRules.Ber), encodeNodes(children[i]!, EncodingRules.Ber)) > 0) {
                    throw decodeError(`${path}[${i}]`,
                        `Not valid ${rulesName(this.strict)}: SET OF components must be in the order of their encodings (11.6)`,
                        children[i]!);
                }
            }
        }
        mutable(element).items = items;
    }

    /** X.690 11.5: in DER and CER a component equal to its DEFAULT value is not encoded. */
    private checkNotDefault(c: Asn1Component, field: Asn1Element, path: string, node: Node): void {
        if (this.strict === null || c.defaultValue === null) return;
        const definition = c.type.resolve();
        if (sameValue(defaultValueOf(definition, c.defaultValue).value, field.value, hasNamedBits(c.type)) ||
            isTheDefault(c, node, field.value instanceof Asn1Time ? field.value : null)) {
            throw decodeError(`${path}.${c.name}`,
                `Not valid ${rulesName(this.strict)}: a value equal to the DEFAULT must not be encoded (11.5)`, node);
        }
    }

    /** ANY DEFINED BY: decodes the value with the type registered for the identifying component. */
    private resolveDefinedBy(fields: Asn1Element[], path: string): void {
        const table = this.definedBy;
        if (table === null) return;
        for (const field of fields) {
            const by = field.definition?.definedBy ?? null;
            const value = field.value;
            if (field.kind !== Asn1TypeKind.Any && field.kind !== Asn1TypeKind.OpenType || by === null || !(value instanceof Node)) {
                continue;
            }
            const identifying = fields.find(f => f.name === by)?.value;
            const key = typeof identifying === "string" ? identifying
                : typeof identifying === "bigint" ? identifying.toString()
                : null;
            if (key === null) {
                continue;
            }
            const type = table instanceof Map
                ? (table as ReadonlyMap<string, Asn1Type>).get(key)
                : Object.hasOwn(table, key) ? (table as Record<string, Asn1Type>)[key] : undefined;
            if (type !== undefined) {
                this.depth = field._depth;
                mutable(field).definedValue = this.decode(type, value, field.name, `${path}.${field.name}`);
            }
        }
    }
}

function withoutDotsAtEnd(text: string): string {
    let end = text.length;
    while (end > 0 && text[end - 1] === ".") end--;
    return text.substring(0, end);
}

function readPrimitive(target: Asn1Element, t: Asn1Type, n: Node): void {
    const element = mutable(target);
    switch (t.kind) {
        case Asn1TypeKind.Boolean:
            element.value = n.readBoolean();
            break;
        case Asn1TypeKind.Integer:
        case Asn1TypeKind.Enumerated: {
            const number = n.readInteger();
            element.value = number;
            element.namedValue = t.namedNumbers.find(x => x.number === number)?.name ?? null;
            break;
        }
        case Asn1TypeKind.Null:
            n.readNull();
            break;
        case Asn1TypeKind.BitString: {
            const bits = n.readBitString();
            element.value = bits;
            element.namedBits = namedBitsOf(t, bits);
            break;
        }
        case Asn1TypeKind.OctetString:
            element.value = n.readOctetString();
            break;
        case Asn1TypeKind.ObjectIdentifier:
            element.value = n.readObjectIdentifier();
            break;
        case Asn1TypeKind.RelativeOid:
            element.value = n.readRelativeObjectIdentifier();
            break;
        case Asn1TypeKind.CharacterString:
            element.value = n.readString(t.universalType!);
            break;
        case Asn1TypeKind.Time:
            if (t.universalType === UniversalTypes.UtcTime) {
                element._timeText = n.readString(UniversalTypes.UtcTime);
                element.value = n.readUtcTime();
            } else if (t.universalType === UniversalTypes.GeneralizedTime) {
                element._timeText = n.readString(UniversalTypes.GeneralizedTime);
                element.value = n.readGeneralizedTime();
            } else {
                element.value = n.readString(UniversalTypes.VisibleString); // DATE, TIME-OF-DAY...: as text
            }
            break;
        default:
            element.value = n; // REAL, EXTERNAL, EMBEDDED PDV, CHARACTER STRING: as a node
            break;
    }
}

/**
 * X.680 20: the values of an ENUMERATED are its enumeration items; others can only come from a later
 * version of an extensible type. Like an unknown CHOICE alternative, an unknown item of a type that
 * is not extensible is an error in every mode.
 */
function checkEnumerated(t: Asn1Type, element: Asn1Element, path: string, n: Node): void {
    if (t.kind === Asn1TypeKind.Enumerated && !t.isExtensible && t.namedNumbers.length > 0 && element.namedValue === null) {
        throw decodeError(path, `the value is not an item of ${t}`, n);
    }
}

/**
 * Reads the DEFAULT of a component as decoding does the first time it is needed, when the modules
 * are read: a value that holds its own component stops with its error now.
 * @internal
 */
export function readDefault(c: Asn1Component, schema: Asn1Schema): void {
    try {
        defaultElement(c, schema, []);
    } catch (error) {
        // Anything else is what decoding gives when the value is needed, as before.
        if (error instanceof Asn1SchemaError) throw error;
    }
}

/**
 * The element of an absent component with a DEFAULT. reading are the components whose DEFAULT is
 * being read: a value that is absent in its own DEFAULT would be read without end.
 */
function defaultElement(c: Asn1Component, schema: Asn1Schema, reading: readonly Asn1Component[]): Asn1Element {
    const definition = c.type.resolve();
    if (isStructuredDefault(definition) && reading.includes(c)) {
        const which = c.name.length === 0 ? "a component without a name" : `component ${c.name}`;
        throw new Asn1SchemaError(
            `The DEFAULT of ${which} holds the component itself: the value has no end.`, c.type.module.name, c.line, c.column);
    }
    const node = isStructuredDefault(definition) ? defaultNodeOf(c) : null;
    if (node !== null) {
        try {
            // The value is read from its node, as one in the data is: so it has all of an element.
            const read = new SchemaDecoder(schema, null, null, false, [...reading, c]).decode(c.type, node, c.name, c.name);
            mutable(read).isDefault = true;
            return read;
        } catch (error) {
            // Not a value the decoder reads: the element has no value, as before.
            if (!(error instanceof Asn1ParseError)) throw error;
        }
    }
    const made = new Asn1Element(c.name, c.type, definition, null);
    const element = mutable(made);
    element.isDefault = true;
    const found = defaultValueOf(definition, c.defaultValue!);
    element.value = found.value;
    element.namedValue = found.named;
    if (definition !== null && found.value instanceof BitString) {
        element.namedBits = namedBitsOf(definition, found.value);
    }
    return made;
}

// ---------------------------------------------------------------
// Encoder.
// ---------------------------------------------------------------

function describe(value: unknown): string {
    if (value === null) return "null";
    if (typeof value !== "object") return typeof value;
    const name = (value as { constructor?: { name?: unknown } }).constructor?.name;
    return typeof name === "string" && name.length > 0 ? name : "object";
}

function expected(path: string, what: string, value: unknown): TypeError {
    return new TypeError(`${path}: expected ${what}, found ${describe(value)}.`);
}

function isArgumentError(ex: unknown): ex is Error {
    return ex instanceof RangeError || ex instanceof TypeError;
}

function guardBuild(path: string, build: () => Node): Node {
    try {
        return build();
    } catch (ex) {
        if (!isArgumentError(ex)) throw ex;
        throw new RangeError(`${path}: ${ex.message}`, { cause: ex });
    }
}

function rawNode(value: unknown, path: string, why: string): Node {
    if (value instanceof Node) {
        return value;
    }
    if (value instanceof Uint8Array) {
        const nodes = decodeNodes(value);
        if (nodes.length !== 1) {
            throw new RangeError(`${path}: the bytes must hold exactly one encoded value.`);
        }
        return nodes.get(0)!;
    }
    if (value instanceof Asn1Element && value.value instanceof Node) {
        return value.value;
    }
    throw new TypeError(`${path}: ${why}: give a Node or its encoded bytes, found ${describe(value)}.`);
}

function toInteger(t: Asn1Type, value: unknown, path: string): bigint {
    if (typeof value === "bigint") {
        return value;
    }
    if (typeof value === "number" && Number.isSafeInteger(value)) {
        return BigInt(value);
    }
    if (typeof value === "string") {
        const named = t.namedNumbers.find(n => n.name === value);
        if (named === undefined) {
            throw new RangeError(`${path}: ${shortened(value)} is not a named number of ${t}.`);
        }
        return named.number;
    }
    throw expected(path, "an integer or a named number", value);
}

function toBitString(t: Asn1Type, value: unknown, path: string): BitString {
    if (value instanceof BitString) {
        return value;
    }
    if (value instanceof Uint8Array) {
        return new BitString(value, 0);
    }
    if (Array.isArray(value) && value.every(name => typeof name === "string")) {
        // Named bits: the bits set, without trailing zero bits (X.690 11.2.2).
        const positions = (value as string[]).map(name => {
            const named = t.namedNumbers.find(n => n.name === name);
            if (named === undefined || named.number < 0n || named.number > 0x7fffffffn) {
                throw new RangeError(`${path}: ${shortened(String(name))} is not a named bit of ${t}.`);
            }
            return Number(named.number);
        });
        if (positions.length === 0) return new BitString(new Uint8Array(0), 0);
        const length = positions.reduce((most, position) => Math.max(most, position), -1) + 1;
        const data = new Uint8Array((length + 7) >> 3);
        for (const p of positions) data[p >> 3]! |= 0x80 >> (p % 8);
        return new BitString(data, data.length * 8 - length);
    }
    throw expected(path, "BitString, Uint8Array or names of bits", value);
}

/**
 * X.690 11.2.2: a BIT STRING with named bits is written without trailing zero bits, whatever form
 * the value was given in (DER and CER require it, BER allows it). Kept with a SIZE constraint, whose
 * lower bound can require them (the decoder doesn't check those either).
 */
function withoutTrailingZeroBits(t: Asn1Type, position: Asn1Type, bits: BitString): BitString {
    if (t.namedNumbers.length === 0 || hasSizeConstraint(position)) return bits;
    let length = bits.length;
    while (length > 0 && !bits.get(length - 1)) length--;
    if (length === bits.length) return bits;
    const data = copyBytes(bits.bytes, 0, (length + 7) >> 3);
    const unused = data.length * 8 - length;
    if (data.length > 0) data[data.length - 1]! &= (0xff << unused) & 0xff;
    return new BitString(data, unused);
}

/**
 * The component a key stands for: its ASN.1 name, or, for keys that come from members of an object
 * (where a hyphen can't be written without quotes), the name without hyphens, underscores and case:
 * ship_to, shipTo and ShipTo are ship-to. Null if none, or more than one, matches.
 */
function componentName(t: Asn1Type, key: string): string | null {
    for (const c of t.components) {
        if (c.name === key) return c.name;
    }
    const fold = (name: string) => name.split("-").join("").split("_").join("").toUpperCase();
    const wanted = fold(key);
    let found: string | null = null;
    for (const c of t.components) {
        if (c.name.length > 0 && fold(c.name) === wanted) {
            if (found !== null) return null;
            found = c.name;
        }
    }
    return found;
}

function isEncoded(value: unknown): boolean {
    return value === null || value === undefined || value instanceof Node || value instanceof Uint8Array ||
        value instanceof Asn1Element;
}

function isList(value: unknown): value is Iterable<unknown> {
    return typeof value === "object" && value !== null && !(value instanceof Uint8Array) && !(value instanceof Map) &&
        Symbol.iterator in value;
}

/** The value of an element in the form body() takes. */
function fromElement(e: Asn1Element): unknown {
    switch (e.kind) {
        case Asn1TypeKind.Sequence:
        case Asn1TypeKind.Set:
            return Asn1Fields._from(e);
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf:
            return e.items;
        case Asn1TypeKind.Choice:
            return e.choice !== null ? new Asn1Choice(e.choice, e.chosen) : e.chosen?.value ?? null;
        default:
            return e.value;
    }
}

/** A value in the form defaultValueOf gives, to compare with the DEFAULT. */
function normalize(type: Asn1Type | null, value: unknown): unknown {
    if (value instanceof Asn1Element) value = value.value;
    try {
        switch (type?.kind) {
            case Asn1TypeKind.Integer:
            case Asn1TypeKind.Enumerated:
                return toInteger(type, value, "");
            case Asn1TypeKind.BitString:
                return toBitString(type, value, "");
            default:
                return value;
        }
    } catch (ex) {
        if (!isArgumentError(ex)) throw ex;
        return value;
    }
}

/** @internal */
export class SchemaEncoder {
    // Contents constraints inside contents constraints, the levels being built.
    private containedLevels = 0;

    // The SEQUENCE and SET values being built, the innermost last: an identifying component can be of an outer one.
    private readonly building: BuildFrame[] = [];

    build(position: Asn1Type, value: unknown, path: string): Node {
        // Tags of the position and of the references behind it, outermost first.
        const layers: Asn1Type[] = [];
        let t: Asn1Type | null = position;
        for (let guard = 0; t !== null; guard++) {
            if (guard > 1000) throw new RangeError(`${path}: references loop.`);
            layers.push(t);
            if (t.kind !== Asn1TypeKind.Reference) break;
            t = t.target;
        }
        let body = t === null
            ? rawNode(value, path, "its type can't be resolved")
            : this.body(t, position, value, path);
        // Innermost tag first: an outer IMPLICIT tag replaces an inner one.
        for (let i = layers.length - 1; i >= 0; i--) {
            const layer = layers[i]!;
            if (layer.tag !== null) {
                body = layer.tagMode === Asn1TagMode.Explicit ? Node.create(layer.tag, body) : body.implicit(layer.tag);
            }
        }
        return body;
    }

    private body(t: Asn1Type, position: Asn1Type, value: unknown, path: string): Node {
        if (value instanceof Asn1Element) {
            value = fromElement(value);
        }
        return this.bodyOf(t, position, value, path);
    }

    private bodyOf(t: Asn1Type, position: Asn1Type, value: unknown, path: string): Node {
        if (value === undefined) {
            value = null;
        }
        switch (t.kind) {
            case Asn1TypeKind.Boolean:
                if (typeof value !== "boolean") throw expected(path, "boolean", value);
                return Node.boolean(value);
            case Asn1TypeKind.Integer:
                return Node.integer(toInteger(t, value, path));
            case Asn1TypeKind.Enumerated:
                return Node.create(Tag.enumerated, integerContents(toInteger(t, value, path)));
            case Asn1TypeKind.Null:
                return Node.null();
            case Asn1TypeKind.BitString:
                return Node.bitString(withoutTrailingZeroBits(t, position, toBitString(t, value, path)));
            case Asn1TypeKind.OctetString: {
                if (value instanceof Uint8Array) {
                    return Node.octetString(value);
                }
                const contained = value !== null && this.containedLevels < maxContainedDepth ? containedOf(position) : null;
                if (contained !== null && tableOf(contained) === null) {
                    // OCTET STRING (CONTAINING Type), given the value: its DER encoding. A type can
                    // be the contents of itself: after the levels decoding reads, the octets must
                    // be given.
                    this.containedLevels++;
                    try {
                        return Node.octetString(encodeNodes(this.build(contained, value, path), EncodingRules.Der));
                    } finally {
                        this.containedLevels--;
                    }
                }
                throw expected(path, "Uint8Array", value);
            }
            case Asn1TypeKind.ObjectIdentifier: {
                if (typeof value !== "string") throw expected(path, "string (dotted OBJECT IDENTIFIER)", value);
                const oid = value;
                return guardBuild(path, () => Node.objectIdentifier(oid));
            }
            case Asn1TypeKind.RelativeOid: {
                if (typeof value !== "string") throw expected(path, "string (dotted RELATIVE-OID)", value);
                const oid = value;
                return guardBuild(path, () => Node.relativeObjectIdentifier(oid));
            }
            case Asn1TypeKind.CharacterString: {
                if (typeof value !== "string") throw expected(path, "string", value);
                const text = value;
                return guardBuild(path, () => Node.string(t.universalType!, text));
            }
            case Asn1TypeKind.Time: {
                const time = value;
                if ((time instanceof Asn1Time || time instanceof Date) && t.universalType === UniversalTypes.UtcTime) {
                    return guardBuild(path, () => Node.utcTime(time));
                }
                if ((time instanceof Asn1Time || time instanceof Date) && t.universalType === UniversalTypes.GeneralizedTime) {
                    return guardBuild(path, () => Node.generalizedTime(time));
                }
                if (typeof time === "string") {
                    // As written: UTCTime/GeneralizedTime text, or DATE, TIME-OF-DAY... values.
                    return guardBuild(path, () => Node.create(Tag.universal(t.universalType!),
                        Node.string(UniversalTypes.VisibleString, time).contents!));
                }
                throw expected(path, "Asn1Time or Date", value);
            }
            case Asn1TypeKind.Sequence:
            case Asn1TypeKind.Set:
                return this.constructed(t, value, path);
            case Asn1TypeKind.SequenceOf:
            case Asn1TypeKind.SetOf: {
                if (!isList(value) || value instanceof Node) {
                    throw expected(path, "an array of values", value);
                }
                const nodes: Node[] = [];
                let i = 0;
                for (const item of value) {
                    nodes.push(this.build(t.elementType!, item, `${path}[${i++}]`));
                }
                return t.kind === Asn1TypeKind.SetOf ? Node.setOf(nodes) : Node.sequence(nodes);
            }
            case Asn1TypeKind.Choice: {
                let alternative: string;
                let chosen: unknown;
                const pairs = value instanceof Asn1Choice ? null : pairsOf(value);
                if (value instanceof Asn1Choice) {
                    alternative = value.alternative;
                    chosen = value.value;
                } else if (pairs !== null && pairs.length === 1) {
                    // An object (or a Map) with one entry: the alternative and its value.
                    alternative = pairs[0]![0];
                    chosen = pairs[0]![1];
                } else if (value instanceof Node && t.isExtensible) {
                    return value; // unknown alternative kept from decoding
                } else {
                    throw expected(path, "Asn1Choice", value);
                }
                const name = componentName(t, alternative) ?? alternative;
                const c = t.components.find(x => x.name === name);
                if (c === undefined) {
                    throw new RangeError(`${path}: ${shortened(alternative)} is not an alternative of ${t}.`);
                }
                return this.build(c.type, chosen, `${path}.${c.name}`);
            }
            default:
                // A number for a REAL; a Node or its encoding are still accepted.
                if (t.kind === Asn1TypeKind.Real && (typeof value === "number" || typeof value === "bigint")) {
                    return Node.real(Number(value));
                }
                // ANY, open types, REAL, EXTERNAL...: an already built node, or its encoding.
                return rawNode(value, path, `${t} has no typed representation`);
        }
    }

    private constructed(t: Asn1Type, value: unknown, path: string): Node {
        const pairs = pairsOf(value);
        if (pairs === null) {
            throw expected(path, "an object or a Map of field names and values", value);
        }
        const values = new Map<string, unknown>();
        for (const [key, given] of pairs) {
            const name = componentName(t, key);
            if (name === null) {
                throw new RangeError(`${path}: ${shortened(key)} is not a component of ${t}.`);
            }
            values.set(name, given);
        }
        const nodes: Node[] = [];
        this.building.push({ type: t, values });
        try {
            this.buildComponents(t, values, nodes, path);
        } finally {
            this.building.pop();
        }
        if (value instanceof Asn1Fields) {
            pushAll(nodes, value.unknownExtensions);
        }
        return t.kind === Asn1TypeKind.Set ? Node.set(nodes) : Node.sequence(nodes);
    }

    private buildComponents(t: Asn1Type, values: Map<string, unknown>, nodes: Node[], path: string): void {
        for (const c of t.components) {
            const v = values.get(c.name);
            const definition = c.type.resolve();
            if (!values.has(c.name) || (v === null || v === undefined) && c.canBeAbsent && definition?.kind !== Asn1TypeKind.Null) {
                if (!c.canBeAbsent) throw new RangeError(`${path}: component ${c.name} is missing.`);
                continue;
            }
            // X.690 11.5: a value equal to the DEFAULT is not encoded.
            if (c.defaultValue !== null &&
                sameValue(defaultValueOf(definition, c.defaultValue).value, normalize(definition, v), hasNamedBits(c.type))) {
                continue;
            }
            const built = this.build(c.type, this.withTable(c, v, `${path}.${c.name}`), `${path}.${c.name}`);
            if (c.defaultValue !== null && isTheDefault(c, built, timeGiven(definition, v))) {
                continue;
            }
            nodes.push(built);
        }
    }

    /**
     * A value whose type the object set gives, for the value of another component: built with that
     * type. Values already encoded (a Node, bytes, a decoded element) are left as they are.
     */
    private withTable(c: Asn1Component, value: unknown, path: string): unknown {
        if (isEncoded(value)) {
            return value;
        }
        const definition = c.type.resolve();
        const found = (open: Asn1Type | null) =>
            open !== null ? typeFromTable(open, reference => identifyIn(this.building, reference)).type : null;
        switch (definition?.kind) {
            case Asn1TypeKind.OpenType: {
                const type = found(tableOf(c.type));
                return type !== null ? this.build(type, value, path) : value;
            }
            case Asn1TypeKind.OctetString: {
                const contained = found(tableOf(containedOf(c.type)));
                return contained !== null ? encodeNodes(this.build(contained, value, path), EncodingRules.Der) : value;
            }
            case Asn1TypeKind.SequenceOf:
            case Asn1TypeKind.SetOf: {
                if (!isList(value)) {
                    return value;
                }
                const itemType = found(tableOf(definition.elementType));
                if (itemType === null) {
                    return value;
                }
                const built: unknown[] = [];
                for (const item of value) {
                    built.push(isEncoded(item) ? item : this.build(itemType, item, `${path}[${built.length}]`));
                }
                return built;
            }
            default:
                return value;
        }
    }
}

// ---------------------------------------------------------------
// What Asn1Schema offers.
// ---------------------------------------------------------------

/** How to decode with a schema: the settings of decode, plus the types for ANY DEFINED BY. */
export interface SchemaDecodeSettings extends DecodeSettings {
    /**
     * Types for ANY DEFINED BY: the key is the value of the identifying component (dotted OBJECT
     * IDENTIFIER, or INTEGER); see Asn1Element.definedValue.
     */
    definedBy?: DefinedByTable;
}

function settingsOf(settings: DecodeOptions | SchemaDecodeSettings | null | undefined): SchemaDecodeSettings {
    return typeof settings === "number" ? { options: settings } : settings ?? {};
}

/** @internal */
export function typeOf(schema: Asn1Schema, type: string | Asn1Type): Asn1Type {
    if (typeof type === "string") {
        return schema.getType(type);
    }
    if (!(type instanceof Asn1Type)) {
        throw new TypeError("The type must be an Asn1Type or the name of one.");
    }
    return type;
}

/** @internal */
export function decodeData(schema: Asn1Schema, data: Uint8Array | null | undefined, type: string | Asn1Type,
    settings: DecodeOptions | SchemaDecodeSettings | undefined): Asn1Element {
    const resolved = typeOf(schema, type);
    const all = settingsOf(settings);
    // The schema reads the nodes it needs at once: reading them later would only move the errors.
    const options = (all.options ?? DecodeOptions.None) & ~DecodeOptions.Lazy;
    const maxDepth = all.maxDepth ?? DEFAULT_MAX_DEPTH;
    const maxNodes = all.maxNodes ?? INT32_MAX;
    const counter = { count: 0 };
    const nodes = readNodes(data, 0, data?.length ?? 0, 0, options, maxDepth, maxNodes, 1, counter);
    if (nodes.length !== 1) {
        throw new Asn1ParseError(nodes.length === 0
            ? "No value in the data."
            : `The data holds ${nodes.length} values, one expected (offset ${nodes.get(1)!.offset}).`);
    }
    // The limits hold for what is read later from the contents of a string too (CONTAINING).
    const name = resolved.name ?? resolved.toString();
    const decoder = new SchemaDecoder(schema, rulesFromOptions(options), all.definedBy ?? null,
        (options & DecodeOptions.CheckConstraints) !== 0);
    decoder._maxDepth = maxDepth;
    decoder._maxNodes = maxNodes;
    decoder._counter.count = counter.count;
    return decoder.decode(resolved, nodes.get(0)!, name, name);
}

/** @internal */
export function decodeNode(schema: Asn1Schema, node: Node, type: string | Asn1Type,
    settings: DecodeOptions | SchemaDecodeSettings | undefined): Asn1Element {
    const resolved = typeOf(schema, type);
    if (!(node instanceof Node)) {
        throw new TypeError("The node must be a Node.");
    }
    const all = settingsOf(settings);
    const options = all.options ?? DecodeOptions.None;
    const name = resolved.name ?? resolved.toString();
    return new SchemaDecoder(schema, rulesFromOptions(options), all.definedBy ?? null,
        (options & DecodeOptions.CheckConstraints) !== 0).decode(resolved, node, name, name);
}

/** @internal */
export function buildNode(schema: Asn1Schema, type: string | Asn1Type, value: unknown): Node {
    const resolved = typeOf(schema, type);
    return new SchemaEncoder().build(resolved, value, resolved.name ?? resolved.toString());
}

/** @internal */
export function encodeValue(schema: Asn1Schema, type: string | Asn1Type, value: unknown, rules: EncodingRules,
    checkConstraints: boolean): Uint8Array {
    const resolved = typeOf(schema, type);
    const node = buildNode(schema, resolved, value);
    if (checkConstraints) {
        try {
            // The node just built, read back with the schema: the same check as in decoding.
            decodeNode(schema, node, resolved, DecodeOptions.CheckConstraints);
        } catch (ex) {
            if (!(ex instanceof Asn1ParseError)) throw ex;
            const offset = ex.message.lastIndexOf(" (offset ");
            throw new RangeError((offset > 0 ? ex.message.substring(0, offset) : withoutDotsAtEnd(ex.message)) + ".", { cause: ex });
        }
    }
    return encodeNodes(node, rules);
}

/**
 * A value read from JSON or XML, of a type found for it: as a node, which says by itself what it is.
 * @internal
 */
export function nodeFromText(type: Asn1Type, value: unknown, path: string, format: string): Node {
    try {
        return new SchemaEncoder().build(type, value, path);
    } catch (ex) {
        if (!isArgumentError(ex)) throw ex;
        throw new Asn1ParseError(`Invalid ${format} value: ${ex.message}`, { cause: ex });
    }
}
