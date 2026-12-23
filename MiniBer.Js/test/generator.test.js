/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { test } from "node:test";
import {
    Asn1Codec, Asn1ParseError, Asn1Schema, Asn1SchemaError, DecodeOptions, EncodingRules, Node, generateTypeScript,
} from "../dist/index.js";
import { run } from "../bin/tool.js";

const root = fileURLToPath(new URL("..", import.meta.url));
const tests = new URL("../../MiniBer.UnitTests/", import.meta.url);
const examples = new URL("../../MiniBer.Examples/", import.meta.url);
const inRepository = existsSync(tests);
const notInPackage = !inRepository && "the modules and the data are in the repository, not in the package";
const tool = fileURLToPath(new URL("../bin/miniber.js", import.meta.url));
const generated = fileURLToPath(new URL("../test-types/generated", import.meta.url));
const hex = bytes => Array.from(bytes, b => b.toString(16).toUpperCase().padStart(2, "0")).join(" ");

// The command of the package, run here.
function miniber(...args) {
    let out = "";
    let err = "";
    const code = run(args, text => { out += text; }, text => { err += text; });
    return { code, out, err };
}

// Modules with what the RFC modules don't have: names that need care, components without a name.
const odd = [`
Odd-Names DEFINITIONS IMPLICIT TAGS ::= BEGIN
    IMPORTS Thing, Colour FROM Other-Module;
    default INTEGER ::= 1
    class INTEGER ::= 2
    schema INTEGER ::= 3
    huge INTEGER ::= 123456789012345678901234567890
    negative INTEGER ::= -5
    Uint8Array ::= OCTET STRING
    Record ::= SEQUENCE { }
    Other-Module ::= BOOLEAN
    Clash ::= SEQUENCE { a-b INTEGER, aB INTEGER, unknownExtensions BOOLEAN, x OCTET STRING (CONTAINING Thing), xDecoded NULL, ... }
    Empty ::= SEQUENCE { inner SEQUENCE { }, list SEQUENCE OF SEQUENCE { } }
    One ::= ENUMERATED { only }
    None ::= ENUMERATED { ... }
    Bit ::= BIT STRING { single(0) }
    Bits ::= BIT STRING { a(0), b(1) }
    Far ::= BIT STRING { far(1048575) }
    Day ::= DATE
    Uses ::= SEQUENCE { thing Thing, things SEQUENCE OF Thing, colours SET OF Colour, colour [0] Colour DEFAULT red,
        pick CHOICE { a NULL, b BOOLEAN, ... }, picks SEQUENCE OF CHOICE { a NULL, b BOOLEAN },
        kinds SEQUENCE OF ENUMERATED { x, y }, flags SEQUENCE OF BIT STRING { p(0), q(1) }, small INTEGER (0..9),
        wide INTEGER (0..18446744073709551615), open INTEGER (0..MAX), date Day, real REAL, oid OBJECT IDENTIFIER,
        external EXTERNAL, record Record, bytes Uint8Array, any ANY }
    Alt ::= CHOICE { unknownAlternative [0] NULL, other-one [1] NULL, ... }
    Nobody ::= CHOICE { }
    Text ::= [UNIVERSAL 12] IMPLICIT OCTET STRING
    Texts ::= SEQUENCE { text Text, more SEQUENCE OF Text }
END`, `
Other-Module DEFINITIONS ::= BEGIN
    Thing ::= SEQUENCE { name UTF8String }
    Colour ::= ENUMERATED { red(0), green(1) }
END`, `
Old DEFINITIONS ::= BEGIN
    IMPORTS Missing FROM Nowhere;
    Pair ::= SEQUENCE { INTEGER, BOOLEAN, named NULL }
    One ::= SEQUENCE { Inner }
    Inner ::= INTEGER
    Either ::= CHOICE { INTEGER, named NULL }
    Lost ::= SEQUENCE { gone Missing }
END`];

test("the generated types compile, and work as they say",
    { skip: notInPackage, timeout: 600_000 }, async () => {
        rmSync(generated, { recursive: true, force: true });
        rmSync(fileURLToPath(new URL("../test-types/out", import.meta.url)), { recursive: true, force: true });

        // The modules of the tests of the .NET library, those its generator writes classes for, and the one of the guide.
        const modules = fileURLToPath(new URL("Asn1Modules", tests));
        const result = miniber("generate", modules, modules + "/Rfc5912", modules + "/Rfc6268", modules + "/Rfc5911", modules + "/Rfc5083",
            fileURLToPath(new URL("TestModules", tests)), fileURLToPath(new URL("Schemas/Shop.asn", examples)), "--out", generated);
        assert.equal(result.code, 0, result.err);
        assert.equal(result.out, `47 files written in ${generated}.\n`);
        assert.match(result.err, /^(warning: .*Module PKIXAttributeCertificate is not given.*\n)+$/);
        assert.equal(readdirSync(generated).length, 47);

        const code = generateTypeScript(odd);
        mkdirSync(generated + "/odd");
        for (const file of code.files) {
            writeFileSync(`${generated}/odd/${file.name}`, file.text);
        }
        mkdirSync(generated + "/lines");
        for (const file of generateTypeScript(lines).files) {
            writeFileSync(`${generated}/lines/${file.name}`, file.text);
        }

        // Everything is compiled together with a program that uses it, test-types/usage.ts, with strict settings,
        // and with the declarations of the library itself checked: what the compiler accepts is then run.
        try {
            execFileSync(process.execPath, ["node_modules/typescript/bin/tsc", "-p", "test-types/tsconfig.json"], { cwd: root, encoding: "utf8" });
        } catch (ex) {
            assert.fail("The generated code doesn't compile:\n" + ex.stdout);
        }
        const { run } = await import("../test-types/out/usage.js");
        const data = name => new Uint8Array(readFileSync(new URL("TestData/" + name, tests)));
        run((actual, expected, what) => assert.deepStrictEqual(actual, expected, what),
            { certificate: data("SelfSigned.cer"), signedCms: data("SignedCms.der") });
    });

// Lines that end with a carriage return and a line feed, also inside quoted strings, where the two
// are characters of the value; a quote in a comment starts no string.
const lines = 'Lines DEFINITIONS ::= BEGIN\r\n  -- "a comment\r\n  greeting UTF8String ::= "a\r\nb"\r\n' +
    '  /* " */ Note ::= SEQUENCE { text UTF8String DEFAULT "c\r\n""d""\r\n", data OCTET STRING DEFAULT \'0A\r\n0B\'H }\r\nEND\r\n';

test("a line break in a quoted string of a module is in the generated code as it is", () => {
    const code = generateTypeScript(lines);
    const holder = code.files[0].text;
    // In the file every carriage return is written as an escape, and a line ends with a line feed.
    assert.equal(holder.includes("\r"), false);
    assert.equal(holder.split("\\r\n").length, 4);
    const read = embedded(holder);
    assert.deepEqual(read, ['Lines DEFINITIONS ::= BEGIN\n  -- "a comment\n  greeting UTF8String ::= "a\r\nb"\n' +
        '  /* " */ Note ::= SEQUENCE { text UTF8String DEFAULT "c\r\n""d""\r\n", data OCTET STRING DEFAULT \'0A\n0B\'H }\nEND\n']);
    // The same schema, values included.
    const given = Asn1Schema.parse(lines);
    const again = Asn1Schema.parse(read);
    assert.equal(given.getValue("greeting").value.text, "a\r\nb");
    assert.equal(again.getValue("greeting").value.text, "a\r\nb");
    const empty = Uint8Array.of(0x30, 0x00);
    for (const schema of [given, again]) {
        assert.equal(schema.decode(empty, "Note").field("text").text, 'c\r\n"d"\r\n');
        assert.deepEqual(schema.decode(empty, "Note").field("data").bytes, Uint8Array.of(0x0a, 0x0b));
        assert.deepEqual(schema.encode("Note", { text: 'c\r\n"d"\r\n' }), empty);
        assert.notDeepEqual(schema.encode("Note", { text: 'c\n"d"\n' }), empty);
    }
});

test("names, and what has none", () => {
    const code = generateTypeScript(odd);
    assert.deepEqual(code.files.map(f => f.name), ["asn1Schema.ts", "Odd-Names.ts", "Other-Module.ts", "Old.ts"]);
    const text = name => code.files.find(f => f.name === name).text;
    const names = text("Odd-Names.ts");
    const expected = [
        'import * as miniber from "miniber";\nimport { schema } from "./asn1Schema.js";\nimport type * as OtherModule2 from "./Other-Module.js";\n',
        "/** default INTEGER ::= 1 */\nexport const default_ = 1;\n",
        "export const class_ = 2;\n",
        "export const schema2 = 3;\n",
        "export const huge = 123456789012345678901234567890n;\n",
        "export const negative = -5;\n",
        "export type Uint8Array2 = Uint8Array;\n",
        "export interface Record2 {\n}\n",
        "export type OtherModule = boolean;\n",
        "    aB: bigint;\n    aB2: bigint;\n    unknownExtensions2: boolean;\n    x: Uint8Array;\n",
        "    readonly xDecoded?: OtherModule2.Thing;\n    xDecoded2: null;\n",
        "    unknownExtensions?: miniber.Node[];\n}\n",
        "    inner: Record<string, never>;\n    list: Record<string, never>[];\n",
        'export type One = "only";\n',
        "export type None = bigint;\n",
        'export type Bit = ("single" | number)[];\n',
        'export type Bits = ("a" | "b" | number)[];\n',
        'export type Far = ("far" | number)[];\n',
        "export type Day = string;\n",
        "    thing: OtherModule2.Thing;\n    things: OtherModule2.Thing[];\n    colours: OtherModule2.Colour[];\n",
        "    /** Has a DEFAULT: can be left out. */\n    colour?: OtherModule2.Colour;\n",
        "    pick: { a: null } | { b: boolean } | { unknownAlternative: miniber.Node };\n",
        "    picks: ({ a: null } | { b: boolean })[];\n",
        '    kinds: ("x" | "y")[];\n    flags: ("p" | "q" | number)[][];\n    small: number;\n    wide: bigint;\n    open: bigint;\n    date: Day;\n',
        "    real: number;\n    oid: string;\n    external: miniber.Node;\n    record: Record2;\n    bytes: Uint8Array2;\n    any: miniber.Node;\n",
        "export type Alt = { unknownAlternative2: null } | { otherOne: null } | { unknownAlternative: miniber.Node };\n",
        "export type Nobody = never;\n",
        "export type Text = string;\n",
        "    text: Text;\n    more: Text[];\n",
        'export const Texts = new miniber.Asn1Codec<Texts>(schema, "Odd-Names.Texts");\n',
    ];
    for (const part of expected) {
        assert.ok(names.includes(part), `Not in the code: ${part}\n${names}`);
    }

    const old = text("Old.ts");
    assert.ok(old.includes("export interface Pair {\n    /** The component without a name. */\n    value: bigint;\n    boolean: boolean;\n    named: null;\n}\n"), old);
    assert.ok(old.includes("    /** The component without a name. */\n    inner: Inner;\n"), old);
    assert.ok(old.includes("export type Either = { named: null };\n"), old);
    assert.ok(old.includes("    gone: miniber.Node;\n"), old);
    assert.deepEqual(code.warnings, [
        "Old(3,26): Module Nowhere is not given: types imported from it can't be resolved.",
        "Old.Either: an alternative without a name is not generated.",
    ]);

    // The values, as the types say.
    const schema = Asn1Schema.parse(odd);
    const clash = new Asn1Codec(schema, "Clash");
    const thing = schema.encode("Thing", { name: "n" });
    const value = clash.decode(clash.encode({ aB: 1n, aB2: 2n, unknownExtensions2: true, x: thing, xDecoded2: null }));
    assert.deepEqual(value, { aB: 1n, aB2: 2n, unknownExtensions2: true, x: thing, xDecoded: { name: "n" }, xDecoded2: null });
    const pair = new Asn1Codec(schema, "Old.Pair");
    assert.deepEqual(pair.decode(Uint8Array.of(0x30, 0x08, 0x02, 0x01, 0x05, 0x01, 0x01, 0xff, 0x05, 0x00)), { value: 5n, boolean: true, named: null });
    const one = new Asn1Codec(schema, "Old.One");
    assert.equal(hex(one.encode({ inner: 5n })), "30 03 02 01 05");
    assert.deepEqual(one.decode(one.encode({ inner: 5n })), { inner: 5n });
    const texts = new Asn1Codec(schema, "Texts");
    assert.equal(hex(texts.encode({ text: "è", more: ["a"] })), "30 09 0C 02 C3 A8 30 03 0C 01 61");
    assert.deepEqual(texts.decode(texts.encode({ text: "è", more: ["a"] })), { text: "è", more: ["a"] });
    const alt = new Asn1Codec(schema, "Alt");
    assert.deepEqual(alt.decode(alt.encode({ unknownAlternative2: null })), { unknownAlternative2: null });
    assert.deepEqual(alt.decode(alt.encode({ otherOne: null })), { otherOne: null });
    const unknown = alt.decode(Uint8Array.of(0x87, 0x01, 0x00));
    assert.ok(unknown.unknownAlternative instanceof Node);
    assert.equal(hex(alt.encode(unknown)), "87 01 00");
});

test("options, and modules with errors", () => {
    const module = "M DEFINITIONS ::= BEGIN A ::= SEQUENCE { b B } END";
    const other = "N DEFINITIONS ::= BEGIN B ::= INTEGER (0..9) END";
    const code = generateTypeScript([module.replace("BEGIN", "BEGIN IMPORTS B FROM N;"), other], { package: "../lib/index.js", importExtension: "" });
    assert.ok(code.files[0].text.includes('import { Asn1Schema } from "../lib/index.js";'));
    assert.ok(code.files[1].text.includes('import * as miniber from "../lib/index.js";\nimport { schema } from "./asn1Schema";\nimport type * as N from "./N";\n'));
    assert.ok(code.files[1].text.includes("    b: N.B;\n"));
    assert.ok(code.files[2].text.includes("export type B = number;\n"));
    assert.deepEqual(code.warnings, []);

    // A module without types has nothing to import, and is still a module.
    const values = generateTypeScript("V DEFINITIONS ::= BEGIN v INTEGER ::= 1 END").files[1].text;
    assert.ok(values.endsWith("// </auto-generated>\n\n/** v INTEGER ::= 1 */\nexport const v = 1;\n"), values);
    assert.ok(generateTypeScript("E DEFINITIONS ::= BEGIN END").files[1].text.endsWith("\n\nexport {};\n"));

    // The text of the modules, in the code: what a template literal would read otherwise is escaped.
    const tricky = "T DEFINITIONS ::= BEGIN -- a `quote`, a ${hole} and a \\ --\r\n A ::= NULL END";
    const holder = generateTypeScript(tricky).files[0].text;
    assert.ok(holder.includes("`T DEFINITIONS ::= BEGIN -- a \\`quote\\`, a \\${hole} and a \\\\ --\n A ::= NULL END`,"), holder);

    assert.throws(() => generateTypeScript(module.replace("END", "")), Asn1SchemaError);
    assert.throws(() => generateTypeScript([module, 5]), TypeError);
});

test("the tool says what is wrong", { skip: notInPackage }, () => {
    const shop = fileURLToPath(new URL("Schemas/Shop.asn", examples));
    assert.match(miniber().out, /^Usage: miniber generate /);
    assert.match(miniber("generate", "--help").out, /^Usage: miniber generate /);
    let result = miniber("build");
    assert.equal(result.code, 1);
    assert.match(result.err, /^Unknown command: build\.\n\nUsage: /);
    assert.equal(miniber("generate", shop).err, "--out is needed: the folder to write the files in.\n");
    assert.equal(miniber("generate", "--out", "x").err, "No modules given.\n");
    assert.equal(miniber("generate", shop, "--out").err, "--out needs a value.\n");
    assert.match(miniber("generate", shop, "--fast").err, /^Unknown option: --fast\./);
    assert.equal(miniber("generate", "nothing.asn", "--out", "x").err, "nothing.asn: not found.\n");
    assert.equal(miniber("generate", root + "src", "--out", "x").err, `${root}src: no .asn or .asn1 files.\n`);

    // As a program.
    const program = (...args) => spawnSync(process.execPath, [tool, ...args], { encoding: "utf8" });
    assert.match(program("--help").stdout, /^Usage: miniber generate /);
    result = program("generate");
    assert.equal(result.status, 1);
    assert.equal(result.stderr, "No modules given.\n");
    assert.ok(!existsSync(root + "/x"));

    const folder = generated + "-tool";
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(folder);
    try {
        writeFileSync(folder + "/Bad.asn1", "Bad DEFINITIONS ::= BEGIN\n  A ::= SEQUENCE {\nEND");
        result = miniber("generate", folder, "--out", folder + "/out");
        assert.equal(result.code, 1);
        assert.match(result.err, /^error: Expected "}", found end of text\. \(module Bad, line 3, column 4\)\n$/);
        assert.ok(!existsSync(folder + "/out"));

        result = miniber("generate", shop, "--out", folder + "/out/deep", "--package", "@scope/asn1", "--import-extension", ".ts");
        assert.equal(result.code, 0, result.err);
        assert.equal(result.err, "");
        assert.ok(statSync(folder + "/out/deep/asn1Schema.ts").isFile());
        const text = readFileSync(folder + "/out/deep/Shop.ts", "utf8");
        assert.ok(text.includes('import * as miniber from "@scope/asn1";\nimport { schema } from "./asn1Schema.ts";\n'), text);
        assert.ok(text.includes('export type Payment = { card: Uint8Array } | { cash: null };\n'), text);
    } finally {
        rmSync(folder, { recursive: true, force: true });
    }
});

const shopText = `
Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
    Order ::= SEQUENCE { id INTEGER (0..4294967295), customer UTF8String, express BOOLEAN DEFAULT FALSE, status Status,
        items SEQUENCE OF Item, payment Payment OPTIONAL, ... }
    Item ::= SEQUENCE { code PrintableString, quantity INTEGER (1..1000) }
    Status ::= ENUMERATED { received(0), shipped(1), delivered(2) }
    Payment ::= CHOICE { card OCTET STRING, cash NULL }
    Rights ::= BIT STRING { read(0), write(1), run(2) }
    File ::= SEQUENCE { name UTF8String, rights Rights DEFAULT '1'B, when GeneralizedTime OPTIONAL }
END`;

test("a codec without generated types", () => {
    const shop = Asn1Schema.parse(shopText);
    let asked = 0;
    const order = new Asn1Codec(() => { asked++; return shop; }, "Shop.Order");
    assert.equal(asked, 0); // the modules are asked for when they are needed
    const value = { id: 42, customer: "Mario Rossi", status: "shipped", items: [{ code: "A-100", quantity: 2 }], payment: { cash: null } };
    const der = order.encode(value);
    assert.ok(asked > 0);
    assert.equal(order.schema, shop);
    assert.equal(order.type, shop.getType("Order"));
    assert.equal(hex(der), hex(shop.encode("Order", value)));
    assert.deepEqual(order.decode(der), { ...value, express: false });
    assert.deepEqual(order.decode(der, { options: DecodeOptions.RequireDer, maxDepth: 4 }), { ...value, express: false });
    assert.throws(() => order.decode(der, { maxDepth: 2 }), Asn1ParseError);
    assert.deepEqual(order.fromElement(shop.decode(der, "Order")), { ...value, express: false });
    assert.equal(hex(order.encode(value, EncodingRules.Cer)), hex(shop.encode("Order", value, EncodingRules.Cer)));
    assert.equal(order.toJson(value), shop.toJson("Order", value));
    assert.equal(order.toXml(value, true), shop.toXml("Order", value, true));
    assert.deepEqual(order.fromJson(order.toJson(value, true)), { ...value, express: false });
    assert.deepEqual(order.fromXml(order.toXml(value)), { ...value, express: false });
    assert.throws(() => order.fromJson(order.toJson({ ...value, id: 2 ** 40 }), DecodeOptions.CheckConstraints), Asn1ParseError);
    assert.throws(() => order.encode({ ...value, id: 2 ** 40 }, EncodingRules.Der, true), RangeError);

    // By type, and with the modules themselves; other values are those Asn1Schema.encode takes.
    const item = new Asn1Codec(shop, shop.getType("Item"));
    assert.equal(hex(item.encode(new Map([["code", "A"], ["quantity", 1n]]))), "30 06 80 01 41 81 01 01");
    assert.equal(hex(item.encode(shop.decode(item.encode({ code: "A", quantity: 1 }), "Item"))), "30 06 80 01 41 81 01 01");
    assert.equal(hex(item.encode({ code: "A", quantity: 1, colour: undefined })), "30 06 80 01 41 81 01 01");
    assert.ok(order.toValue(value).get("items")[0] instanceof Map);

    // A DEFAULT with named bits, and a time.
    const file = new Asn1Codec(shop, "File");
    assert.deepEqual(file.decode(file.encode({ name: "a" })), { name: "a", rights: ["read"] });
    assert.equal(hex(file.encode({ name: "a", rights: ["read"] })), "30 03 80 01 61");
    // A DEFAULT written as a string or by the names of the bits, one of a REAL, and those with values inside: a
    // SEQUENCE, a list, a CHOICE, a value of the module. One of a NULL is left out.
    const note = new Asn1Codec(Asn1Schema.parse(`N DEFINITIONS AUTOMATIC TAGS ::= BEGIN
        A ::= SEQUENCE { text UTF8String DEFAULT "none", bits BIT STRING { a(0) } DEFAULT { a }, nothing NULL DEFAULT NULL,
            real REAL DEFAULT 0, ratio REAL DEFAULT 2.5, tenth REAL DEFAULT { mantissa 5, base 10, exponent -1 },
            point P DEFAULT { x 1 }, start P DEFAULT origin, list SEQUENCE OF INTEGER DEFAULT { 1, 2 }, pick C DEFAULT flag : TRUE }
        P ::= SEQUENCE { x INTEGER, y INTEGER DEFAULT 7 }
        origin P ::= { x 0, y 0 }
        C ::= CHOICE { number INTEGER, flag BOOLEAN }
    END`), "A");
    const defaults = {
        text: "none", bits: ["a"], real: 0, ratio: 2.5, tenth: 0.5,
        point: { x: 1n, y: 7n }, start: { x: 0n, y: 0n }, list: [1n, 2n], pick: { flag: true },
    };
    assert.deepEqual(note.decode(Uint8Array.of(0x30, 0x00)), defaults);
    // Values equal to the DEFAULT are not encoded, also when they are written in another way.
    assert.equal(hex(note.encode(defaults)), "30 00");
    assert.equal(hex(note.encode({ ...defaults, point: { x: 1n }, real: 1 })), "30 05 83 03 80 00 01");
    // In DER a value equal to the DEFAULT must not be in the data.
    const strict = Asn1Schema.parse("N DEFINITIONS ::= BEGIN A ::= SEQUENCE { p SEQUENCE { x INTEGER } DEFAULT { x 1 }, r REAL DEFAULT 1.5E1 } END");
    assert.equal(strict.decode(Uint8Array.of(0x30, 0x00), "A").get("r").node.readReal(), 15);
    assert.throws(() => strict.decode(Uint8Array.of(0x30, 0x05, 0x30, 0x03, 0x02, 0x01, 0x01), "A", DecodeOptions.RequireDer),
        /a value equal to the DEFAULT must not be encoded/);
    assert.equal(strict.decode(Uint8Array.of(0x30, 0x05, 0x30, 0x03, 0x02, 0x01, 0x02), "A", DecodeOptions.RequireDer).get("p").get("x").integer, 2n);
    const when = new Date(Date.UTC(2026, 11, 11, 8, 30));
    // A bit that is set and has no name is kept, as its number; and it is written from it.
    const withMore = Uint8Array.of(0x30, 0x07, 0x80, 0x01, 0x61, 0x81, 0x02, 0x02, 0xA4);
    assert.deepEqual(file.decode(withMore), { name: "a", rights: ["read", "run", 5] });
    assert.equal(hex(file.encode({ name: "a", rights: ["read", "run", 5] })), hex(withMore));
    assert.equal(hex(file.encode({ name: "a", rights: [5] })), "30 07 80 01 61 81 02 02 04");
    assert.throws(() => file.encode({ name: "a", rights: ["fly", 5] }), /fly is not a bit of/);
    assert.throws(() => file.encode({ name: "a", rights: [1.5] }), RangeError);
    // Components without a name after the first one have the name of their type.
    const pair = new Asn1Codec(Asn1Schema.parse("Old DEFINITIONS ::= BEGIN Pair ::= SEQUENCE { INTEGER, BOOLEAN, T, T, named NULL } T ::= UTF8String END"), "Pair");
    const both = { value: 5n, boolean: true, t: "a", t2: "b", named: null };
    assert.deepEqual(pair.decode(pair.encode(both)), both);
    assert.equal(hex(pair.encode(both)), "30 0E 02 01 05 01 01 FF 0C 01 61 0C 01 62 05 00");
    const read = file.decode(file.encode({ name: "a", rights: ["write", "run"], when }));
    assert.deepEqual(read.rights, ["write", "run"]);
    assert.equal(read.when.date.getTime(), when.getTime());

    // What can't be.
    assert.throws(() => order.encode({ ...value, colour: "red" }), /^RangeError: Order: colour is not a property of SEQUENCE/);
    assert.throws(() => order.encode({ ...value, items: [{ code: "A", amount: 1 }] }), /^RangeError: Order\.items\[0\]: amount is not a property of/);
    assert.throws(() => order.encode({ ...value, payment: {} }), /^RangeError: Order\.payment: expected an object with one property, the alternative chosen, found 0\./);
    assert.throws(() => order.encode({ ...value, payment: { cash: null, card: new Uint8Array(1) } }), /found 2\.$/);
    assert.throws(() => order.encode({ ...value, payment: { cheque: null } }), /^RangeError: Order\.payment: cheque is not an alternative of CHOICE/);
    assert.throws(() => order.encode({ ...value, payment: { unknownAlternative: Node.null() } }), /unknownAlternative is not an alternative/);
    assert.throws(() => order.encode({ ...value, unknownExtensions: [1] }), /^TypeError: Order\.unknownExtensions: expected an array of nodes\./);
    assert.throws(() => item.encode({ code: "A", quantity: 1, unknownExtensions: [] }), /unknownExtensions is not a property/);
    assert.throws(() => order.encode({ ...value, customer: 5 }), TypeError);
    assert.throws(() => order.fromElement({}), TypeError);
    assert.throws(() => new Asn1Codec(null, "Order"), TypeError);
    assert.throws(() => new Asn1Codec(shop, 5), TypeError);
    assert.throws(() => new Asn1Codec(shop, "Nothing").type, RangeError);

    // A property called __proto__ is a property like the others.
    const proto = new Asn1Codec(Asn1Schema.parse("P DEFINITIONS ::= BEGIN A ::= SEQUENCE { constructor INTEGER, toString BOOLEAN } END"), "A");
    const plain = proto.decode(proto.encode({ constructor: 1n, toString: true }));
    assert.deepEqual(Object.keys(plain), ["constructor", "toString"]);
    assert.equal(Object.getPrototypeOf(plain), Object.prototype);
});

// Every value the two libraries decode alike (MiniBer.UnitTests/TestData/SchemaVectors.txt), as a plain
// value and back: the same bytes as the decoded value gives.
test("plain values encode to the bytes they were decoded from", { skip: notInPackage }, () => {
    const lines = readFileSync(new URL("TestData/SchemaVectors.txt", tests), "utf8").replaceAll("\r\n", "\n").split("\n");
    const sources = names => names.split(" ").flatMap(name => {
        const path = new URL(name, tests);
        return statSync(path).isDirectory()
            ? readdirSync(path).filter(f => f.endsWith(".asn")).sort().map(f => readFileSync(new URL(name + "/" + f, tests), "utf8"))
            : [readFileSync(path, "utf8")];
    });
    const parse = texts => {
        try {
            return Asn1Schema.parse(texts);
        } catch (ex) {
            if (!(ex instanceof Asn1SchemaError)) throw ex;
            return null;
        }
    };
    const flags = { none: DecodeOptions.None, der: DecodeOptions.RequireDer, cer: DecodeOptions.RequireCer, check: DecodeOptions.CheckConstraints };
    let schema = null;
    let values = 0;
    for (let i = 0; i < lines.length; i++) {
        const line = lines[i];
        if (line.startsWith("> schema ")) {
            schema = parse(sources(line.substring(9)));
        } else if (line === "> text") {
            let text = "";
            for (; i + 1 < lines.length && lines[i + 1].startsWith("|"); i++) text += lines[i + 1].substring(2) + "\n";
            schema = parse([text]);
        } else if (line.startsWith("> decode ") || line.startsWith("> file ")) {
            const parts = line.split(" ");
            if (schema === null || schema.tryGetType(parts[3]) === null) continue;
            const data = parts[1] === "file"
                ? new Uint8Array(readFileSync(new URL("TestData/" + parts[4], tests)))
                : Uint8Array.from(parts.slice(4).filter(p => p.length > 0), p => Number.parseInt(p, 16));
            let element;
            try {
                element = schema.decode(data, parts[3], parts[2].split("+").reduce((all, name) => all | flags[name], 0));
            } catch (ex) {
                if (!(ex instanceof Asn1ParseError)) throw ex;
                continue;
            }
            const codec = new Asn1Codec(schema, parts[3]);
            // An alternative without a name is not in the generated types.
            if (element.choice === "") continue;
            assert.equal(hex(codec.encode(codec.fromElement(element))), hex(schema.encodeElement(element)), `Line ${i + 1}: ${line}`);
            values++;
        }
    }
    assert.ok(values > 90, `${values} values`);
});

// The texts of the modules as the generated asn1Schema.ts gives them to Asn1Schema.parse.
function embedded(holder) {
    const start = holder.indexOf("Asn1Schema.parse([") + "Asn1Schema.parse(".length;
    return new Function(`return ${holder.substring(start, holder.lastIndexOf("]);") + 1)};`)();
}

test("the modules in the generated code are the modules the code was generated from", () => {
    // A carriage return alone doesn't end a "--" comment: here A is in the comment. Written as it is
    // in the generated file, TypeScript reads it as a line feed, and A would be a type.
    const loneReturn = "T DEFINITIONS ::= BEGIN -- a comment\r A ::= NULL --\n B ::= NULL END";
    assert.deepEqual([...Asn1Schema.parse(loneReturn).modules[0].types.keys()], ["B"]);
    const texts = [
        loneReturn,
        "U DEFINITIONS ::= BEGIN\r\n  -- `a` ${b} \\ \\r \\u0041 \u2028 \u0085 --\r\n  C ::= UTF8String (\"x\ry\")\rEND\r",
        "V DEFINITIONS ::= BEGIN /* \ud83d\ude00 \ud800 \udc00 */ D ::= NULL END",
    ];
    const code = generateTypeScript(texts);
    const holder = code.files[0].text;
    assert.equal(holder.includes("\r"), false);
    const read = embedded(holder);
    // A line break written as CR LF is a line feed in the generated file, as it always was.
    assert.deepEqual(read, texts.map(text => text.replaceAll("\r\n", "\n")));
    const again = Asn1Schema.parse(read);
    assert.deepEqual(again.modules.map(m => [m.name, [...m.types.keys()]]), [["T", ["B"]], ["U", ["C"]], ["V", ["D"]]]);
    assert.equal(code.files[1].text.includes("export const A "), false);
    // The file can be written: no half of a surrogate pair as it is.
    assert.equal(holder.isWellFormed(), true);
    assert.deepEqual(Buffer.from(holder, "utf8").toString("utf8"), holder);
});

test("the files have names that differ also where the case of a name doesn't count", () => {
    const module = name => `${name} DEFINITIONS ::= BEGIN IMPORTS A FROM Foo B FROM FOO; A ::= NULL B ::= BOOLEAN ` +
        "S ::= SEQUENCE { a Foo.A, b FOO.B } END";
    const code = generateTypeScript([module("Foo"), module("Asn1Schema"), module("FOO"), module("FoO"), module("ASN1SCHEMA")]);
    assert.deepEqual(code.files.map(f => f.name), ["asn1Schema.ts", "Foo.ts", "Asn1Schema_2.ts", "FOO_2.ts", "FoO_3.ts", "ASN1SCHEMA_3.ts"]);
    const lower = code.files.map(f => f.name.toLowerCase());
    assert.equal(new Set(lower).size, lower.length);
    // The files import each other with the names they have.
    const last = code.files[5].text;
    assert.ok(last.includes('import { schema } from "./asn1Schema.js";\n'), last);
    assert.ok(last.includes(' from "./Foo.js";\n'), last);
    assert.ok(last.includes(' from "./FOO_2.js";\n'), last);

    // Written by the tool, where the file system may be one of those: every file is there, with its own text.
    const folder = generated + "-names";
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(folder);
    try {
        for (const name of ["Foo", "Asn1Schema", "FOO"]) writeFileSync(`${folder}/${name === "FOO" ? "Upper" : name}.asn`, module(name));
        const result = miniber("generate", folder, "--out", folder + "/out");
        assert.equal(result.code, 0, result.err);
        assert.equal(result.out, `4 files written in ${folder}/out.\n`);
        const written = readdirSync(folder + "/out").sort();
        assert.equal(written.length, 4, written.join(" "));
        const expected = generateTypeScript(["Asn1Schema", "Foo", "FOO"].map(module));
        for (const file of expected.files) {
            assert.equal(readFileSync(`${folder}/out/${file.name}`, "utf8"), file.text, file.name);
        }
    } finally {
        rmSync(folder, { recursive: true, force: true });
    }
});

test("the tool says that the files can't be written, and doesn't fall", { skip: notInPackage }, () => {
    const shop = fileURLToPath(new URL("Schemas/Shop.asn", examples));
    const folder = generated + "-out";
    rmSync(folder, { recursive: true, force: true });
    mkdirSync(folder);
    try {
        const file = folder + "/taken";
        writeFileSync(file, "a file");
        let result = miniber("generate", shop, "--out", file);
        assert.equal(result.code, 1);
        assert.equal(result.err, `--out ${file}: it is a file, not a folder.\n`);
        // A file on the way to the folder.
        result = miniber("generate", shop, "--out", file + "/inside");
        assert.equal(result.code, 1);
        assert.match(result.err, /^--out .*taken\/inside: the files can't be written \(E[A-Z]+\)\.\n$/);
        assert.equal(readFileSync(file, "utf8"), "a file");

        // As a program: one line, no stack trace.
        const program = spawnSync(process.execPath, [tool, "generate", shop, "--out", file], { encoding: "utf8" });
        assert.equal(program.status, 1);
        assert.equal(program.stderr, `--out ${file}: it is a file, not a folder.\n`);
        assert.equal(program.stdout, "");
    } finally {
        rmSync(folder, { recursive: true, force: true });
    }
});

test("the package is built before it is packed", () => {
    // npm pack and npm publish take dist as it is, and git doesn't keep it: it is built then.
    const scripts = JSON.parse(readFileSync(root + "/package.json", "utf8")).scripts;
    assert.equal(scripts.prepack, scripts.build);
    assert.equal(scripts.build, "tsc -p tsconfig.json");
});
