/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Asn1TypeKind } from "./model.js";
import type { Asn1Module, Asn1Type } from "./model.js";
import { Asn1Schema } from "./schema.js";
import { camel, pascal, shapeOf, unique, unknownAlternativeKey, unknownExtensionsKey } from "./shape.js";
import type { Shape } from "./shape.js";

/** How generateTypeScript writes the code. */
export interface GenerateOptions {
    /** The name the library is imported with. Default: "miniber". */
    package?: string;
    /** The extension the generated files import each other with. Default: ".js"; "" for a bundler. */
    importExtension?: string;
}

/** A file written by generateTypeScript. */
export interface GeneratedFile {
    /**
     * The name of the file: the name of the module and ".ts", or "asn1Schema.ts". A module whose name
     * is that of another file but for the case of its letters has a number after its name: the files
     * don't replace each other where the case of a file name doesn't count.
     */
    name: string;
    text: string;
}

/** What generateTypeScript gives. */
export interface GeneratedCode {
    /** A file for each module, and "asn1Schema.ts" with the modules themselves. */
    files: GeneratedFile[];
    /** What was left out or could not be resolved: imports from modules not given, constructs not supported. */
    warnings: string[];
}

/** The file with the modules, which the others import. */
const holder = "asn1Schema";

// Words that can't be the name of a constant.
const reserved = [
    "arguments", "await", "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else",
    "enum", "eval", "export", "extends", "false", "finally", "for", "function", "if", "implements", "import", "in", "instanceof",
    "interface", "let", "new", "null", "package", "private", "protected", "public", "return", "static", "super", "switch", "this",
    "throw", "true", "try", "typeof", "undefined", "var", "void", "while", "with", "yield",
];

/**
 * Writes TypeScript for the types of ASN.1 modules: for each type a TypeScript type that describes
 * its values, and a constant with the same name, an Asn1Codec, to decode and encode them. OBJECT
 * IDENTIFIER and INTEGER values of the modules become constants.
 * @param texts The modules: all those that import from each other, together.
 * @throws Asn1SchemaError The modules have errors.
 */
export function generateTypeScript(texts: string | readonly string[], options: GenerateOptions = {}): GeneratedCode {
    const all = typeof texts === "string" ? [texts] : [...texts];
    if (all.some(text => typeof text !== "string")) {
        throw new TypeError("The modules must be given as text.");
    }
    return new Generator(Asn1Schema.parse(all), options).run(all);
}

interface Entry {
    module: Asn1Module;
    name: string;
}

interface Text {
    text: string;
    /** True if the text must be put in brackets to add "[]" to it. */
    union: boolean;
}

class Generator {
    private readonly library: string;
    private readonly extension: string;
    private readonly entries = new Map<Asn1Type, Entry>();
    private readonly used = new Map<Asn1Module, Set<string>>();
    private readonly warnings: string[] = [];
    // The name of the file of each module, without the extension.
    private readonly fileNames = new Map<Asn1Module, string>();

    // Of the module being written.
    private module!: Asn1Module;
    private readonly aliases = new Map<Asn1Module, string>();
    private usesLibrary = false;
    private readonly inside: Asn1Type[] = [];
    // Uses of parameterized types met while writing, still to be written.
    private readonly pending: Asn1Type[] = [];
    private declaring = "";

    constructor(private readonly schema: Asn1Schema, options: GenerateOptions) {
        this.library = options.package ?? "miniber";
        this.extension = options.importExtension ?? ".js";
    }

    run(texts: string[]): GeneratedCode {
        for (const d of this.schema.diagnostics) {
            this.warnings.push(`${d.moduleName ?? "?"}(${d.line},${d.column}): ${d.message}`);
        }
        const valueNames = new Map<Asn1Module, Map<string, string>>();
        for (const module of this.schema.modules) {
            const used = new Set<string>(["miniber", "schema", "Uint8Array", "Record", ...reserved]);
            this.used.set(module, used);
            for (const [key, type] of module.types) {
                const entry = { module, name: unique(pascal(key), used) };
                this.entries.set(type, entry);
                // A type that is a parameterized type with its parameters (Certificate ::= SIGNED{TBSCertificate})
                // gives its name to that use.
                const use = type.kind === Asn1TypeKind.Reference ? type.target : null;
                if (use !== null && use.name !== null && use.kind !== Asn1TypeKind.Reference && !this.entries.has(use)) {
                    this.entries.set(use, entry);
                }
            }
            const names = new Map<string, string>();
            for (const key of module.values.keys()) {
                const name = camel(key);
                names.set(key, unique(used.has(name) && reserved.includes(name) ? name + "_" : name, used));
            }
            valueNames.set(module, names);
        }
        // File names that differ only in the case of their letters are one file on Windows and macOS:
        // a module named Asn1Schema would replace asn1Schema.ts, and FOO the file of Foo.
        const taken = new Set<string>([holder.toLowerCase()]);
        for (const module of this.schema.modules) {
            let name = module.name;
            for (let i = 2; taken.has(name.toLowerCase()); i++) {
                name = `${module.name}_${i}`;
            }
            taken.add(name.toLowerCase());
            this.fileNames.set(module, name);
        }
        const files: GeneratedFile[] = [{ name: `${holder}.ts`, text: this.holder(texts) }];
        for (const module of this.schema.modules) {
            files.push({ name: `${this.fileNames.get(module)!}.ts`, text: this.moduleFile(module, valueNames.get(module)!) });
        }
        return { files, warnings: this.warnings };
    }

    private static header(): string {
        return "// <auto-generated>\n//     Generated by miniber from ASN.1 modules. Changes will be lost.\n// </auto-generated>\n";
    }

    private holder(texts: string[]): string {
        let code = Generator.header();
        code += `import { Asn1Schema } from ${JSON.stringify(this.library)};\n\n`;
        code += "let parsed: Asn1Schema | undefined;\n\n";
        code += "/** The ASN.1 modules the types were generated from, parsed when they are first needed. */\n";
        code += "export function schema(): Asn1Schema {\n";
        code += "    return parsed ??= Asn1Schema.parse([\n";
        for (const text of texts) {
            // A carriage return alone is written as an escape: as it is, TypeScript would read it as a
            // line feed, which ends a "--" comment that the carriage return doesn't end, and the text
            // would not be the module the code was generated from. Half of a surrogate pair too: it
            // can't be written to a file. A line of the module ends as those of the code do, but not
            // inside a quoted string, where the carriage return is part of the value.
            const literal = lineFeedsOutsideStrings(text).replaceAll("\\", "\\\\").replaceAll("`", "\\`").replaceAll("${", "\\${")
                .replaceAll("\r", "\\r")
                .replace(/[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/g,
                    half => "\\u" + half.charCodeAt(0).toString(16));
            code += "        `" + literal + "`,\n";
        }
        code += "    ]);\n}\n";
        return code;
    }

    private moduleFile(module: Asn1Module, valueNames: Map<string, string>): string {
        this.module = module;
        this.aliases.clear();
        this.usesLibrary = false;
        let body = "";

        for (const [key, assignment] of module.values) {
            const value = assignment.value;
            let literal: string;
            if (value.objectIdentifier !== null) {
                literal = JSON.stringify(value.objectIdentifier);
            } else if (value.number !== null) {
                literal = Number.isSafeInteger(Number(value.number)) ? value.number.toString() : `${value.number}n`;
            } else {
                continue;
            }
            body += `${doc(assignment.toString(), "")}export const ${valueNames.get(key)!} = ${literal};\n`;
        }
        if (body.length > 0) body += "\n";

        let codecs = false;
        for (const [key, type] of module.types) {
            const name = this.entries.get(type)!.name;
            const schemaName = `${module.name}.${key}`;
            this.declaring = schemaName;
            this.inside.length = 0;
            const shape = shapeOf(type);
            const alias = this.named(type, shape, this.entries.get(type)!);
            body += doc(`ASN.1: ${schemaName} ::= ${type}`, "");
            body += alias === null && shape.kind === "struct"
                ? `export interface ${name} ${this.struct(shape, "", false)}\n`
                : `export type ${name} =${written(alias ?? this.inline(shape, "", true).text)};\n`;
            body += `export const ${name} = new miniber.Asn1Codec<${name}>(schema, ${JSON.stringify(schemaName)});\n\n`;
            codecs = true;
        }
        // Parameterized types with their parameters, where no type of the modules is that use: one type
        // for every use with the same parameters, beside the types of the module that uses it first.
        for (let i = 0; i < this.pending.length; i++) {
            const type = this.pending[i]!;
            const name = this.entries.get(type)!.name;
            this.declaring = `${module.name}.${name}`;
            this.inside.length = 0;
            const shape = shapeOf(type);
            body += doc(`ASN.1: ${type}`, "");
            body += shape.kind === "struct"
                ? `export interface ${name} ${this.struct(shape, "", false)}\n\n`
                : `export type ${name} =${written(this.inline(shape, "", true).text)};\n\n`;
        }
        this.pending.length = 0;
        this.usesLibrary ||= codecs;

        let code = Generator.header();
        if (this.usesLibrary) code += `import * as miniber from ${JSON.stringify(this.library)};\n`;
        if (codecs) code += `import { schema } from ${JSON.stringify(`./${holder}${this.extension}`)};\n`;
        for (const [other, alias] of this.aliases) {
            code += `import type * as ${alias} from ${JSON.stringify(`./${this.fileNames.get(other)!}${this.extension}`)};\n`;
        }
        if (body.length === 0) body = "export {};\n";
        return code + "\n" + body.trimEnd() + "\n";
    }

    /**
     * The name of a type of the modules, for a position that is that type and whose values have the
     * same shape: a constraint written at the position can make an INTEGER a number, not a bigint.
     */
    private named(position: Asn1Type | null, shape: Shape, self: Entry | null): string | null {
        let t = position;
        for (let guard = 0; t !== null && guard < 1000; guard++) {
            const entry = this.entries.get(t);
            if (entry !== undefined && entry !== self) {
                const other = shapeOf(t);
                if (other.kind === shape.kind && other.universal === shape.universal && other.type === shape.type) {
                    return this.reference(entry);
                }
            }
            if (t.kind !== Asn1TypeKind.Reference) break;
            t = t.target;
        }
        return null;
    }

    private reference(entry: Entry): string {
        if (entry.module === this.module) return entry.name;
        let alias = this.aliases.get(entry.module);
        if (alias === undefined) {
            alias = unique(pascal(entry.module.name), this.used.get(this.module)!);
            this.aliases.set(entry.module, alias);
        }
        return `${alias}.${entry.name}`;
    }

    private text(position: Asn1Type | null, indent: string): Text {
        const shape = shapeOf(position);
        const name = this.named(position, shape, null);
        return name !== null ? { text: name, union: false } : this.inline(shape, indent);
    }

    private inline(shape: Shape, indent: string, declared = false): Text {
        const plain = (text: string): Text => ({ text, union: false });
        const type = shape.type;
        if (!declared && type !== null && type.name !== null && shape.kind !== "list") {
            // Pair{BOOLEAN} is PairBoolean: the parameterized type and what is given for its parameters.
            const name = pascal(type.name) + (type.argumentNames ?? []).map(argumentName).join("");
            const entry = { module: this.module, name: unique(name, this.used.get(this.module)!) };
            this.entries.set(type, entry);
            this.pending.push(type);
            return plain(entry.name);
        }
        switch (shape.kind) {
            case "boolean":
                return plain("boolean");
            case "number":
            case "real":
                return plain("number");
            case "bigint":
                return plain("bigint");
            case "text":
            case "oid":
            case "octetText":
                return plain("string");
            case "bytes":
                return plain("Uint8Array");
            case "bits":
                this.usesLibrary = true;
                return plain("miniber.BitString");
            case "time":
                this.usesLibrary = true;
                return plain("miniber.Asn1Time");
            case "null":
                return plain("null");
            case "enum": {
                const names = shape.type!.namedNumbers.map(n => JSON.stringify(n.name));
                // An extensible ENUMERATED keeps an item of a later version, as its number.
                if (shape.isExtensible || names.length === 0) names.push("bigint");
                return { text: names.join(" | "), union: names.length > 1 };
            }
            case "flags": {
                // The names of the bits set; a bit set that has no name, as its number.
                const names = shape.type!.namedNumbers.map(n => JSON.stringify(n.name));
                return plain(`(${names.join(" | ")} | number)[]`);
            }
            case "list":
            case "struct":
            case "choice": {
                // A type inside itself with no name to stop at: a parameterized type that uses itself.
                if (this.inside.includes(shape.type!)) {
                    this.warnings.push(`${this.declaring}: a type without a name contains itself: written as unknown.`);
                    return plain("unknown");
                }
                this.inside.push(shape.type!);
                try {
                    if (shape.kind === "list") {
                        const item = this.text(shape.type!.elementType, indent);
                        return plain(item.union ? `(${item.text})[]` : `${item.text}[]`);
                    }
                    return shape.kind === "struct" ? plain(this.struct(shape, indent, true)) : this.choice(shape, indent);
                } finally {
                    this.inside.pop();
                }
            }
            default:
                this.usesLibrary = true;
                return plain("miniber.Node");
        }
    }

    private struct(shape: Shape, indent: string, inline: boolean): string {
        const inner = indent + "    ";
        let body = "";
        for (const m of shape.members) {
            const type = this.text(m.type, inner).text;
            if (m.name.length === 0) {
                body += doc("The component without a name.", inner);
            } else if (m.hasDefault) {
                body += doc("Has a DEFAULT: can be left out.", inner);
            }
            body += `${inner}${m.key}${m.optional ? "?" : ""}:${written(type)};\n`;
            if (m.decodedKey !== null) {
                const decoded = m.decodedKind === "list" ? "unknown[]"
                    : m.decodedKind === "typed" ? this.text(m.decodedType, inner).text
                    : "unknown";
                const what = m.decodedKind === "typed"
                    ? "with the type the schema says it contains"
                    : "with the type the object set of the schema gives for it";
                body += doc(`The value in ${m.key} as it was when this object was decoded, ${what}. ` +
                    "Absent if there is none, or if the object was not decoded. It is not used to encode.", inner);
                body += `${inner}readonly ${m.decodedKey}?: ${decoded};\n`;
            }
        }
        if (shape.skipped > 0) {
            this.warnings.push(`${this.declaring}: only one component without a name per type is supported: the others are not generated.`);
        }
        if (shape.isExtensible) {
            this.usesLibrary = true;
            body += doc("Components of later versions of the type, kept as they are.", inner);
            body += `${inner}${unknownExtensionsKey}?: miniber.Node[];\n`;
        }
        if (body.length === 0) {
            return inline ? "Record<string, never>" : "{\n}";
        }
        return `{\n${body}${indent}}`;
    }

    private choice(shape: Shape, indent: string): Text {
        const inner = indent + "    ";
        const alternatives = shape.members.map(m => `{ ${m.key}: ${this.text(m.type, inner).text} }`);
        if (shape.skipped > 0) {
            this.warnings.push(`${this.declaring}: an alternative without a name is not generated.`);
        }
        if (shape.isExtensible) {
            // An alternative of a later version of the type, kept as it is.
            this.usesLibrary = true;
            alternatives.push(`{ ${unknownAlternativeKey}: miniber.Node }`);
        }
        if (alternatives.length === 0) {
            return { text: "never", union: false };
        }
        const line = alternatives.join(" | ");
        if (alternatives.length <= 3 && !line.includes("\n") && indent.length + line.length <= 110) {
            return { text: line, union: alternatives.length > 1 };
        }
        return { text: alternatives.map(a => `\n${inner}| ${a}`).join(""), union: true };
    }
}

/**
 * A part of a type name from the name of what is given for a parameter: BOOLEAN is Boolean,
 * OCTET STRING is OctetString, ub-name is UbName, UTF8String and CertExtensions as they are.
 */
function argumentName(name: string): string {
    return /[a-z]/.test(name)
        ? pascal(name)
        : name.split(/[ -]/).filter(w => w.length > 0).map(w => w[0]!.toUpperCase() + w.substring(1).toLowerCase()).join("");
}

/** After "=": a type on one line, or one that starts on the next. */
function written(text: string): string {
    return text.startsWith("\n") ? text : " " + text;
}

function doc(text: string, indent: string): string {
    text = text.replace(/\s+/g, " ");
    if (text.length > 300) text = text.substring(0, 300) + "...";
    return `${indent}/** ${text.replaceAll("*/", "* /")} */\n`;
}

/**
 * The text of a module with a line feed for every carriage return and line feed, but for those
 * inside a quoted character string ("..."), which are characters of its value. Comments and strings
 * are told apart as the lexer does (X.680 12.6, 12.10, 12.14).
 */
function lineFeedsOutsideStrings(text: string): string {
    if (!text.includes("\r\n")) {
        return text;
    }
    let out = "";
    let copied = 0;
    let pos = 0;
    // A line break at pos, outside a string: one line feed.
    const lineBreak = () => {
        if (text[pos] === "\r" && text[pos + 1] === "\n") {
            out += text.substring(copied, pos);
            copied = pos + 1;
        }
    };
    while (pos < text.length) {
        const c = text[pos]!;
        if (c === "-" && text[pos + 1] === "-") {
            pos += 2;
            while (pos < text.length && text[pos] !== "\n") {
                if (text[pos] === "-" && text[pos + 1] === "-") {
                    pos += 2;
                    break;
                }
                lineBreak();
                pos++;
            }
        } else if (c === "/" && text[pos + 1] === "*") {
            let depth = 0;
            do {
                if (text[pos] === "/" && text[pos + 1] === "*") { depth++; pos += 2; }
                else if (text[pos] === "*" && text[pos + 1] === "/") { depth--; pos += 2; }
                else {
                    lineBreak();
                    pos++;
                }
            } while (depth > 0 && pos < text.length);
        } else if (c === '"') {
            pos++;
            while (pos < text.length) {
                if (text[pos] === '"') {
                    if (text[pos + 1] !== '"') break;
                    pos++;
                }
                pos++;
            }
            pos++;
        } else if (c === "'") {
            pos++;
            while (pos < text.length && text[pos] !== "'") {
                lineBreak();
                pos++;
            }
            pos++;
        } else {
            lineBreak();
            pos++;
        }
    }
    return out + text.substring(copied);
}
