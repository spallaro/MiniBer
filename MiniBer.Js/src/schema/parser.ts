/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { INT32_MAX, pushAll } from "../internal.js";
import { Tag } from "../tag.js";
import { Classes, UniversalTypes } from "../types.js";
import { Asn1Diagnostic, Asn1SchemaError } from "./errors.js";
import { Asn1Token, Asn1TokenKind, isLower, isUpper, tokenize } from "./lexer.js";
import {
    Asn1Argument, Asn1AtReference, Asn1Class, Asn1ClassField, Asn1Component, Asn1FieldKind, Asn1FieldSetting,
    Asn1Module, Asn1NamedNumber, Asn1Object, Asn1ObjectSet, Asn1ObjectSetElement, Asn1Parameter, Asn1ParameterKind,
    Asn1ParameterizedType, Asn1PendingSet, Asn1SyntaxItem, Asn1TagDefault, Asn1TagMode, Asn1Type, Asn1TypeKind,
    Asn1Value, Asn1ValueAssignment, Asn1ValueKind, ImportedModule,
} from "./model.js";

/** An assignment that can't be parsed as a whole: it is skipped with a diagnostic. */
export class UnsupportedAssignment extends Error {
    // Where it is, for the one that is thrown while a parameterized type is read.
    constructor(message: string, readonly moduleName: string | null = null, readonly line = 0, readonly column = 0) {
        super(message);
    }
}

/** The text without the given character at its end, however many times it is there. */
export function trimEnd(text: string, ch: string): string {
    let end = text.length;
    while (end > 0 && text[end - 1] === ch) end--;
    return text.substring(0, end);
}

/**
 * Recursive-descent parser of ASN.1 modules (X.680), 1988 syntax included (ANY DEFINED BY).
 *
 * MACROs and parameterized assignments other than types are skipped with a diagnostic. Inside
 * types, selection types become open types, with a diagnostic. References are resolved afterwards
 * by Asn1Schema.
 */
export class Asn1Parser {
    private readonly tokens: Asn1Token[];
    private readonly diagnostics: Asn1Diagnostic[];
    private pos = 0;
    private module: Asn1Module | null = null;

    private constructor(tokens: Asn1Token[], diagnostics: Asn1Diagnostic[]) {
        this.tokens = tokens;
        this.diagnostics = diagnostics;
    }

    static parse(text: string, diagnostics: Asn1Diagnostic[]): Asn1Module[] {
        const parser = new Asn1Parser(tokenize(text), diagnostics);
        const modules: Asn1Module[] = [];
        while (parser.peek().kind !== Asn1TokenKind.EndOfText) {
            modules.push(parser.parseModule());
        }
        if (modules.length === 0) {
            throw parser.error("No ASN.1 module found.", parser.peek());
        }
        return modules;
    }

    // ---------------------------------------------------------------
    // Tokens.
    // ---------------------------------------------------------------

    private peek(ahead = 0): Asn1Token {
        return this.tokens[Math.min(this.pos + ahead, this.tokens.length - 1)]!;
    }

    private next(): Asn1Token {
        const t = this.tokens[this.pos]!;
        if (t.kind !== Asn1TokenKind.EndOfText) this.pos++;
        return t;
    }

    private accept(text: string): boolean {
        if (this.peek().is(text)) {
            this.pos++;
            return true;
        }
        return false;
    }

    private expect(text: string): Asn1Token {
        const t = this.peek();
        if (!t.is(text)) {
            throw this.error(`Expected "${text}", found ${t}.`, t);
        }
        return this.next();
    }

    private expectIdentifier(what: string): Asn1Token {
        const t = this.peek();
        if (t.kind !== Asn1TokenKind.Identifier) {
            throw this.error(`Expected ${what}, found ${t}.`, t);
        }
        return this.next();
    }

    private error(message: string, at: Asn1Token): Asn1SchemaError {
        return new Asn1SchemaError(message, this.module?.name ?? null, at.line, at.column);
    }

    // True while a type is read only to find where it ends: nothing is reported.
    private muted = false;

    private warn(message: string, at: Asn1Token): void {
        if (!this.muted) {
            this.diagnostics.push(new Asn1Diagnostic(message, this.module?.name ?? null, at.line, at.column));
        }
    }

    // ---------------------------------------------------------------
    // Modules.
    // ---------------------------------------------------------------

    private parseModule(): Asn1Module {
        const nameToken = this.expectIdentifier("a module name");
        if (!nameToken.isTypeReference) {
            throw this.error(`Module names start with an upper-case letter: ${nameToken}.`, nameToken);
        }
        const module = new Asn1Module(nameToken.text, nameToken.line, nameToken.column);
        module.tokens = this.tokens;
        this.module = module;
        if (this.peek().is("{")) {
            module.headerOid = this.parseBraces();
        }
        if (this.peek().kind === Asn1TokenKind.CString) {
            this.next(); // IRI value of the module
        }
        this.expect("DEFINITIONS");
        if (this.peek().kind === Asn1TokenKind.Identifier && this.peek(1).is("INSTRUCTIONS")) {
            this.pos += 2; // encoding reference default, e.g. XER INSTRUCTIONS
        }
        if (this.accept("EXPLICIT")) {
            this.expect("TAGS");
            module.tagDefault = Asn1TagDefault.Explicit;
        } else if (this.accept("IMPLICIT")) {
            this.expect("TAGS");
            module.tagDefault = Asn1TagDefault.Implicit;
        } else if (this.accept("AUTOMATIC")) {
            this.expect("TAGS");
            module.tagDefault = Asn1TagDefault.Automatic;
        }
        if (this.accept("EXTENSIBILITY")) {
            this.expect("IMPLIED");
            module.extensibilityImplied = true;
        }
        this.expect("::=");
        this.expect("BEGIN");
        if (this.accept("EXPORTS")) {
            while (!this.accept(";")) {
                if (this.peek().kind === Asn1TokenKind.EndOfText || this.peek().is("END")) {
                    throw this.error('Expected ";" at the end of EXPORTS.', this.peek());
                }
                this.next();
            }
        }
        if (this.accept("IMPORTS")) {
            this.parseImports();
        }
        while (!this.peek().is("END")) {
            if (this.peek().kind === Asn1TokenKind.EndOfText) {
                throw this.error(`Module ${module.name} has no END.`, this.peek());
            }
            this.parseAssignment();
        }
        this.expect("END");
        this.module = null;
        return module;
    }

    private parseImports(): void {
        const module = this.module!;
        while (!this.accept(";")) {
            const symbols: Asn1Token[] = [];
            do {
                const symbol = this.expectIdentifier("an imported symbol");
                if (this.peek().is("{") && this.peek(1).is("}")) {
                    this.pos += 2; // parameterized reference: Name{}
                }
                symbols.push(symbol);
            } while (this.accept(","));
            this.expect("FROM");
            const from = this.expectIdentifier("a module name");
            // AssignedIdentifier: an OID, or a value reference not followed by "," or FROM (X.680 13.13).
            let identifier: Asn1Value | null = null;
            if (this.peek().is("{")) {
                identifier = this.parseBraces();
            } else if (this.peek().isValueReference && !this.peek(1).is(",") && !this.peek(1).is("FROM")) {
                this.next();
            }
            if (this.peek().is("WITH") && (this.peek(1).is("SUCCESSORS") || this.peek(1).is("DESCENDANTS"))) {
                this.pos += 2;
            }
            const imported = new ImportedModule(from.text, from.line, from.column);
            imported.identifier = identifier;
            module.importedModules.push(imported);
            for (const symbol of symbols) {
                module.imports.set(symbol.text, from.text);
            }
            if (this.peek().kind === Asn1TokenKind.EndOfText || this.peek().is("END")) {
                throw this.error('Expected ";" at the end of IMPORTS.', this.peek());
            }
        }
    }

    // ---------------------------------------------------------------
    // Assignments.
    // ---------------------------------------------------------------

    private parseAssignment(): void {
        const module = this.module!;
        const tokens = this.tokens;
        const start = this.pos;
        const first = this.peek();
        const pending = (name: string) => module.pendingSetNames.has(name);
        try {
            if (first.isTypeReference) {
                if (this.peek(1).is("::=")) {
                    this.pos += 2;
                    if (this.peek().is("CLASS")) {
                        let parsed: Asn1Class;
                        try {
                            parsed = this.parseClass(first);
                        } catch (ex) {
                            if (!(ex instanceof Asn1SchemaError)) throw ex;
                            // A form of class definition that is not understood: the module is still read.
                            this.syntaxHalf = 0;
                            throw new UnsupportedAssignment(
                                `Information object class ${first.text} is not supported (${trimEnd(ex.message, ".")}): skipped.`);
                        }
                        if (module.classes.has(first.text) || module.types.has(first.text)) {
                            throw this.error(`${first.text} is defined twice.`, first);
                        }
                        module.classes.set(first.text, parsed);
                        // Not a type: where it is written as one, it stands for an open type.
                        module.unsupportedNames.add(first.text);
                        return;
                    }
                    const type = this.parseType();
                    type.name = first.text;
                    this.addType(first, type);
                    return;
                }
                if (this.peek(1).is("MACRO")) {
                    this.skipMacro(first);
                    return;
                }
                if (this.peek(1).is("{")) {
                    // Name { parameters } ::= Type: kept, and read where it is used.
                    this.pos++;
                    const parameters = this.parseParameters();
                    if (parameters !== null && this.tryParameterizedObjects(first, parameters, true)) {
                        return;
                    }
                    if (parameters !== null && !this.peek().is("::=") && this.isValueSetOfType(0)) {
                        // Name { parameters } Type ::= { values }: a parameterized set of values of a
                        // type (X.683), kept and read where it is used.
                        if (module.types.has(first.text) || module.classes.has(first.text) ||
                            module.parameterized.has(first.text) || pending(first.text)) {
                            throw this.error(`${first.text} is defined twice.`, first);
                        }
                        const valueSet = new Asn1ParameterizedType(first.text, module, parameters, this.pos);
                        valueSet.isValueSet = true;
                        valueSet.line = first.line;
                        valueSet.column = first.column;
                        module.parameterized.set(first.text, valueSet);
                        module.unsupportedNames.add(first.text); // without parameters, it is not a type
                        this.skipDefinition(start, () => this.parseValueSetType());
                        return;
                    }
                    if (parameters === null || !this.accept("::=")) {
                        this.pos = start;
                        throw new UnsupportedAssignment(`Parameterized assignment ${first.text} is not supported: skipped.`);
                    }
                    if (this.peek().is("CLASS")) {
                        // NAME { parameters } ::= CLASS { ... }: kept, and read for the objects and the
                        // object sets that are of it.
                        if (module.classes.has(first.text) || module.types.has(first.text) ||
                            module.parameterizedClasses.has(first.text) || module.parameterized.has(first.text)) {
                            throw this.error(`${first.text} is defined twice.`, first);
                        }
                        const parameterizedClass = new Asn1ParameterizedType(first.text, module, parameters, this.pos);
                        parameterizedClass.line = first.line;
                        parameterizedClass.column = first.column;
                        module.parameterizedClasses.set(first.text, parameterizedClass);
                        module.unsupportedNames.add(first.text); // not a type
                        this.skipDefinition(start, () => this.parseClass(first));
                        return;
                    }
                    if (module.types.has(first.text) || module.classes.has(first.text) ||
                        module.parameterized.has(first.text) || pending(first.text)) {
                        throw this.error(`${first.text} is defined twice.`, first);
                    }
                    module.parameterized.set(first.text, new Asn1ParameterizedType(first.text, module, parameters, this.pos));
                    module.unsupportedNames.add(first.text); // without parameters, it is not a type
                    // To the end of the type: read once, with the parameters as plain names. If it is
                    // not understood, that is reported where the type is used.
                    this.muted = true;
                    try {
                        this.parseType();
                    } catch (ex) {
                        if (!(ex instanceof Asn1SchemaError)) throw ex;
                        this.nesting = 0;
                        this.skipToNextAssignment(start);
                    } finally {
                        this.muted = false;
                    }
                    return;
                }
                // Name GOVERNOR ::= { ... }, Name Module.GOVERNOR ::= { ... }: an object set, if the
                // governor is a class. Known when the modules are resolved.
                const after = this.peek(1).isTypeReference && this.peek(2).is(".") && this.peek(3).isTypeReference ? 4 : 2;
                if (this.peek(1).isTypeReference && this.peek(after).is("::=")) {
                    if (!this.peek(after + 1).is("{")) {
                        throw new UnsupportedAssignment(`Information object (set) ${first.text} is not supported: skipped.`);
                    }
                    if (module.types.has(first.text) || module.classes.has(first.text) || pending(first.text)) {
                        throw this.error(`${first.text} is defined twice.`, first);
                    }
                    const governor = this.peek(after - 1).text;
                    const governorModule = after === 4 ? this.peek(1).text : null;
                    this.pos += after + 1;
                    module.pendingSets.push(new Asn1PendingSet(first.text, governor, governorModule, this.pos, first.line, first.column));
                    module.pendingSetNames.add(first.text);
                    module.unsupportedNames.add(first.text); // not a type either
                    this.skipBalanced("{", "}");
                    return;
                }
                if (this.peek(1).isTypeReference && this.peek(2).is("{")) {
                    // Name CLASS{...} ::= { ... }: an object set of a parameterized class, if CLASS is one.
                    let close = this.pos + 2;
                    for (let depth = 0; close < tokens.length; close++) {
                        if (tokens[close]!.is("{")) depth++;
                        else if (tokens[close]!.is("}") && --depth === 0) break;
                    }
                    if (close + 2 < tokens.length && tokens[close + 1]!.is("::=") && tokens[close + 2]!.is("{") &&
                        !module.types.has(first.text) && !module.classes.has(first.text) && !pending(first.text)) {
                        const set = new Asn1PendingSet(first.text, this.peek(1).text, null, close + 2, first.line, first.column);
                        set.governorArguments = this.pos + 2;
                        module.pendingSets.push(set);
                        module.pendingSetNames.add(first.text);
                        module.unsupportedNames.add(first.text);
                        this.pos = close + 2;
                        this.skipBalanced("{", "}");
                        return;
                    }
                }
                if (this.isValueSetOfType()) {
                    // Name OBJECT IDENTIFIER ::= { a | b, ... }: a set of values of a type (X.680 16.6).
                    this.pos++;
                    const subtype = this.parseValueSetType();
                    subtype.name = first.text;
                    this.addType(first, subtype);
                    return;
                }
                throw this.error(`Expected "::=" after ${first}, found ${this.peek(1)}.`, this.peek(1));
            }
            if (first.isValueReference) {
                if (this.peek(1).is("{")) {
                    // name { parameters } CLASS ::= { ... }: a parameterized object, kept and read where it is used.
                    this.pos++;
                    const parameters = this.parseParameters();
                    if (parameters !== null && this.tryParameterizedObjects(first, parameters, false)) {
                        return;
                    }
                    if (parameters !== null && this.tryParameterizedValue(first, parameters, start)) {
                        return;
                    }
                    this.pos = start;
                    throw new UnsupportedAssignment(`Parameterized assignment ${first.text} is not supported: skipped.`);
                }
                this.next();
                const type = this.parseType();
                this.expect("::=");
                const bodyStart = type.kind === Asn1TypeKind.Reference && type.tag === null && this.peek().is("{") ? this.pos : -1;
                const value = this.parseValueOrUse();
                if (module.values.has(first.text)) {
                    throw this.error(`Value ${first.text} is defined twice.`, first);
                }
                const assignment = new Asn1ValueAssignment(first.text, type, value, module);
                assignment.bodyStart = bodyStart;
                module.values.set(first.text, assignment);
                return;
            }
            throw this.error(`Expected an assignment, found ${first}.`, first);
        } catch (unsupported) {
            if (!(unsupported instanceof UnsupportedAssignment)) throw unsupported;
            this.warn(unsupported.message, first);
            module.unsupportedNames.add(first.text);
            this.skipToNextAssignment(start);
        }
    }

    /**
     * Reads a definition that is kept as it is, only to find where it ends: nothing is reported. If
     * it is not understood (that is reported where it is used), the next assignment is looked for.
     */
    private skipDefinition(start: number, read: () => void): void {
        const wasMuted = this.muted;
        this.muted = true;
        try {
            read();
        } catch (ex) {
            if (ex instanceof Asn1SchemaError) {
                this.nesting = 0;
                this.syntaxHalf = 0;
                this.skipToNextAssignment(start);
            } else if (ex instanceof UnsupportedAssignment) {
                this.nesting = 0;
                this.skipToNextAssignment(start);
            } else {
                throw ex;
            }
        } finally {
            this.muted = wasMuted;
        }
    }

    /**
     * After the parameters: Type "::=" value, a parameterized value. Kept as it is, and read where
     * it is used. False (and nothing kept) if what follows is something else.
     */
    private tryParameterizedValue(name: Asn1Token, parameters: Asn1Parameter[], _start: number): boolean {
        const module = this.module!;
        const typeStart = this.pos;
        const depth = this.nesting;
        const wasMuted = this.muted;
        this.muted = true;
        try {
            this.parseType();
            this.expect("::=");
            this.parseValueOrUse();
        } catch (ex) {
            if (ex instanceof Asn1SchemaError || ex instanceof UnsupportedAssignment) {
                this.nesting = depth;
                return false;
            }
            throw ex;
        } finally {
            this.muted = wasMuted;
        }
        if (module.parameterizedValues.has(name.text) || module.values.has(name.text)) {
            throw this.error(`${name.text} is defined twice.`, name);
        }
        const kept = new Asn1ParameterizedType(name.text, module, parameters, typeStart);
        kept.line = name.line;
        kept.column = name.column;
        module.parameterizedValues.set(name.text, kept);
        return true;
    }

    /**
     * A value, or name{...}: a parameterized value with what is given for its parameters, read when
     * the modules are resolved. Where a value stands alone: after "::=" and after DEFAULT.
     */
    private parseValueOrUse(): Asn1Value {
        const t = this.peek();
        if (!t.isValueReference || !this.peek(1).is("{")) {
            return this.parseValue();
        }
        this.pos++;
        const use = new Asn1Value(Asn1ValueKind.Identifier, t.text, t.line, t.column);
        use.argumentsStart = this.pos;
        use.environment = this.environment;
        this.skipBalanced("{", "}");
        return use;
    }

    private static at(module: Asn1Module, start: number, environment: Map<string, Asn1Argument> | null,
        diagnostics: Asn1Diagnostic[]): Asn1Parser {
        const parser = new Asn1Parser(module.tokens!, diagnostics);
        parser.module = module;
        parser.pos = start;
        parser.environment = environment;
        return parser;
    }

    static parseClassAt(module: Asn1Module, start: number, name: string, environment: Map<string, Asn1Argument>,
        diagnostics: Asn1Diagnostic[]): Asn1Class {
        const parser = Asn1Parser.at(module, start, environment, diagnostics);
        const at = module.tokens![start]!;
        return parser.parseClass(new Asn1Token(Asn1TokenKind.Identifier, name, at.line, at.column, false));
    }

    /** Type "::=" value, of a parameterized value read for one of its uses. */
    static parseValueDefinitionAt(module: Asn1Module, start: number, environment: Map<string, Asn1Argument>,
        diagnostics: Asn1Diagnostic[]): { type: Asn1Type; value: Asn1Value } {
        const parser = Asn1Parser.at(module, start, environment, diagnostics);
        const type = parser.parseType();
        parser.expect("::=");
        return { type, value: parser.parseValueOrUse() };
    }

    /**
     * After the parameters: CLASS "::=" "{" ... "}", a parameterized object or object set. Kept as
     * it is, and read where it is used. False (and nothing read) if what follows is something else.
     */
    private tryParameterizedObjects(name: Asn1Token, parameters: Asn1Parameter[], isSet: boolean): boolean {
        const module = this.module!;
        const qualified = this.peek().isTypeReference && this.peek(1).is(".") && this.peek(2).isTypeReference;
        const after = qualified ? 3 : 1;
        if (!this.peek().isTypeReference || !this.peek(after).is("::=") || !this.peek(after + 1).is("{")) {
            return false;
        }
        if (module.parameterizedObjects.has(name.text) || module.types.has(name.text) ||
            module.values.has(name.text) || module.classes.has(name.text)) {
            throw this.error(`${name.text} is defined twice.`, name);
        }
        const governor = this.peek(after - 1).text;
        const governorModule = qualified ? this.peek().text : null;
        this.pos += after + 1;
        const kept = new Asn1ParameterizedType(name.text, module, parameters, this.pos);
        kept.governor = governor;
        kept.governorModule = governorModule;
        kept.isSet = isSet;
        kept.line = name.line;
        kept.column = name.column;
        module.parameterizedObjects.set(name.text, kept);
        if (isSet) {
            module.unsupportedNames.add(name.text); // not a type
        }
        this.skipBalanced("{", "}");
        return true;
    }

    /** True if after the name comes a type, then "::=" and "{": a value set of a built-in type. */
    private isValueSetOfType(skip = 1): boolean {
        const saved = this.pos;
        const depth = this.nesting;
        const wasMuted = this.muted;
        this.muted = true;
        try {
            this.pos += skip;
            this.parseType();
            return this.peek().is("::=") && this.peek(1).is("{");
        } catch (ex) {
            if (ex instanceof Asn1SchemaError || ex instanceof UnsupportedAssignment) {
                return false;
            }
            throw ex;
        } finally {
            this.pos = saved;
            this.nesting = depth;
            this.muted = wasMuted;
        }
    }

    // ---------------------------------------------------------------
    // Information object classes (X.681 9 and 10).
    // ---------------------------------------------------------------

    /** CLASS "{" field "," ... "}" [ WITH SYNTAX "{" ... "}" ] */
    private parseClass(name: Asn1Token): Asn1Class {
        this.expect("CLASS");
        this.expect("{");
        const fields: Asn1ClassField[] = [];
        do {
            const field = this.parseClassField();
            if (fields.some(f => f.name === field.name)) {
                throw this.error(`Field &${field.name} is defined twice.`, this.peek());
            }
            fields.push(field);
        } while (this.accept(","));
        this.expect("}");
        let syntax: Asn1SyntaxItem[] | null = null;
        if (this.accept("WITH")) {
            this.expect("SYNTAX");
            this.expect("{");
            syntax = this.parseSyntaxItems("}");
            for (const item of allSyntaxFields(syntax)) {
                if (fields.every(f => f.name !== item)) {
                    throw this.error(`WITH SYNTAX names &${item}, which is not a field of the class.`, name);
                }
            }
        }
        return new Asn1Class(name.text, this.module!, fields, syntax, name.line, name.column);
    }

    /**
     * A field: its name says whether it holds one thing (lower case: a value or an object) or a type
     * or a set (upper case); what follows says of what.
     */
    private parseClassField(): Asn1ClassField {
        this.expect("&");
        const name = this.expectIdentifier("a field name");
        const upper = isUpper(name.text.charAt(0));
        const field = new Asn1ClassField(name.text, upper ? Asn1FieldKind.Type : Asn1FieldKind.FixedTypeValue, name.line, name.column);
        const ends = this.peek().is(",") || this.peek().is("}") || this.peek().is("OPTIONAL") || this.peek().is("DEFAULT");
        if (upper && ends) {
            // &Type [OPTIONAL | DEFAULT Type]
            if (this.accept("OPTIONAL")) {
                field.isOptional = true;
            } else if (this.accept("DEFAULT")) {
                field.hasDefault = true;
                field.defaultType = this.parseType();
            }
            return field;
        }
        if (this.peek().is("&")) {
            // The type is the one held by another field: &value &Type, &Values &Type.
            field.kind = upper ? Asn1FieldKind.VariableTypeValueSet : Asn1FieldKind.VariableTypeValue;
            let path = "";
            do {
                this.expect("&");
                path += (path.length > 0 ? ".&" : "&") + this.expectIdentifier("a field name").text;
            } while (this.accept("."));
            field.typeField = path;
        } else {
            // A type, or the name of a class: which one is known when the modules are resolved.
            field.kind = upper ? Asn1FieldKind.ValueSet : Asn1FieldKind.FixedTypeValue;
            field.type = this.parseType();
            if (!upper && this.accept("UNIQUE")) {
                field.isUnique = true;
            }
        }
        if (this.accept("OPTIONAL")) {
            field.isOptional = true;
        } else if (this.accept("DEFAULT")) {
            field.hasDefault = true;
            if (upper) {
                // A value set or an object set: kept out of the model.
                this.skipBalanced("{", "}");
            } else {
                field.defaultValue = this.parseValue();
            }
        }
        return field;
    }

    // "[[" and "]]" are single tokens for the lexer (version brackets); in a WITH SYNTAX they are
    // two brackets each. This is 1 when the first half of such a token was already taken.
    private syntaxHalf = 0;

    private syntaxSymbol(): string {
        const t = this.peek();
        if (t.is("[[") || t.is("]]")) {
            const half = t.text.substring(0, 1);
            if (this.syntaxHalf === 0) {
                this.syntaxHalf = 1;
            } else {
                this.syntaxHalf = 0;
                this.pos++;
            }
            return half;
        }
        this.pos++;
        return t.kind === Asn1TokenKind.Symbol ? t.text : "";
    }

    /**
     * The items of a WITH SYNTAX, up to the closing "}" or "]": words in capital letters and commas,
     * &fields, and optional groups in brackets.
     */
    private parseSyntaxItems(close: string): Asn1SyntaxItem[] {
        this.enter(this.peek());
        try {
            const items: Asn1SyntaxItem[] = [];
            for (;;) {
                const t = this.peek();
                if (t.kind === Asn1TokenKind.EndOfText) {
                    throw this.error("WITH SYNTAX not closed.", t);
                }
                if (t.kind === Asn1TokenKind.Identifier) {
                    if (t.text.split("").some(c => isLower(c))) {
                        throw this.error(`A word of a WITH SYNTAX is in capital letters, found ${t}.`, t);
                    }
                    this.pos++;
                    items.push(new Asn1SyntaxItem(t.text, null, null));
                    continue;
                }
                const symbol = this.syntaxSymbol();
                if (symbol === close) {
                    if (items.length === 0) {
                        throw this.error("An empty WITH SYNTAX or optional group.", t);
                    }
                    return items;
                }
                switch (symbol) {
                    case "&":
                        items.push(new Asn1SyntaxItem(null, this.expectIdentifier("a field name").text, null));
                        break;
                    case ",":
                        items.push(new Asn1SyntaxItem(",", null, null));
                        break;
                    case "[":
                        items.push(new Asn1SyntaxItem(null, null, this.parseSyntaxItems("]")));
                        break;
                    default:
                        throw this.error(`Unexpected ${t} in a WITH SYNTAX.`, t);
                }
            }
        } finally {
            this.nesting--;
        }
    }

    // ---------------------------------------------------------------
    // Information objects and object sets (X.681 11 and 12). Read when the modules are resolved,
    // from the tokens of the module: the class says how an object is written.
    // ---------------------------------------------------------------

    static parseObjectAt(module: Asn1Module, start: number, name: string | null, objectClass: Asn1Class,
        diagnostics: Asn1Diagnostic[], environment: Map<string, Asn1Argument> | null = null): Asn1Object {
        return Asn1Parser.at(module, start, environment, diagnostics).parseObjectDefinition(name, objectClass);
    }

    static parseObjectSetAt(module: Asn1Module, start: number, name: string | null, objectClass: Asn1Class,
        diagnostics: Asn1Diagnostic[], environment: Map<string, Asn1Argument> | null = null): Asn1ObjectSet {
        return Asn1Parser.at(module, start, environment, diagnostics).parseObjectSetDefinition(name, objectClass);
    }

    /** "{" ... "}": the fields in the WITH SYNTAX of the class or, if it has none, as &field setting, ... */
    private parseObjectDefinition(name: string | null, objectClass: Asn1Class): Asn1Object {
        const open = this.expect("{");
        this.enter(open);
        try {
            const result = new Asn1Object(name, objectClass, this.module!, open.line, open.column);
            if (objectClass.syntax === null || this.peek().is("&")) {
                if (!this.peek().is("}")) {
                    do {
                        this.expect("&");
                        const fieldName = this.expectIdentifier("a field name");
                        const field = objectClass.getField(fieldName.text);
                        if (field === null) {
                            throw this.error(`Class ${objectClass.name} has no field &${fieldName.text}.`, fieldName);
                        }
                        this.addSetting(result, field);
                    } while (this.accept(","));
                }
            } else {
                this.parseDefinedSyntax(objectClass.syntax, result, null);
            }
            this.expect("}");
            const missing = objectClass.fields.find(f => !f.canBeAbsent && result.get(f.name) === null);
            if (missing !== undefined) {
                throw this.error(`Field &${missing.name} of class ${objectClass.name} is not given.`, open);
            }
            return result;
        } finally {
            this.nesting--;
        }
    }

    /**
     * Reads an object as the items of the WITH SYNTAX say. after is the word that comes after the
     * items, null if there is none or it is not a word.
     */
    private parseDefinedSyntax(items: readonly Asn1SyntaxItem[], result: Asn1Object, after: string | null): void {
        for (let i = 0; i < items.length; i++) {
            const item = items[i]!;
            if (item.literal !== null) {
                const t = this.peek();
                if (!isLiteral(t, item.literal)) {
                    throw this.error(`Expected ${item.literal}, found ${t}.`, t);
                }
                this.pos++;
            } else if (item.field !== null) {
                this.addSetting(result, result.class.getField(item.field)!);
            } else {
                const next = i + 1 < items.length ? items[i + 1]!.literal : after;
                if (this.groupStarts(item.group!, next)) {
                    this.parseDefinedSyntax(item.group!, result, next);
                }
            }
        }
    }

    /**
     * True if what comes next is the beginning of the optional group. A group that begins with a
     * field is not there when what comes next is the word that comes after it.
     */
    private groupStarts(group: readonly Asn1SyntaxItem[], after: string | null): boolean {
        for (const item of group) {
            if (item.group === null) {
                if (item.literal !== null) return isLiteral(this.peek(), item.literal);
                return !this.peek().is("}") && (after === null || !isLiteral(this.peek(), after));
            }
            if (this.groupStarts(item.group, after)) {
                return true;
            }
        }
        return false;
    }

    /** What an object gives for a field: a type, a value, a set in braces, an object or an object set. */
    private addSetting(result: Asn1Object, field: Asn1ClassField): void {
        const t = this.peek();
        if (result.get(field.name) !== null) {
            throw this.error(`Field &${field.name} is given twice.`, t);
        }
        const setting = new Asn1FieldSetting(field, t.line, t.column);
        switch (field.kind) {
            case Asn1FieldKind.Type:
                setting.type = this.parseType();
                break;
            case Asn1FieldKind.FixedTypeValue:
            case Asn1FieldKind.VariableTypeValue:
                setting.value = this.parseValue();
                break;
            case Asn1FieldKind.ValueSet:
            case Asn1FieldKind.VariableTypeValueSet:
                if (!t.is("{")) {
                    throw this.error(`Expected a value set in braces for &${field.name}, found ${t}.`, t);
                }
                setting.value = this.parseBraces();
                break;
            case Asn1FieldKind.Object:
                if (t.is("{")) {
                    setting.object = this.parseObjectDefinition(null, this.classOf(field, t));
                } else {
                    setting.reference = this.parseObjectReference(true);
                }
                break;
            default:
                if (t.is("{")) {
                    setting.objectSet = this.parseObjectSetDefinition(null, this.classOf(field, t));
                } else {
                    setting.reference = this.parseObjectReference(false);
                }
                break;
        }
        result.settings.push(setting);
    }

    private classOf(field: Asn1ClassField, at: Asn1Token): Asn1Class {
        if (field.class === null) {
            throw this.error(`Objects of class ${field.className} are not supported.`, at);
        }
        return field.class;
    }

    /** name, Module.name (an object), Name, Module.Name (an object set); with lower null, either. */
    private parseObjectReference(lower: boolean | null, fieldAllowed = false): string {
        const t = this.expectIdentifier(lower === false ? "an object set" : "an object");
        let text = t.text;
        let last = t;
        if (t.isTypeReference && this.peek().is(".") && this.peek(1).kind === Asn1TokenKind.Identifier) {
            this.next();
            last = this.next();
            text += "." + last.text;
        }
        if (lower !== null && last.isValueReference !== lower) {
            throw this.error(lower ? `Expected an object, found ${t}.` : `Expected an object set, found ${t}.`, t);
        }
        if (this.peek().is(".") && !fieldAllowed) {
            throw this.error(`A field of ${text} (${text}.&...) as an object or object set is not supported.`, t);
        }
        return text;
    }

    /**
     * "{" objects and object sets "}" (X.681 12): joined with "|" or UNION, "^" or INTERSECTION,
     * EXCEPT and parentheses, with "..." for an extensible set.
     */
    private parseObjectSetDefinition(name: string | null, objectClass: Asn1Class): Asn1ObjectSet {
        const open = this.expect("{");
        this.enter(open);
        try {
            const result = new Asn1ObjectSet(name, objectClass, this.module!, open.line, open.column);
            while (!this.accept("}")) {
                const t = this.peek();
                if (t.kind === Asn1TokenKind.EndOfText) {
                    throw this.error('"{" not closed.', open);
                }
                if (this.accept(",")) {
                    continue;
                }
                if (this.accept("...")) {
                    result.isExtensible = true;
                    continue;
                }
                result.elements.push(this.parseSetUnion(objectClass));
            }
            return result;
        } finally {
            this.nesting--;
        }
    }

    private parseSetUnion(objectClass: Asn1Class): Asn1ObjectSetElement {
        if (this.peek().is("ALL") && this.peek(1).is("EXCEPT")) {
            // ALL EXCEPT elements (X.680 50.3): every object of the class, without those.
            const all = this.peek();
            this.pos += 2;
            const element = new Asn1ObjectSetElement();
            element.allOfClass = true;
            element.except = this.parseSetElement(objectClass);
            element.line = all.line;
            element.column = all.column;
            return element;
        }
        const first = this.parseSetIntersection(objectClass);
        if (!this.peek().is("|") && !this.peek().is("UNION")) {
            return first;
        }
        const parts = [first];
        while (this.accept("|") || this.accept("UNION")) {
            parts.push(this.parseSetIntersection(objectClass));
        }
        const union = new Asn1ObjectSetElement();
        union.union = parts;
        union.line = first.line;
        union.column = first.column;
        return union;
    }

    private parseSetIntersection(objectClass: Asn1Class): Asn1ObjectSetElement {
        const first = this.parseSetExclusion(objectClass);
        if (!this.peek().is("^") && !this.peek().is("INTERSECTION")) {
            return first;
        }
        const parts = [first];
        while (this.accept("^") || this.accept("INTERSECTION")) {
            parts.push(this.parseSetExclusion(objectClass));
        }
        const intersection = new Asn1ObjectSetElement();
        intersection.intersection = parts;
        intersection.line = first.line;
        intersection.column = first.column;
        return intersection;
    }

    private parseSetExclusion(objectClass: Asn1Class): Asn1ObjectSetElement {
        const first = this.parseSetElement(objectClass);
        if (!this.accept("EXCEPT")) {
            return first;
        }
        const exclusion = new Asn1ObjectSetElement();
        exclusion.union = [first];
        exclusion.except = this.parseSetElement(objectClass);
        exclusion.line = first.line;
        exclusion.column = first.column;
        return exclusion;
    }

    private parseSetElement(objectClass: Asn1Class): Asn1ObjectSetElement {
        const t = this.peek();
        if (t.is("(")) {
            this.enter(t);
            try {
                this.next();
                const inner = this.parseSetUnion(objectClass);
                this.expect(")");
                return inner;
            } finally {
                this.nesting--;
            }
        }
        const element = new Asn1ObjectSetElement();
        element.line = t.line;
        element.column = t.column;
        const given = this.environment?.get(t.text);
        if (t.is("{")) {
            element.object = this.parseObjectDefinition(null, objectClass);
        } else if (given !== undefined && (given.objectSet !== null || given.object !== null) && !this.peek(1).is(".")) {
            // A parameter: the object set, or the object, given for it.
            this.pos++;
            element.set = given.objectSet;
            element.object = given.object;
        } else if (t.kind === Asn1TokenKind.Identifier && !t.is("EXCEPT") && !t.is("INTERSECTION") && !t.is("UNION") && !t.is("ALL")) {
            element.reference = this.parseObjectReference(null, true);
            if (this.peek().is(".") && this.peek(1).is("&")) {
                // object.&field: what the object gives for a field that holds objects.
                this.pos += 2;
                element.field = this.expectIdentifier("a field name").text;
                if (this.peek().is(".")) {
                    throw this.error(
                        `A field of a field (${element.reference}.&${element.field}.&...) in an object set is not supported.`, t);
                }
            } else if (this.peek().is("{")) {
                // Name{...}: a parameterized object or object set, read when the modules are resolved.
                element.argumentsStart = this.pos;
                element.environment = this.environment;
                this.skipBalanced("{", "}");
            }
        } else {
            throw this.error(`${t} in an object set is not supported.`, t);
        }
        return element;
    }

    // ---------------------------------------------------------------
    // Parameterized types (X.683).
    // ---------------------------------------------------------------

    // While a parameterized type is read for one of its uses: what was given for its parameters.
    private environment: Map<string, Asn1Argument> | null = null;

    /** "{" Name | Governor ":" name, ... "}". Null if the list is not understood. */
    private parseParameters(): Asn1Parameter[] | null {
        const tokens = this.tokens;
        if (!this.accept("{")) {
            return null;
        }
        const list: Asn1Parameter[] = [];
        do {
            const from = this.pos;
            let colon = -1;
            let depth = 0;
            for (;;) {
                const t = this.peek();
                if (t.kind === Asn1TokenKind.EndOfText) {
                    return null;
                }
                if (depth === 0 && (t.is(",") || t.is("}"))) {
                    break;
                }
                if (t.is("{") || t.is("(")) depth++;
                else if (t.is("}") || t.is(")")) depth--;
                else if (depth === 0 && t.is(":") && colon < 0) colon = this.pos;
                this.pos++;
            }
            const nameAt = this.pos - 1;
            if (nameAt < from || tokens[nameAt]!.kind !== Asn1TokenKind.Identifier ||
                list.some(p => p.name === tokens[nameAt]!.text)) {
                return null;
            }
            const name = tokens[nameAt]!.text;
            if (colon < 0) {
                if (nameAt !== from) {
                    return null;
                }
                list.push(new Asn1Parameter(name, false, null, null));
            } else {
                if (colon !== nameAt - 1 || colon === from) {
                    return null;
                }
                let governor: string | null = null;
                let governorModule: string | null = null;
                if (colon - from === 1 && tokens[from]!.isTypeReference) {
                    governor = tokens[from]!.text;
                } else if (colon - from === 3 && tokens[from]!.isTypeReference && tokens[from + 1]!.is(".") &&
                    tokens[from + 2]!.isTypeReference) {
                    governorModule = tokens[from]!.text;
                    governor = tokens[from + 2]!.text;
                }
                list.push(new Asn1Parameter(name, true, governor, governorModule));
            }
        } while (this.accept(","));
        return this.accept("}") ? list : null;
    }

    /** "{" what is given for each parameter "}", where a parameterized type is used. */
    static parseArgumentsAt(module: Asn1Module, start: number, parameters: Asn1Parameter[], kinds: Asn1ParameterKind[],
        classes: (Asn1Class | null)[], environment: Map<string, Asn1Argument> | null,
        classOf: (name: string, module: string | null) => Asn1Class | null, diagnostics: Asn1Diagnostic[]): Asn1Argument[] {
        return Asn1Parser.at(module, start, environment, diagnostics).parseArguments(parameters, kinds, classes, classOf);
    }

    static parseTypeAt(module: Asn1Module, start: number, environment: Map<string, Asn1Argument>,
        diagnostics: Asn1Diagnostic[]): Asn1Type {
        return Asn1Parser.at(module, start, environment, diagnostics).parseType();
    }

    private parseArguments(parameters: Asn1Parameter[], kinds: Asn1ParameterKind[], classes: (Asn1Class | null)[],
        classOf: (name: string, module: string | null) => Asn1Class | null): Asn1Argument[] {
        const open = this.expect("{");
        const list: Asn1Argument[] = [];
        for (let i = 0; i < parameters.length; i++) {
            const parameter = parameters[i]!;
            if (i > 0) {
                this.expect(",");
            }
            const from = this.pos;
            const t = this.peek();
            const argument = new Asn1Argument();
            let valueSet: string | null = null;
            let kind = kinds[i]!;
            let objectClass = classes[i] ?? null;
            // Name{CLASS, CLASS:Set}: the parameter is governed by an earlier one, which stands for
            // a class. The class is the one given for it.
            const governor = parameter.governor !== null && parameter.governorModule === null
                ? parameters.findIndex(p => p.name === parameter.governor)
                : -1;
            if (governor >= 0 && governor < i && list[governor]!.class !== null) {
                objectClass = list[governor]!.class;
                kind = isLower(parameter.name.charAt(0)) ? Asn1ParameterKind.Object : Asn1ParameterKind.ObjectSet;
            } else if (kind === Asn1ParameterKind.Type && t.isTypeReference) {
                // A name in capital letters alone stands for a type or for a class: here a class is given.
                const qualified = this.peek(1).is(".") && this.peek(2).isTypeReference;
                const after = this.peek(qualified ? 3 : 1);
                if (after.is(",") || after.is("}")) {
                    const given = classOf(qualified ? this.peek(2).text : t.text, qualified ? t.text : null);
                    if (given !== null) {
                        this.pos += qualified ? 3 : 1;
                        argument.class = given;
                        kind = Asn1ParameterKind.Class;
                    }
                }
            }
            switch (kind) {
                case Asn1ParameterKind.Class:
                    break;
                case Asn1ParameterKind.Type:
                    argument.type = this.parseType();
                    break;
                case Asn1ParameterKind.Value:
                    argument.value = this.parseValueOrUse();
                    break;
                case Asn1ParameterKind.Object: {
                    const known = this.environment?.get(t.text);
                    if (t.is("{")) {
                        argument.object = this.parseObjectDefinition(null, objectClass!);
                    } else if (known !== undefined && known.object !== null) {
                        this.pos++;
                        argument.object = known.object;
                    } else {
                        argument.reference = this.parseObjectReference(true);
                    }
                    break;
                }
                case Asn1ParameterKind.ObjectSet:
                    if (!t.is("{")) {
                        throw this.error(`Expected an object set in braces for ${parameter.name}, found ${t}.`, t);
                    }
                    argument.objectSet = this.parseObjectSetDefinition(null, objectClass!);
                    break;
                case Asn1ParameterKind.ValueSet:
                    if (!t.is("{")) {
                        throw this.error(`Expected a set of values in braces for ${parameter.name}, found ${t}.`, t);
                    }
                    valueSet = this.parseConstraintText("{", "}");
                    break;
                default:
                    throw this.error(`The kind of the parameter ${parameter.name} is not supported.`, open);
            }
            // An object set, without its braces: where the parameter is written, it is in braces.
            const inner = kind === Asn1ParameterKind.ObjectSet ? 1 : 0;
            argument.text = this.tokens.slice(from + inner, this.pos - inner).map(t => this.tokenText(t)).join(" ");
            if (valueSet !== null) {
                // A set of values: where the parameter is written, in a constraint, it is the set in
                // parentheses.
                argument.text = "(" + valueSet.substring(1, valueSet.length - 1).trim() + ")";
            }
            list.push(argument);
        }
        if (!this.peek().is("}")) {
            throw this.error(`Expected ${parameters.length} parameter(s), found more.`, this.peek());
        }
        return list;
    }

    private addType(name: Asn1Token, type: Asn1Type): void {
        const module = this.module!;
        if (module.types.has(name.text) || module.classes.has(name.text) ||
            module.parameterized.has(name.text) || module.pendingSetNames.has(name.text)) {
            throw this.error(`Type ${name.text} is defined twice.`, name);
        }
        module.types.set(name.text, type);
    }

    private skipMacro(name: Asn1Token): void {
        this.warn(`MACRO ${name.text} is not supported: skipped.`, name);
        this.module!.unsupportedNames.add(name.text);
        this.pos += 2;
        this.expect("::=");
        this.expect("BEGIN");
        while (!this.peek().is("END")) {
            if (this.peek().kind === Asn1TokenKind.EndOfText) {
                throw this.error(`MACRO ${name.text} has no END.`, name);
            }
            this.next();
        }
        this.next();
    }

    /**
     * Moves to the next assignment after the one starting at start: the first token of the line
     * holding the next "::=" at nesting level 0, or the END of the module.
     */
    private skipToNextAssignment(start: number): void {
        const tokens = this.tokens;
        const open: Asn1Token[] = []; // the brackets that are open
        let notClosed: Asn1Token | null = null;
        let ownAssignment = -1;
        for (let i = start; i < tokens.length; i++) {
            const t = tokens[i]!;
            const depth = open.length;
            if (t.kind === Asn1TokenKind.EndOfText) {
                if (depth > 0) {
                    // The module would seem to have no END: what is wrong is the bracket.
                    notClosed ??= open[0]!;
                    throw this.error(`${notClosed} is not closed.`, notClosed);
                }
                this.pos = i;
                return;
            }
            if (t.is("{") || t.is("(") || t.is("[")) open.push(t);
            else if (t.is("}") || t.is(")") || t.is("]")) {
                if (depth > 0) {
                    if (notClosed === null && !closes(open[depth - 1]!, t)) notClosed = open[depth - 1]!;
                    open.pop();
                }
            } else if (depth === 0 && t.is("END") && ownAssignment >= 0) {
                this.pos = i;
                return;
            } else if (depth === 0 && t.is("::=")) {
                if (ownAssignment < 0) {
                    ownAssignment = i;
                    continue;
                }
                // Back to the start of the left side: over a parameter list, then to the line start,
                // never before the end of the assignment being skipped.
                let k = i - 1;
                if (tokens[k]!.is("}")) {
                    let braces = 0;
                    for (; k > ownAssignment; k--) {
                        if (tokens[k]!.is("}")) braces++;
                        else if (tokens[k]!.is("{") && --braces === 0) break;
                    }
                    k--;
                }
                let lineStart = k;
                while (lineStart > ownAssignment + 1 && !tokens[lineStart]!.firstOnLine) lineStart--;
                if (tokens[lineStart]!.firstOnLine && lineStart > ownAssignment) {
                    this.pos = lineStart;
                } else {
                    // Same line as the skipped assignment: "name Type ::=" or "Name ::=".
                    this.pos = k > ownAssignment + 1 && tokens[k]!.isTypeReference &&
                        this.isLeftSideName(k - 1, i) ? k - 1 : k;
                }
                // Never back into the skipped assignment, or it would be read again without end:
                // a "}" before "::=" with no "{" of its own takes k there.
                if (this.pos <= ownAssignment) this.pos = Math.max(i - 1, ownAssignment + 1);
                return;
            }
        }
    }

    /**
     * True if the word at k, before the type or the class that comes before the "::=" at
     * assignment, is the name of that assignment and not the end of the one passed over: a value
     * reference, or the name of a set, which has "{" after its "::=".
     */
    private isLeftSideName(k: number, assignment: number): boolean {
        const name = this.tokens[k]!;
        if (name.isValueReference) return true;
        return name.isTypeReference && assignment + 1 < this.tokens.length && this.tokens[assignment + 1]!.is("{");
    }

    // ---------------------------------------------------------------
    // Types.
    // ---------------------------------------------------------------

    private newType(kind: Asn1TypeKind, at: Asn1Token, universal: UniversalTypes | null = null): Asn1Type {
        const type = new Asn1Type(kind, this.module!, at.line, at.column);
        type.universalType = universal;
        type.environment = this.environment;
        return type;
    }

    /**
     * Maximum nesting of types and of values: the parser is recursive, and deeper text would exhaust
     * the stack. Real modules nest a few levels.
     */
    static readonly maxNesting = 100;

    private nesting = 0;

    private enter(at: Asn1Token): void {
        if (++this.nesting > Asn1Parser.maxNesting) {
            throw this.error(`Types or values nested more than ${Asn1Parser.maxNesting} levels.`, at);
        }
    }

    private parseType(): Asn1Type {
        this.enter(this.peek());
        try {
            return this.parseTypeCore();
        } finally {
            this.nesting--;
        }
    }

    private parseTypeCore(): Asn1Type {
        const start = this.peek();
        if (start.is("[")) {
            const tag = this.parseTag();
            let mode: Asn1TagMode | null = null;
            if (this.accept("IMPLICIT")) mode = Asn1TagMode.Implicit;
            else if (this.accept("EXPLICIT")) mode = Asn1TagMode.Explicit;
            let inner = this.parseType();
            if (inner.tag !== null) {
                // [1] [2] T: our model keeps one tag per type, so wrap the inner type in a reference.
                const wrapper = this.newType(Asn1TypeKind.Reference, start);
                wrapper.referenceName = inner.toString();
                wrapper.target = inner;
                inner = wrapper;
            }
            inner.tag = tag;
            inner.writtenTagMode = mode;
            return inner;
        }
        const type = this.parseUntaggedType();
        while (this.peek().is("(")) {
            this.noteConstraint(type);
            const constraint = this.parseConstraintText();
            type.constraint = type.constraint === null ? constraint : `${type.constraint} ${constraint}`;
        }
        return type;
    }

    /**
     * Before a constraint is taken as text: what the decoder uses of it. A table constraint,
     * ({ObjectSet}) or ({ObjectSet}{@component}), and a contents constraint, (CONTAINING Type).
     */
    private noteConstraint(type: Asn1Type): void {
        const saved = this.pos;
        const depth = this.nesting;
        try {
            if (this.peek(1).is("{")) {
                this.pos++;
                const start = this.pos;
                this.skipBalanced("{", "}");
                let components: Asn1AtReference[] | null = null;
                if (this.accept("{")) {
                    // {@component, ...}: the components that identify the object (X.682 10.7).
                    components = [];
                    do {
                        this.expect("@");
                        let levels = 0;
                        while (this.peek().kind === Asn1TokenKind.Symbol && onlyDots(this.peek().text)) {
                            levels += this.next().text.length;
                        }
                        const path = [this.expectIdentifier("a component name").text];
                        while (this.accept(".")) {
                            path.push(this.expectIdentifier("a component name").text);
                        }
                        components.push(new Asn1AtReference(levels, path));
                    } while (this.accept(","));
                    this.expect("}");
                }
                if (this.peek().is(")")) {
                    type.tableStart = start;
                    type.atComponents = components;
                    // The component, when it is one alone and of the same SEQUENCE or SET.
                    const only = components !== null && components.length === 1 ? components[0]! : null;
                    type.definedBy = only !== null && only.levels <= 1 && only.path.length === 1 ? only.path[0]! : null;
                }
            } else if (this.peek(1).is("CONTAINING")) {
                this.pos += 2;
                const contained = this.parseType();
                if (this.peek().is(")")) {
                    type.contained = contained; // not with ENCODED BY: another encoding
                }
            }
        } catch (ex) {
            if (!(ex instanceof Asn1SchemaError)) throw ex;
            // Kept as text only.
            this.nesting = depth;
        } finally {
            this.pos = saved;
        }
    }

    private parseTag(): Tag {
        this.expect("[");
        let tagClass = Classes.ContextSpecific;
        if (this.accept("UNIVERSAL")) tagClass = Classes.Universal;
        else if (this.accept("APPLICATION")) tagClass = Classes.Application;
        else if (this.accept("PRIVATE")) tagClass = Classes.Private;
        const number = this.peek();
        let value: number;
        if (number.kind === Asn1TokenKind.Number && isInt32(number.text)) {
            this.next();
            value = Number(number.text);
        } else if (number.isValueReference) {
            this.next();
            const assignment = this.module!.values.get(number.text);
            const n = assignment !== undefined && assignment.value.kind === Asn1ValueKind.Integer ? assignment.value.number : null;
            if (n === null || n < 0n || n > BigInt(INT32_MAX)) {
                throw this.error(`Tag number ${number.text} must be an INTEGER value defined before it.`, number);
            }
            value = Number(n);
        } else {
            throw this.error(`Expected a tag number, found ${number}.`, number);
        }
        this.expect("]");
        return new Tag(tagClass, value);
    }

    private parseUntaggedType(): Asn1Type {
        const t = this.peek();
        if (t.kind !== Asn1TokenKind.Identifier) {
            throw this.error(`Expected a type, found ${t}.`, t);
        }
        switch (t.text) {
            case "BOOLEAN": this.next(); return this.newType(Asn1TypeKind.Boolean, t, UniversalTypes.Boolean);
            case "NULL": this.next(); return this.newType(Asn1TypeKind.Null, t, UniversalTypes.Null);
            case "REAL": this.next(); return this.newType(Asn1TypeKind.Real, t, UniversalTypes.Real);
            case "EXTERNAL": this.next(); return this.newType(Asn1TypeKind.Other, t, UniversalTypes.External);
            case "RELATIVE-OID": this.next(); return this.newType(Asn1TypeKind.RelativeOid, t, UniversalTypes.RelativeOid);
            case "OID-IRI": this.next(); return this.newType(Asn1TypeKind.Other, t, UniversalTypes.OidIri);
            case "RELATIVE-OID-IRI": this.next(); return this.newType(Asn1TypeKind.Other, t, UniversalTypes.RelativeOidIri);
            case "INTEGER": {
                this.next();
                const type = this.newType(Asn1TypeKind.Integer, t, UniversalTypes.Integer);
                if (this.peek().is("{")) type.namedNumbers = this.parseNamedNumbers(false, type);
                return type;
            }
            case "ENUMERATED": {
                this.next();
                const type = this.newType(Asn1TypeKind.Enumerated, t, UniversalTypes.Enumerated);
                type.namedNumbers = this.parseNamedNumbers(true, type);
                return type;
            }
            case "BIT": {
                this.next();
                this.expect("STRING");
                const type = this.newType(Asn1TypeKind.BitString, t, UniversalTypes.BitString);
                if (this.peek().is("{")) type.namedNumbers = this.parseNamedNumbers(false, type);
                return type;
            }
            case "OCTET":
                this.next();
                this.expect("STRING");
                return this.newType(Asn1TypeKind.OctetString, t, UniversalTypes.OctetString);
            case "OBJECT":
                this.next();
                this.expect("IDENTIFIER");
                return this.newType(Asn1TypeKind.ObjectIdentifier, t, UniversalTypes.ObjectIdentifier);
            case "EMBEDDED":
                this.next();
                this.expect("PDV");
                return this.newType(Asn1TypeKind.Other, t, UniversalTypes.EmbeddedPdv);
            case "CHARACTER":
                this.next();
                this.expect("STRING");
                return this.newType(Asn1TypeKind.Other, t, UniversalTypes.CharacterString);
            case "SEQUENCE":
            case "SET": {
                this.next();
                const sequence = t.text === "SEQUENCE";
                if (this.peek().is("{")) {
                    const type = this.newType(sequence ? Asn1TypeKind.Sequence : Asn1TypeKind.Set, t,
                        sequence ? UniversalTypes.Sequence : UniversalTypes.Set);
                    this.parseComponents(type, false);
                    return type;
                }
                // SEQUENCE OF, SEQUENCE SIZE (...) OF, SEQUENCE (SIZE (...)) OF.
                let constraint: string | null = null;
                if (this.accept("SIZE")) constraint = "SIZE " + this.parseConstraintText();
                else if (this.peek().is("(")) constraint = this.parseConstraintText();
                this.expect("OF");
                const of = this.newType(sequence ? Asn1TypeKind.SequenceOf : Asn1TypeKind.SetOf, t,
                    sequence ? UniversalTypes.Sequence : UniversalTypes.Set);
                of.constraint = constraint;
                if (this.peek().isValueReference) {
                    of.elementName = this.next().text;
                }
                of.elementType = this.parseType();
                return of;
            }
            case "CHOICE": {
                this.next();
                const type = this.newType(Asn1TypeKind.Choice, t);
                this.parseComponents(type, true);
                return type;
            }
            case "ANY": {
                this.next();
                const type = this.newType(Asn1TypeKind.Any, t);
                if (this.accept("DEFINED")) {
                    this.expect("BY");
                    type.definedBy = this.expectIdentifier("a component name").text;
                }
                return type;
            }
            case "INSTANCE": {
                this.next();
                this.expect("OF");
                // The class, written as a type would be. INSTANCE OF INSTANCE OF ... is a level each time.
                this.enter(t);
                let named: Asn1Type;
                try {
                    named = this.parseUntaggedType();
                } finally {
                    this.nesting--;
                }
                if (named.kind !== Asn1TypeKind.Reference || named.target !== null || named.classReference !== null) {
                    // INSTANCE OF INTEGER, INSTANCE OF SEQUENCE { ... }: X.681 annex C wants a class.
                    throw this.error(`INSTANCE OF needs an information object class: ${named} is a type.`, t);
                }
                // X.681 annex C: INSTANCE OF CLASS is
                // [UNIVERSAL 8] IMPLICIT SEQUENCE { type-id CLASS.&id, value [0] EXPLICIT CLASS.&Type },
                // and a table constraint on it is on both components, the value identified by type-id.
                const field = (path: string): Asn1Type => {
                    const type = this.newType(Asn1TypeKind.OpenType, t);
                    type.classReference = named.referenceName;
                    type.classModule = named.referenceModule;
                    type.classFieldPath = path;
                    type.classArgumentsStart = named.argumentsStart; // INSTANCE OF CLASS{...}
                    type.instanceOf = named.toString();
                    return type;
                };
                const id = field("&id");
                const value = field("&Type");
                value.tag = Tag.context(0);
                value.writtenTagMode = Asn1TagMode.Explicit;
                if (this.peek().is("(") && this.peek(1).is("{")) {
                    id.tableStart = value.tableStart = this.pos + 1;
                    value.definedBy = "type-id";
                    value.atComponents = [new Asn1AtReference(1, ["type-id"])];
                }
                const instance = this.newType(Asn1TypeKind.Sequence, t, UniversalTypes.Sequence);
                instance.parsedComponents.push(new Asn1Component("type-id", id, false, null, false, t.line, t.column));
                instance.parsedComponents.push(new Asn1Component("value", value, false, null, false, t.line, t.column));
                instance.tag = Tag.universal(UniversalTypes.External);
                instance.writtenTagMode = Asn1TagMode.Implicit;
                return instance;
            }
            case "CLASS":
                throw new UnsupportedAssignment("Information object classes are not supported: skipped.", this.module?.name ?? null, t.line, t.column);
            default:
                break;
        }
        if (t.isValueReference && this.peek(1).is("<")) {
            // Selection type: identifier < Type (X.680 30). The type of that alternative of the
            // CHOICE, known when the modules are resolved.
            this.next();
            this.next();
            const choice = this.parseType();
            const selected = this.newType(Asn1TypeKind.Reference, t);
            selected.referenceName = `${t.text} < ${choice}`;
            selected.selection = t.text;
            selected.selectionOf = choice;
            return selected;
        }
        if (!t.isTypeReference) {
            throw this.error(`Expected a type, found ${t}.`, t);
        }
        this.next();
        // CLASS.&field, CLASS.&field.&field...
        if (this.peek().is(".") && this.peek(1).is("&")) {
            let path = "";
            while (this.peek().is(".") && this.peek(1).is("&")) {
                this.pos += 2;
                path += (path.length > 0 ? ".&" : "&") + this.expectIdentifier("a field name").text;
            }
            // What it is, is known when the modules are resolved: the type of the field, or an open type.
            const fieldType = this.newType(Asn1TypeKind.OpenType, t);
            fieldType.classReference = t.text;
            fieldType.classFieldPath = path;
            return fieldType;
        }
        const reference = this.newType(Asn1TypeKind.Reference, t);
        reference.referenceName = t.text;
        const given = this.environment?.get(t.text);
        if (given !== undefined && given.type !== null && !this.peek().is(".")) {
            // A parameter: the type given for it.
            reference.referenceName = given.text;
            reference.target = given.type;
            return reference;
        }
        if (this.peek().is(".") && this.peek(1).isTypeReference) {
            // Module.Type
            this.next();
            reference.referenceModule = t.text;
            reference.referenceName = this.next().text;
        }
        if (this.peek().is("{")) {
            // Name{...}: read when the modules are resolved, and the parameterized type is known.
            reference.argumentsStart = this.pos;
            this.skipBalanced("{", "}");
            if (this.peek().is(".") && this.peek(1).is("&")) {
                // CLASS{...}.&field: a field of a parameterized class, with what is given for its
                // parameters.
                let path = "";
                while (this.peek().is(".") && this.peek(1).is("&")) {
                    this.pos += 2;
                    path += (path.length > 0 ? ".&" : "&") + this.expectIdentifier("a field name").text;
                }
                const ofInstance = this.newType(Asn1TypeKind.OpenType, t);
                ofInstance.classReference = reference.referenceName;
                ofInstance.classModule = reference.referenceModule;
                ofInstance.classFieldPath = path;
                ofInstance.classArgumentsStart = reference.argumentsStart;
                return ofInstance;
            }
        }
        return reference;
    }

    private parseComponents(type: Asn1Type, choice: boolean): void {
        this.expect("{");
        if (this.accept("}")) {
            return;
        }
        let markers = 0;
        for (;;) {
            const t = this.peek();
            if (t.is("...")) {
                this.next();
                markers++;
                type.isExtensible = true;
                if (this.accept("!")) this.skipExceptionSpec();
            } else if (t.is("[[")) {
                this.next();
                if (this.peek().kind === Asn1TokenKind.Number && this.peek(1).is(":")) this.pos += 2; // version
                do {
                    type.parsedComponents.push(this.parseComponent(choice, true));
                } while (this.accept(","));
                this.expect("]]");
            } else {
                type.parsedComponents.push(this.parseComponent(choice, markers === 1));
            }
            if (this.accept(",")) continue;
            this.expect("}");
            nameUnnamed(type.parsedComponents);
            return;
        }
    }

    private parseComponent(choice: boolean, isExtension: boolean): Asn1Component {
        const t = this.peek();
        if (!choice && t.is("COMPONENTS")) {
            this.next();
            this.expect("OF");
            const of = this.parseType();
            const included = new Asn1Component("", of, false, null, isExtension, t.line, t.column);
            included.componentsOf = of;
            return included;
        }
        // 1988 syntax allowed components without a name: SEQUENCE { INTEGER, BOOLEAN }.
        let name = "";
        if (t.isValueReference && !this.peek(1).is("<")) {
            name = this.next().text;
        }
        const type = this.parseType();
        let optional = false;
        let defaultValue: Asn1Value | null = null;
        if (!choice) {
            if (this.accept("OPTIONAL")) optional = true;
            else if (this.accept("DEFAULT")) defaultValue = this.parseValueOrUse();
        }
        return new Asn1Component(name, type, optional, defaultValue, isExtension, t.line, t.column);
    }

    private parseNamedNumbers(enumerated: boolean, type: Asn1Type): Asn1NamedNumber[] {
        const list: Asn1NamedNumber[] = [];
        this.expect("{");
        let markers = 0;
        for (;;) {
            const t = this.peek();
            if (enumerated && t.is("...")) {
                this.next();
                markers++;
                type.isExtensible = true;
                if (this.accept("!")) this.skipExceptionSpec();
            } else {
                const name = this.expectIdentifier("a name");
                let value: Asn1Value | null = null;
                if (this.accept("(")) {
                    value = this.parseSignedNumberOrReference();
                    this.expect(")");
                } else if (!enumerated) {
                    throw this.error(`Expected "(" and a number after ${name}.`, this.peek());
                }
                list.push(new Asn1NamedNumber(name.text, value, markers === 1));
            }
            if (this.accept(",")) continue;
            this.expect("}");
            return list;
        }
    }

    /**
     * X.680 12.9: after a number, a fraction and an exponent written right after it (3.14, 1.5E3,
     * 2E-3) make a real number. A "." or a name that is apart from the number is something else.
     */
    private parseRealNumber(integer: Asn1Value): Asn1Value {
        let text = integer.text;
        let column = integer.column + text.length;
        const follows = (token: Asn1Token) => token.line === integer.line && token.column === column;
        const dot = this.peek();
        const digits = this.peek(1);
        if (dot.kind === Asn1TokenKind.Symbol && dot.text === "." && follows(dot) &&
            digits.kind === Asn1TokenKind.Number && digits.line === integer.line && digits.column === column + 1) {
            this.next();
            this.next();
            text += "." + digits.text;
            column += 1 + digits.text.length;
        }
        const exponent = this.peek();
        if (exponent.kind === Asn1TokenKind.Identifier && follows(exponent) && /^[eE]-?[0-9]+$/.test(exponent.text)) {
            text += this.next().text;
        }
        return text.length === integer.text.length ? integer : new Asn1Value(Asn1ValueKind.Real, text, integer.line, integer.column);
    }

    private parseSignedNumberOrReference(): Asn1Value {
        const t = this.peek();
        if (t.is("-") && this.peek(1).kind === Asn1TokenKind.Number) {
            this.next();
            const n = this.next();
            const negative = new Asn1Value(Asn1ValueKind.Integer, "-" + n.text, t.line, t.column);
            negative.number = -BigInt(n.text);
            return negative;
        }
        if (t.kind === Asn1TokenKind.Number) {
            this.next();
            const number = new Asn1Value(Asn1ValueKind.Integer, t.text, t.line, t.column);
            number.number = BigInt(t.text);
            return number;
        }
        if (t.isValueReference) {
            this.next();
            return new Asn1Value(Asn1ValueKind.Identifier, t.text, t.line, t.column);
        }
        throw this.error(`Expected a number, found ${t}.`, t);
    }

    /**
     * Type "::=" "{" values "}" (X.680 16.6): the type whose values are those of the set, which is
     * the type with the set as a constraint.
     */
    private parseValueSetType(): Asn1Type {
        let type = this.parseType();
        this.expect("::=");
        const set = this.parseConstraintText("{", "}");
        const constraint = "(" + set.substring(1, set.length - 1).trim() + ")";
        if (type.name !== null || type.constraint !== null || type.kind === Asn1TypeKind.Reference && type.target !== null) {
            // Already a type with a name, or with a constraint of its own: the set is on a reference to it.
            const wrapper = this.newType(Asn1TypeKind.Reference, this.peek());
            wrapper.referenceName = type.toString();
            wrapper.target = type;
            type = wrapper;
        }
        type.constraint = constraint;
        return type;
    }

    static parseValueSetTypeAt(module: Asn1Module, start: number, diagnostics: Asn1Diagnostic[],
        environment: Map<string, Asn1Argument> | null = null): Asn1Type {
        return Asn1Parser.at(module, start, environment, diagnostics).parseValueSetType();
    }

    /** "(" ... ")" with nested parentheses, returned as text (tokens separated by spaces). */
    private parseConstraintText(opening = "(", closing = ")"): string {
        const open = this.expect(opening);
        let sb = opening;
        let depth = 1;
        let previous = open;
        while (depth > 0) {
            const t = this.next();
            if (t.kind === Asn1TokenKind.EndOfText) {
                throw this.error("Constraint not closed.", open);
            }
            if (t.is(opening)) depth++;
            else if (t.is(closing)) depth--;
            // Spaces between tokens, except: after "(", before ")" and ",", around "..", after a
            // unary minus.
            const before = sb.length >= 2 ? sb[sb.length - 2] : "";
            const unaryMinus = previous.is("-") && (before === "(" || before === "." || before === " ");
            const space = !previous.is("(") && !t.is(")") && !t.is(",") && !t.is("..") && !previous.is("..") && !unaryMinus;
            if (space) sb += " ";
            sb += this.tokenText(t);
            previous = t;
        }
        return sb;
    }

    /** A token as it is written; for a parameter, what was given for it. */
    private tokenText(t: Asn1Token): string {
        switch (t.kind) {
            case Asn1TokenKind.CString: return `"${t.text}"`;
            case Asn1TokenKind.BString: return `'${t.text}'B`;
            case Asn1TokenKind.HString: return `'${t.text}'H`;
            case Asn1TokenKind.Identifier: return this.environment?.get(t.text)?.text ?? t.text;
            default: return t.text;
        }
    }

    private skipBalanced(open: string, close: string): void {
        const start = this.expect(open);
        let depth = 1;
        while (depth > 0) {
            const t = this.next();
            if (t.kind === Asn1TokenKind.EndOfText) throw this.error(`"${open}" not closed.`, start);
            if (t.is(open)) depth++;
            else if (t.is(close)) depth--;
        }
    }

    /** Exception specification after "!": skipped up to the next "," or "}" at the same level. */
    private skipExceptionSpec(): void {
        let depth = 0;
        for (;;) {
            const t = this.peek();
            if (t.kind === Asn1TokenKind.EndOfText) return;
            if (depth === 0 && (t.is(",") || t.is("}"))) return;
            if (t.is("{") || t.is("(")) depth++;
            else if (t.is("}") || t.is(")")) depth--;
            this.next();
        }
    }

    // ---------------------------------------------------------------
    // Values.
    // ---------------------------------------------------------------

    private parseValue(): Asn1Value {
        this.enter(this.peek());
        try {
            return this.parseValueCore();
        } finally {
            this.nesting--;
        }
    }

    private parseValueCore(): Asn1Value {
        const t = this.peek();
        switch (t.kind) {
            case Asn1TokenKind.Number:
                return this.parseRealNumber(this.parseSignedNumberOrReference());
            case Asn1TokenKind.CString:
                this.next();
                return new Asn1Value(Asn1ValueKind.String, t.text, t.line, t.column);
            case Asn1TokenKind.BString:
                this.next();
                return new Asn1Value(Asn1ValueKind.BinaryString, t.text, t.line, t.column);
            case Asn1TokenKind.HString:
                this.next();
                return new Asn1Value(Asn1ValueKind.HexString, t.text, t.line, t.column);
            case Asn1TokenKind.Symbol:
                if (t.is("-") && this.peek(1).kind === Asn1TokenKind.Number) {
                    return this.parseRealNumber(this.parseSignedNumberOrReference());
                }
                if (t.is("{")) {
                    return this.parseBraces();
                }
                break;
            case Asn1TokenKind.Identifier: {
                this.next();
                const given = this.environment?.get(t.text);
                if (given !== undefined && given.value !== null) {
                    return given.value; // a parameter: the value given for it
                }
                switch (t.text) {
                    case "TRUE":
                    case "FALSE":
                        return new Asn1Value(Asn1ValueKind.Boolean, t.text, t.line, t.column);
                    case "NULL":
                        return new Asn1Value(Asn1ValueKind.Null, t.text, t.line, t.column);
                    case "MIN":
                    case "MAX":
                    case "PLUS-INFINITY":
                    case "MINUS-INFINITY":
                        return new Asn1Value(Asn1ValueKind.Special, t.text, t.line, t.column);
                    default:
                        break;
                }
                if (this.peek().is(":")) {
                    this.next();
                    const chosen = this.parseValue();
                    const choice = new Asn1Value(Asn1ValueKind.Choice, t.text, t.line, t.column);
                    choice.elements = [chosen];
                    return choice;
                }
                if (t.isTypeReference && this.peek().is(".") && this.peek(1).isValueReference) {
                    this.next();
                    const name = this.next();
                    return new Asn1Value(Asn1ValueKind.Identifier, `${t.text}.${name.text}`, t.line, t.column);
                }
                return new Asn1Value(Asn1ValueKind.Identifier, t.text, t.line, t.column);
            }
            default:
                break;
        }
        throw this.error(`Expected a value, found ${t}.`, t);
    }

    /**
     * { ... }: OBJECT IDENTIFIER components (numbers, name(number), references), named values, bit
     * names, nested braces. Unknown symbols (object sets) are kept as Special values.
     */
    private parseBraces(): Asn1Value {
        const at = this.pos;
        const open = this.expect("{");
        const elements: Asn1Value[] = [];
        while (!this.accept("}")) {
            const t = this.peek();
            if (t.kind === Asn1TokenKind.EndOfText) {
                throw this.error('"{" not closed.', open);
            }
            if (this.accept(",")) continue;
            if (t.kind === Asn1TokenKind.Identifier && this.peek(1).is("(") &&
                (this.peek(2).kind === Asn1TokenKind.Number || this.peek(2).isValueReference) && this.peek(3).is(")")) {
                // name(number) in an OBJECT IDENTIFIER.
                this.next();
                this.next();
                const n = this.next();
                this.next();
                const value = new Asn1Value(Asn1ValueKind.Identifier, t.text, t.line, t.column);
                if (n.kind === Asn1TokenKind.Number) {
                    value.writtenNumber = BigInt(n.text);
                    value.number = value.writtenNumber;
                } else {
                    value.elements = [new Asn1Value(Asn1ValueKind.Identifier, n.text, n.line, n.column)];
                }
                elements.push(value);
                continue;
            }
            if (t.kind === Asn1TokenKind.Symbol && !t.is("{") && !(t.is("-") && this.peek(1).kind === Asn1TokenKind.Number)) {
                this.next();
                elements.push(new Asn1Value(Asn1ValueKind.Special, t.text, t.line, t.column));
                continue;
            }
            elements.push(this.parseValue());
        }
        const braces = new Asn1Value(Asn1ValueKind.Braces, "", open.line, open.column);
        braces.elements = elements;
        braces.bracesStart = at;
        braces.environment = this.environment;
        return braces;
    }
}

function allSyntaxFields(items: readonly Asn1SyntaxItem[]): string[] {
    const names: string[] = [];
    for (const item of items) {
        if (item.field !== null) names.push(item.field);
        if (item.group !== null) pushAll(names, allSyntaxFields(item.group));
    }
    return names;
}

/** True if the closing bracket is the one of the opening bracket. */
function closes(opening: Asn1Token, closing: Asn1Token): boolean {
    return closing.is(opening.text === "{" ? "}" : opening.text === "(" ? ")" : "]");
}

function isLiteral(t: Asn1Token, literal: string): boolean {
    return (t.kind === Asn1TokenKind.Identifier || t.kind === Asn1TokenKind.Symbol) && t.text === literal;
}

function onlyDots(text: string): boolean {
    if (text.length === 0) return false;
    for (const c of text) {
        if (c !== ".") return false;
    }
    return true;
}

/** True for digits alone that make a number up to 2^31 - 1. */
function isInt32(text: string): boolean {
    if (text.length === 0) return false;
    for (const c of text) {
        if (c < "0" || c > "9") return false;
    }
    return BigInt(text) <= BigInt(INT32_MAX);
}

/**
 * A type can have one component without a name, which is told apart by having none. The others take the
 * name of their type with a small initial (Time: time; INTEGER: integer), and a number if another
 * component has that name: so every component can be given, and found.
 */
export function nameUnnamed(components: readonly Asn1Component[]): void {
    let first = true;
    // The names taken, and for each name given here the next number to try: found once, not looked
    // for again among all the components for each one.
    let names: Set<string> | null = null;
    let next: Map<string, number> | null = null;
    for (const c of components) {
        if (c.name.length > 0 || c.componentsOf !== null) continue;
        if (first) {
            first = false;
            continue;
        }
        names ??= new Set(components.map(x => x.name));
        next ??= new Map();
        let typeName = c.type.referenceName ?? Asn1TypeKind[c.type.kind]!;
        typeName = typeName.substring(typeName.lastIndexOf(".") + 1);
        const baseName = typeName[0]!.toLowerCase() + typeName.substring(1);
        let name = baseName;
        let n = next.get(baseName) ?? 2;
        for (; names.has(name); n++) {
            name = baseName + n;
        }
        next.set(baseName, n);
        (c as { name: string }).name = name;
        names.add(name);
    }
}
