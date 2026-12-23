/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Tag } from "../tag.js";
import { UniversalTypes, enumName } from "../types.js";
import { Asn1ParseError } from "../errors.js";
import { Asn1Diagnostic, Asn1SchemaError } from "./errors.js";
import { isLetterOrDigit, isLower } from "./lexer.js";
import {
    Asn1Argument, Asn1Class, Asn1ClassField, Asn1Component, Asn1FieldKind, Asn1FieldSetting, Asn1Module, Asn1Object,
    Asn1ObjectSet, Asn1ObjectSetElement, Asn1ParameterKind, Asn1ParameterizedType, Asn1PendingSet, Asn1TagDefault,
    Asn1TagMode, Asn1Type, Asn1TypeKind, Asn1Value, Asn1ValueAssignment, Asn1ValueKind, isStructuredDefault,
} from "./model.js";
import { Node } from "../node.js";
import { DecodeOptions, EncodingRules } from "../types.js";
import { pushAll } from "../internal.js";
import { buildNode, checkContainedSubtypes, decodeData, decodeNode, encodeValue, readDefault } from "./codec.js";
import type { SchemaDecodeSettings } from "./codec.js";
import { Asn1Element } from "./element.js";
import { elementOf, fromJson, toJson } from "./json.js";
import { fromXml, toXml } from "./xml.js";
import { Asn1Parser, UnsupportedAssignment, nameUnnamed, trimEnd } from "./parser.js";

/** The classes every module has without defining or importing them (X.681 annex A and B). */
const builtinClasses = `
    ASN1 DEFINITIONS ::= BEGIN
        TYPE-IDENTIFIER ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type }
            WITH SYNTAX { &Type IDENTIFIED BY &id }
        ABSTRACT-SYNTAX ::= CLASS {
            &id OBJECT IDENTIFIER UNIQUE,
            &Type,
            &property BIT STRING { handles-invalid-encodings(0) } DEFAULT {}
        } WITH SYNTAX { &Type IDENTIFIED BY &id [HAS PROPERTY &property] }
    END`;

function isBuiltinClass(name: string): boolean {
    return name === "TYPE-IDENTIFIER" || name === "ABSTRACT-SYNTAX";
}

/** An optional sign and digits alone, as a number; null for anything else. */
function parseSignedInteger(text: string): bigint | null {
    const digits = text.startsWith("-") || text.startsWith("+") ? text.substring(1) : text;
    if (digits.length === 0) return null;
    for (const c of digits) {
        if (c < "0" || c > "9") return null;
    }
    return text.startsWith("-") ? -BigInt(digits) : BigInt(digits);
}

/**
 * A set of ASN.1 modules, parsed from text, with references resolved across them.
 *
 * Supported: the X.680 type notation (SEQUENCE, SET, CHOICE, OF, OPTIONAL, DEFAULT, extensions,
 * COMPONENTS OF, tags with EXPLICIT/IMPLICIT/AUTOMATIC TAGS), the 1988 ANY DEFINED BY, value
 * assignments (OBJECT IDENTIFIER and INTEGER values are resolved), IMPORTS between the given
 * modules, information object classes, objects and object sets (X.681), parameterized types
 * (X.683). MACROs are not supported: they are reported in diagnostics, and types depending on them
 * become Asn1TypeKind.OpenType. Imports from modules that are not given are reported in diagnostics
 * too, and their references have a null target.
 */
export class Asn1Schema {
    /** The modules, in the order given. */
    readonly modules: readonly Asn1Module[];

    /** Warnings: unsupported constructs, imports from modules that were not given. */
    readonly diagnostics: readonly Asn1Diagnostic[];

    // Not one of modules: it holds the built-in classes alone.
    /** @internal */ readonly _builtin: Asn1Module;
    /** @internal */ readonly _diagnostics: Asn1Diagnostic[];

    private constructor(modules: Asn1Module[], diagnostics: Asn1Diagnostic[]) {
        this.modules = modules;
        this.diagnostics = diagnostics;
        this._diagnostics = diagnostics;
        this._builtin = Asn1Parser.parse(builtinClasses, [])[0]!;
    }

    /**
     * Parses ASN.1 modules. Each text can hold one or more modules; modules can import from each
     * other. Throws Asn1SchemaError for a syntax error, an unknown reference, an invalid value.
     */
    static parse(...texts: (string | readonly string[])[]): Asn1Schema {
        const diagnostics: Asn1Diagnostic[] = [];
        const modules: Asn1Module[] = [];
        for (const text of texts.flat()) {
            if (typeof text !== "string") {
                throw new TypeError("The texts of the modules must be strings.");
            }
            pushAll(modules, Asn1Parser.parse(text, diagnostics));
        }
        const names = new Set<string>();
        for (const module of modules) {
            if (names.has(module.name)) {
                // The first name given twice, at its second module.
                const first = modules.find(m => modules.filter(o => o.name === m.name).length > 1)!;
                const second = modules.filter(m => m.name === first.name)[1]!;
                throw new Asn1SchemaError(`Module ${second.name} is given twice.`, second.name, second.line, second.column);
            }
            names.add(module.name);
        }
        const schema = new Asn1Schema(modules, diagnostics);
        try {
            new Resolver(schema).run();
        } catch (ex) {
            if (!(ex instanceof UnsupportedAssignment)) throw ex;
            // Inside a parameterized type, read when it is used: there is no assignment to skip.
            throw new Asn1SchemaError(ex.message.replace(": skipped.", " here."), ex.moduleName, ex.line, ex.column);
        }
        return schema;
    }

    /** The module with the given name, or null. */
    getModule(name: string): Asn1Module | null {
        return this.modules.find(m => m.name === name) ?? null;
    }

    /** A type by name: "Type" (it must be defined in a single module) or "Module.Type". Throws if there is none. */
    /**
     * Decodes BER/DER/CER data as a value of the given type.
     * @param data The data: exactly one value.
     * @param type The type, or its name: "Type" or "Module.Type".
     * @param settings Flags of DecodeOptions, or the settings in full. With RequireDer or RequireCer,
     * the rules that need the schema are checked too: contents of implicitly tagged values, DEFAULT
     * values not encoded, SET in tag order and SET OF in encoding order. CheckConstraints checks the
     * constraints of the schema.
     * @throws Asn1ParseError The data is not a valid value of the type.
     */
    decode(data: Uint8Array, type: string | Asn1Type, settings?: DecodeOptions | SchemaDecodeSettings): Asn1Element {
        return decodeData(this, data, type, settings);
    }

    /**
     * Decodes an already decoded node as a value of the given type: e.g. the contents of an OCTET
     * STRING, decoded apart. The rules on identifier and length octets were, or were not, checked when
     * the node was decoded.
     * @throws Asn1ParseError The node is not a valid value of the type.
     */
    decodeNode(node: Node, type: string | Asn1Type, settings?: DecodeOptions | SchemaDecodeSettings): Asn1Element {
        return decodeNode(this, node, type, settings);
    }

    /**
     * Encodes a value of the given type.
     * @param type The type, or its name: "Type" or "Module.Type".
     * @param value The value: boolean; a bigint, a safe integer number or a named number as string
     * (INTEGER, ENUMERATED); string (character strings, OBJECT IDENTIFIER); Uint8Array (OCTET STRING);
     * BitString, Uint8Array or an array with the names of the bits set (BIT STRING); Asn1Time or Date
     * (times); an object or a Map of field names (SEQUENCE, SET); an array or another iterable
     * (SEQUENCE OF, SET OF); Asn1Choice or an object with one member (CHOICE); a number (REAL); Node
     * or encoded Uint8Array (ANY, open types); or an Asn1Element (at any level).
     * @param rules The encoding rules: DER by default.
     * @param checkConstraints Checks the value against the constraints of the schema first (the ones
     * DecodeOptions.CheckConstraints checks when decoding).
     * @throws TypeError, RangeError The value doesn't fit the type, or a constraint doesn't allow it.
     */
    encode(type: string | Asn1Type, value: unknown, rules: EncodingRules = EncodingRules.Der, checkConstraints = false): Uint8Array {
        return encodeValue(this, type, value, rules, checkConstraints);
    }

    /**
     * Encodes a decoded element again, from its values: the result is canonical for the rules (e.g. a
     * DEFAULT value written in BER is left out). For a byte-for-byte copy of BER data use
     * encode(element.node, EncodingRules.Ber). Elements are read-only: to change a value, give encode
     * an object mixing decoded elements and new values.
     * @throws Asn1ParseError A value of the element is not a value of its type: decoding doesn't check
     * the characters of a string.
     */
    encodeElement(element: Asn1Element, rules: EncodingRules = EncodingRules.Der): Uint8Array {
        if (!(element instanceof Asn1Element)) {
            throw new TypeError("The element must be an Asn1Element.");
        }
        try {
            return encodeValue(this, element.type, element, rules, false);
        } catch (ex) {
            throw fromData(ex);
        }
    }

    /**
     * The value as JSON, with the JSON Encoding Rules (JER, X.697).
     *
     * SEQUENCE and SET are objects (absent components and those with their DEFAULT value are left
     * out), SEQUENCE OF and SET OF arrays, CHOICE an object with one member, the alternative. BOOLEAN,
     * INTEGER and REAL are JSON values (infinities, NaN and minus zero the strings "INF", "-INF",
     * "NaN", "-0"), NULL is null, ENUMERATED the name of the item, OBJECT IDENTIFIER and the time
     * types their text, OCTET STRING a string of hexadecimal digits, BIT STRING the same when its size
     * is fixed by a constraint, otherwise an object with "value" and "length" (in bits).
     *
     * A value whose type the schema doesn't give (ANY, open types, alternatives and components of a
     * later version) has no JSON form in X.697 without its type: an ANY decoded with a definedBy table
     * is written as its value, any other as the hexadecimal digits of its BER encoding; components of
     * a later version are left out.
     * @param element A decoded value.
     * @param indented Line breaks and two spaces per level, for people; otherwise no white space.
     */
    toJson(element: Asn1Element, indented?: boolean): string;
    /** A value of the given type as JSON: the value is given as for encode. */
    toJson(type: string | Asn1Type, value: unknown, indented?: boolean): string;
    toJson(first: Asn1Element | string | Asn1Type, second?: unknown, third?: boolean): string {
        if (!(first instanceof Asn1Element)) {
            return toJson(elementOf(this, first, second), third === true);
        }
        try {
            return toJson(first, second === true);
        } catch (ex) {
            throw fromData(ex);
        }
    }

    /**
     * Reads JSON written with the JSON Encoding Rules as a value of the given type.
     * @param options CheckConstraints checks the constraints of the schema.
     * @throws Asn1ParseError The text is not JSON, or not a value of the type.
     */
    fromJson(json: string, type: string | Asn1Type, options: DecodeOptions = DecodeOptions.None): Asn1Element {
        return fromJson(this, json, type, options);
    }

    /**
     * The value as XML, with the basic XML Encoding Rules (BASIC-XER, X.693).
     *
     * The outermost element is named after the type; the components of a SEQUENCE or SET are elements
     * named after them (absent ones, and those with their DEFAULT value, are left out); the elements
     * of a SEQUENCE OF or SET OF are named after their type. BOOLEAN, ENUMERATED and the chosen
     * alternative of a CHOICE are empty or nested elements (<true/>, <shipped/>, <cash/>); NULL is an
     * empty element; INTEGER and REAL are numbers (<PLUS-INFINITY/>, <MINUS-INFINITY/>,
     * <NOT-A-NUMBER/> for the special values); BIT STRING is binary digits, OCTET STRING hexadecimal
     * digits; OBJECT IDENTIFIER, character strings and time types are text.
     *
     * As for JSON, a value whose type the schema doesn't give (ANY, open types) is written as the
     * hexadecimal digits of its BER encoding, unless a definedBy table decoded it; components of a
     * later version are left out. Characters that XML 1.0 can't hold (most control characters) are not
     * supported in strings: the escapes of X.693 for them are not implemented.
     * @param element A decoded value.
     * @param indented Line breaks and two spaces per level, for people; otherwise no white space.
     * @throws Asn1ParseError A string of the element holds a character that XML can't.
     */
    toXml(element: Asn1Element, indented?: boolean): string;
    /**
     * A value of the given type as XML: the value is given as for encode.
     * @throws RangeError A string holds a character that XML can't.
     */
    toXml(type: string | Asn1Type, value: unknown, indented?: boolean): string;
    toXml(first: Asn1Element | string | Asn1Type, second?: unknown, third?: boolean): string {
        if (!(first instanceof Asn1Element)) {
            return toXml(elementOf(this, first, second), third === true);
        }
        try {
            return toXml(first, second === true);
        } catch (ex) {
            throw fromData(ex);
        }
    }

    /**
     * Reads XML written with the basic XML Encoding Rules as a value of the given type. A DTD is
     * refused, and no entities are read but the five of XML and the character references.
     * @param options CheckConstraints checks the constraints of the schema.
     * @throws Asn1ParseError The text is not XML, or not a value of the type.
     */
    fromXml(xml: string, type: string | Asn1Type, options: DecodeOptions = DecodeOptions.None): Asn1Element {
        return fromXml(this, xml, type, options);
    }

    /** Builds the node of a value of the given type (see encode), to be encoded later or nested. */
    toNode(type: string | Asn1Type, value: unknown): Node {
        return buildNode(this, type, value);
    }

    getType(name: string): Asn1Type {
        return this.get(name, m => m.types);
    }

    /** A type by name: "Type" (it must be defined in a single module) or "Module.Type"; null if there is none. */
    tryGetType(name: string): Asn1Type | null {
        return this.find(name, m => m.types).found;
    }

    /** A value assignment by name: "value" (defined in a single module) or "Module.value". Throws if there is none. */
    getValue(name: string): Asn1ValueAssignment {
        return this.get(name, m => m.values);
    }

    /** A value assignment by name: "value" (defined in a single module) or "Module.value"; null if there is none. */
    tryGetValue(name: string): Asn1ValueAssignment | null {
        return this.find(name, m => m.values).found;
    }

    /** An information object class by name: "CLASS" (defined in a single module) or "Module.CLASS". Throws if there is none. */
    getClass(name: string): Asn1Class {
        const found = this.tryGetClass(name);
        if (found === null) {
            const direct = this.find(name, m => m.classes);
            throw new RangeError(direct.found !== null ? `${name} not found.` : direct.error);
        }
        return found;
    }

    /** An information object class by name: "CLASS" (defined in a single module) or "Module.CLASS"; null if there is none. */
    tryGetClass(name: string): Asn1Class | null {
        const found = this.find(name, m => m.classes).found;
        if (found !== null) {
            return found;
        }
        // TYPE-IDENTIFIER and ABSTRACT-SYNTAX, unless a module defines its own.
        return isBuiltinClass(name) && !this.modules.some(m => m.classes.has(name))
            ? this._builtin.classes.get(name) ?? null
            : null;
    }

    /** An information object by name: "name" (defined in a single module) or "Module.name". Throws if there is none. */
    getObject(name: string): Asn1Object {
        return this.get(name, m => m.objects);
    }

    /** An information object by name: "name" (defined in a single module) or "Module.name"; null if there is none. */
    tryGetObject(name: string): Asn1Object | null {
        return this.find(name, m => m.objects).found;
    }

    /** An information object set by name: "Name" (defined in a single module) or "Module.Name". Throws if there is none. */
    getObjectSet(name: string): Asn1ObjectSet {
        return this.get(name, m => m.objectSets);
    }

    /** An information object set by name: "Name" (defined in a single module) or "Module.Name"; null if there is none. */
    tryGetObjectSet(name: string): Asn1ObjectSet | null {
        return this.find(name, m => m.objectSets).found;
    }

    private get<T>(name: string, table: (module: Asn1Module) => Map<string, T>): T {
        const result = this.find(name, table);
        if (result.found === null) {
            throw new RangeError(result.error);
        }
        return result.found;
    }

    private find<T>(name: string, table: (module: Asn1Module) => Map<string, T>): { found: T | null; error: string } {
        if (typeof name !== "string") {
            throw new TypeError("The name must be a string.");
        }
        const dot = name.indexOf(".");
        if (dot > 0) {
            const module = this.getModule(name.substring(0, dot));
            const found = module !== null ? table(module).get(name.substring(dot + 1)) : undefined;
            return found !== undefined ? { found, error: "" } : { found: null, error: `${name} not found.` };
        }
        const matches = this.modules.filter(m => table(m).has(name));
        if (matches.length === 1) {
            return { found: table(matches[0]!).get(name)!, error: "" };
        }
        return {
            found: null,
            error: matches.length === 0
                ? `${name} not found.`
                : `${name} is defined in more modules (${matches.map(m => m.name).join(", ")}): use Module.${name}.`,
        };
    }
}

// ---------------------------------------------------------------
// Resolution.
// ---------------------------------------------------------------

// COMPONENTS OF a type that has COMPONENTS OF another: the levels, as many as types can be nested.
const maxExpandDepth = 100;

class Resolver {
    private readonly schema: Asn1Schema;
    private readonly modules: readonly Asn1Module[];
    private readonly diagnostics: Asn1Diagnostic[];
    private readonly reportedMissingModules = new Set<string>();
    private readonly expanded = new Set<Asn1Type>();
    private readonly expanding = new Set<Asn1Type>();
    private expandDepth = 0;

    constructor(schema: Asn1Schema) {
        this.schema = schema;
        this.modules = schema.modules;
        this.diagnostics = schema._diagnostics;
    }

    run(): void {
        const schema = this.schema;
        const linkReference = (t: Asn1Type) => this.linkReference(t);
        const expand = (t: Asn1Type) => this.expand(t);
        const finish = (t: Asn1Type) => this.finish(t);
        const checkChoiceNesting = (t: Asn1Type) => this.checkChoiceNesting(t);
        const resolveDefaults = (t: Asn1Type) => this.resolveDefaults(t);
        const resolveValueRange = (t: Asn1Type) => this.resolveValueRange(t);
        // A module is known by its name and by its identifier: an import that names a module no one
        // has, with the identifier of one that is there, is from that one. (RFC 5911 imports from
        // "PKIX-CommonTypes" with the identifier of PKIX-CommonTypes-2009.)
        for (const module of this.modules) {
            if (module.headerOid !== null) {
                module.objectIdentifier = this.tryOid(module.headerOid, module, false);
            }
        }
        for (const module of this.modules) {
            for (const imported of module.importedModules) {
                if (imported.identifier === null || schema.getModule(imported.module) !== null) {
                    continue;
                }
                const identifier = this.tryOid(imported.identifier, module, false);
                if (identifier === null) {
                    continue;
                }
                const same = this.modules.filter(m => m.objectIdentifier === identifier);
                if (same.length !== 1) {
                    continue;
                }
                for (const [symbol, from] of [...module.imports]) {
                    if (from === imported.module) {
                        module.imports.set(symbol, same[0]!.name);
                    }
                }
                imported.module = same[0]!.name;
            }
        }
        for (const module of this.modules) {
            for (const imported of module.importedModules) {
                const key = `${module.name}>${imported.module}`;
                if (schema.getModule(imported.module) === null && !this.reportedMissingModules.has(key)) {
                    this.reportedMissingModules.add(key);
                    this.diagnostics.push(new Asn1Diagnostic(
                        `Module ${imported.module} is not given: types imported from it can't be resolved.`,
                        module.name, imported.line, imported.column));
                }
            }
        }
        // A name imported from a module that imports it in turn (X.680 13.13: a module exports what
        // it imports too): the import is taken from the module that defines the name.
        for (const module of this.modules) {
            for (const name of [...module.imports.keys()]) {
                let source = schema.getModule(module.imports.get(name)!);
                for (let guard = 0; source !== null && guard < 100 && !defines(source, name); guard++) {
                    const next = source.imports.get(name);
                    const further = next !== undefined ? schema.getModule(next) : null;
                    if (further === null) break;
                    source = further;
                }
                if (source !== null && defines(source, name)) {
                    module.imports.set(name, source.name);
                }
            }
        }
        // The classes every module has: their fields have types of their own.
        for (const type of classTypes(schema._builtin)) {
            this.walk(type, linkReference);
            this.walk(type, expand);
            this.walk(type, finish);
        }
        schema._builtin.tokens = null;
        // OTHER-NAME ::= TYPE-IDENTIFIER: another name for a class, read as a type that is a
        // reference. Known only now that every module is there.
        for (let round = 0, renamed = 1; renamed > 0 && round < 100; round++) {
            renamed = 0;
            for (const module of this.modules) {
                for (const type of [...module.types.values()]) {
                    if (type.kind !== Asn1TypeKind.Reference || type.tag !== null || type.constraint !== null ||
                        type.target !== null || type.argumentsStart >= 0) {
                        continue;
                    }
                    const same = this.findClass(type.referenceName!, type.referenceModule, module);
                    if (same !== null) {
                        module.types.delete(type.name!);
                        module.classes.set(type.name!, same);
                        module.unsupportedNames.add(type.name!);
                        renamed++;
                    }
                }
            }
        }
        // The fields of the classes: a field written with the name of a class holds objects, not
        // values. Known only now that every module is there.
        for (const module of this.modules) {
            for (const objectClass of module.classes.values()) {
                for (const field of objectClass.fields) {
                    this.classifyField(field, module);
                }
            }
        }
        // Objects and object sets: read now that the classes, which say how they are written, are known.
        this.readObjects();
        // Parameterized objects and object sets, parameterized types (read once for each way they
        // are used), CLASS.&field as a type and the object sets of the table constraints. What one
        // of these reads can use the others: again, until nothing new comes out.
        const count = () => this.allSets.length + this.allObjects.length + this.instances.size;
        for (let round = 0, before = -1; round < 20 && before !== count(); round++) {
            before = count();
            this.expandParameterizedObjects();
            this.expandParameterized();
            this.resolveClassFields();
        }
        const everywhere = (action: (t: Asn1Type) => void, classes: boolean, values: boolean) => {
            for (const module of this.modules) {
                if (classes) for (const type of classTypes(module)) this.walk(type, action);
                for (const type of module.types.values()) this.walk(type, action);
                if (values) for (const value of module.values.values()) this.walk(value.type, action);
            }
        };
        // 1. References.
        for (const type of this.instanceTypes()) this.walk(type, linkReference);
        for (const type of this.objectTypes()) this.walk(type, linkReference);
        everywhere(linkReference, true, true);
        // Information objects of a class that is not there (skipped, or one of the classes every
        // module has) can't be described: dropped.
        for (const module of this.modules) {
            for (const value of [...module.values.values()]) {
                if (value.type.resolve()?.kind !== Asn1TypeKind.OpenType) {
                    continue;
                }
                module.values.delete(value.name);
                module.unsupportedNames.add(value.name);
                this.diagnostics.push(new Asn1Diagnostic(
                    `Information object ${value.name} is not supported: skipped.`,
                    module.name, value.value.line, value.value.column));
            }
        }
        // 2. COMPONENTS OF and automatic tagging (needs the referenced SEQUENCEs).
        for (const type of this.instanceTypes()) this.walk(type, expand);
        for (const type of this.objectTypes()) this.walk(type, expand);
        everywhere(expand, true, true);
        // 3. Tag modes, named numbers.
        for (const type of this.instanceTypes()) this.walk(type, finish);
        for (const type of this.objectTypes()) this.walk(type, finish);
        everywhere(finish, true, true);
        // A CHOICE can't be one of its own alternatives without a tag in between: no data could tell
        // the levels apart, and decoding would never end.
        everywhere(checkChoiceNesting, false, true);
        for (const type of this.instanceTypes()) this.walk(type, checkChoiceNesting);
        // 4. Values.
        for (const module of this.modules) {
            if (module.headerOid !== null) {
                module.objectIdentifier = this.tryOid(module.headerOid, module, false);
            }
            for (const value of module.values.values()) {
                this.resolveValueAssignment(value, new Set());
            }
        }
        everywhere(resolveDefaults, false, false);
        for (const type of this.instanceTypes()) this.walk(type, resolveDefaults);
        this.linkObjects();
        // 5. Value ranges of INTEGER types (needs the values).
        everywhere(resolveValueRange, false, false);
        for (const type of this.instanceTypes()) this.walk(type, resolveValueRange);
        // A DEFAULT value in which the component itself is absent has no end (needs the values).
        const checkDefaultNesting = (t: Asn1Type) => this.checkDefaultNesting(t);
        everywhere(checkDefaultNesting, false, false);
        for (const type of this.instanceTypes()) this.walk(type, checkDefaultNesting);
        // A constraint can't include the type it is written for (needs the values).
        const constrained: Asn1Type[] = [];
        const addConstrained = (t: Asn1Type) => {
            if (t.constraint !== null) constrained.push(t);
        };
        for (const module of this.modules) {
            for (const type of module.types.values()) this.walk(type, addConstrained);
        }
        for (const type of this.instanceTypes()) this.walk(type, addConstrained);
        checkContainedSubtypes(this.schema, constrained);
        // The text of the modules is no longer needed.
        for (const module of this.modules) {
            module.tokens = null;
        }
    }

    /**
     * The types that are in no module: parameterized types read for their uses, and the types in the
     * fields of parameterized classes read for theirs.
     */
    private instanceTypes(): Asn1Type[] {
        const types = [...this.instances.values()];
        for (const instance of [...this.classInstances.values()]) {
            for (const field of instance.fields) {
                if (field.type !== null) types.push(field.type);
                if (field.defaultType !== null) types.push(field.defaultType);
            }
        }
        return types;
    }

    /** "(lower..upper)" alone: other constraints (unions, extensible ranges, SIZE, FROM...) are left as text. */
    private resolveValueRange(type: Asn1Type): void {
        const text = type.constraint?.trim();
        if (text === undefined || text.length < 2 || !text.startsWith("(") || !text.endsWith(")")) return;
        const parts = text.substring(1, text.length - 1).split("..");
        if (parts.length !== 2) return;
        const minimum = this.tryBound(parts[0]!.trim(), "MIN", type);
        const maximum = this.tryBound(parts[1]!.trim(), "MAX", type);
        if (minimum === undefined || maximum === undefined) {
            return;
        }
        type.rangeMinimum = minimum;
        type.rangeMaximum = maximum;
        type.hasValueRange = true;
    }

    /** The bound; null for MIN or MAX; undefined if it is not understood. */
    private tryBound(text: string, unbounded: string, type: Asn1Type): bigint | null | undefined {
        if (text === unbounded) return null;
        // A named number of the type: INTEGER { low(0), high(9) } (low..high).
        const named = type.resolve()?.namedNumbers.find(n => n.name === text);
        if (named !== undefined) {
            return named.number;
        }
        const number = parseSignedInteger(text);
        if (number !== null) {
            return number;
        }
        if (text.length > 0 && isLower(text.charAt(0))) {
            const value = this.findValue(text, type.module)?.value.number ?? null;
            if (value !== null) {
                return value;
            }
        }
        return undefined;
    }

    // ---------------------------------------------------------------
    // Information objects and object sets.
    // ---------------------------------------------------------------

    // Every object, those written in place inside sets and other objects included.
    private readonly allObjects: Asn1Object[] = [];
    private readonly allSets: Asn1ObjectSet[] = [];

    // The same, to tell at once if one is there.
    private readonly knownObjects = new Set<Asn1Object>();
    private readonly knownSets = new Set<Asn1ObjectSet>();

    /** A class with a definition among the given modules, by the name written in a module. */
    private findClass(name: string, qualifier: string | null, module: Asn1Module): Asn1Class | null {
        if (qualifier !== null) {
            return this.schema.getModule(qualifier)?.classes.get(name) ?? null;
        }
        const own = module.classes.get(name);
        if (own !== undefined) {
            return own;
        }
        if (module.types.has(name)) {
            return null;
        }
        const from = module.imports.get(name);
        const imported = from !== undefined ? this.schema.getModule(from)?.classes.get(name) : undefined;
        if (imported !== undefined) {
            return imported;
        }
        // The classes every module has (X.681 annex A and B).
        return isBuiltinClass(name) ? this.schema._builtin.classes.get(name) ?? null : null;
    }

    /**
     * A class by the name written in a type that is part of a parameterized type: the class given
     * for a parameter, or a class of the modules.
     */
    private classIn(environment: Map<string, Asn1Argument> | null, name: string, qualifier: string | null,
        module: Asn1Module): Asn1Class | null {
        const given = qualifier === null ? environment?.get(name)?.class ?? null : null;
        return given ?? this.findClass(name, qualifier, module);
    }

    private readObjects(): void {
        const notSupported = (what: string, name: string, ex: unknown, module: Asn1Module, line: number, column: number) => {
            if (!(ex instanceof Asn1SchemaError)) throw ex;
            this.diagnostics.push(new Asn1Diagnostic(
                `${what} ${name} is not supported (${trimEnd(ex.message, ".")}): skipped.`, module.name, line, column));
        };
        // name{parameters} GOVERNOR ::= { ... }: a parameterized object or object set if the governor
        // is a class, or one of the parameters. A parameterized value otherwise.
        for (const module of this.modules) {
            for (const definition of [...module.parameterizedObjects.values()]) {
                if (this.findClass(definition.governor!, definition.governorModule, module) !== null ||
                    definition.governorModule === null && definition.parameters.some(p => p.name === definition.governor)) {
                    continue;
                }
                module.parameterizedObjects.delete(definition.name);
                const typeStart = definition.bodyStart - (definition.governorModule !== null ? 4 : 2);
                if (!definition.isSet && !module.parameterizedValues.has(definition.name)) {
                    // name{...} Type ::= { ... }: a parameterized value of a type, in braces.
                    const value = new Asn1ParameterizedType(definition.name, module, definition.parameters, typeStart);
                    value.line = definition.line;
                    value.column = definition.column;
                    module.parameterizedValues.set(definition.name, value);
                    continue;
                }
                if (definition.isSet && !module.parameterized.has(definition.name) && !module.types.has(definition.name)) {
                    // Name{...} Type ::= { ... }: a parameterized set of values of a type.
                    const valueSet = new Asn1ParameterizedType(definition.name, module, definition.parameters, typeStart);
                    valueSet.isValueSet = true;
                    valueSet.line = definition.line;
                    valueSet.column = definition.column;
                    module.parameterized.set(definition.name, valueSet);
                    continue;
                }
                this.diagnostics.push(new Asn1Diagnostic(
                    `Parameterized assignment ${definition.name} is not supported: skipped.`,
                    module.name, definition.line, definition.column));
            }
        }
        for (const module of this.modules) {
            // name CLASS ::= { ... } was read as a value: an object, if CLASS is a class.
            for (const value of [...module.values.values()].filter(v => v.bodyStart >= 0)) {
                let objectClass = this.findClass(value.type.referenceName!, value.type.referenceModule, module);
                if (objectClass === null && value.type.argumentsStart >= 0) {
                    // name CLASS{...} ::= { ... }: an object of a parameterized class.
                    try {
                        objectClass = this.classInstance(value.type.referenceName!, value.type.referenceModule, module,
                            value.type.argumentsStart, value.type.environment);
                    } catch (ex) {
                        module.values.delete(value.name);
                        module.unsupportedNames.add(value.name);
                        notSupported("Information object", value.name, ex, module, value.value.line, value.value.column);
                        continue;
                    }
                }
                if (objectClass === null) {
                    continue;
                }
                module.values.delete(value.name);
                try {
                    module.objects.set(value.name,
                        Asn1Parser.parseObjectAt(module, value.bodyStart, value.name, objectClass, this.diagnostics));
                } catch (ex) {
                    module.unsupportedNames.add(value.name);
                    notSupported("Information object", value.name, ex, module, value.value.line, value.value.column);
                }
            }
            for (const pending of module.pendingSets) {
                let objectClass = this.findClass(pending.governor, pending.governorModule, module);
                if (objectClass === null && pending.governorArguments >= 0) {
                    // Name CLASS{...} ::= { ... }: an object set of a parameterized class.
                    try {
                        objectClass = this.classInstance(pending.governor, null, module, pending.governorArguments, null);
                    } catch (ex) {
                        notSupported("Information object set", pending.name, ex, module, pending.line, pending.column);
                        continue;
                    }
                }
                if (objectClass === null) {
                    // A set of values of a type (X.680 16.6): the type with the set as a constraint.
                    const subtype = this.valueSetType(module, pending);
                    if (subtype !== null) {
                        subtype.name = pending.name;
                        module.types.set(pending.name, subtype);
                        module.unsupportedNames.delete(pending.name);
                        continue;
                    }
                    // Or a set of objects of a class that is not there.
                    this.diagnostics.push(new Asn1Diagnostic(
                        `Information object (set) ${pending.name} is not supported: skipped.`,
                        module.name, pending.line, pending.column));
                    continue;
                }
                try {
                    module.objectSets.set(pending.name,
                        Asn1Parser.parseObjectSetAt(module, pending.bodyStart, pending.name, objectClass, this.diagnostics));
                } catch (ex) {
                    notSupported("Information object set", pending.name, ex, module, pending.line, pending.column);
                }
            }
        }
        for (const module of this.modules) {
            for (const item of module.objects.values()) this.collect(item);
            for (const set of module.objectSets.values()) this.collectSet(set);
            module.pendingSets.length = 0;
            module.pendingSetNames.clear();
        }
    }

    // ---------------------------------------------------------------
    // Parameterized types (X.683).
    // ---------------------------------------------------------------

    // A parameterized type with what is given for its parameters: read once.
    private readonly instances = new Map<string, Asn1Type>();

    private expandParameterized(): void {
        const pending: Asn1Type[] = [];
        // For each one, the parameterized types it is used inside of, itself counted.
        const depths: number[] = [];
        const findAt = (root: Asn1Type, depth: number) => this.walk(root, t => {
            if (t.argumentsStart >= 0 && t.target === null && t.kind === Asn1TypeKind.Reference) {
                pending.push(t);
                depths.push(depth);
            }
        });
        const find = (root: Asn1Type) => findAt(root, 1);
        for (const module of this.modules) {
            for (const type of classTypes(module)) find(type);
            for (const type of module.types.values()) find(type);
            for (const value of module.values.values()) find(value.type);
        }
        for (const type of this.objectTypes()) find(type);
        for (let next = 0; next < pending.length; next++) {
            const use = pending[next]!;
            if (use.target !== null) {
                continue;
            }
            const name = use.referenceModule !== null ? `${use.referenceModule}.${use.referenceName}` : use.referenceName!;
            const definition = this.findNamed(name, use.module, m => m.parameterized);
            let reason = "";
            if (definition !== null) {
                if (this.instances.size >= maxExpansions) {
                    throw this.error(
                        `Parameterized types expanded more than ${maxExpansions} times: ${use.referenceName}{...} never ends.`, use);
                }
                if (depths[next]! > maxInstantiationDepth) {
                    throw this.error(
                        `Parameterized types used one in the other for more than ${maxInstantiationDepth} levels: ` +
                        `${use.referenceName}{...} never ends.`, use);
                }
                try {
                    const before = this.instances.size;
                    use.target = this.instantiate(use, definition);
                    if (this.instances.size > before) {
                        findAt(use.target, depths[next]! + 1); // the parameterized types it uses in turn
                    }
                    continue;
                } catch (ex) {
                    if (!(ex instanceof Asn1SchemaError)) throw ex;
                    reason = ` (${trimEnd(ex.message, ".")})`;
                }
            }
            this.warn(
                `Parameterized type ${use.referenceName}{...} is not supported${reason}: its values are kept as plain nodes.`, use);
            use.kind = Asn1TypeKind.OpenType;
            use.referenceName = null;
            use.referenceModule = null;
        }
    }

    // ---------------------------------------------------------------
    // Fields of classes as types, table constraints (X.681 14, X.682 10).
    // ---------------------------------------------------------------

    private readonly classFieldsDone = new Set<Asn1Type>();

    private resolveClassFields(): void {
        const found = new Set<Asn1Type>();
        const find = (root: Asn1Type) => this.walk(root, t => {
            if (t.classReference !== null) found.add(t);
        });
        for (const module of this.modules) {
            for (const type of classTypes(module)) find(type);
            for (const type of module.types.values()) find(type);
            for (const value of module.values.values()) find(value.type);
        }
        for (const type of this.objectTypes()) find(type);
        for (const type of this.instanceTypes()) find(type);
        for (const type of found) {
            if (this.classFieldsDone.has(type)) {
                continue;
            }
            this.classFieldsDone.add(type);
            let objectClass: Asn1Class | null;
            if (type.classArgumentsStart >= 0) {
                // CLASS{...}.&field: the parameterized class, with what is given for its parameters.
                try {
                    objectClass = this.classInstance(type.classReference!, type.classModule, type.module,
                        type.classArgumentsStart, type.environment);
                } catch (ex) {
                    if (!(ex instanceof Asn1SchemaError)) throw ex;
                    objectClass = null;
                }
            } else {
                objectClass = this.classIn(type.environment, type.classReference!, type.classModule, type.module);
            }
            if (objectClass !== null && type.environment?.has(type.classReference!) === true) {
                type.classReference = objectClass.name; // a parameter: the class given for it
            }
            const written = `${type.classReference}${type.classArgumentsStart >= 0 ? "{...}" : ""}.${type.classFieldPath}`;
            const field = objectClass?.getField(type.classFieldPath!) ?? null;
            if (field === null || field.kind !== Asn1FieldKind.Type && field.kind !== Asn1FieldKind.FixedTypeValue &&
                field.kind !== Asn1FieldKind.VariableTypeValue) {
                // A class that is not there, a field of a field, a set: an open type, as before.
                if (type.instanceOf === null) {
                    this.warn(`Information object class field ${written} is not supported: its values are kept as plain nodes.`, type);
                } else if (objectClass === null && type.classArgumentsStart < 0 &&
                    (this.findNamed(type.classModule !== null ? `${type.classModule}.${type.classReference}` : type.classReference!,
                        type.module, m => m.types) !== null ||
                        type.classModule === null && this.builtin(type.classReference!, type) !== null)) {
                    // The name of a type: X.681 annex C wants a class.
                    throw this.error(`INSTANCE OF needs an information object class: ${type.instanceOf} is a type.`, type);
                } else if (type.classFieldPath === "&id") {
                    // A class that is not there (of a module not given), or without &id and &Type.
                    this.warn(`INSTANCE OF ${type.instanceOf} is not supported: its values are kept as plain nodes.`, type);
                }
                type.definedBy = null;
                type.atComponents = null;
                continue;
            }
            type.classField = field;
            if (type.tableStart >= 0) {
                try {
                    type.objectSet = this.tableSet(type, objectClass!);
                } catch (ex) {
                    if (!(ex instanceof Asn1SchemaError)) throw ex;
                    this.warn(`The table constraint of ${written} is not supported (${trimEnd(ex.message, ".")}): ` +
                        "its values are kept as plain nodes.", type);
                }
            }
            if (type.objectSet === null) {
                type.definedBy = null;
                type.atComponents = null;
            }
            if (field.kind === Asn1FieldKind.FixedTypeValue) {
                // EXTENSION.&id: a value of the type of the field.
                type.kind = Asn1TypeKind.Reference;
                type.referenceName = written;
                type.target = field.type;
                type.definedBy = null;
                type.atComponents = null;
            }
        }
    }

    /** The object set of a table constraint: the one named, if it is one alone. */
    private tableSet(type: Asn1Type, objectClass: Asn1Class): Asn1ObjectSet {
        const set = Asn1Parser.parseObjectSetAt(type.module, type.tableStart, null, objectClass, this.diagnostics, type.environment);
        const same = this.theSetItIs(set);
        if (same === set) {
            this.collectSet(set);
        }
        return same;
    }

    /** { OtherSet } is OtherSet: the set a set written in place stands for, if it is one alone. */
    private theSetItIs(set: Asn1ObjectSet): Asn1ObjectSet {
        for (let guard = 0; guard < 100 && set.name === null && set.elements.length === 1 && set.elements[0]!.isPlain &&
            !set.isExtensible; guard++) {
            const only = set.elements[0]!;
            const other = only.set ?? (only.reference !== null ? this.findNamed(only.reference, set.module, m => m.objectSets) : null);
            if (other === null) {
                break;
            }
            set = other;
        }
        return set;
    }

    private readonly identities = new Map<object, number>();

    /** What tells an argument from another: two uses with the same arguments are one type. */
    private argumentKey(argument: Asn1Argument, use: Asn1Module): string {
        let thing: object | null = argument.object ?? argument.class;
        if (argument.type !== null) {
            // Through the parameters of the types it is written in, to the type first given.
            let type = argument.type;
            while (type.kind === Asn1TypeKind.Reference && type.target !== null && type.tag === null && type.constraint === null) {
                type = type.target;
            }
            if (type.kind === Asn1TypeKind.Reference && type.tag === null && type.constraint === null && type.argumentsStart < 0) {
                return `type ${type.module.name}:${type.referenceModule ?? ""}.${type.referenceName ?? ""}`;
            }
            if (type.kind !== Asn1TypeKind.Reference && type.tag === null && type.parsedComponents.length === 0 &&
                type.elementType === null && type.namedNumbers.length === 0) {
                // BOOLEAN, UTF8String (SIZE (1..8)): written again, it is the same type.
                return `plain ${type.module.name}:${type} ${type.constraint ?? ""}`;
            }
            thing = type;
        }
        if (thing === null) {
            // Values and object sets: as written, in the module they are written in.
            return `${use.name}:${argument.text}`;
        }
        let id = this.identities.get(thing);
        if (id === undefined) {
            id = this.identities.size;
            this.identities.set(thing, id);
        }
        return `#${id}`;
    }

    private keyOf(definition: Asn1ParameterizedType, parameters: Asn1Argument[], use: Asn1Module): string {
        return `${definition.module.name}.${definition.name}: ${parameters.map(a => this.argumentKey(a, use)).join(" , ")}`;
    }

    /** What a use gives for the parameters of a parameterized type, object or object set. */
    private readArguments(definition: Asn1ParameterizedType, use: Asn1Module, argumentsStart: number,
        environment: Map<string, Asn1Argument> | null): Asn1Argument[] {
        const schema = this.schema;
        const kinds: Asn1ParameterKind[] = [];
        const classes: (Asn1Class | null)[] = [];
        for (const parameter of definition.parameters) {
            const objectClass = parameter.governor !== null
                ? this.findClass(parameter.governor, parameter.governorModule, definition.module)
                : null;
            const lower = isLower(parameter.name.charAt(0));
            // Type:Name with a capital letter is a set of values of the type; not if the governor
            // comes from a module that is not given, where it can be a class.
            let unknown: boolean;
            if (parameter.governor !== null && parameter.governorModule === null) {
                const from = definition.module.imports.get(parameter.governor);
                unknown = from !== undefined && schema.getModule(from) === null;
            } else {
                unknown = parameter.governorModule !== null && schema.getModule(parameter.governorModule) === null;
            }
            classes.push(objectClass);
            kinds.push(
                !parameter.hasGovernor ? (lower ? Asn1ParameterKind.Unsupported : Asn1ParameterKind.Type) :
                objectClass !== null ? (lower ? Asn1ParameterKind.Object : Asn1ParameterKind.ObjectSet) :
                lower ? Asn1ParameterKind.Value :
                unknown ? Asn1ParameterKind.Unsupported : Asn1ParameterKind.ValueSet);
        }
        const given = Asn1Parser.parseArgumentsAt(use, argumentsStart, definition.parameters, kinds, classes, environment,
            (name, qualifier) => this.classIn(environment, name, qualifier, use), this.diagnostics);
        for (const argument of given) {
            if (argument.objectSet !== null) {
                argument.objectSet = this.theSetItIs(argument.objectSet);
            }
        }
        for (const argument of given) {
            if (argument.reference !== null) {
                argument.object = this.findNamed(argument.reference, use, m => m.objects);
                if (argument.object === null) {
                    throw new Asn1SchemaError(`${argument.reference} is not available.`, use.name, 0, 0);
                }
            }
        }
        // Sets and objects written in place for a parameter are read like the others.
        this.collectArguments(given);
        return given;
    }

    private collectArguments(given: Asn1Argument[]): void {
        for (const argument of given) {
            if (argument.objectSet !== null && !this.knownSets.has(argument.objectSet)) this.collectSet(argument.objectSet);
            if (argument.object !== null && argument.reference === null && !this.knownObjects.has(argument.object)) {
                this.collect(argument.object);
            }
        }
    }

    private static environmentOf(definition: Asn1ParameterizedType, given: Asn1Argument[]): Map<string, Asn1Argument> {
        const environment = new Map<string, Asn1Argument>();
        for (let i = 0; i < given.length; i++) {
            environment.set(definition.parameters[i]!.name, given[i]!);
        }
        return environment;
    }

    // ---------------------------------------------------------------
    // Parameterized classes and values (X.683).
    // ---------------------------------------------------------------

    // A parameterized class, or value, with what is given for its parameters: read once.
    private readonly classInstances = new Map<string, Asn1Class>();
    private readonly valueInstances = new Map<string, Asn1ValueAssignment>();

    /**
     * CLASS{...}: the parameterized class, read with what is given for its parameters. Null if no
     * parameterized class has that name.
     */
    private classInstance(name: string, qualifier: string | null, module: Asn1Module, argumentsStart: number,
        environment: Map<string, Asn1Argument> | null): Asn1Class | null {
        const definition = this.findNamed(qualifier !== null ? `${qualifier}.${name}` : name, module, m => m.parameterizedClasses);
        if (definition === null) {
            return null;
        }
        const given = this.readArguments(definition, module, argumentsStart, environment);
        const key = this.keyOf(definition, given, module);
        const known = this.classInstances.get(key);
        if (known !== undefined) {
            return known;
        }
        if (this.classInstances.size >= maxExpansions) {
            throw new Asn1SchemaError(`Parameterized classes expanded more than ${maxExpansions} times.`,
                module.name, definition.line, definition.column);
        }
        const instance = Asn1Parser.parseClassAt(definition.module, definition.bodyStart, definition.name,
            Resolver.environmentOf(definition, given), this.diagnostics);
        for (const field of instance.fields) {
            this.classifyField(field, definition.module);
        }
        this.classInstances.set(key, instance);
        return instance;
    }

    /**
     * name{...}: the parameterized value, read with what is given for its parameters. Null if no
     * parameterized value has that name.
     */
    private valueInstance(use: Asn1Value, module: Asn1Module): Asn1ValueAssignment | null {
        const definition = this.findNamed(use.text, module, m => m.parameterizedValues);
        if (definition === null) {
            return null;
        }
        const given = this.readArguments(definition, module, use.argumentsStart, use.environment);
        const key = this.keyOf(definition, given, module);
        const known = this.valueInstances.get(key);
        if (known !== undefined) {
            return known;
        }
        if (this.valueInstances.size >= maxExpansions) {
            throw this.errorAt(`Parameterized values expanded more than ${maxExpansions} times: ${use.text}{...} never ends.`,
                use, module);
        }
        const read = Asn1Parser.parseValueDefinitionAt(definition.module, definition.bodyStart,
            Resolver.environmentOf(definition, given), this.diagnostics);
        this.walk(read.type, t => this.linkReference(t));
        this.walk(read.type, t => this.expand(t));
        this.walk(read.type, t => this.finish(t));
        const instance = new Asn1ValueAssignment(definition.name, read.type, read.value, definition.module);
        this.valueInstances.set(key, instance);
        return instance;
    }

    /**
     * The value a name in a value stands for: a value of the modules, or a parameterized value with
     * what is given for its parameters.
     */
    private referencedValue(reference: Asn1Value, module: Asn1Module): Asn1ValueAssignment | null {
        return reference.argumentsStart >= 0 ? this.valueInstance(reference, module) : this.findValue(reference.text, module);
    }

    // ---------------------------------------------------------------
    // Parameterized objects and object sets (X.683).
    // ---------------------------------------------------------------

    // A parameterized object or object set with what is given for its parameters: read once.
    private readonly objectInstances = new Map<string, Asn1Object | Asn1ObjectSet>();
    private checkedSets = 0;

    /** Name{...} in the object sets read so far: the object or the set, read with what is given for the parameters. */
    private expandParameterizedObjects(): void {
        for (; this.checkedSets < this.allSets.length; this.checkedSets++) {
            const set = this.allSets[this.checkedSets]!;
            for (const element of set.elements.flatMap(e => [...e.all()])) {
                if (element.argumentsStart < 0 || element.object !== null || element.set !== null || element.reference === null) {
                    continue;
                }
                const definition = this.findNamed(element.reference, set.module, m => m.parameterizedObjects);
                if (definition === null) {
                    continue; // reported when the objects of the set are put together
                }
                if (this.objectInstances.size >= maxExpansions) {
                    throw new Asn1SchemaError(
                        `Parameterized objects expanded more than ${maxExpansions} times: ${element.reference}{...} never ends.`,
                        set.module.name, element.line, element.column);
                }
                try {
                    const given = this.readArguments(definition, set.module, element.argumentsStart, element.environment);
                    const environment = Resolver.environmentOf(definition, given);
                    const objectClass = this.classIn(environment, definition.governor!, definition.governorModule, definition.module);
                    if (objectClass === null) {
                        throw new Asn1SchemaError(`${definition.governor} is not a class.`, set.module.name, element.line, element.column);
                    }
                    const key = this.keyOf(definition, given, set.module);
                    let instance = this.objectInstances.get(key);
                    if (instance === undefined) {
                        if (definition.isSet) {
                            const read = Asn1Parser.parseObjectSetAt(definition.module, definition.bodyStart, null, objectClass,
                                this.diagnostics, environment);
                            this.collectSet(read);
                            instance = read;
                        } else {
                            const read = Asn1Parser.parseObjectAt(definition.module, definition.bodyStart, null, objectClass,
                                this.diagnostics, environment);
                            this.collect(read);
                            instance = read;
                        }
                        this.objectInstances.set(key, instance);
                    }
                    element.set = instance instanceof Asn1ObjectSet ? instance : null;
                    element.object = instance instanceof Asn1Object ? instance : null;
                } catch (ex) {
                    if (!(ex instanceof Asn1SchemaError)) throw ex;
                    this.diagnostics.push(new Asn1Diagnostic(
                        `Parameterized ${element.reference}{...} is not supported (${trimEnd(ex.message, ".")}): ` +
                        `left out of the object set${set.name !== null ? " " + set.name : ""}.`,
                        set.module.name, element.line, element.column));
                    element.reference = null;
                    element.argumentsStart = -1;
                    element.union = []; // nothing
                }
            }
        }
    }

    /**
     * The type, read with what the use gives for the parameters; the one already read, if the same
     * was given before.
     */
    private instantiate(use: Asn1Type, definition: Asn1ParameterizedType): Asn1Type {
        const given = this.readArguments(definition, use.module, use.argumentsStart, use.environment);
        const key = this.keyOf(definition, given, use.module);
        const known = this.instances.get(key);
        if (known !== undefined) {
            return known;
        }
        const environment = Resolver.environmentOf(definition, given);
        const instance = definition.isValueSet
            ? Asn1Parser.parseValueSetTypeAt(definition.module, definition.bodyStart, this.diagnostics, environment)
            : Asn1Parser.parseTypeAt(definition.module, definition.bodyStart, environment, this.diagnostics);
        instance.name = definition.name;
        instance.argumentNames = argumentNames(given);
        this.instances.set(key, instance);
        this.collectArguments(given);
        return instance;
    }

    /**
     * "Name Governor ::= { ... }" where the governor is a type that is there: the value set as a
     * type. Null if the governor is not a type (a class of a module not given, a name that is not
     * defined).
     */
    private valueSetType(module: Asn1Module, pending: Asn1PendingSet): Asn1Type | null {
        try {
            const type = Asn1Parser.parseValueSetTypeAt(module, pending.governorStart, this.diagnostics);
            let governor = type;
            while (governor.kind === Asn1TypeKind.Reference && governor.target !== null) {
                governor = governor.target;
            }
            if (governor.kind === Asn1TypeKind.Reference) {
                const found = this.lookup(governor);
                if (found === null || found.kind === Asn1TypeKind.OpenType) {
                    return null;
                }
            }
            return type;
        } catch (ex) {
            if (!(ex instanceof Asn1SchemaError)) throw ex;
            return null;
        }
    }

    private collect(item: Asn1Object): void {
        this.allObjects.push(item);
        this.knownObjects.add(item);
        for (const setting of item.settings) {
            if (setting.object !== null) this.collect(setting.object);
            if (setting.objectSet !== null) this.collectSet(setting.objectSet);
        }
    }

    private collectSet(set: Asn1ObjectSet): void {
        this.allSets.push(set);
        this.knownSets.add(set);
        for (const top of set.elements) {
            for (const element of top.all()) {
                if (element.object !== null && !this.knownObjects.has(element.object)) this.collect(element.object);
            }
        }
    }

    /** The types the objects give for their type fields. */
    private objectTypes(): Asn1Type[] {
        const types: Asn1Type[] = [];
        for (const item of this.allObjects) {
            for (const setting of item.settings) {
                if (setting.type !== null) types.push(setting.type);
            }
        }
        return types;
    }

    private findNamed<T>(name: string, module: Asn1Module, table: (module: Asn1Module) => Map<string, T>): T | null {
        const dot = name.indexOf(".");
        if (dot > 0) {
            const other = this.schema.getModule(name.substring(0, dot));
            return other !== null ? table(other).get(name.substring(dot + 1)) ?? null : null;
        }
        const local = table(module).get(name);
        if (local !== undefined) {
            return local;
        }
        const from = module.imports.get(name);
        const source = from !== undefined ? this.schema.getModule(from) : null;
        return source !== null ? table(source).get(name) ?? null : null;
    }

    /** References between objects and sets, the values of the fields, the objects of each set. */
    private linkObjects(): void {
        for (const item of this.allObjects) {
            for (const setting of item.settings) {
                if (setting.reference !== null) {
                    if (setting.field.kind === Asn1FieldKind.Object) {
                        setting.object = this.findNamed(setting.reference, item.module, m => m.objects);
                    } else {
                        setting.objectSet = this.findNamed(setting.reference, item.module, m => m.objectSets);
                    }
                    if (setting.object === null && setting.objectSet === null) {
                        // Not defined, skipped, or of a module that was not given.
                        this.diagnostics.push(new Asn1Diagnostic(
                            `${setting.reference}, given for &${setting.name}, is not available: the field is left empty.`,
                            item.module.name, setting.line, setting.column));
                    }
                } else if (setting.value !== null && (setting.field.kind === Asn1FieldKind.FixedTypeValue ||
                    setting.field.kind === Asn1FieldKind.VariableTypeValue)) {
                    this.resolveSetting(item, setting);
                }
            }
        }
        const done = new Set<Asn1ObjectSet>();
        for (const set of this.allSets) {
            this.flatten(set, done, new Set());
        }
    }

    private resolveSetting(item: Asn1Object, setting: Asn1FieldSetting): void {
        // The type of the value: the one of the field, or the one the object gives for the field
        // that holds it.
        const type = (setting.field.kind === Asn1FieldKind.FixedTypeValue
            ? setting.field.type?.resolve()
            : item.get(setting.field.typeField!)?.type?.resolve()) ?? null;
        const value = setting.value!;
        try {
            if (type?.kind === Asn1TypeKind.ObjectIdentifier || type?.kind === Asn1TypeKind.RelativeOid) {
                value.objectIdentifier ??= this.oid(value, item.module, new Set(), type.kind === Asn1TypeKind.RelativeOid);
            } else if (type?.kind === Asn1TypeKind.Integer || type?.kind === Asn1TypeKind.Enumerated) {
                value.number ??= this.integerValue(value, item.module, new Set(), type);
            }
        } catch (ex) {
            if (!(ex instanceof MissingModuleValue)) throw ex;
            // Reported by the missing module diagnostic.
        }
    }

    private objectsInSets = 0;

    // What each object gives for the UNIQUE field of its class: looked for once.
    private readonly uniqueValues = new Map<Asn1Object, Asn1Value | null>();

    private flatten(set: Asn1ObjectSet, done: Set<Asn1ObjectSet>, visiting: Set<Asn1ObjectSet>): Asn1Object[] {
        if (done.has(set)) {
            return set.objects;
        }
        if (visiting.has(set)) {
            throw new Asn1SchemaError(`Object set ${set.name} refers back to itself.`, set.module.name, set.line, set.column);
        }
        visiting.add(set);
        if (visiting.size > maxSetNesting) {
            // Each set is read inside the one that includes it: the stack of the process has an end.
            throw new Asn1SchemaError(
                `Object sets that include other object sets, more than ${maxSetNesting} levels: ${set.name ?? "a set"} never ends.`,
                set.module.name, set.line, set.column);
        }
        const objects: Asn1Object[] = [];
        const seen = new Set<Asn1Object>();
        for (const element of set.elements) {
            for (const item of this.evaluate(element, set, done, visiting)) {
                if (item.class !== set.class) {
                    throw new Asn1SchemaError(
                        `${item.name ?? "An object"} is of class ${item.class.name}, not ${set.class.name}.`,
                        set.module.name, element.line, element.column);
                }
                if (!seen.has(item)) {
                    seen.add(item);
                    objects.push(item);
                }
            }
        }
        // A set can include another, which includes another: each one lists all its objects, and a
        // chain of them takes a memory that grows with the square of its length.
        this.objectsInSets += objects.length;
        if (this.objectsInSets > maxObjectsInSets) {
            throw new Asn1SchemaError(
                `The object sets hold more than ${maxObjectsInSets} objects in all.`, set.module.name, set.line, set.column);
        }
        set.objects = objects;
        visiting.delete(set);
        done.add(set);
        return objects;
    }

    /**
     * The objects of an element of a set: an object, the objects of a set, or those of the elements
     * it is made of, joined (UNION), in common (INTERSECTION), taken away (EXCEPT).
     */
    private evaluate(element: Asn1ObjectSetElement, set: Asn1ObjectSet, done: Set<Asn1ObjectSet>,
        visiting: Set<Asn1ObjectSet>): Asn1Object[] {
        let result: Asn1Object[] = [];
        const leftOut = set.name !== null ? " " + set.name : "";
        const seen = new SameObjects(this.uniqueValues);
        const add = (item: Asn1Object) => {
            if (!seen.has(item)) {
                result.push(item);
                seen.add(item);
            }
        };
        if (element.allOfClass) {
            // ALL: the objects of the class that have a name in the modules given. Others can be met
            // too: the set is open, like one with "...".
            for (const item of this.allObjects) {
                if (item.name !== null && item.class === set.class) add(item);
            }
            set.isExtensible = true;
        } else if (element.union !== null) {
            for (const part of element.union) {
                for (const item of this.evaluate(part, set, done, visiting)) add(item);
            }
        } else if (element.intersection !== null) {
            result = this.evaluate(element.intersection[0]!, set, done, visiting);
            for (const part of element.intersection.slice(1)) {
                const other = new SameObjects(this.uniqueValues, this.evaluate(part, set, done, visiting));
                result = result.filter(o => other.has(o));
            }
        } else if (element.object !== null) {
            result.push(element.object);
        } else if (element.set !== null) {
            pushAll(result, this.flatten(element.set, done, visiting));
            set.isExtensible ||= element.set.isExtensible;
        } else {
            const named = element.argumentsStart < 0 ? this.findNamed(element.reference!, set.module, m => m.objects) : null;
            const inner = element.argumentsStart < 0 && named === null
                ? this.findNamed(element.reference!, set.module, m => m.objectSets)
                : null;
            if (named !== null) {
                const fieldKind = element.field !== null ? named.class.getField(element.field)?.kind : undefined;
                if (element.field === null) {
                    result.push(named);
                } else if (fieldKind !== Asn1FieldKind.Object && fieldKind !== Asn1FieldKind.ObjectSet) {
                    this.diagnostics.push(new Asn1Diagnostic(
                        `${element.reference}.&${element.field} is not an object or an object set: left out of the object set${leftOut}.`,
                        set.module.name, element.line, element.column));
                } else {
                    const given = named.get(element.field);
                    if (given !== null) {
                        // object.&field: the object, or the objects of the set, given for the field.
                        if (given.object !== null) result.push(given.object);
                        if (given.objectSet !== null) pushAll(result, this.flatten(given.objectSet, done, visiting));
                    }
                }
            } else if (inner !== null) {
                pushAll(result, this.flatten(inner, done, visiting));
                set.isExtensible ||= inner.isExtensible; // objects not listed can be met in it too
            } else {
                // Not defined, skipped, or of a module that was not given.
                this.diagnostics.push(new Asn1Diagnostic(
                    `${element.reference}${element.argumentsStart >= 0 ? "{...}" : ""} is not available: ` +
                    `left out of the object set${leftOut}.`,
                    set.module.name, element.line, element.column));
            }
        }
        if (element.except !== null) {
            const without = new SameObjects(this.uniqueValues, this.evaluate(element.except, set, done, visiting));
            result = result.filter(o => !without.has(o));
        }
        return result;
    }

    /**
     * X.681 9.9, 9.11: a field followed by the name of a class is an object field (lower case) or an
     * object set field (upper case).
     */
    private classifyField(field: Asn1ClassField, module: Asn1Module): void {
        const reference = field.type;
        if (reference === null || reference.kind !== Asn1TypeKind.Reference || reference.tag !== null) {
            return;
        }
        const name = reference.referenceName!;
        const found = this.findClass(name, reference.referenceModule, module);
        if (found === null) {
            return;
        }
        field.kind = field.kind === Asn1FieldKind.ValueSet ? Asn1FieldKind.ObjectSet : Asn1FieldKind.Object;
        field.className = name;
        field.class = found;
        field.type = null;
    }

    /** Visits a type and the types inside it (not through references), once per pass. */
    private walk(root: Asn1Type, action: (type: Asn1Type) => void): void {
        const stack = [root];
        const seen = new Set<Asn1Type>();
        while (stack.length > 0) {
            const t = stack.pop()!;
            if (seen.has(t)) continue;
            seen.add(t);
            action(t);
            for (const c of t.parsedComponents) {
                stack.push(c.type);
            }
            for (const c of t.components) {
                stack.push(c.type);
            }
            if (t.elementType !== null) stack.push(t.elementType);
            if (t.contained !== null) stack.push(t.contained);
            if (t.kind === Asn1TypeKind.Reference && t.target !== null && t.target.name === null) stack.push(t.target);
        }
    }

    // --- 1. References ---

    private linkReference(type: Asn1Type): void {
        if (type.kind !== Asn1TypeKind.Reference || type.target !== null) {
            return;
        }
        if (type.selection !== null) {
            type.target = this.selected(type);
            return;
        }
        type.target = this.lookup(type);
    }

    /**
     * identifier < Type (X.680 30): the type of that alternative of the CHOICE, with its tag. An
     * open type if the CHOICE can't be resolved.
     */
    private selected(type: Asn1Type): Asn1Type {
        this.walk(type.selectionOf!, t => this.linkReference(t));
        let choice = type.selectionOf;
        for (let guard = 0; choice !== null && choice.kind === Asn1TypeKind.Reference && guard < 1000; guard++) {
            choice = choice.target;
        }
        if (choice === null || choice.kind === Asn1TypeKind.OpenType || choice.kind === Asn1TypeKind.Reference) {
            return unsupported(type.referenceName!, type); // of a module not given: reported there
        }
        if (choice.kind !== Asn1TypeKind.Choice) {
            throw this.error(`${type.selectionOf} is not a CHOICE: ${type.referenceName} selects nothing.`, type);
        }
        const alternative = choice.parsedComponents.find(c => c.name === type.selection);
        if (alternative === undefined) {
            throw this.error(`${type.selection} is not an alternative of ${type.selectionOf}.`, type);
        }
        return alternative.type;
    }

    private lookup(reference: Asn1Type): Asn1Type | null {
        const module = reference.module;
        const name = reference.referenceName!;
        if (reference.referenceModule !== null) {
            const other = this.schema.getModule(reference.referenceModule);
            if (other === null) {
                this.warn(`Module ${reference.referenceModule} is not given: ${reference.referenceModule}.${name} can't be resolved.`,
                    reference);
                return null;
            }
            const t = other.types.get(name);
            if (t === undefined) {
                throw this.error(`Type ${name} is not defined in module ${other.name}.`, reference);
            }
            return t;
        }
        const local = module.types.get(name);
        if (local !== undefined) {
            return local;
        }
        if (module.unsupportedNames.has(name)) {
            return unsupported(name, reference);
        }
        const from = module.imports.get(name);
        if (from !== undefined) {
            const other = this.schema.getModule(from);
            if (other === null) {
                return null; // reported once per module
            }
            const imported = other.types.get(name);
            if (imported !== undefined) {
                return imported;
            }
            if (other.unsupportedNames.has(name) || isBuiltinClass(name)) {
                return unsupported(name, reference);
            }
            const builtinImported = this.builtin(name, reference);
            if (builtinImported === null) {
                throw this.error(`Type ${name} is imported from ${from}, but ${from} doesn't define it.`, reference);
            }
            return builtinImported;
        }
        if (isBuiltinClass(name)) {
            return unsupported(name, reference); // built-in information object classes (X.681 annex A, B)
        }
        const found = this.builtin(name, reference);
        if (found === null) {
            throw this.error(`Type ${name} is not defined.`, reference);
        }
        return found;
    }

    /** Useful and character string types written as type references (X.680 41, 45, 46, 47). */
    private builtin(name: string, at: Asn1Type): Asn1Type | null {
        const universal = builtinTypes.get(name);
        if (universal === undefined) {
            return null;
        }
        const type = new Asn1Type(timeTypes.has(universal) ? Asn1TypeKind.Time : Asn1TypeKind.CharacterString,
            at.module, at.line, at.column);
        type.universalType = universal;
        type.name = name;
        return type;
    }

    // --- 2. COMPONENTS OF, automatic tagging ---

    private expand(type: Asn1Type): void {
        if (type.kind !== Asn1TypeKind.Sequence && type.kind !== Asn1TypeKind.Set && type.kind !== Asn1TypeKind.Choice) {
            return;
        }
        if (this.expanded.has(type)) {
            return;
        }
        if (this.expanding.has(type)) {
            throw this.error("COMPONENTS OF refers back to the type itself.", type);
        }
        this.expanding.add(type);
        const components: Asn1Component[] = [];
        for (const c of type.parsedComponents) {
            if (c.componentsOf === null) {
                components.push(c);
                continue;
            }
            const of = c.componentsOf.resolve();
            if (of === null) {
                this.warn("COMPONENTS OF a type that can't be resolved: no components included.", c.componentsOf);
                continue;
            }
            if (of.kind !== type.kind) {
                const kind = enumName(Asn1TypeKind, type.kind);
                throw this.error(`COMPONENTS OF in a ${kind} must refer to a ${kind}.`, c.componentsOf);
            }
            if (++this.expandDepth > maxExpandDepth) {
                throw this.error(`COMPONENTS OF nested more than ${maxExpandDepth} levels.`, c.componentsOf);
            }
            this.expand(of);
            this.expandDepth--;
            // X.690 25.5: only the root components are included, as copies (they may be re-tagged).
            for (const included of of.components) {
                if (!included.isExtensionAddition) {
                    // A type can include another twice over, which includes another twice over: the
                    // components double at every level.
                    if (components.length >= maxComponents) {
                        throw this.error(`A type with COMPONENTS OF can't have more than ${maxComponents} components.`, type);
                    }
                    components.push(included.with(included.type.clone(), c.isExtensionAddition));
                }
            }
        }
        if (components.length > maxComponents && type.parsedComponents.some(c => c.componentsOf !== null)) {
            throw this.error(`A type with COMPONENTS OF can't have more than ${maxComponents} components.`, type);
        }
        // X.680 25.3: AUTOMATIC TAGS tags the components [0], [1]... if none of the root components
        // written in this type has a tag.
        if (type.module.tagDefault === Asn1TagDefault.Automatic &&
            !type.parsedComponents.some(c => c.componentsOf === null && !c.isExtensionAddition && c.type.tag !== null)) {
            let number = 0;
            const ordered = [...components.filter(c => !c.isExtensionAddition), ...components.filter(c => c.isExtensionAddition)];
            for (const c of ordered) {
                const tagged = c.type.tag !== null ? c.type.clone() : c.type;
                if (tagged !== c.type) c.type = tagged;
                tagged.tag = Tag.context(number++);
                tagged.writtenTagMode = null;
                tagged.tagMode = null;
            }
        }
        // COMPONENTS OF can bring in a second component without a name: it is named as one written here.
        nameUnnamed(components);
        type.components = components;
        // The types written inside the components, while this one is still being expanded: one that
        // includes the components of this type would hold itself, and be expanded without end.
        for (const c of components) {
            this.expandInside(c.type);
        }
        this.expanding.delete(type);
        this.expanded.add(type);
    }

    /**
     * Expands the SEQUENCE, SET or CHOICE written inside a type: the type itself, or what its
     * elements or its contents are. Not through references.
     */
    private expandInside(inside: Asn1Type | null): void {
        let type = inside;
        while (type !== null && type.kind !== Asn1TypeKind.Reference) {
            if (type.kind === Asn1TypeKind.Sequence || type.kind === Asn1TypeKind.Set || type.kind === Asn1TypeKind.Choice) {
                this.expand(type);
                return;
            }
            type = type.elementType ?? type.contained;
        }
    }

    /**
     * Reads the DEFAULT values that are read as data is (those of the structured types), as decoding
     * does the first time one is needed: one that holds its own component, absent, is found now.
     */
    private checkDefaultNesting(type: Asn1Type): void {
        for (const c of type.components) {
            if (c.defaultValue !== null && isStructuredDefault(c.type.resolve())) {
                readDefault(c, this.schema);
            }
        }
    }

    // --- 3. Tag modes, named numbers ---

    private finish(type: Asn1Type): void {
        if (type.tag !== null && type.tagMode === null) {
            const choiceLike = isUntaggedChoiceLike(type);
            if (type.writtenTagMode === Asn1TagMode.Implicit && choiceLike) {
                this.warn("IMPLICIT can't be used on an untagged CHOICE, ANY or open type (X.680 31.2.9): taken as EXPLICIT.", type);
                type.tagMode = Asn1TagMode.Explicit;
            } else if (type.writtenTagMode !== null) {
                type.tagMode = type.writtenTagMode;
            } else {
                // X.680 31.2.7: in IMPLICIT and AUTOMATIC modules, tags are implicit unless the tagged
                // type is an untagged CHOICE, ANY or open type.
                type.tagMode = type.module.tagDefault === Asn1TagDefault.Explicit || choiceLike
                    ? Asn1TagMode.Explicit
                    : Asn1TagMode.Implicit;
            }
        }
        if (type.module.extensibilityImplied &&
            (type.kind === Asn1TypeKind.Sequence || type.kind === Asn1TypeKind.Set || type.kind === Asn1TypeKind.Choice ||
                type.kind === Asn1TypeKind.Enumerated)) {
            type.isExtensible = true;
        }
        if (type.namedNumbers.length > 0) {
            this.resolveNamedNumbers(type);
            if (type.kind === Asn1TypeKind.BitString) {
                // The number of a bit is its place in the string: a value with the bit set has all
                // the octets before it.
                for (const bit of type.namedNumbers) {
                    if (bit.number < 0n || bit.number > BigInt(maxNamedBit)) {
                        throw this.error(`${bit.name}: the number of a named bit must be from 0 to ${maxNamedBit}.`, type);
                    }
                }
            }
        }
    }

    private readonly checkedChoices = new Set<Asn1Type>();

    private checkChoiceNesting(type: Asn1Type): void {
        if (type.kind === Asn1TypeKind.Choice) {
            this.checkChoice(type, new Set(), type);
        }
    }

    /** Follows the alternatives that are untagged CHOICEs (directly or through references). */
    private checkChoice(choice: Asn1Type, path: Set<Asn1Type>, root: Asn1Type): void {
        if (this.checkedChoices.has(choice)) return;
        if (path.has(choice)) {
            throw this.error("A CHOICE can't be an alternative of itself without a tag.", root);
        }
        path.add(choice);
        if (path.size > maxChoiceNesting) {
            throw this.error(`Untagged CHOICEs nested more than ${maxChoiceNesting} levels.`, root);
        }
        for (const alternative of choice.components) {
            let t: Asn1Type | null = alternative.type;
            for (let guard = 0; t !== null && t.tag === null && guard < 1000; guard++) {
                if (t.kind === Asn1TypeKind.Choice) {
                    this.checkChoice(t, path, root);
                    break;
                }
                t = t.kind === Asn1TypeKind.Reference ? t.target : null;
            }
        }
        path.delete(choice);
        this.checkedChoices.add(choice);
    }

    private resolveNamedNumbers(type: Asn1Type): void {
        const used = new Set<bigint>();
        for (const n of type.namedNumbers) {
            if (n.value === null) continue;
            let number: bigint | null;
            try {
                number = this.integerValue(n.value, type.module, new Set());
            } catch (ex) {
                if (!(ex instanceof MissingModuleValue)) throw ex;
                number = null;
            }
            if (number === null && n.value.kind === Asn1ValueKind.Identifier && this.fromMissingModule(n.value.text, type.module)) {
                this.warn(`${n.name}: ${n.value} comes from a module that is not given: numbered 0.`, type);
                number = 0n;
            }
            if (number === null) {
                throw this.error(`${n.name}: ${n.value} is not an INTEGER value.`, type);
            }
            n.number = number;
            used.add(number);
        }
        // X.680 20.3: ENUMERATED items without a number get the lowest numbers not used.
        let next = 0n;
        let maxRoot = -1n;
        for (const u of used) {
            if (u > maxRoot) maxRoot = u;
        }
        for (const n of type.namedNumbers) {
            if (n.value !== null) continue;
            if (n.isExtensionAddition && maxRoot + 1n > next) {
                next = maxRoot + 1n;
            }
            while (used.has(next)) next++;
            n.number = next;
            used.add(next);
            if (!n.isExtensionAddition && next > maxRoot) maxRoot = next;
        }
    }

    // --- 4. Values ---

    private readonly resolved = new Set<Asn1ValueAssignment>();

    private resolveValueAssignment(assignment: Asn1ValueAssignment, visiting: Set<Asn1ValueAssignment>): void {
        if (this.resolved.has(assignment)) {
            return;
        }
        if (visiting.has(assignment)) {
            throw this.errorAt(`Value ${assignment.name} refers back to itself.`, assignment.value, assignment.module);
        }
        visiting.add(assignment);
        if (visiting.size > maxValueNesting) {
            visiting.delete(assignment);
            throw this.errorAt(
                `Values that refer to other values, more than ${maxValueNesting} levels: ${assignment.name} never ends.`,
                assignment.value, assignment.module);
        }
        try {
            const type = assignment.type.resolve();
            const value = assignment.value;
            if (type?.kind === Asn1TypeKind.ObjectIdentifier || type?.kind === Asn1TypeKind.RelativeOid) {
                value.objectIdentifier ??= this.oid(value, assignment.module, visiting, type.kind === Asn1TypeKind.RelativeOid);
            } else if (type?.kind === Asn1TypeKind.Integer || type?.kind === Asn1TypeKind.Enumerated) {
                value.number ??= this.integerValue(value, assignment.module, visiting, type);
            }
        } catch (ex) {
            if (!(ex instanceof MissingModuleValue)) throw ex;
            // Reported by the missing module diagnostic: objectIdentifier and number stay null.
        } finally {
            visiting.delete(assignment);
            this.resolved.add(assignment);
        }
    }

    /** True if the name is imported from a module that was not given (or is Module.value of one). */
    private fromMissingModule(name: string, module: Asn1Module): boolean {
        const dot = name.indexOf(".");
        if (dot > 0) {
            return this.schema.getModule(name.substring(0, dot)) === null;
        }
        const from = module.imports.get(name);
        return !module.values.has(name) && from !== undefined && this.schema.getModule(from) === null;
    }

    private findValueOrThrow(at: Asn1Value, name: string, module: Asn1Module): Asn1ValueAssignment {
        const found = this.findValue(name, module);
        if (found !== null) return found;
        if (this.fromMissingModule(name, module)) throw new MissingModuleValue();
        throw this.errorAt(`Value ${name} is not defined.`, at, module);
    }

    private resolveDefaults(type: Asn1Type): void {
        for (const c of type.components) {
            const value = c.defaultValue;
            if (value === null || value.number !== null) continue;
            const t = c.type.resolve();
            if (t?.kind === Asn1TypeKind.Integer || t?.kind === Asn1TypeKind.Enumerated) {
                value.number = this.integerValue(value, type.module, new Set(), t);
            } else if (t?.kind === Asn1TypeKind.ObjectIdentifier &&
                (value.kind === Asn1ValueKind.Braces || value.kind === Asn1ValueKind.Identifier)) {
                value.objectIdentifier = this.tryOid(value, type.module, true);
            } else if (isStructuredDefault(t)) {
                this.linkReferences(value, type.module, 0);
            }
        }
    }

    /** The names in a DEFAULT value that are value assignments: what they refer to is kept with them. */
    private linkReferences(value: Asn1Value, module: Asn1Module, depth: number): void {
        if (depth > maxValueNesting) return;
        if (value.kind === Asn1ValueKind.Identifier) {
            const assignment = value.referenced === null && value.argumentsStart < 0 ? this.findValue(value.text, module) : null;
            if (assignment !== null) {
                this.resolveValueAssignment(assignment, new Set());
                value.referenced = assignment;
                this.linkReferences(assignment.value, assignment.module, depth + 1);
            }
            return;
        }
        for (const inner of value.elements) {
            this.linkReferences(inner, module, depth + 1);
        }
    }

    /** INTEGER value: a number, a named number of the type, or a reference to an INTEGER value. */
    private integerValue(value: Asn1Value, module: Asn1Module, visiting: Set<Asn1ValueAssignment>,
        type: Asn1Type | null = null): bigint | null {
        if (value.number !== null) return value.number;
        if (value.kind !== Asn1ValueKind.Identifier) return null;
        const named = type?.namedNumbers.find(n => n.name === value.text);
        if (named !== undefined) {
            return named.value !== null ? this.integerValue(named.value, module, visiting) : named.number;
        }
        const assignment = this.referencedValue(value, module);
        if (assignment === null) return null;
        this.resolveValueAssignment(assignment, visiting);
        return assignment.value.number;
    }

    private findValue(name: string, module: Asn1Module): Asn1ValueAssignment | null {
        return this.findNamed(name, module, m => m.values);
    }

    private tryOid(value: Asn1Value, module: Asn1Module, allowReferences: boolean): string | null {
        try {
            return this.oid(value, module, allowReferences ? new Set() : null, false);
        } catch (ex) {
            if (ex instanceof Asn1SchemaError || ex instanceof MissingModuleValue) {
                return null;
            }
            throw ex;
        }
    }

    /** The OBJECT IDENTIFIER a value assignment was resolved to; throws if it has none. */
    private oidOf(target: Asn1ValueAssignment, name: string, at: Asn1Value, module: Asn1Module): string {
        const found = target.value.objectIdentifier;
        if (found !== null) {
            return found;
        }
        if (fromUnresolved(target)) {
            throw new MissingModuleValue();
        }
        throw this.errorAt(`${name} is not an OBJECT IDENTIFIER value.`, at, module);
    }

    /**
     * OBJECT IDENTIFIER value { ... } (X.680 32.3): numbers, name(number), well-known names, a
     * reference to another OBJECT IDENTIFIER as first component.
     */
    private oid(value: Asn1Value, module: Asn1Module, visiting: Set<Asn1ValueAssignment> | null, relative: boolean): string {
        if (value.kind === Asn1ValueKind.Identifier && visiting !== null) {
            // oid-value ::= other-oid-value
            let target: Asn1ValueAssignment | null;
            if (value.argumentsStart >= 0) {
                target = this.valueInstance(value, module);
                if (target === null) {
                    throw this.errorAt(`Parameterized value ${value.text}{...} is not defined.`, value, module);
                }
            } else {
                target = this.findValueOrThrow(value, value.text, module);
            }
            this.resolveValueAssignment(target, visiting);
            return this.oidOf(target, value.text, value, module);
        }
        if (value.kind !== Asn1ValueKind.Braces) {
            throw this.errorAt(`Expected an OBJECT IDENTIFIER value, found ${value}.`, value, module);
        }
        const arcs: bigint[] = [];
        for (let i = 0; i < value.elements.length; i++) {
            const e = value.elements[i]!;
            if (e.kind === Asn1ValueKind.Integer && e.number !== null && e.number >= 0n) {
                arcs.push(e.number);
                continue;
            }
            if (e.kind !== Asn1ValueKind.Identifier) {
                throw this.errorAt(`Invalid OBJECT IDENTIFIER component ${e}.`, e, module);
            }
            if (e.writtenNumber !== null) {
                arcs.push(e.writtenNumber);
                continue;
            }
            // name{...}: a parameterized value with what is given for its parameters, written here
            // (the braces are the next element) or given for a parameter. First, it can be an OBJECT
            // IDENTIFIER the others follow; anywhere, an INTEGER.
            let use = e.argumentsStart >= 0 ? e : null;
            const given = i + 1 < value.elements.length ? value.elements[i + 1]! : null;
            if (use === null && given !== null && given.kind === Asn1ValueKind.Braces && given.bracesStart >= 0 &&
                this.findNamed(e.text, module, m => m.parameterizedValues) !== null) {
                use = new Asn1Value(Asn1ValueKind.Identifier, e.text, e.line, e.column);
                use.argumentsStart = given.bracesStart;
                use.environment = given.environment;
                i++;
            }
            if (use !== null && visiting !== null) {
                const instance = this.valueInstance(use, module);
                if (instance === null) {
                    throw this.errorAt(`Parameterized value ${e.text}{...} is not defined.`, e, module);
                }
                this.resolveValueAssignment(instance, visiting);
                const start = instance.value.objectIdentifier;
                const one = instance.value.number;
                if (arcs.length === 0 && start !== null) {
                    pushAll(arcs, start.split(".").map(BigInt));
                } else if (one !== null && one >= 0n) {
                    arcs.push(one);
                } else {
                    throw this.errorAt(`${e.text}{...} is not an INTEGER value.`, e, module);
                }
                continue;
            }
            if (e.elements.length === 1) {
                // name(valuereference)
                const number = this.integerValue(e.elements[0]!, module, visiting ?? new Set());
                if (number === null) {
                    throw this.errorAt(`${e.elements[0]} is not an INTEGER value.`, e, module);
                }
                arcs.push(number);
                continue;
            }
            const root = !relative && arcs.length === 0 ? wellKnownRoot(e.text) : null;
            if (root !== null) {
                arcs.push(BigInt(root));
                continue;
            }
            const second = !relative && arcs.length === 1 ? wellKnownSecond(arcs[0]!, e.text) : null;
            if (second !== null) {
                arcs.push(BigInt(second));
                continue;
            }
            if (i === 0 && visiting !== null) {
                if (this.findValue(e.text, module) === null && this.fromMissingModule(e.text, module)) {
                    throw new MissingModuleValue();
                }
                const target = this.findValueOrThrow(e, e.text, module);
                this.resolveValueAssignment(target, visiting);
                pushAll(arcs, this.oidOf(target, e.text, e, module).split(".").map(BigInt));
                continue;
            }
            const numberValue = visiting !== null ? this.findValue(e.text, module) : null;
            if (visiting !== null && numberValue !== null) {
                this.resolveValueAssignment(numberValue, visiting);
                if (numberValue.value.number !== null) {
                    arcs.push(numberValue.value.number);
                    continue;
                }
            }
            if (this.fromMissingModule(e.text, module)) {
                throw new MissingModuleValue();
            }
            throw this.errorAt(`Unknown OBJECT IDENTIFIER component ${e.text}.`, e, module);
        }
        if (arcs.length === 0 || !relative && arcs.length < 2) {
            throw this.errorAt("An OBJECT IDENTIFIER needs at least two components.", value, module);
        }
        // A value can start with another, which starts with another: each one is written whole, and
        // a chain of them takes a memory that grows with the square of its length.
        if (arcs.length > maxOidComponents) {
            throw this.errorAt(`An OBJECT IDENTIFIER value of more than ${maxOidComponents} components is not supported.`, value, module);
        }
        // What no encoding can hold.
        if (arcs.some(a => a > maxOidComponent)) {
            throw this.errorAt(`${relative ? "RELATIVE-OID" : "OBJECT IDENTIFIER"} arc too large (maximum 64 octets).`, value, module);
        }
        return arcs.join(".");
    }

    private warn(message: string, at: Asn1Type): void {
        this.diagnostics.push(new Asn1Diagnostic(message, at.module.name, at.line, at.column));
    }

    private error(message: string, at: Asn1Type): Asn1SchemaError {
        return new Asn1SchemaError(message, at.module.name, at.line, at.column);
    }

    private errorAt(message: string, at: Asn1Value, module: Asn1Module): Asn1SchemaError {
        return new Asn1SchemaError(message, module.name, at.line, at.column);
    }
}

/** A value depends on a module that was not given: it stays unresolved (null). */
class MissingModuleValue extends Error {
}

const maxChoiceNesting = 100;

// A value that refers to a value that refers to a value: how far it is followed. A parameterized
// value can refer to itself with other arguments, and never end.
const maxValueNesting = 100;

const builtinTypes = new Map<string, UniversalTypes>([
    ["UTF8String", UniversalTypes.Utf8String],
    ["NumericString", UniversalTypes.NumericString],
    ["PrintableString", UniversalTypes.PrintableString],
    ["TeletexString", UniversalTypes.T61String],
    ["T61String", UniversalTypes.T61String],
    ["VideotexString", UniversalTypes.VideotexString],
    ["IA5String", UniversalTypes.IA5String],
    ["GraphicString", UniversalTypes.GraphicString],
    ["VisibleString", UniversalTypes.VisibleString],
    ["ISO646String", UniversalTypes.VisibleString],
    ["GeneralString", UniversalTypes.GeneralString],
    ["UniversalString", UniversalTypes.UniversalString],
    ["BMPString", UniversalTypes.BmpString],
    ["ObjectDescriptor", UniversalTypes.ObjectDescriptor],
    ["UTCTime", UniversalTypes.UtcTime],
    ["GeneralizedTime", UniversalTypes.GeneralizedTime],
    ["DATE", UniversalTypes.Date],
    ["TIME-OF-DAY", UniversalTypes.TimeOfDay],
    ["DATE-TIME", UniversalTypes.DateTime],
    ["DURATION", UniversalTypes.Duration],
    ["TIME", UniversalTypes.Time],
]);

const timeTypes = new Set<UniversalTypes>([
    UniversalTypes.UtcTime, UniversalTypes.GeneralizedTime, UniversalTypes.Date, UniversalTypes.TimeOfDay,
    UniversalTypes.DateTime, UniversalTypes.Duration, UniversalTypes.Time,
]);

/** The types written in the fields of the classes of a module. */
function classTypes(module: Asn1Module): Asn1Type[] {
    const types: Asn1Type[] = [];
    for (const objectClass of module.classes.values()) {
        for (const field of objectClass.fields) {
            if (field.type !== null) types.push(field.type);
            if (field.defaultType !== null) types.push(field.defaultType);
        }
    }
    return types;
}

/**
 * A reference to something skipped (information object class, object set, parameterized assignment,
 * MACRO): an open type.
 */
function unsupported(name: string, at: Asn1Type): Asn1Type {
    const type = new Asn1Type(Asn1TypeKind.OpenType, at.module, at.line, at.column);
    type.name = name;
    return type;
}

/** The type, without its own tag, is an untagged CHOICE, ANY or open type. */
function isUntaggedChoiceLike(type: Asn1Type): boolean {
    const choiceLike = (kind: Asn1TypeKind) =>
        kind === Asn1TypeKind.Choice || kind === Asn1TypeKind.Any || kind === Asn1TypeKind.OpenType;
    if (choiceLike(type.kind)) {
        return true;
    }
    let t = type.kind === Asn1TypeKind.Reference ? type.target : null;
    for (let guard = 0; t !== null && guard < 1000; guard++) {
        if (t.tag !== null) return false;
        if (t.kind !== Asn1TypeKind.Reference) return choiceLike(t.kind);
        t = t.target;
    }
    return false;
}

/**
 * Objects, to tell if one is among them. Two objects are the same if they are one object, or have
 * the same value in the UNIQUE field of their class (an object written in place twice). Found at
 * once, however many the objects are: a set that includes a set that includes a set compares each
 * object with all the others otherwise.
 */
class SameObjects {
    private readonly items = new Set<Asn1Object>();
    private readonly identifiers = new Map<Asn1Class, Set<string>>();
    private readonly numbers = new Map<Asn1Class, Set<bigint>>();

    constructor(private readonly uniqueValues: Map<Asn1Object, Asn1Value | null>, objects: Iterable<Asn1Object> = []) {
        for (const item of objects) this.add(item);
    }

    private uniqueValue(item: Asn1Object): Asn1Value | null {
        let value = this.uniqueValues.get(item);
        if (value === undefined) {
            const unique = item.class.fields.find(f => f.isUnique);
            value = unique !== undefined ? item.get(unique.name)?.value ?? null : null;
            this.uniqueValues.set(item, value);
        }
        return value;
    }

    has(item: Asn1Object): boolean {
        if (this.items.has(item)) {
            return true;
        }
        const value = this.uniqueValue(item);
        return value !== null &&
            (value.objectIdentifier !== null && this.identifiers.get(item.class)?.has(value.objectIdentifier) === true ||
                value.number !== null && this.numbers.get(item.class)?.has(value.number) === true);
    }

    add(item: Asn1Object): void {
        if (this.items.has(item)) {
            return;
        }
        this.items.add(item);
        const value = this.uniqueValue(item);
        if (value !== null && value.objectIdentifier !== null) {
            let known = this.identifiers.get(item.class);
            if (known === undefined) this.identifiers.set(item.class, known = new Set());
            known.add(value.objectIdentifier);
        }
        if (value !== null && value.number !== null) {
            let known = this.numbers.get(item.class);
            if (known === undefined) this.numbers.set(item.class, known = new Set());
            known.add(value.number);
        }
    }
}

// The objects the object sets of the modules can hold, counted in each set that lists them.
const maxObjectsInSets = 1000000;

// A set that includes a set that includes a set, written before them: how far it is followed.
const maxSetNesting = 100;

// The components a type can have, once those of COMPONENTS OF are in it.
const maxComponents = 10000;

// The largest number a named bit can have: a string of 128 KiB.
const maxNamedBit = 1048575;

// The components an OBJECT IDENTIFIER or RELATIVE-OID value can have in a module.
const maxOidComponents = 256;

// The largest component: 64 octets of 7 bits.
const maxOidComponent = 2n ** 448n - 1n;

/**
 * A parameterized type used in a parameterized type, used in another: how many levels are read.
 * What is given for a parameter can hold the parameter of the level before more than once, and be
 * twice as large at every level; real modules have a few levels.
 */
const maxInstantiationDepth = 16;

/** A resolved value assignment whose value stayed null because of a missing module. */
function fromUnresolved(assignment: Asn1ValueAssignment): boolean {
    const kind = assignment.type.resolve()?.kind;
    return assignment.value.objectIdentifier === null && assignment.value.number === null &&
        (kind === undefined || kind === Asn1TypeKind.ObjectIdentifier || kind === Asn1TypeKind.RelativeOid);
}

/**
 * The names of what is given for the parameters. A class is left out when other parameters follow
 * (the set it governs says more), and is the only name when one of them has none (a set written in
 * place). Null if something has no name, and no class is given.
 */
function argumentNames(given: Asn1Argument[]): string[] | null {
    const names: string[] = [];
    const className = given.find(a => a.class !== null)?.class!.name ?? null;
    for (const argument of given) {
        let name: string | null;
        if (argument.class !== null) {
            if (given.length > 1) continue;
            name = argument.class.name;
        } else if (argument.type !== null) {
            const type = argument.type;
            name = type.kind === Asn1TypeKind.Reference
                ? (type.argumentsStart < 0 && type.tag === null ? type.referenceName : null)
                : type.tag === null && type.parsedComponents.length === 0 && type.elementType === null && type.namedNumbers.length === 0
                    ? type.toString()
                    : null;
        } else if (argument.value !== null) {
            name = argument.value.kind === Asn1ValueKind.Identifier || argument.value.kind === Asn1ValueKind.Integer
                ? argument.text
                : null;
        } else {
            name = argument.object?.name ?? argument.objectSet?.name ?? null;
        }
        if (name === null || name.length === 0 || name.split("").some(c => !(isLetterOrDigit(c) || c === "-" || c === " "))) {
            return className !== null ? [className] : null;
        }
        names.push(name);
    }
    return names;
}

/** X.660 A.2 names of the root arcs. */
function wellKnownRoot(name: string): number | null {
    switch (name) {
        case "itu-t": case "ccitt": case "itu-r": return 0;
        case "iso": return 1;
        case "joint-iso-itu-t": case "joint-iso-ccitt": return 2;
        default: return null;
    }
}

/** X.660 A.3 and A.4 names of the arcs under itu-t and iso. */
function wellKnownSecond(root: bigint, name: string): number | null {
    const names = root === 0n
        ? ["recommendation", "question", "administration", "network-operator", "identified-organization"]
        : root === 1n
            ? ["standard", "registration-authority", "member-body", "identified-organization"]
            : [];
    const index = names.indexOf(name);
    return index >= 0 ? index : null;
}

/**
 * What was thrown while writing a decoded element. Its values came from the data: one that can't be
 * written is an error of the data, with the same message.
 */
function fromData(ex: unknown): unknown {
    return ex instanceof RangeError || ex instanceof TypeError
        ? new Asn1ParseError(ex.message, { cause: ex })
        : ex;
}

/**
 * Parameterized types that never stop expanding (A{T} ::= SEQUENCE { a A{SEQUENCE OF T} }) are
 * refused. Real modules use each parameterized type in a few ways.
 */
export const maxExpansions = 10000;

function defines(module: Asn1Module, name: string): boolean {
    return module.types.has(name) || module.values.has(name) || module.classes.has(name) ||
        module.parameterized.has(name) || module.parameterizedObjects.has(name) ||
        module.parameterizedValues.has(name) || module.parameterizedClasses.has(name) || module.unsupportedNames.has(name) ||
        module.pendingSetNames.has(name);
}
