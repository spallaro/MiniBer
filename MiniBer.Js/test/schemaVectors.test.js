/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// MiniBer.UnitTests/TestData/SchemaVectors.txt holds ASN.1 modules to read and data to decode with
// them, each followed by what the .NET library makes of it: types, values, classes, objects, decoded
// values, encodings, errors. This test makes the same of them with the JavaScript library and
// compares, line by line: the two libraries are proven to behave the same.

import assert from "node:assert/strict";
import { existsSync, readFileSync, readdirSync, statSync } from "node:fs";
import { test } from "node:test";
import {
    Asn1ParseError, Asn1Schema, Asn1SchemaError, Asn1FieldKind, Asn1TagDefault, Asn1TagMode, Asn1TypeKind, Asn1ValueKind,
    DecodeOptions, EncodingRules, UniversalTypes, noNodeLimit,
} from "../dist/index.js";

const tests = new URL("../../MiniBer.UnitTests/", import.meta.url);
const file = new URL("TestData/SchemaVectors.txt", tests);

test("the schema vectors are what the library gives", { skip: !existsSync(file) && "the vectors are in the repository, not in the package" }, () => {
    const expected = trimEnd(readFileSync(file, "utf8").replaceAll("\r\n", "\n")).split("\n");
    const actual = run(expected);
    let lastCase = "";
    for (let i = 0; i < Math.min(expected.length, actual.length); i++) {
        if (expected[i].startsWith("> ")) lastCase = expected[i];
        if (expected[i] !== actual[i]) {
            assert.equal(actual[i], expected[i], `Line ${i + 1}, case "${lastCase}".`);
        }
    }
    assert.equal(actual.length, expected.length);
});

function trimEnd(text) {
    let end = text.length;
    while (end > 0 && text[end - 1] === "\n") end--;
    return text.substring(0, end);
}

function run(lines) {
    const output = [];
    let schema = null;
    for (let i = 0; i < lines.length; i++) {
        const line = lines[i];
        if (line.startsWith("#")) {
            output.push(line);
        } else if (line.startsWith("> schema ")) {
            output.push(line);
            schema = schemaCase(() => sources(line.substring(9)), output);
        } else if (line === "> text") {
            output.push(line);
            let text = "";
            for (; i + 1 < lines.length && lines[i + 1].startsWith("|"); i++) {
                output.push(lines[i + 1]);
                text += lines[i + 1].substring(2) + "\n";
            }
            schema = schemaCase(() => [text], output);
        } else if (line.startsWith("> decode ") || line.startsWith("> file ")) {
            output.push(line);
            const parts = line.split(" ");
            const data = parts[1] === "file"
                ? new Uint8Array(readFileSync(new URL("TestData/" + parts[4], tests)))
                : Uint8Array.from(parts.slice(4).filter(p => p.length > 0), p => Number.parseInt(p, 16));
            const settings = { options: options(parts[2]), maxDepth: limit(parts[2], "depth=", 64), maxNodes: limit(parts[2], "nodes=", noNodeLimit) };
            decodeCase(schema, settings, parts[3], data, parts[1] !== "file", output);
        } else if (line.startsWith("> json ") || line.startsWith("> xml ")) {
            output.push(line);
            const parts = line.split(" ");
            const text = parts.length > 4 ? parts.slice(4).join(" ") : "";
            textCase(schema, parts[1] === "json", options(parts[2]), parts[3], text, output);
        }
    }
    return output;
}

// ---------------------------------------------------------------
// Cases.
// ---------------------------------------------------------------

// Files and folders of modules, relative to the folder of the .NET tests; a folder stands for its .asn files.
function sources(names) {
    const texts = [];
    for (const name of names.split(" ")) {
        const path = new URL(name, tests);
        if (statSync(path).isDirectory()) {
            const files = readdirSync(path).filter(f => f.endsWith(".asn")).sort();
            for (const f of files) {
                texts.push(readFileSync(new URL(name + "/" + f, tests), "utf8"));
            }
        } else {
            texts.push(readFileSync(path, "utf8"));
        }
    }
    return texts;
}

function schemaCase(texts, output) {
    let schema;
    try {
        schema = Asn1Schema.parse(texts());
    } catch (ex) {
        if (!(ex instanceof Asn1SchemaError)) throw ex;
        output.push("error: " + ex.message);
        return null;
    }
    output.push("diagnostics: " + schema.diagnostics.length);
    for (const d of schema.diagnostics) {
        output.push("  " + d);
    }
    for (const module of schema.modules) {
        dumpModule(module, output);
    }
    return schema;
}

function decodeCase(schema, settings, typeName, data, indented, output) {
    if (schema === null) {
        output.push("error: no schema");
        return;
    }
    let element;
    try {
        element = schema.decode(data, typeName, settings);
    } catch (ex) {
        if (ex instanceof Asn1ParseError) {
            output.push("error: " + ex.message);
            return;
        }
        if (ex instanceof RangeError) {
            output.push("error: no such type");
            return;
        }
        throw ex;
    }
    written(schema, element, output);
    textForms(schema, element, indented, output);
}

// JSON or XML read as a value of a type: the value, and its encodings. In an "xml" case, "\n" stands
// for a line break.
function textCase(schema, json, decodeOptions, typeName, text, output) {
    if (schema === null) {
        output.push("error: no schema");
        return;
    }
    let element;
    try {
        element = json
            ? schema.fromJson(text, typeName, decodeOptions)
            : schema.fromXml(text.replaceAll("\\n", "\n"), typeName, decodeOptions);
    } catch (ex) {
        if (ex instanceof Asn1ParseError) {
            output.push("error: " + textError(ex.message));
            return;
        }
        if (ex instanceof RangeError) {
            output.push("error: no such type");
            return;
        }
        throw ex;
    }
    written(schema, element, output);
    textForms(schema, element, false, output);
}

// Messages that are not the same in the two libraries: those of the XML reader (in .NET, the one of
// the framework) and those about a value that can't be encoded, which name types of .NET.
function textError(message) {
    for (const prefix of ["Invalid XML: ", "Invalid JSON value: ", "Invalid XML value: "]) {
        if (message.startsWith(prefix)) {
            return prefix.substring(0, prefix.length - 2);
        }
    }
    return message;
}

// The value as JSON and as XML, and what comes of reading each again.
function textForms(schema, element, indented, output) {
    for (const json of [true, false]) {
        const name = json ? "json" : "xml";
        let text;
        try {
            text = json ? schema.toJson(element) : schema.toXml(element);
            output.push(...`${name}: ${text}`.split("\n")); // a string can hold line breaks
            if (indented) {
                for (const line of (json ? schema.toJson(element, true) : schema.toXml(element, true)).split("\n")) {
                    output.push("  " + line);
                }
            }
        } catch (ex) {
            if (ex instanceof Asn1ParseError) {
                // Data that is read and can't be written. A character that XML can't hold is found by
                // the writer of each language, with its own words.
                output.push(ex.cause instanceof RangeError || ex.cause instanceof TypeError ? `${name}: error` : `${name}: error: ${ex.message}`);
                continue;
            }
            if (!(ex instanceof RangeError || ex instanceof TypeError)) throw ex;
            output.push(`${name}: error`);
            continue;
        }
        try {
            const back = json ? schema.fromJson(text, element.type) : schema.fromXml(text, element.type);
            output.push(`${name}.der: ${hex(schema.encodeElement(back))}`);
        } catch (ex) {
            if (ex instanceof Asn1ParseError) output.push(`${name}.der: error: ${textError(ex.message)}`);
            else if (ex instanceof RangeError || ex instanceof TypeError) output.push(`${name}.der: error`);
            else throw ex;
        }
    }
}

// The value in ASN.1 notation, what the notation doesn't show, and the encodings.
function written(schema, element, output) {
    for (const line of element.toString().replaceAll("\r\n", "\n").split("\n")) {
        output.push("  " + line);
    }
    details(element, element.name, 0, output);
    for (const [name, rules] of [["der", EncodingRules.Der], ["ber", EncodingRules.Ber]]) {
        try {
            output.push(`${name}: ${hex(schema.encodeElement(element, rules))}`);
        } catch (ex) {
            if (!(ex instanceof RangeError || ex instanceof TypeError)) throw ex;
            output.push(`${name}: error`);
        }
    }
}

// What toString doesn't show: named bits, DEFAULT values, unknown extensions.
function details(element, path, depth, output) {
    if (depth > 40) return;
    if (element.namedBits.length > 0) {
        output.push(`bits ${path}: ${element.namedBits.join(" ")}`);
    }
    if (element.isDefault) {
        output.push(`default ${path}`);
    }
    if (element.unknownExtensions.length > 0) {
        output.push(`unknown ${path}: ${element.unknownExtensions.map(n => n.tag.toString()).join(" ")}`);
    }
    for (const field of element.fields) {
        details(field, `${path}.${field.name}`, depth + 1, output);
    }
    for (let i = 0; i < element.items.length; i++) {
        details(element.items[i], `${path}[${i}]`, depth + 1, output);
    }
    if (element.chosen !== null) {
        details(element.chosen, `${path}.${element.chosen.name}`, depth + 1, output);
    }
    if (element.definedValue !== null) {
        details(element.definedValue, path + "!", depth + 1, output);
    }
}

// ---------------------------------------------------------------
// What is written of a schema.
// ---------------------------------------------------------------

function dumpModule(module, output) {
    output.push(`module ${module.name} oid=${module.objectIdentifier ?? "-"} tags=${Asn1TagDefault[module.tagDefault]}` +
        ` extensible=${flag(module.extensibilityImplied)}`);
    for (const name of sorted(module.imports.keys())) {
        output.push(`  import ${name} from ${module.imports.get(name)}`);
    }
    for (const name of sorted(module.types.keys())) {
        const type = module.types.get(name);
        output.push(`  type ${name} ::= ${describe(type)}`);
        inside(type, 2, output);
    }
    for (const name of sorted(module.values.keys())) {
        const value = module.values.get(name);
        output.push(`  value ${value} | ${Asn1ValueKind[value.value.kind]} number=${value.value.number ?? "-"}` +
            ` oid=${value.value.objectIdentifier ?? "-"} elements=${value.value.elements.length}`);
    }
    for (const name of sorted(module.classes.keys())) {
        const c = module.classes.get(name);
        output.push(`  class ${name} ::= ${c}`);
        for (const field of c.fields) {
            output.push(`    ${field} | ${Asn1FieldKind[field.kind]} unique=${flag(field.isUnique)} optional=${flag(field.isOptional)}` +
                ` default=${flag(field.hasDefault)} type=${field.type ?? "-"} typeField=${field.typeField ?? "-"}` +
                ` class=${field.className ?? "-"}`);
        }
        if (c.syntax !== null) {
            output.push(`    syntax ${c.syntax.join(" ")}`);
        }
    }
    for (const name of sorted(module.objects.keys())) {
        const o = module.objects.get(name);
        output.push(`  object ${name} ${o.class.name} ::= ${o}`);
    }
    for (const name of sorted(module.objectSets.keys())) {
        const set = module.objectSets.get(name);
        output.push(`  set ${name} ${set.class.name} ::= ${set} | objects=${set.objects.length} extensible=${flag(set.isExtensible)}`);
    }
}

function describe(type) {
    let text = `${type} | ${Asn1TypeKind[type.kind]}`;
    if (type.universalType !== null) text += ` universal=${UniversalTypes[type.universalType]}`;
    if (type.tag !== null) text += ` tag=${type.tag} ${type.tagMode === null ? "-" : Asn1TagMode[type.tagMode]}`;
    if (type.isExtensible) text += " extensible";
    if (type.constraint !== null) text += ` constraint=${type.constraint}`;
    if (type.definedBy !== null) text += ` definedBy=${type.definedBy}`;
    if (type.referenceName !== null) text += ` reference=${type.referenceModule ?? "-"}.${type.referenceName}`;
    if (type.kind === Asn1TypeKind.Reference) text += ` target=${type.target === null ? "none" : type.target.name ?? "(unnamed)"}`;
    if (type.classField !== null) text += ` field=${type.classField.name}`;
    if (type.objectSet !== null) text += ` set=${type.objectSet.name ?? type.objectSet.toString()}`;
    if (type.contained !== null) text += ` contained=${type.contained}`;
    if (type.elementName !== null) text += ` elementName=${type.elementName}`;
    if (type.namedNumbers.length > 0) text += ` named=${type.namedNumbers.join(",")}`;
    return text;
}

function inside(type, depth, output) {
    if (depth > 12) return;
    const indent = " ".repeat(depth * 2);
    for (const c of type.components) {
        output.push(`${indent}${c.name}: ${describe(c.type)}` + (c.isOptional ? " OPTIONAL" : "") +
            (c.defaultValue !== null ? ` DEFAULT ${c.defaultValue}` : "") + (c.isExtensionAddition ? " addition" : ""));
        if (c.type.kind !== Asn1TypeKind.Reference) {
            inside(c.type, depth + 1, output);
        }
    }
    if (type.elementType !== null) {
        output.push(`${indent}of: ${describe(type.elementType)}`);
        if (type.elementType.kind !== Asn1TypeKind.Reference) {
            inside(type.elementType, depth + 1, output);
        }
    }
}

// ---------------------------------------------------------------
// Helpers.
// ---------------------------------------------------------------

// The order of the UTF-16 code units: the ordinal order of .NET.
function sorted(names) {
    return [...names].sort();
}

function flag(value) {
    return value ? "yes" : "no";
}

function options(text) {
    let result = DecodeOptions.None;
    for (const part of text.split("+")) {
        if (part === "der") result |= DecodeOptions.RequireDer;
        else if (part === "cer") result |= DecodeOptions.RequireCer;
        else if (part === "check") result |= DecodeOptions.CheckConstraints;
    }
    return result;
}

// "depth=3", "nodes=100" among the options: the limits of the call.
function limit(text, name, without) {
    const part = text.split("+").find(p => p.startsWith(name));
    return part === undefined ? without : Number(part.substring(name.length));
}

function hex(bytes) {
    return Array.from(bytes, b => b.toString(16).toUpperCase().padStart(2, "0")).join("");
}
