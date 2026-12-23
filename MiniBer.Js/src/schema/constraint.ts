/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { BitString } from "../bitString.js";
import { Asn1Element } from "./element.js";
import { Asn1SchemaError } from "./errors.js";
import { Asn1Token, Asn1TokenKind, tokenize } from "./lexer.js";
import { Asn1Module, Asn1Type, Asn1TypeKind } from "./model.js";

// A constraint of X.680 (clauses 49 to 51), parsed from the text kept in Asn1Type.constraint, and
// tested against decoded values.
//
// A test has three answers. "Unknown" is given by what can't be decided here: user-defined and
// contents constraints, patterns, values outside the root of an extensible constraint, anything the
// parser doesn't understand. Only a definite "no" rejects a value.

export enum Answer { No, Yes, Unknown }

/** What a test needs besides the value: where to find referenced types, and what failed. */
export class Context {
    /** What was not allowed, for the message: "the size 9", "the character 'a'"... */
    reason: string | null = null;
    depth = 0;

    // The answers found in this test for the types included, by type and value, each with what was
    // not allowed.
    private answers: Map<Asn1Type, Map<unknown, { answer: Answer; reason: string | null }>> | null = null;

    /** The answer found for a type and a value; undefined if there is none yet. */
    known(type: Asn1Type, value: unknown): Answer | undefined {
        const found = this.answers?.get(type)?.get(value);
        if (found === undefined) {
            return undefined;
        }
        if (found.answer === Answer.No) this.reason = found.reason;
        return found.answer;
    }

    remember(type: Asn1Type, value: unknown, answer: Answer): void {
        this.answers ??= new Map();
        let ofType = this.answers.get(type);
        if (ofType === undefined) {
            this.answers.set(type, ofType = new Map());
        }
        ofType.set(value, { answer, reason: answer === Answer.No ? this.reason : null });
    }

    constructor(
        readonly findType: (name: string, module: Asn1Module) => Asn1Type | null,
        readonly testType: (type: Asn1Type, value: unknown, context: Context) => Answer) {
    }
}

export interface Asn1Constraint {
    /**
     * @param value A bigint, a string, a boolean, a Uint8Array, a BitString, or the Asn1Element of a
     * constructed value.
     * @param alphabet Inside FROM: the value is one character, and a string stands for the set of
     * its characters.
     */
    test(value: unknown, alphabet: boolean, context: Context): Answer;

    /**
     * Adds the types this constraint includes for the value itself (contained subtypes), in the
     * order they are written: not those for its size or for what is inside it.
     */
    addContained?(found: Contained[]): void;
}

// ---------------------------------------------------------------
// Elements.
// ---------------------------------------------------------------

const notInterpreted: Asn1Constraint = {
    test: () => Answer.Unknown,
};

function isHighSurrogate(unit: number): boolean {
    return unit >= 0xd800 && unit <= 0xdbff;
}

function isLowSurrogate(unit: number): boolean {
    return unit >= 0xdc00 && unit <= 0xdfff;
}

function isSurrogatePair(text: string, index: number): boolean {
    return index + 1 < text.length && isHighSurrogate(text.charCodeAt(index)) && isLowSurrogate(text.charCodeAt(index + 1));
}

function isOneCharacter(text: string): boolean {
    return text.length === 1 || text.length === 2 && isSurrogatePair(text, 0);
}

function isOf(element: unknown): element is Asn1Element {
    return element instanceof Asn1Element && (element.kind === Asn1TypeKind.SequenceOf || element.kind === Asn1TypeKind.SetOf);
}

class SingleValue implements Asn1Constraint {
    constructor(private readonly literal: bigint | boolean | string) {
    }

    test(value: unknown, alphabet: boolean): Answer {
        const expected = this.literal;
        if (typeof value === "bigint" && typeof expected === "bigint" || typeof value === "boolean" && typeof expected === "boolean") {
            return value === expected ? Answer.Yes : Answer.No;
        }
        if (typeof value === "string" && typeof expected === "string") {
            // In a permitted alphabet a string is the set of its characters (51.7.3).
            const allowed = alphabet ? expected.includes(value) : value === expected;
            return allowed ? Answer.Yes : Answer.No;
        }
        return Answer.Unknown;
    }
}

type BoundValue = bigint | boolean | string | null;

/** Bounds are bigints or one-character strings; null is MIN or MAX. */
class ValueRange implements Asn1Constraint {
    constructor(
        private readonly minimum: BoundValue,
        private readonly minimumOpen: boolean,
        private readonly maximum: BoundValue,
        private readonly maximumOpen: boolean) {
    }

    test(value: unknown, alphabet: boolean): Answer {
        // Numbers are compared with numbers, characters with characters.
        const characters = typeof this.minimum === "string" || typeof this.maximum === "string";
        if (typeof value === "string" && !characters || typeof value === "bigint" && characters) {
            return Answer.Unknown;
        }
        let point: bigint | null = null;
        if (typeof value === "bigint") {
            point = value;
        } else if (typeof value === "string" && value.length > 0 && (alphabet || isOneCharacter(value))) {
            point = BigInt(value.codePointAt(0)!);
        }
        const low = ValueRange.bound(this.minimum);
        const high = ValueRange.bound(this.maximum);
        if (point === null || low === undefined || high === undefined) {
            return Answer.Unknown;
        }
        const above = low === null || (this.minimumOpen ? point > low : point >= low);
        const below = high === null || (this.maximumOpen ? point < high : point <= high);
        return above && below ? Answer.Yes : Answer.No;
    }

    /** The bound as a number; null for MIN and MAX; undefined for what is not a bound. */
    private static bound(bound: BoundValue): bigint | null | undefined {
        if (bound === null || typeof bound === "bigint") {
            return bound;
        }
        return typeof bound === "string" && isOneCharacter(bound) ? BigInt(bound.codePointAt(0)!) : undefined;
    }
}

class Size implements Asn1Constraint {
    constructor(private readonly inner: Asn1Constraint) {
    }

    test(value: unknown, _alphabet: boolean, context: Context): Answer {
        let size: number;
        if (typeof value === "string") {
            // Characters, not UTF-16 units.
            size = value.length;
            for (let i = 0; i < value.length; i++) {
                if (isLowSurrogate(value.charCodeAt(i))) size--;
            }
        } else if (value instanceof Uint8Array || value instanceof BitString) {
            size = value.length;
        } else if (isOf(value)) {
            size = value.items.length;
        } else {
            return Answer.Unknown;
        }
        const answer = this.inner.test(BigInt(size), false, context);
        if (answer === Answer.No) {
            context.reason = `the size ${size}`;
        }
        return answer;
    }
}

class From implements Asn1Constraint {
    constructor(private readonly inner: Asn1Constraint) {
    }

    // The characters of a string of one character are the string.
    addContained(found: Contained[]): void {
        this.inner.addContained?.(found);
    }

    test(value: unknown, _alphabet: boolean, context: Context): Answer {
        if (typeof value !== "string") {
            return Answer.Unknown;
        }
        let result = Answer.Yes;
        for (let i = 0; i < value.length; i++) {
            const character = isSurrogatePair(value, i) ? value.substring(i++, i + 1) : value.charAt(i);
            const answer = this.inner.test(character, true, context);
            if (answer === Answer.No) {
                const code = character.codePointAt(0)!;
                context.reason = code >= 0x20 && code <= 0x7e
                    ? `the character '${character}'`
                    : `the character U+${code.toString(16).toUpperCase().padStart(4, "0")}`;
                return Answer.No;
            }
            if (answer === Answer.Unknown) result = Answer.Unknown;
        }
        return result;
    }
}

/** WITH COMPONENT: every element of a SEQUENCE OF or SET OF. */
class WithComponent implements Asn1Constraint {
    constructor(private readonly inner: Asn1Constraint) {
    }

    test(value: unknown, _alphabet: boolean, context: Context): Answer {
        if (!isOf(value)) {
            return Answer.Unknown;
        }
        let result = Answer.Yes;
        for (const item of value.items) {
            const answer = this.inner.test(valueOf(item), false, context);
            if (answer === Answer.No) return Answer.No;
            if (answer === Answer.Unknown) result = Answer.Unknown;
        }
        return result;
    }
}

enum Presence { Any, Present, Absent, Optional }

class Component {
    constructor(
        readonly name: string,
        readonly value: Asn1Constraint | null,
        readonly presence: Presence) {
    }
}

/** WITH COMPONENTS: the components of a SEQUENCE, SET or CHOICE. */
class WithComponents implements Asn1Constraint {
    constructor(
        private readonly components: Component[],
        private readonly partial: boolean) {
    }

    test(value: unknown, _alphabet: boolean, context: Context): Answer {
        if (!(value instanceof Asn1Element) || value.kind !== Asn1TypeKind.Sequence && value.kind !== Asn1TypeKind.Set &&
            value.kind !== Asn1TypeKind.Choice) {
            return Answer.Unknown;
        }
        const element = value;
        const isChoice = element.kind === Asn1TypeKind.Choice;
        const find = (name: string): Asn1Element | null => isChoice
            ? (element.choice === name ? element.chosen : null)
            : element.fields.find(f => f.name === name && !f.isDefault) ?? null;
        let result = Answer.Yes;
        for (const c of this.components) {
            const field = find(c.name);
            // 51.8.9: in a full specification, a component without PRESENT or ABSENT is PRESENT.
            const presence = c.presence === Presence.Any && !this.partial && c.value === null ? Presence.Present : c.presence;
            if (presence === Presence.Present && field === null || presence === Presence.Absent && field !== null) {
                context.reason = presence === Presence.Present ? `the absence of ${c.name}` : `the presence of ${c.name}`;
                return Answer.No;
            }
            if (field !== null && c.value !== null) {
                const answer = c.value.test(valueOf(field), false, context);
                if (answer === Answer.No) {
                    context.reason = `${context.reason ?? "the value"} of ${c.name}`;
                    return Answer.No;
                }
                if (answer === Answer.Unknown) result = Answer.Unknown;
            }
        }
        if (!this.partial) {
            // 51.8.9: components that are not listed must be absent.
            const listed = new Set(this.components.map(c => c.name));
            const extra = isChoice
                ? (element.choice !== null && !listed.has(element.choice) ? element.choice : null)
                : element.fields.find(f => !f.isDefault && !listed.has(f.name))?.name ?? null;
            if (extra !== null) {
                context.reason = `the presence of ${extra}`;
                return Answer.No;
            }
        }
        return result;
    }
}

/** A contained subtype: the values of another type. */
export class Contained implements Asn1Constraint {
    constructor(
        readonly typeName: string,
        readonly module: Asn1Module) {
    }

    addContained(found: Contained[]): void {
        found.push(this);
    }

    test(value: unknown, _alphabet: boolean, context: Context): Answer {
        const type = context.findType(this.typeName, this.module);
        return type === null ? Answer.Unknown : context.testType(type, value, context);
    }
}

class Union implements Asn1Constraint {
    constructor(private readonly parts: Asn1Constraint[]) {
    }

    addContained(found: Contained[]): void {
        for (const part of this.parts) part.addContained?.(found);
    }

    test(value: unknown, alphabet: boolean, context: Context): Answer {
        let result = Answer.No;
        let reason: string | null = null;
        for (const part of this.parts) {
            const answer = part.test(value, alphabet, context);
            if (answer === Answer.Yes) {
                context.reason = null;
                return Answer.Yes;
            }
            if (answer === Answer.Unknown) result = Answer.Unknown;
            reason ??= context.reason;
        }
        context.reason = this.parts.length === 1 ? reason : null;
        return result;
    }
}

class Intersection implements Asn1Constraint {
    constructor(private readonly parts: Asn1Constraint[]) {
    }

    addContained(found: Contained[]): void {
        for (const part of this.parts) part.addContained?.(found);
    }

    test(value: unknown, alphabet: boolean, context: Context): Answer {
        let result = Answer.Yes;
        for (const part of this.parts) {
            const answer = part.test(value, alphabet, context);
            if (answer === Answer.No) return Answer.No;
            if (answer === Answer.Unknown) result = Answer.Unknown;
        }
        return result;
    }
}

/** "included EXCEPT excluded"; ALL EXCEPT has no included part. */
class Except implements Asn1Constraint {
    constructor(
        private readonly included: Asn1Constraint | null,
        private readonly excluded: Asn1Constraint) {
    }

    addContained(found: Contained[]): void {
        this.included?.addContained?.(found);
        this.excluded.addContained?.(found);
    }

    test(value: unknown, alphabet: boolean, context: Context): Answer {
        const inside = this.included?.test(value, alphabet, context) ?? Answer.Yes;
        if (inside === Answer.No) return Answer.No;
        const outside = this.excluded.test(value, alphabet, context);
        context.reason = null;
        if (outside === Answer.Yes) return Answer.No;
        return inside === Answer.Yes && outside === Answer.No ? Answer.Yes : Answer.Unknown;
    }
}

/**
 * "root, ...": values outside the root may come from a later version, so they are not rejected
 * (X.680 50.4).
 */
class Extensible implements Asn1Constraint {
    constructor(private readonly root: Asn1Constraint) {
    }

    addContained(found: Contained[]): void {
        this.root.addContained?.(found);
    }

    test(value: unknown, alphabet: boolean, context: Context): Answer {
        const answer = this.root.test(value, alphabet, context);
        context.reason = null;
        return answer === Answer.Yes ? Answer.Yes : Answer.Unknown;
    }
}

/**
 * The value a constraint is tested against: plain for the simple types, the element itself for the
 * constructed ones.
 */
export function valueOf(element: Asn1Element): unknown {
    if (element.kind === Asn1TypeKind.Choice && element.choice !== null && element.chosen !== null) {
        return element;
    }
    switch (element.kind) {
        case Asn1TypeKind.Sequence:
        case Asn1TypeKind.Set:
        case Asn1TypeKind.SequenceOf:
        case Asn1TypeKind.SetOf:
            return element;
        case Asn1TypeKind.Time:
            return element._timeText ?? element.value;
        default:
            return element.value;
    }
}

// ---------------------------------------------------------------
// Parser.
// ---------------------------------------------------------------

class NotUnderstood extends Error {
}

/**
 * Parses the text of Asn1Type.constraint: a series of "(...)" constraints, all of which apply, or
 * "SIZE (...)" written before OF. Text that is not understood is not interpreted.
 */
export function parseConstraint(text: string, module: Asn1Module,
    constantValue: (name: string, module: Asn1Module) => bigint | string | null): Asn1Constraint {
    try {
        return new Parser(tokenize(text), module, constantValue).parseAll();
    } catch (ex) {
        if (ex instanceof NotUnderstood || ex instanceof Asn1SchemaError) {
            return notInterpreted;
        }
        throw ex;
    }
}

const maxNesting = 50;

class Parser {
    private pos = 0;
    private nesting = 0;

    constructor(
        private readonly tokens: Asn1Token[],
        private readonly module: Asn1Module,
        private readonly constantValue: (name: string, module: Asn1Module) => bigint | string | null) {
    }

    private peek(ahead = 0): Asn1Token {
        return this.tokens[Math.min(this.pos + ahead, this.tokens.length - 1)]!;
    }

    private next(): Asn1Token {
        return this.tokens[Math.min(this.pos++, this.tokens.length - 1)]!;
    }

    private accept(text: string): boolean {
        if (!this.peek().is(text)) return false;
        this.pos++;
        return true;
    }

    private expect(text: string): void {
        if (!this.accept(text)) throw new NotUnderstood();
    }

    parseAll(): Asn1Constraint {
        const all: Asn1Constraint[] = [];
        while (this.peek().kind !== Asn1TokenKind.EndOfText) {
            all.push(this.accept("SIZE") ? new Size(this.parenthesized()) : this.parenthesized());
        }
        if (all.length === 0) throw new NotUnderstood();
        return all.length === 1 ? all[0]! : new Intersection(all);
    }

    /** "(" ElementSetSpecs [ "," "..." [ "," additions ] ] [ "!" exception ] ")" */
    private parenthesized(): Asn1Constraint {
        if (++this.nesting > maxNesting) throw new NotUnderstood();
        this.expect("(");
        let result: Asn1Constraint;
        if (this.peek().is("CONSTRAINED") || this.peek().is("CONTAINING") || this.peek().is("ENCODED") || this.peek().is("{")) {
            // User-defined, contents and table constraints: nothing to test.
            this.skipToClosing();
            result = notInterpreted;
        } else {
            result = this.elementSet();
            if (this.accept(",")) {
                this.expect("...");
                if (this.accept(",")) this.elementSet(); // additions: values of later versions
                result = new Extensible(result);
            }
            if (this.peek().is("!")) this.skipToClosing(); // exception specification
        }
        this.expect(")");
        this.nesting--;
        return result;
    }

    private skipToClosing(): void {
        let depth = 0;
        for (;;) {
            const t = this.peek();
            if (t.kind === Asn1TokenKind.EndOfText) throw new NotUnderstood();
            if (t.is("(") || t.is("{") || t.is("[")) depth++;
            else if (t.is(")") && depth === 0) return;
            else if (t.is(")") || t.is("}") || t.is("]")) depth--;
            this.pos++;
        }
    }

    private elementSet(): Asn1Constraint {
        if (this.accept("ALL")) {
            this.expect("EXCEPT");
            return new Except(null, this.elements());
        }
        const unions = [this.intersections()];
        while (this.accept("|") || this.accept("UNION")) {
            unions.push(this.intersections());
        }
        return unions.length === 1 ? unions[0]! : new Union(unions);
    }

    private intersections(): Asn1Constraint {
        const parts = [this.intersectionElements()];
        while (this.accept("^") || this.accept("INTERSECTION")) {
            parts.push(this.intersectionElements());
        }
        return parts.length === 1 ? parts[0]! : new Intersection(parts);
    }

    private intersectionElements(): Asn1Constraint {
        const elements = this.elements();
        return this.accept("EXCEPT") ? new Except(elements, this.elements()) : elements;
    }

    private elements(): Asn1Constraint {
        const t = this.peek();
        if (t.is("(")) {
            if (++this.nesting > maxNesting) throw new NotUnderstood();
            this.pos++;
            const inner = this.elementSet();
            this.expect(")");
            this.nesting--;
            return inner;
        }
        if (this.accept("SIZE")) return new Size(this.parenthesized());
        if (this.accept("FROM")) return new From(this.parenthesized());
        if (this.accept("PATTERN")) {
            this.next();
            return notInterpreted;
        }
        if (this.accept("WITH")) {
            if (this.accept("COMPONENT")) return new WithComponent(this.parenthesized());
            this.expect("COMPONENTS");
            return this.components();
        }
        if (this.accept("INCLUDES")) return this.containedType();
        if (t.isTypeReference && !t.is("MIN") && !t.is("MAX") && !t.is("TRUE") && !t.is("FALSE")) {
            return this.containedType();
        }
        const low = this.bound();
        const lowOpen = this.accept("<");
        if (!this.accept("..")) {
            if (lowOpen || low.unbounded || low.value === null) throw new NotUnderstood();
            return new SingleValue(low.value);
        }
        const highOpen = this.accept("<");
        const high = this.bound();
        return new ValueRange(low.value, lowOpen, high.value, highOpen);
    }

    private containedType(): Contained {
        const name = this.next();
        if (!name.isTypeReference) throw new NotUnderstood();
        let text = name.text;
        if (this.peek().is(".") && this.peek(1).isTypeReference) {
            this.pos++;
            text += "." + this.next().text;
        }
        return new Contained(text, this.module);
    }

    /** "{" [ "..." "," ] name [ "(" constraint ")" ] [ PRESENT | ABSENT | OPTIONAL ] "," ... "}" */
    private components(): WithComponents {
        this.expect("{");
        let partial = false;
        if (this.accept("...")) {
            partial = true;
            this.expect(",");
        }
        const components: Component[] = [];
        do {
            const name = this.next();
            if (!name.isValueReference) throw new NotUnderstood();
            const value = this.peek().is("(") ? this.parenthesized() : null;
            const presence = this.accept("PRESENT") ? Presence.Present
                : this.accept("ABSENT") ? Presence.Absent
                : this.accept("OPTIONAL") ? Presence.Optional
                : Presence.Any;
            components.push(new Component(name.text, value, presence));
        } while (this.accept(","));
        this.expect("}");
        return new WithComponents(components, partial);
    }

    /** A value: a number, a string, TRUE or FALSE, an INTEGER value reference; null for MIN and MAX. */
    private bound(): { value: BoundValue; unbounded: boolean } {
        let t = this.next();
        if (t.is("MIN") || t.is("MAX")) {
            return { value: null, unbounded: true };
        }
        if (t.is("TRUE")) return { value: true, unbounded: false };
        if (t.is("FALSE")) return { value: false, unbounded: false };
        if (t.kind === Asn1TokenKind.CString) return { value: t.text, unbounded: false };
        let negative = false;
        if (t.is("-")) {
            negative = true;
            t = this.next();
        }
        if (t.kind === Asn1TokenKind.Number && onlyDigits(t.text)) {
            const number = BigInt(t.text);
            return { value: negative ? -number : number, unbounded: false };
        }
        if (!negative && t.isValueReference) {
            // An INTEGER value, or an OBJECT IDENTIFIER value (dotted, as the decoder gives it).
            const value = this.constantValue(t.text, this.module);
            if (value !== null) return { value, unbounded: false };
        }
        throw new NotUnderstood();
    }
}

function onlyDigits(text: string): boolean {
    if (text.length === 0) return false;
    for (const c of text) {
        if (c < "0" || c > "9") return false;
    }
    return true;
}
