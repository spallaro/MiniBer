/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// The data and the ASN.1 modules that are open, and what the library reads in them: what the page
// shows, without the page. The library is given, not imported: the page and the tests each have
// their own way to it.

// Longer values are shortened in a row; the details show more of them.
const rowLength = 60;
const detailLength = 2000;

/**
 * Data with more nodes than these is not shown: a few megabytes can hold millions of them, and the
 * rows of all of them would take the memory of the page.
 */
export const mostNodes = 200_000;

/** Data and a module to begin with: a value with an open type, named numbers and named bits. */
export const sample = Object.freeze({
    moduleName: "Demo.asn",
    typeName: "Demo.Signed",
    module: `Demo DEFINITIONS ::= BEGIN

    ALGORITHM ::= CLASS {
        &id    OBJECT IDENTIFIER UNIQUE,
        &Type  OPTIONAL
    } WITH SYNTAX { [PARAMS &Type] ID &id }

    sha256WithRSAEncryption ALGORITHM ::= { PARAMS NULL ID { 1 2 840 113549 1 1 11 } }
    Algorithms ALGORITHM ::= { sha256WithRSAEncryption, ... }

    Signed ::= SEQUENCE {
        version    INTEGER { v1(0), v3(2) },
        algorithm  SEQUENCE {
            id          ALGORITHM.&id({Algorithms}),
            parameters  ALGORITHM.&Type({Algorithms}{@.id}) OPTIONAL
        },
        issued     UTCTime,
        subject    UTF8String (SIZE (1..64)),
        flags      BIT STRING { digitalSignature(0), keyEncipherment(2) }
    }
END`,
    // DER: version v3, sha256WithRSAEncryption with NULL parameters, 2026-12-06 12:00:00Z,
    // "MiniBer demo", digitalSignature and keyEncipherment.
    hex: "30 33 02 01 02 30 0D 06 09 2A 86 48 86 F7 0D 01 01 0B 05 00 " +
        "17 0D 32 36 31 32 30 36 31 32 30 30 30 30 5A " +
        "0C 0C 4D 69 6E 69 42 65 72 20 64 65 6D 6F 03 02 05 A0",
});

// ---------------------------------------------------------------
// Bytes from what is opened, dropped or pasted.
// ---------------------------------------------------------------

const pem = /-----BEGIN ([^-]+)-----([^-]*)-----END \1-----/;
const isHexDigit = c => /^[0-9A-Fa-f]$/.test(c);

/**
 * The bytes of a file: the file itself, or what its text says if it is text in hexadecimal, Base64 or PEM.
 * @param {Uint8Array} file
 * @returns {{ bytes: Uint8Array, format: string }}
 */
export function fromFile(file) {
    const text = asText(file);
    return (text !== null && tryFromText(text)) || { bytes: file, format: "binary" };
}

/**
 * The bytes a text says: hexadecimal, Base64 or PEM.
 * @param {string} text
 * @returns {{ bytes: Uint8Array, format: string } | null} null if the text is none of them.
 */
export function tryFromText(text) {
    if (text.trim() === "") {
        return null;
    }
    const found = pem.exec(text);
    if (found !== null) {
        const bytes = tryBase64(found[2]);
        if (bytes !== null) {
            return { bytes, format: `PEM (${found[1].trim()})` };
        }
    }
    const hex = tryHex(text);
    if (hex !== null) {
        return { bytes: hex, format: "hexadecimal" };
    }
    const base64 = tryBase64(text);
    return base64 === null ? null : { bytes: base64, format: "Base64" };
}

// 30 0D 06, 30:0D:06, 300D06, 0x30, 0x0D: digits in pairs, with what usually separates them.
function tryHex(text) {
    let digits = "";
    for (let i = 0; i < text.length; i++) {
        const c = text[i];
        if (c === "0" && (text[i + 1] === "x" || text[i + 1] === "X") && (i === 0 || !isHexDigit(text[i - 1]))) {
            i++;
        } else if (isHexDigit(c)) {
            digits += c;
        } else if (!/\s/.test(c) && c !== ":" && c !== "," && c !== "-") {
            return null;
        }
    }
    if (digits.length === 0 || digits.length % 2 !== 0) {
        return null;
    }
    const bytes = new Uint8Array(digits.length / 2);
    for (let i = 0; i < bytes.length; i++) {
        bytes[i] = Number.parseInt(digits.substring(i * 2, i * 2 + 2), 16);
    }
    return bytes;
}

function tryBase64(text) {
    const compact = text.replace(/\s/g, "");
    if (compact.length < 4 || compact.length % 4 !== 0 || !/^[A-Za-z0-9+/]+={0,2}$/.test(compact)) {
        return null;
    }
    const binary = atob(compact);
    return binary.length === 0 ? null : Uint8Array.from(binary, c => c.charCodeAt(0));
}

// Text if every byte is a printable ASCII character or white space (after a UTF-8 mark, if any).
function asText(file) {
    const start = file.length >= 3 && file[0] === 0xEF && file[1] === 0xBB && file[2] === 0xBF ? 3 : 0;
    let text = "";
    for (let i = start; i < file.length; i++) {
        const b = file[i];
        if (b !== 0x09 && b !== 0x0D && b !== 0x0A && (b < 0x20 || b > 0x7E)) {
            return null;
        }
        text += String.fromCharCode(b);
    }
    return text;
}

// ---------------------------------------------------------------
// The document.
// ---------------------------------------------------------------

/**
 * A row of the structure: a value, and the values inside it.
 * @typedef {object} TreeItem
 * @property {string} name
 * @property {string} typeText
 * @property {string} valueText
 * @property {number} offset Where the value starts in the data; -1 if it is not in the data.
 * @property {number} headerLength The bytes of tag and length.
 * @property {number} length The bytes of the contents.
 * @property {boolean} isPrimitive Whether its contents are bytes, not other values.
 * @property {boolean} isBitString Whether its contents begin with the number of unused bits.
 * @property {boolean} contentsRead Whether the rows inside it are nodes read in its contents, as asked.
 * @property {[string, string][]} details
 * @property {TreeItem[]} children
 */

/**
 * Whether reading the contents of a row as nodes can be asked: a primitive value of the data,
 * with contents, that shows nothing inside it. It does not say that the contents are nodes.
 * @param {TreeItem} item
 */
export function canReadContents(item) {
    return item.isPrimitive && item.offset >= 0 && item.length > 0 && item.children.length === 0;
}

/** The data and the ASN.1 modules that are open, and what the library reads in them. */
export class ExplorerDocument {
    #lib;
    #modules = [];
    // The offsets of the values whose contents were asked to be read as nodes.
    #contentsRead = new Set();

    /** The encoded bytes. */
    data = new Uint8Array(0);
    /** How the bytes were written where they were read: binary, hexadecimal, Base64, PEM. */
    format = "";
    /** The modules read; null if there are none, or if they can't be read. */
    schema = null;
    /** Why the modules can't be read. */
    schemaError = null;

    /** @param {typeof import("../MiniBer.Js/dist/index.js")} miniber The library. */
    constructor(miniber) {
        this.#lib = miniber;
    }

    /** Names of the modules, as they were opened. */
    get moduleNames() {
        return this.#modules.map(m => m.name);
    }

    /** Module.Type for every type that has a name, in the order of the modules. */
    get typeNames() {
        return this.schema === null ? [] : this.schema.modules.flatMap(
            m => [...m.types.keys()].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0)).map(n => `${m.name}.${n}`));
    }

    setData(data, format) {
        this.data = data;
        this.format = format;
        this.#contentsRead.clear();
    }

    addModule(name, text) {
        this.#modules = this.#modules.filter(m => m.name !== name);
        this.#modules.push({ name, text });
        this.#readModules();
    }

    clearModules() {
        this.#modules = [];
        this.#readModules();
    }

    #readModules() {
        this.schema = null;
        this.schemaError = null;
        if (this.#modules.length === 0) {
            return;
        }
        try {
            this.schema = this.#lib.Asn1Schema.parse(this.#modules.map(m => m.text));
        } catch (ex) {
            if (!(ex instanceof this.#lib.Asn1SchemaError)) throw ex;
            this.schemaError = ex.message;
        }
    }

    /**
     * The TypeScript that `miniber generate` writes for the modules: the file of the module of a
     * type, or those of all the modules.
     * @param {string | null} typeName Module.Type, or null for all the modules.
     * @returns {string | null} null if there are no modules, or if they can't be read.
     */
    typeScript(typeName) {
        if (this.schema === null) {
            return null;
        }
        const code = this.#lib.generateTypeScript(this.#modules.map(m => m.text));
        const plain = name => name.replace(/\.ts$/, "").replace(/-/g, "").toLowerCase();
        const module = typeName === null ? null : plain(typeName.split(".")[0]);
        // The file of the schema holds the texts of the modules, for the types to read: not shown.
        let files = code.files.filter(f => f.name !== "asn1Schema.ts");
        if (module !== null && files.some(f => plain(f.name) === module)) {
            files = files.filter(f => plain(f.name) === module);
        }
        let text = code.warnings.map(w => `// Warning: ${inComment(w)}\n`).join("");
        for (const file of files) {
            text += `${text.length > 0 ? "\n" : ""}// ${inComment(file.name)}: written by "miniber generate".\n\n${file.text}`;
        }
        return text;
    }

    /**
     * A small TypeScript program that uses the types "miniber generate" writes for the modules, with
     * the data and the modules that are open: what to write to do in a program what the page shows.
     * @param {string} typeName Module.Type.
     * @param {string | null} dataFile The name of the file of the data; null if the data is not from a file.
     * @param {number} rules The encoding rules chosen for the data (EncodingRules).
     * @returns {string | null} null without data or modules, or if nothing is generated to decode that type with.
     */
    example(typeName, dataFile, rules) {
        const lib = this.#lib;
        if (this.schema === null || this.data.length === 0) {
            return null;
        }
        const code = lib.generateTypeScript(this.#modules.map(m => m.text));
        // The constant that decodes and encodes the type, as the generator writes it, and the file it is in.
        const codec = new RegExp(`^export const ([A-Za-z_$][\\w$]*) = new miniber\\.Asn1Codec<.*>\\(schema, ${JSON.stringify(typeName).replace(/[.$]/g, "\\$&")}\\);$`, "m");
        const file = code.files.find(f => codec.test(f.text));
        if (file === undefined) {
            return null;
        }
        const name = codec.exec(file.text)[1];
        const members = membersOf(file.text, name);
        // A string of the program: JSON, and as escapes the characters that end a line where they are read as such.
        const quoted = text => JSON.stringify(text).replace(/[\u007f-\u009f\u2028\u2029]/g,
            c => "\\u" + c.charCodeAt(0).toString(16).padStart(4, "0"));
        const lines = [];
        // The names of the files are not trusted: in the command each is one argument, whatever it
        // holds, or it is not written at all.
        const standIns = [];
        const moduleArguments = this.moduleNames.map((m, index) => {
            const argument = commandArgument(m);
            if (argument !== null) return argument;
            standIns.push(`module-${index + 1}.asn`);
            return standIns.at(-1);
        });
        lines.push(`// A program that reads ${dataFile === null ? "this data" : inComment(dataFile)} as ${inComment(typeName)}, with the types of the TypeScript tab.`,
            "//",
            "// In its project, the library and the types, which are written from the modules:",
            "//",
            "//   npm install miniber",
            `//   npx miniber generate ${moduleArguments.join(" ")} --out src/asn1`);
        if (standIns.length > 0) {
            lines.push("//",
                `//   (${standIns.join(", ")}: in place of a file whose name can't be written in a command as it is.)`);
        }
        lines.push("");
        const fromFile = dataFile !== null || this.data.length > mostBytesInline;
        if (fromFile) lines.push('import { readFileSync } from "node:fs";');
        if (rules !== lib.EncodingRules.Ber) lines.push('import { DecodeOptions } from "miniber";');
        lines.push(`import { ${name} } from "./asn1/${file.name.replace(/\.ts$/, ".js")}";`, "");

        if (dataFile !== null && this.format.startsWith("PEM")) {
            lines.push("// The file is PEM text: the bytes are between its BEGIN and END lines, in Base64.",
                `const pem = /-----BEGIN [^-]+-----([^-]+)-----END/.exec(readFileSync(${quoted(dataFile)}, "utf8"));`,
                'const data: Uint8Array = Buffer.from(pem?.[1] ?? "", "base64");');
        } else if (dataFile !== null && this.format === "Base64") {
            lines.push("// The file is text: the bytes in Base64.",
                `const data: Uint8Array = Buffer.from(readFileSync(${quoted(dataFile)}, "utf8"), "base64");`);
        } else if (dataFile !== null && this.format === "hexadecimal") {
            lines.push("// The file is text: the bytes in hexadecimal, with spaces or other signs between them.",
                `const text = readFileSync(${quoted(dataFile)}, "utf8").replace(/0x/gi, "").replace(/[^0-9a-f]/gi, "");`,
                'const data: Uint8Array = Buffer.from(text, "hex");');
        } else if (dataFile !== null) {
            lines.push(`const data: Uint8Array = readFileSync(${quoted(dataFile)});`);
        } else if (!fromFile) {
            const digits = Array.from(this.data, b => b.toString(16).toUpperCase().padStart(2, "0")).join("");
            lines.push(`const data = Uint8Array.from(${quoted(digits)}.match(/../g) ?? [], h => Number.parseInt(h, 16));`);
        } else {
            lines.push("// The data was not read from a file: save its bytes in one.",
                'const data: Uint8Array = readFileSync("data.bin");');
        }
        lines.push("");

        const rulesName = rules === lib.EncodingRules.Der ? "DER" : rules === lib.EncodingRules.Cer ? "CER" : null;
        lines.push(`// Decode: the value of the data as ${members === null ? "a value of the type" : "an object of the interface"} ${name}${rulesName === null ? "" : `, refusing data that is not ${rulesName}`}.`,
            "// Data that is not a value of the type throws Asn1ParseError.",
            `const value: ${name} = ${name}.decode(data${rulesName === null ? "" : `, DecodeOptions.Require${rulesName === "DER" ? "Der" : "Cer"}`});`,
            "");
        if (members !== null && members.length > 0) {
            lines.push("// Its components are properties: plain values, objects and arrays.");
            for (const member of members.slice(0, mostMembers)) {
                lines.push(`console.log(${quoted(member + ":")}, value.${member});`);
            }
            if (members.length > mostMembers) lines.push(`// ... and ${members.length - mostMembers} more.`);
        } else {
            lines.push("// The value is a plain one: nothing to construct.", "console.log(value);");
        }
        lines.push("",
            "// The same value as JSON and as XML.",
            `console.log(${name}.toJson(value, true));`,
            `console.log(${name}.toXml(value, true));`,
            "",
            "// Encode: change the value, then write it again. DER unless other rules are asked for.",
            `const encoded = ${name}.encode(value);`,
            "console.log(`${encoded.length} bytes`);",
            "");
        return lines.join("\n");
    }

    /**
     * Decodes the data: as nodes, and with the type if one is given.
     * @param {string | null} typeName Module.Type, or null to see the nodes alone.
     * @param {number} rules The encoding rules the data is checked against (EncodingRules).
     * @returns {{ checks: { ok: boolean, text: string }[], roots: TreeItem[], json: string | null, xml: string | null }}
     */
    decode(typeName, rules) {
        const lib = this.#lib;
        const result = { checks: [], roots: [], json: null, xml: null };
        if (this.schemaError !== null) {
            result.checks.push({ ok: false, text: "Modules: " + this.schemaError });
        } else if (this.schema !== null) {
            for (const diagnostic of this.schema.diagnostics.slice(0, 20)) {
                result.checks.push({ ok: false, text: "Modules: " + diagnostic });
            }
        }
        if (this.data.length === 0) {
            return result;
        }
        let nodes;
        try {
            nodes = lib.decode(this.data, { maxNodes: mostNodes });
        } catch (ex) {
            if (!(ex instanceof lib.Asn1ParseError)) throw ex;
            result.checks.push({ ok: false, text: tooManyNodes(ex) ? tooManyText : "Not BER data: " + ex.message });
            return result;
        }
        this.#checkRules(rules, result);

        const element = typeName !== null && this.schema !== null ? this.#decodeWithType(typeName, result) : null;
        if (element !== null) {
            result.roots.push(this.#itemOfElement(element));
            try {
                result.json = this.schema.toJson(element, true);
                result.xml = this.schema.toXml(element, true);
            } catch (ex) {
                // A value that is read as its type but can't be written: a REAL that is not a number.
                if (!(ex instanceof lib.Asn1ParseError)) throw ex;
                result.json = null;
                result.checks.push({ ok: false, text: "JSON and XML can't be written: " + ex.message });
            }
        } else {
            // One by one: the nodes can be more than the arguments a function takes.
            for (const node of nodes) result.roots.push(this.#itemOfNode(node));
        }
        this.#readAskedContents(result.roots);
        return result;
    }

    // ---------------------------------------------------------------
    // Contents read as nodes, when asked.
    // ---------------------------------------------------------------

    /**
     * Reads the contents of a primitive value as nodes, and shows them inside its row: some
     * values carry a whole encoding, as the OCTET STRING of an X.509 extension does. Nothing is
     * read this way unless asked. What was asked is kept until other data is set: the rows that
     * decode gives afterwards have these nodes too.
     * @param {TreeItem} item A row that canReadContents is true of.
     * @returns {boolean} False if the contents are not nodes: the row is left as it is.
     */
    readContents(item) {
        if (!canReadContents(item) || !this.#addContents(item)) return false;
        this.#contentsRead.add(item.offset);
        return true;
    }

    /**
     * Takes back readContents: the rows that decode gives afterwards show the value with its
     * bytes alone.
     * @param {TreeItem} item
     */
    closeContents(item) {
        this.#contentsRead.delete(item.offset);
    }

    // The nodes of the values that were asked for, also inside other nodes read this way.
    #readAskedContents(items) {
        for (const item of items) {
            if (canReadContents(item) && this.#contentsRead.has(item.offset)) this.#addContents(item);
            this.#readAskedContents(item.children);
        }
    }

    #addContents(item) {
        const start = item.offset + item.headerLength;
        // A BIT STRING holds an encoding after the octet of the unused bits, which is zero.
        // Without a type, a BIT STRING under another tag is not known to be one: it is tried
        // both ways.
        let nodes = item.isBitString ? null : this.#contentsNodes(start, item.length);
        let skipped = 0;
        if (nodes === null && item.length > 1 && this.data[start] === 0) {
            nodes = this.#contentsNodes(start + 1, item.length - 1);
            skipped = 1;
        }
        if (nodes === null) return false;

        for (const node of nodes) item.children.push(this.#itemOfNode(node, start + skipped));
        item.contentsRead = true;
        item.typeText = item.typeText.length > 0 ? item.typeText + ", contents as nodes" : "contents as nodes";
        item.details.push(["Contents", skipped === 0
            ? "Read as nodes, as asked"
            : "Read as nodes, as asked, after the octet of the unused bits"]);
        return true;
    }

    // The nodes that some bytes of the data are, all of them; null if they are not nodes.
    #contentsNodes(start, length) {
        const lib = this.#lib;
        try {
            const nodes = lib.decode(this.data.slice(start, start + length), { maxNodes: mostNodes }).toArray();
            return nodes.length > 0 ? nodes : null;
        } catch (ex) {
            if (!(ex instanceof lib.Asn1ParseError)) throw ex;
            return null;
        }
    }

    /**
     * The type of the modules that the data is a value of; null if there is none, or no data, or
     * no modules. Data can be a value of more than one type: a loose type, like a sequence of an
     * identifier and anything, takes what was written as another. So a type that no other type of
     * the modules uses comes before one that is a part of other types: a file holds a whole value
     * more often than a part of one. Among equals, the order of typeNames.
     * @returns {string | null}
     */
    matchingType() {
        if (this.schema === null || this.data.length === 0) {
            return null;
        }
        try {
            // Data that is not shown is not tried with every type.
            this.#lib.decode(this.data, { maxNodes: mostNodes });
        } catch (ex) {
            if (!(ex instanceof this.#lib.Asn1ParseError)) throw ex;
            return null;
        }
        let part = null;
        let used = null;
        for (const name of this.typeNames) {
            try {
                this.schema.decode(this.data, name, { maxNodes: mostNodes });
            } catch (ex) {
                if (!(ex instanceof Error)) throw ex;
                continue;    // not a value of this type: the next one
            }
            used ??= this.#usedTypes();
            if (!used.has(name.substring(name.indexOf(".") + 1))) {
                return name;
            }
            part ??= name;
        }
        return part;
    }

    // The names of the types that the modules use somewhere besides where they are defined: the
    // words that are written more than once, comments apart.
    #usedTypes() {
        const seen = new Set();
        const used = new Set();
        for (const line of this.#modules.flatMap(m => m.text.split("\n"))) {
            const comment = line.indexOf("--");
            for (const word of (comment < 0 ? line : line.substring(0, comment)).match(/[\p{L}\p{N}-]+/gu) ?? []) {
                if (seen.has(word)) used.add(word);
                seen.add(word);
            }
        }
        return used;
    }

    #checkRules(rules, result) {
        const lib = this.#lib;
        if (rules === lib.EncodingRules.Ber) {
            result.checks.push({ ok: true, text: "Valid BER" });
            return;
        }
        const der = rules === lib.EncodingRules.Der;
        try {
            lib.decode(this.data, { options: der ? lib.DecodeOptions.RequireDer : lib.DecodeOptions.RequireCer, maxNodes: mostNodes });
            result.checks.push({ ok: true, text: `Valid ${der ? "DER" : "CER"}` });
        } catch (ex) {
            if (!(ex instanceof lib.Asn1ParseError)) throw ex;
            result.checks.push({ ok: false, text: ex.message });
        }
    }

    #decodeWithType(typeName, result) {
        const lib = this.#lib;
        if (this.schema.tryGetType(typeName) === null) {
            result.checks.push({ ok: false, text: `${typeName} is not a type of the modules.` });
            return null;
        }
        try {
            const element = this.schema.decode(this.data, typeName, { options: lib.DecodeOptions.CheckConstraints, maxNodes: mostNodes });
            result.checks.push({ ok: true, text: `A value of ${typeName}, all constraints met` });
            return element;
        } catch (first) {
            if (!(first instanceof lib.Asn1ParseError)) throw first;
            try {
                // Without the constraints: a value of the type that breaks one of them is still shown.
                const element = this.schema.decode(this.data, typeName, { maxNodes: mostNodes });
                result.checks.push({ ok: false, text: "Constraint not met: " + first.message });
                return element;
            } catch (second) {
                if (!(second instanceof lib.Asn1ParseError)) throw second;
                result.checks.push({ ok: false, text: `Not a value of ${typeName}: ${second.message}` });
                return null;
            }
        }
    }

    // ---------------------------------------------------------------
    // Rows from the values decoded with a type.
    // ---------------------------------------------------------------

    #itemOfElement(element) {
        const node = element.node;
        const value = this.#valueOfElement(element, detailLength);
        const type = this.#typeOf(element);
        const name = element.name.length > 0 ? element.name : type;
        const item = {
            name,
            typeText: type === element.name ? "" : type,
            valueText: oneLine(this.#valueOfElement(element, rowLength)),
            offset: node === null ? -1 : node.offset,
            headerLength: node === null ? 0 : headerLength(node),
            length: node === null ? 0 : node.length,
            isPrimitive: node !== null && !node.isConstructed,
            isBitString: element.kind === this.#lib.Asn1TypeKind.BitString,
            contentsRead: false,
            details: [["Name", name], ["Type", shorten(element.type.toString(), 200)]],
            children: [],
        };
        if (value.length > 0) item.details.push(["Value", value]);
        if (node !== null) {
            addNodeDetails(item, node, 0);
        } else {
            item.details.push(["In the data", element.isDefault ? "No: the default value" : "No"]);
        }
        for (const field of element.fields) item.children.push(this.#itemOfElement(field));
        for (const one of element.items) item.children.push(this.#itemOfElement(one));
        if (element.chosen !== null) item.children.push(this.#itemOfElement(element.chosen));
        if (element.definedValue !== null) item.children.push(this.#itemOfElement(element.definedValue));
        for (const unknown of element.unknownExtensions) item.children.push(this.#itemOfNode(unknown));
        return item;
    }

    #typeOf(element) {
        const kinds = this.#lib.Asn1TypeKind;
        const type = element.type;
        if (type.name !== null) return type.name;
        if (type.referenceName !== null) return type.referenceName;
        switch (element.kind) {
            case kinds.Sequence: return "SEQUENCE";
            case kinds.Set: return "SET";
            case kinds.SequenceOf: return "SEQUENCE OF";
            case kinds.SetOf: return "SET OF";
            case kinds.Choice: return "CHOICE";
            default: return typeKeyword(type.toString());
        }
    }

    #valueOfElement(element, length) {
        const lib = this.#lib;
        const kinds = lib.Asn1TypeKind;
        switch (element.kind) {
            case kinds.Sequence:
            case kinds.Set:
                return "";
            case kinds.SequenceOf:
            case kinds.SetOf:
                return element.items.length === 1 ? "1 item" : `${element.items.length} items`;
            case kinds.Choice:
                return element.choice ?? "";
        }
        if (element.definedValue !== null) {
            return ""; // an open type whose type was found: the value is the row below
        }
        const value = element.value;
        if (value === null) {
            return element.kind === kinds.Null ? "NULL" : "";
        }
        if (typeof value === "boolean") {
            return value ? "TRUE" : "FALSE";
        }
        if (typeof value === "bigint") {
            return element.namedValue === null ? number(value) : `${element.namedValue} (${number(value)})`;
        }
        if (typeof value === "string") {
            return element.kind === kinds.ObjectIdentifier || element.kind === kinds.RelativeOid
                ? value : `"${shorten(value, length)}"`;
        }
        if (value instanceof Uint8Array) {
            return hex(value, Math.floor(length / 3));
        }
        if (value instanceof lib.BitString) {
            return element.namedBits.length > 0
                ? element.namedBits.join(", ")
                : `${value.length} bits: ${hex(value.bytes, Math.floor(length / 3))}`;
        }
        if (value instanceof lib.Asn1Time) {
            return timeText(value);
        }
        if (element.kind === kinds.Real) {
            try {
                return realText(value.readReal());
            } catch (ex) {
                if (!(ex instanceof lib.Asn1ParseError)) throw ex;
            }
        }
        return value instanceof lib.Node ? `${bytesText(value.length)}, not decoded` : shorten(String(value), length);
    }

    // ---------------------------------------------------------------
    // Rows from the nodes alone, without a type.
    // ---------------------------------------------------------------

    // Nodes read in the contents of a value say where they are in those contents: shift is
    // where the contents are in the data.
    #itemOfNode(node, shift = 0) {
        const lib = this.#lib;
        const universal = node.tagClass === lib.Classes.Universal;
        const type = universal ? this.#universalKeyword(node.tagNumber) : node.tag.toString();
        const value = this.#valueOfNode(node, detailLength);
        const item = {
            name: type,
            typeText: universal ? "" : (node.isConstructed ? "constructed" : "primitive"),
            valueText: oneLine(this.#valueOfNode(node, rowLength)),
            offset: node.offset + shift,
            headerLength: headerLength(node),
            length: node.length,
            isPrimitive: !node.isConstructed,
            isBitString: universal && node.tagNumber === lib.UniversalTypes.BitString,
            contentsRead: false,
            details: [["Type", type]],
            children: [],
        };
        if (value.length > 0) item.details.push(["Value", value]);
        addNodeDetails(item, node, shift);
        if (node.nodes !== null) {
            for (const inner of node.nodes.toArray()) item.children.push(this.#itemOfNode(inner, shift));
        }
        return item;
    }

    #valueOfNode(node, length) {
        const lib = this.#lib;
        const types = lib.UniversalTypes;
        if (node.isConstructed) {
            const count = node.nodes === null ? 0 : node.nodes.length;
            return count === 1 ? "1 value" : `${count} values`;
        }
        const contents = node.contents ?? new Uint8Array(0);
        if (node.tagClass !== lib.Classes.Universal) {
            return hex(contents, Math.floor(length / 3));
        }
        try {
            switch (node.tagNumber) {
                case types.Boolean: return node.readBoolean() ? "TRUE" : "FALSE";
                case types.Integer:
                case types.Enumerated: return number(node.readInteger());
                case types.Null: return "NULL";
                case types.ObjectIdentifier: return node.readObjectIdentifier();
                case types.RelativeOid: return node.readRelativeObjectIdentifier();
                case types.Real: return realText(node.readReal());
                case types.UtcTime: return timeText(node.readUtcTime());
                case types.GeneralizedTime: return timeText(node.readGeneralizedTime());
                case types.BitString: {
                    const bits = node.readBitString();
                    return `${bits.length} bits: ${hex(bits.bytes, Math.floor(length / 3))}`;
                }
                case types.Utf8String: case types.PrintableString: case types.IA5String: case types.BmpString:
                case types.NumericString: case types.VisibleString: case types.T61String:
                case types.UniversalString: case types.GeneralString:
                    return `"${shorten(node.readString(), length)}"`;
            }
        } catch (ex) {
            // Contents that are not a value of the type the tag says: shown as bytes.
            if (!(ex instanceof Error)) throw ex;
        }
        return hex(contents, Math.floor(length / 3));
    }

    #universalKeyword(tagNumber) {
        return universalKeywords.get(tagNumber) ?? this.#lib.UniversalTypes[tagNumber] ?? `[UNIVERSAL ${tagNumber}]`;
    }
}

const universalKeywords = new Map([
    [1, "BOOLEAN"], [2, "INTEGER"], [3, "BIT STRING"], [4, "OCTET STRING"], [5, "NULL"], [6, "OBJECT IDENTIFIER"],
    [9, "REAL"], [10, "ENUMERATED"], [12, "UTF8String"], [13, "RELATIVE-OID"], [16, "SEQUENCE"], [17, "SET"],
    [23, "UTCTime"], [30, "BMPString"],
]);

// ---------------------------------------------------------------
// What is shown of any node.
// ---------------------------------------------------------------

function headerLength(node) {
    return (node.identifierOctets?.length ?? 0) + (node.lengthOctets?.length ?? 0);
}

function addNodeDetails(item, node, shift) {
    const identifier = node.identifierOctets ?? new Uint8Array(0);
    const length = node.lengthOctets ?? new Uint8Array(0);
    const header = new Uint8Array(identifier.length + length.length);
    header.set(identifier);
    header.set(length, identifier.length);
    item.details.push(
        ["Tag", `${node.tag}, ${node.isConstructed ? "constructed" : "primitive"}`],
        ["Offset", String(node.offset + shift)],
        ["Header", hex(header, 16)],
        ["Length", node.indefiniteLength
            ? `${node.length} bytes, indefinite form`
            : bytesText(node.length)]);
}

function bytesText(count) {
    return count === 1 ? "1 byte" : `${count} bytes`;
}

// INTEGER { v1(0), v3(2) } (0..2): the type alone, without its names and constraints.
function typeKeyword(type) {
    const end = type.search(/[{(]/);
    return shorten(end > 0 ? type.substring(0, end).trimEnd() : type, 40);
}

// Writing a number in decimal takes time quadratic in its size: beyond 64 bytes, only the size.
function number(value) {
    const size = Math.ceil((value < 0n ? -value : value).toString(16).length / 2);
    return size > 64 ? `${size} bytes` : value.toString();
}

function realText(value) {
    if (Number.isNaN(value)) return "NaN";
    if (!Number.isFinite(value)) return value > 0 ? "PLUS-INFINITY" : "MINUS-INFINITY";
    return Object.is(value, -0) ? "-0" : String(value);
}

// 2026-12-06 12:00:00 +00:00: the time as it was written, with its distance from UTC.
function timeText(time) {
    const two = n => String(n).padStart(2, "0");
    const local = new Date(time.date.getTime() + time.offsetMinutes * 60000);
    const distance = Math.abs(time.offsetMinutes);
    return `${String(local.getUTCFullYear()).padStart(4, "0")}-${two(local.getUTCMonth() + 1)}-${two(local.getUTCDate())} ` +
        `${two(local.getUTCHours())}:${two(local.getUTCMinutes())}:${two(local.getUTCSeconds())} ` +
        `${time.offsetMinutes < 0 ? "-" : "+"}${two(Math.floor(distance / 60))}:${two(distance % 60)}`;
}

/**
 * Bytes in hexadecimal, with spaces: the first ones, and how many there are if there are more.
 * @param {Uint8Array} bytes
 * @param {number} most
 */
// No more members than these are written out one by one in the example.
const mostMembers = 12;
// Data no longer than this that is not from a file is written in the example; longer data is read from a file.
const mostBytesInline = 48;

/** The names of the properties of an interface the generator has written; null if the type is not an interface. */
function membersOf(text, name) {
    const lines = text.replace(/\r\n/g, "\n").split("\n");
    const start = lines.indexOf(`export interface ${name} {`);
    if (start < 0) {
        return null;
    }
    const members = [];
    for (let i = start + 1; i < lines.length && lines[i] !== "}"; i++) {
        const member = /^ {4}([A-Za-z_$][\w$]*)\??: /.exec(lines[i]);
        if (member !== null && member[1] !== "unknownExtensions") members.push(member[1]);
    }
    return members;
}

const hexOfByte = Array.from({ length: 256 }, (_, b) => b.toString(16).toUpperCase().padStart(2, "0"));

export function hex(bytes, most) {
    const shown = Math.min(bytes.length, Math.max(most, 1));
    // Written for every value there is: one piece after the other.
    let text = "";
    for (let i = 0; i < shown; i++) {
        text += i === 0 ? hexOfByte[bytes[i]] : " " + hexOfByte[bytes[i]];
    }
    return shown < bytes.length ? `${text} ... (${bytes.length} bytes)` : text;
}

function oneLine(text) {
    return text.replace(/[\r\n]/g, " ");
}

/**
 * Text for a "//" comment of a file the page offers to save: names of files and what the modules
 * say are not trusted. Every character that could end the line, and with it the comment, is a
 * space: the control characters, U+0085 among them, and the separators U+2028 and U+2029.
 * @param {string} text
 */
export function inComment(text) {
    return text.replace(/[\u0000-\u001f\u007f-\u009f\u2028\u2029]/g, " ");
}

/**
 * The name of a file as one argument of the command the example suggests, which is copied into a
 * shell that is not known: sh, PowerShell or the command prompt of Windows. A name of letters,
 * digits, "_", "." and "-" is written as it is. Any other is between double quotes if it has
 * nothing that a shell reads there ($ ` \ ! %): all three take it as one argument. Otherwise
 * between single quotes, where sh and PowerShell read nothing, if it has nothing that the command
 * prompt, which doesn't know them, would read (& | < > ^ %).
 * @param {string} name
 * @returns {string | null} null if no way of writing the name is one that every shell reads
 * nothing in, or if it can't be in a comment: a control character, a line separator, and the
 * curved quotes, which PowerShell takes for the straight ones.
 */
export function commandArgument(name) {
    if (name.length === 0 || /[\u0000-\u001f\u007f-\u009f\u2028\u2029\u2018-\u201f]/.test(name)) {
        return null;
    }
    // A name that starts with "-" would be read as an option.
    const path = name.startsWith("-") ? "./" + name : name;
    if (/^[A-Za-z0-9_.\/-]+$/.test(path)) return path;
    if (!/[$`\\!%"]/.test(path)) return `"${path}"`;
    if (!/['"&|<>^%]/.test(path)) return `'${path}'`;
    return null;
}

/** Whether decoding stopped at the limit of the nodes, which the library says this way. */
function tooManyNodes(error) {
    return error.message.startsWith("Maximum number of nodes");
}

const tooManyText = `Too much to show: the data has more than ${mostNodes.toLocaleString("en-US")} nodes.`;

function shorten(text, length) {
    text = oneLine(text);
    return text.length <= length ? text : text.substring(0, length) + "...";
}

// ---------------------------------------------------------------
// Looking for rows.
// ---------------------------------------------------------------

/**
 * The rows and the rows inside them, in the order they are shown.
 * @param {TreeItem[]} items
 * @returns {Generator<TreeItem>}
 */
export function* all(items) {
    for (const item of items) {
        yield item;
        yield* all(item.children);
    }
}

/**
 * The innermost value a byte of the data belongs to; null if none.
 * @param {TreeItem[]} items
 * @param {number} index
 * @returns {TreeItem | null}
 */
export function findAt(items, index) {
    for (const item of items) {
        const inner = findAt(item.children, index);
        if (inner !== null) return inner;
        if (item.offset >= 0 && index >= item.offset && index < item.offset + item.headerLength + item.length) return item;
    }
    return null;
}

/**
 * The rows a row is inside of, from the outermost; empty if it is not among the rows.
 * @param {TreeItem[]} items
 * @param {TreeItem} target
 * @returns {TreeItem[]}
 */
export function pathTo(items, target) {
    const path = [];
    const walk = rows => {
        for (const item of rows) {
            if (item === target) return true;
            path.push(item);
            if (walk(item.children)) return true;
            path.pop();
        }
        return false;
    };
    return walk(items) ? path : [];
}
