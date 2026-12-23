/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { test } from "node:test";
import * as miniber from "../dist/index.js";

// The page of MiniBer Explorer for the web is in the repository, beside the package: what it shows
// is made by a module without the page, tested here.
const web = new URL("../../MiniBer.Explorer.Web/", import.meta.url);
const inRepository = existsSync(web);
const skip = !inRepository && "the page is in the repository, not in the package";
const explorer = inRepository ? await import(new URL("document.js", web).href) : null;

const bytes = text => Uint8Array.from(text.split(" ").filter(h => h.length > 0), h => Number.parseInt(h, 16));
const rules = miniber.EncodingRules;
const rows = items => [...explorer.all(items)].map(i => `${i.name}|${i.typeText}|${i.offset}|${i.length}|${i.valueText}`);

test("a line break in a quoted string of a module is in its value", { skip }, () => {
    // The text of a module is given to the library as it is: nothing in the page writes it again.
    const document = opened('L DEFINITIONS ::= BEGIN\r\n  greeting UTF8String ::= "a\r\nb"\r\n' +
        '  Note ::= SEQUENCE { text UTF8String DEFAULT "c\r\nd" }\r\nEND\r\n', "30 00");
    const result = document.decode("L.Note", rules.Der);
    assert.equal(document.schema.getValue("greeting").value.text, "a\r\nb");
    // The component is not in the data: its DEFAULT is shown, on one line.
    assert.equal(result.roots[0].children[0].valueText, '"c  d"');
    assert.equal(document.schema.decode(Uint8Array.of(0x30, 0x00), "L.Note").field("text").text, "c\r\nd");
    assert.ok(document.typeScript("L.Note").includes("text?: string;"));
    assert.equal(explorer.hex(Uint8Array.of(0, 0x0a, 0xff), 16), "00 0A FF");
    assert.equal(explorer.hex(Uint8Array.of(0, 0x0a, 0xff), 2), "00 0A ... (3 bytes)");
    assert.equal(explorer.hex(new Uint8Array(0), 16), "");
});

function opened(module, data) {
    const document = new explorer.ExplorerDocument(miniber);
    if (module !== null) document.addModule("M.asn", module);
    if (data !== null) document.setData(bytes(data), "hexadecimal");
    return document;
}

function sampleDocument() {
    return opened(explorer.sample.module, explorer.sample.hex);
}

test("bytes are read from text in hexadecimal, Base64 and PEM", { skip }, () => {
    const { tryFromText, fromFile } = explorer;
    for (const text of ["30 03 02 01 05", "30:03:02:01:05", "3003020105", "0x30, 0x03, 0x02, 0x01, 0x05", "30-03-02-01-05\r\n"]) {
        assert.deepEqual(tryFromText(text), { bytes: bytes("30 03 02 01 05"), format: "hexadecimal" });
    }
    assert.deepEqual(tryFromText("MAMCAQU="), { bytes: bytes("30 03 02 01 05"), format: "Base64" });
    assert.deepEqual(tryFromText("MAMC\nAQU=\n"), { bytes: bytes("30 03 02 01 05"), format: "Base64" });
    assert.deepEqual(tryFromText("Some text\n-----BEGIN THING -----\nMAMCAQU=\n-----END THING -----\n"),
        { bytes: bytes("30 03 02 01 05"), format: "PEM (THING)" });
    // Hexadecimal digits that are Base64 too are hexadecimal.
    assert.equal(tryFromText("ABCDEF12").format, "hexadecimal");
    for (const text of ["", "  \n", "3", "30 0", "hello world", "MAMCAQU", "MAM=AQU=", "====", "-----BEGIN A-----\n!!\n-----END A-----"]) {
        assert.equal(tryFromText(text), null, text);
    }

    const ascii = text => Uint8Array.from(text, c => c.charCodeAt(0));
    assert.deepEqual(fromFile(ascii("30 03 02 01 05\n")), { bytes: bytes("30 03 02 01 05"), format: "hexadecimal" });
    assert.deepEqual(fromFile(Uint8Array.of(0xEF, 0xBB, 0xBF, ...ascii("MAMCAQU="))), { bytes: bytes("30 03 02 01 05"), format: "Base64" });
    assert.deepEqual(fromFile(bytes("30 03 02 01 05")), { bytes: bytes("30 03 02 01 05"), format: "binary" });
    // Text that says no bytes is the bytes of the file.
    assert.equal(fromFile(ascii("hello")).format, "binary");
    assert.equal(fromFile(new Uint8Array(0)).format, "binary");
});

test("the sample is shown with the names of its type", { skip }, () => {
    const document = sampleDocument();
    assert.deepEqual(document.moduleNames, ["M.asn"]);
    assert.deepEqual(document.typeNames, ["Demo.Signed"]);
    assert.equal(document.matchingType(), explorer.sample.typeName);

    const result = document.decode("Demo.Signed", rules.Der);
    assert.deepEqual(result.checks, [
        { ok: true, text: "Valid DER" },
        { ok: true, text: "A value of Demo.Signed, all constraints met" },
    ]);
    assert.deepEqual(rows(result.roots), [
        "Signed||0|51|",
        "version|INTEGER|2|1|v3 (2)",
        "algorithm|SEQUENCE|5|13|",
        "id|ALGORITHM.&id|7|9|1.2.840.113549.1.1.11",
        "parameters|ALGORITHM.&Type|18|0|",
        "parameters|NULL|18|0|NULL",
        "issued|UTCTime|20|13|2026-12-06 12:00:00 +00:00",
        "subject|UTF8String|35|12|\"MiniBer demo\"",
        "flags|BIT STRING|49|2|digitalSignature, keyEncipherment",
    ]);
    const id = [...explorer.all(result.roots)][3];
    assert.deepEqual(id.details, [
        ["Name", "id"], ["Type", "ALGORITHM.&id"], ["Value", "1.2.840.113549.1.1.11"],
        ["Tag", "[UNIVERSAL 6], primitive"], ["Offset", "7"], ["Header", "06 09"], ["Length", "9 bytes"],
    ]);
    assert.equal(id.headerLength, 2);
    assert.equal(JSON.parse(result.json).subject, "MiniBer demo");
    assert.match(result.xml, /^<Signed>\n {2}<version><v3\/><\/version>/);

    // Looking for rows.
    const at = index => explorer.findAt(result.roots, index)?.name ?? null;
    assert.deepEqual([at(7), at(17), at(6), at(1), at(40), at(51), at(52), at(53)],
        ["id", "id", "algorithm", "Signed", "subject", "flags", "flags", null]);
    assert.deepEqual(explorer.pathTo(result.roots, id).map(i => i.name), ["Signed", "algorithm"]);
    assert.deepEqual(explorer.pathTo(result.roots, { children: [] }), []);
});

test("without a type, the nodes", { skip }, () => {
    const document = opened(null, explorer.sample.hex);
    assert.equal(document.matchingType(), null);
    assert.equal(document.typeScript(null), null);
    const result = document.decode(null, rules.Ber);
    assert.deepEqual(result.checks, [{ ok: true, text: "Valid BER" }]);
    assert.equal(result.json, null);
    assert.deepEqual(rows(result.roots), [
        "SEQUENCE||0|51|5 values",
        "INTEGER||2|1|2",
        "SEQUENCE||5|13|2 values",
        "OBJECT IDENTIFIER||7|9|1.2.840.113549.1.1.11",
        "NULL||18|0|NULL",
        "UTCTime||20|13|2026-12-06 12:00:00 +00:00",
        "UTF8String||35|12|\"MiniBer demo\"",
        "BIT STRING||49|2|3 bits: A0",
    ]);

    // The other values a node can have.
    const nodes = data => rows(opened(null, data).decode(null, rules.Ber).roots);
    assert.deepEqual(nodes("01 01 FF 01 01 00 0A 01 03 0D 02 2A 03 09 03 80 FF 03 09 01 40 09 01 41 09 01 42 09 01 43"), [
        "BOOLEAN||0|1|TRUE", "BOOLEAN||3|1|FALSE", "ENUMERATED||6|1|3", "RELATIVE-OID||9|2|42.3", "REAL||13|3|1.5",
        "REAL||18|1|PLUS-INFINITY", "REAL||21|1|MINUS-INFINITY", "REAL||24|1|NaN", "REAL||27|1|-0",
    ]);
    assert.deepEqual(nodes("18 0F 32 30 32 36 31 32 30 36 31 32 30 30 30 30 5A 17 11 32 36 31 32 30 36 31 32 30 30 30 30 2D 30 35 33 30"), [
        "GeneralizedTime||0|15|2026-12-06 12:00:00 +00:00", "UTCTime||17|17|2026-12-06 12:00:00 -05:30",
    ]);
    assert.deepEqual(nodes("13 02 68 69 16 02 68 69 1E 02 00 68 04 03 01 02 03 80 02 AB CD A1 03 02 01 05 5F 81 48 00 7F 2A 00 1F 3C 00"), [
        "PrintableString||0|2|\"hi\"", "IA5String||4|2|\"hi\"", "BMPString||8|2|\"h\"", "OCTET STRING||12|3|01 02 03",
        "[0]|primitive|17|2|AB CD", "[1]|constructed|21|3|1 value", "INTEGER||23|1|5",
        "[APPLICATION 200]|primitive|26|0|", "[APPLICATION 42]|constructed|30|0|0 values", "[UNIVERSAL 60]||33|0|",
    ]);
    // Contents that are not a value of the type the tag says are shown as bytes; long values are shortened.
    assert.deepEqual(nodes("01 02 00 00 06 01 80"), ["BOOLEAN||0|2|00 00", "OBJECT IDENTIFIER||4|1|80"]);
    const long = opened(null, "04 28 " + "AB ".repeat(40) + "0C 46 " + "61 ".repeat(70) + "02 41 01 " + "00 ".repeat(64)).decode(null, rules.Ber).roots;
    assert.equal(long[0].valueText, "AB ".repeat(20) + "... (40 bytes)");
    assert.equal(long[0].details[1][1], "AB ".repeat(40).trim());
    assert.equal(long[1].valueText, `"${"a".repeat(60)}..."`);
    assert.equal(long[2].valueText, "65 bytes");
    // Indefinite length.
    const indefinite = opened(null, "30 80 02 01 05 00 00").decode(null, rules.Ber).roots[0];
    assert.deepEqual(indefinite.details.at(-1), ["Length", "3 bytes, indefinite form"]);
    assert.deepEqual(opened(null, "02 01 05").decode(null, rules.Ber).roots[0].details.at(-1), ["Length", "1 byte"]);
});

test("the checks say what is wrong", { skip }, () => {
    // No data.
    assert.deepEqual(opened(null, null).decode(null, rules.Ber), { checks: [], roots: [], json: null, xml: null });
    // Not BER.
    assert.deepEqual(opened(null, "30 05 01").decode(null, rules.Ber).checks, [{ ok: false, text: "Not BER data: Unexpected end of stream." }]);
    // BER that is not DER or CER.
    const loose = opened(null, "30 80 01 01 01 00 00");
    assert.deepEqual(loose.decode(null, rules.Ber).checks, [{ ok: true, text: "Valid BER" }]);
    assert.match(loose.decode(null, rules.Der).checks[0].text, /^Not valid DER: /);
    assert.equal(loose.decode(null, rules.Der).checks[0].ok, false);
    assert.match(loose.decode(null, rules.Cer).checks[0].text, /^Not valid CER: /);
    assert.deepEqual(opened(null, "30 80 01 01 FF 00 00").decode(null, rules.Cer).checks, [{ ok: true, text: "Valid CER" }]);

    const module = "M DEFINITIONS ::= BEGIN A ::= SEQUENCE { n INTEGER (1..10), b BOOLEAN DEFAULT FALSE } END";
    // A constraint that is not met: the value is still shown.
    const broken = opened(module, "30 03 02 01 14").decode("M.A", rules.Ber);
    assert.equal(broken.checks[1].ok, false);
    assert.match(broken.checks[1].text, /^Constraint not met: /);
    assert.deepEqual(rows(broken.roots), ["A||0|3|", "n|INTEGER|2|1|20", "b|BOOLEAN|-1|0|FALSE"]);
    assert.deepEqual(broken.roots[0].children[1].details.at(-1), ["In the data", "No: the default value"]);
    assert.notEqual(broken.json, null);
    // Not a value of the type: the nodes.
    const other = opened(module, "04 01 05").decode("M.A", rules.Ber);
    assert.match(other.checks[1].text, /^Not a value of M\.A: /);
    assert.deepEqual(rows(other.roots), ["OCTET STRING||0|1|05"]);
    assert.equal(other.json, null);
    // A type that is not there.
    assert.deepEqual(opened(module, "04 01 05").decode("M.Z", rules.Ber).checks[1], { ok: false, text: "M.Z is not a type of the modules." });

    // Modules that can't be read, and modules with something missing.
    const wrong = opened("M DEFINITIONS ::= BEGIN A ::= END", "02 01 05");
    assert.equal(wrong.schema, null);
    assert.deepEqual(wrong.typeNames, []);
    assert.match(wrong.decode(null, rules.Ber).checks[0].text, /^Modules: .*\(module M, line 1, column \d+\)$/);
    assert.equal(wrong.matchingType(), null);
    const partial = opened("M DEFINITIONS ::= BEGIN IMPORTS X FROM Other; A ::= INTEGER END", "02 01 05");
    assert.match(partial.decode("M.A", rules.Ber).checks[0].text, /^Modules: Module Other is not given/);
    partial.clearModules();
    assert.deepEqual(partial.moduleNames, []);
    assert.deepEqual(partial.decode(null, rules.Ber).checks, [{ ok: true, text: "Valid BER" }]);
});

test("the other values of a type", { skip }, () => {
    const module = `M DEFINITIONS AUTOMATIC TAGS ::= BEGIN
        A ::= SEQUENCE { list SEQUENCE OF INTEGER, one SET OF BOOLEAN, pick CHOICE { a INTEGER, b NULL },
            bytes OCTET STRING, bits BIT STRING, real REAL, when GeneralizedTime, oid RELATIVE-OID, any ANY OPTIONAL, ... }
        B ::= SEQUENCE { e ENUMERATED { x(1) }, r REAL }
    END`;
    const data = "30 3B A0 06 02 01 01 02 01 02 A1 03 01 01 FF A2 02 81 00 83 02 AB CD 84 02 04 F0 85 03 80 FF 03 " +
        "86 0F 32 30 32 36 31 32 30 36 31 32 30 30 30 30 5A 87 02 2A 03 A8 03 02 01 07 89 01 09";
    const result = opened(module, data).decode("M.A", rules.Ber);
    assert.deepEqual(result.checks.map(c => c.ok), [true, true]);
    assert.deepEqual(rows(result.roots), [
        "A||0|59|",
        "list|SEQUENCE OF|2|6|2 items", "item|INTEGER|4|1|1", "item|INTEGER|7|1|2",
        "one|SET OF|10|3|1 item", "item|BOOLEAN|12|1|TRUE",
        "pick|CHOICE|15|2|b", "b|[1] IMPLICIT NULL|17|0|NULL",
        "bytes|[3] IMPLICIT OCTET STRING|19|2|AB CD",
        "bits|[4] IMPLICIT BIT STRING|23|2|4 bits: F0",
        "real|[5] IMPLICIT REAL|27|3|1.5",
        "when|GeneralizedTime|32|15|2026-12-06 12:00:00 +00:00",
        "oid|[7] IMPLICIT RELATIVE-OID|49|2|42.3",
        "any|[8] EXPLICIT ANY|53|3|1 byte, not decoded",
        "[9]|primitive|58|1|09",
    ]);
    // A REAL that is not a number is shown as bytes, and the value can't be written.
    const notReal = opened(module, "30 07 80 01 01 81 02 FF FF").decode("M.B", rules.Ber);
    assert.deepEqual(rows(notReal.roots).slice(1), ["e|[0] IMPLICIT ENUMERATED|2|1|x (1)", "r|[1] IMPLICIT REAL|5|2|2 bytes, not decoded"]);
    assert.equal(notReal.json, null);
    assert.match(notReal.checks.at(-1).text, /^JSON and XML can't be written: /);
});

test("the type is chosen: a whole value before a part of one", { skip }, () => {
    const parts = `Parts DEFINITIONS ::= BEGIN
        Loose ::= SEQUENCE { id INTEGER, rest ANY OPTIONAL }   -- Whole is one of these too
        Whole ::= SEQUENCE { id INTEGER, part Part }
        Part ::= SEQUENCE { flag BOOLEAN }
        Holder ::= SEQUENCE { loose Loose }
    END`;
    assert.equal(opened(parts, "30 08 02 01 05 30 03 01 01 FF").matchingType(), "Parts.Whole");
    // A part alone is a value of the part.
    assert.equal(opened(parts, "30 03 01 01 FF").matchingType(), "Parts.Part");
    assert.equal(opened(parts, "04 00").matchingType(), null);
    assert.equal(opened(parts, null).matchingType(), null);
    // A module with the same name replaces the one before.
    const document = opened(parts, "02 01 05");
    document.addModule("M.asn", "Other DEFINITIONS ::= BEGIN N ::= INTEGER END");
    assert.deepEqual(document.typeNames, ["Other.N"]);
    document.addModule("More.asn", "More DEFINITIONS ::= BEGIN Z ::= BOOLEAN A ::= NULL END");
    assert.deepEqual(document.moduleNames, ["M.asn", "More.asn"]);
    assert.deepEqual(document.typeNames, ["Other.N", "More.A", "More.Z"]);
    assert.equal(document.matchingType(), "Other.N");
});

test("the TypeScript of the modules", { skip }, () => {
    const document = sampleDocument();
    document.addModule("Other.asn", "Other-Things DEFINITIONS ::= BEGIN IMPORTS X FROM Nowhere; N ::= INTEGER END");
    const one = document.typeScript("Demo.Signed");
    assert.match(one, /^\/\/ Warning: .*Module Nowhere is not given.*\n\n\/\/ Demo\.ts: written by "miniber generate"\.\n\n/);
    assert.match(one, /export interface Signed \{/);
    assert.doesNotMatch(one, /export type N = /);
    assert.match(document.typeScript("Other-Things.N"), /export type N = bigint;/);
    assert.doesNotMatch(document.typeScript("Other-Things.N"), /interface Signed/);
    for (const all of [document.typeScript(null), document.typeScript("Missing.Type")]) {
        assert.match(all, /export interface Signed \{/);
        assert.match(all, /export type N = bigint;/);
        assert.doesNotMatch(all, /asn1Schema\.ts:/);
    }
});

test("the example is a program that compiles and does what the page shows", { skip }, () => {
    const document = sampleDocument();
    document.addModule("N.asn", "N DEFINITIONS ::= BEGIN Count ::= INTEGER (0..100) Wide ::= SEQUENCE { m1 NULL, m2 NULL, m3 NULL, m4 NULL, m5 NULL, " +
        "m6 NULL, m7 NULL, m8 NULL, m9 NULL, m10 NULL, m11 NULL, m12 NULL, m13 NULL, m14 NULL, ... } END");
    document.setData(bytes(explorer.sample.hex), "binary");
    const fromFile = document.example("Demo.Signed", "signed.der", rules.Der);
    assert.match(fromFile, /^\/\/ A program that reads signed\.der as Demo\.Signed, with the types of the TypeScript tab\.\n/);
    assert.match(fromFile, /\/\/ {3}npx miniber generate M\.asn N\.asn --out src\/asn1\n/);
    assert.match(fromFile, /import \{ Signed \} from "\.\/asn1\/Demo\.js";/);
    assert.match(fromFile, /const value: Signed = Signed\.decode\(data, DecodeOptions\.RequireDer\);/);
    assert.match(fromFile, /console\.log\("flags:", value\.flags\);/);

    // How the data is read: as the file has it, or written in the program if it is short and from no file.
    const reads = (format, file) => {
        document.setData(bytes(explorer.sample.hex), format);
        return document.example("Demo.Signed", file, rules.Ber);
    };
    assert.match(reads("PEM (THING)", "a.pem"), /const pem = .*readFileSync\("a\.pem", "utf8"\)\);\nconst data: Uint8Array = Buffer\.from\(pem\?\.\[1\] \?\? "", "base64"\);/);
    assert.match(reads("Base64", "a.txt"), /Buffer\.from\(readFileSync\("a\.txt", "utf8"\), "base64"\);/);
    assert.match(reads("hexadecimal", "a.hex"), /const data: Uint8Array = Buffer\.from\(text, "hex"\);/);
    assert.match(reads("Base64", null), /save its bytes in one\.\nconst data: Uint8Array = readFileSync\("data\.bin"\);/);
    assert.doesNotMatch(reads("binary", "a.der"), /DecodeOptions/);
    document.setData(bytes("02 01 05"), "hexadecimal");
    const inline = document.example("N.Count", null, rules.Cer);
    assert.match(inline, /const data = Uint8Array\.from\("020105"\.match/);
    assert.match(inline, /Count\.decode\(data, DecodeOptions\.RequireCer\);/);
    assert.match(inline, /console\.log\(value\);/);
    assert.doesNotMatch(inline, /node:fs/);
    const wide = document.example("N.Wide", null, rules.Ber);
    assert.match(wide, /value\.m12\);\n\/\/ \.\.\. and 2 more\.\n/);
    assert.doesNotMatch(wide, /value\.m13|unknownExtensions/);

    // No example without data, without modules, or for a type that is not there.
    assert.equal(document.example("N.Missing", null, rules.Ber), null);
    assert.equal(opened(null, "02 01 05").example("N.Count", null, rules.Ber), null);
    assert.equal(opened(explorer.sample.module, null).example("Demo.Signed", null, rules.Ber), null);

    // The programs are compiled with strict settings, beside the types they use, and run.
    const root = fileURLToPath(new URL("..", import.meta.url));
    const folder = join(root, "test-types", "example");
    rmSync(folder, { recursive: true, force: true });
    try {
        mkdirSync(join(folder, "asn1"), { recursive: true });
        for (const file of miniber.generateTypeScript([explorer.sample.module, "N DEFINITIONS ::= BEGIN Count ::= INTEGER (0..100) END"]).files) {
            writeFileSync(join(folder, "asn1", file.name), file.text);
        }
        writeFileSync(join(folder, "signed.ts"), fromFile);
        writeFileSync(join(folder, "count.ts"), inline.replace("RequireCer", "RequireDer"));
        writeFileSync(join(folder, "signed.der"), bytes(explorer.sample.hex));
        // What the programs use of Node.js, in place of its types: they are not among those of the package.
        writeFileSync(join(folder, "node.d.ts"), `declare const console: { log(...values: unknown[]): void };
declare const Buffer: { from(text: string, encoding: "base64" | "hex"): Uint8Array };
declare module "node:fs" {
    export function readFileSync(path: string): Uint8Array;
    export function readFileSync(path: string, encoding: "utf8"): string;
}
`);
        writeFileSync(join(folder, "tsconfig.json"), JSON.stringify({
            compilerOptions: {
                target: "ES2022", module: "NodeNext", moduleResolution: "NodeNext", lib: ["ES2022"], strict: true,
                noUnusedLocals: true, noUnusedParameters: true, exactOptionalPropertyTypes: true, rootDir: ".", outDir: "out", types: [],
            },
            include: ["*.ts", "asn1"],
        }));
        try {
            execFileSync(process.execPath, [join(root, "node_modules", "typescript", "bin", "tsc"), "-p", join(folder, "tsconfig.json")], { cwd: root, encoding: "utf8" });
        } catch (ex) {
            assert.fail(`The example doesn't compile:\n${ex.stdout}`);
        }
        const run = name => execFileSync(process.execPath, [join(folder, "out", name)], { cwd: folder, encoding: "utf8" });
        const signed = run("signed.js");
        assert.match(signed, /^version: 2n\n/);
        assert.match(signed, /subject: MiniBer demo\n/);
        assert.match(signed, /"subject": "MiniBer demo"/);
        assert.match(signed, /<subject>MiniBer demo<\/subject>/);
        assert.match(signed, /\n53 bytes\n$/);
        assert.equal(run("count.js"), "5\n5\n<Count>5</Count>\n3 bytes\n");
    } finally {
        rmSync(folder, { recursive: true, force: true });
    }
});

test("a certificate is read with the modules of its RFC", { skip }, () => {
    const tests = new URL("../../MiniBer.UnitTests/", import.meta.url);
    const document = new explorer.ExplorerDocument(miniber);
    for (const name of ["PKIX1Explicit88.asn", "PKIX1Implicit88.asn"]) {
        document.addModule(name, readFileSync(new URL("Asn1Modules/" + name, tests), "utf8"));
    }
    document.setData(new Uint8Array(readFileSync(new URL("TestData/SelfSigned.cer", tests))), "binary");
    assert.equal(document.matchingType(), "PKIX1Explicit88.Certificate");
    const result = document.decode("PKIX1Explicit88.Certificate", rules.Der);
    assert.deepEqual(result.checks.map(c => c.ok), [true, true]);
    const names = [...explorer.all(result.roots)].map(i => i.name);
    assert.deepEqual(names.slice(0, 4), ["Certificate", "tbsCertificate", "version", "serialNumber"]);
    // Every byte of the data belongs to a value.
    for (let i = 0; i < document.data.length; i += 37) {
        assert.notEqual(explorer.findAt(result.roots, i), null);
    }
});

// A SEQUENCE of: an OCTET STRING that holds a SEQUENCE with an INTEGER and an OCTET STRING that
// holds an INTEGER; a BIT STRING that holds a SEQUENCE; an OCTET STRING of text; and a BIT STRING
// under the tag [0], that holds a SEQUENCE.
const wrapped = "30 23 04 0A 30 08 02 01 05 04 03 02 01 07 03 06 00 30 03 02 01 01 04 05 68 65 6C 6C 6F 80 06 00 30 03 02 01 02";

test("contents are read as nodes only when asked", { skip }, () => {
    const { all, canReadContents, findAt, pathTo } = explorer;
    const rowAt = (result, offset) => [...all(result.roots)].find(r => r.offset === offset);
    const detail = (row, name) => row.details.find(d => d[0] === name)?.[1];
    const document = opened(null, wrapped);

    let result = document.decode(null, rules.Ber);
    assert.equal([...all(result.roots)].length, 5);
    assert.ok([...all(result.roots)].every(r => !r.contentsRead));
    // A constructed value has its nodes already.
    assert.equal(canReadContents(result.roots[0]), false);
    assert.equal(document.readContents(result.roots[0]), false);

    let octets = rowAt(result, 2);
    assert.ok(canReadContents(octets));
    assert.equal(document.readContents(octets), true);
    assert.equal(octets.contentsRead, true);
    assert.equal(octets.children[0].offset, 4);

    // The rows given afterwards have the nodes too, with the offsets they have in the data.
    result = document.decode(null, rules.Der);
    octets = rowAt(result, 2);
    assert.equal(octets.contentsRead, true);
    assert.equal(canReadContents(octets), false);
    assert.equal(octets.typeText, "contents as nodes");
    assert.equal(detail(octets, "Contents"), "Read as nodes, as asked");
    const sequence = octets.children[0];
    assert.equal(`${sequence.name} ${sequence.offset} ${sequence.headerLength} ${sequence.length}`, "SEQUENCE 4 2 8");
    assert.deepEqual(sequence.children.map(c => c.offset), [6, 9]);
    assert.equal(detail(sequence.children[0], "Offset"), "6");

    // Also inside what was read this way.
    assert.equal(document.readContents(rowAt(result, 9)), true);
    result = document.decode(null, rules.Ber);
    const integer = rowAt(result, 9).children[0];
    assert.equal(`${integer.offset} ${integer.name} ${integer.valueText}`, "11 INTEGER 7");
    assert.equal(findAt(result.roots, 13), integer);
    assert.equal(pathTo(result.roots, integer).length, 4);

    // A BIT STRING holds an encoding after the octet of the unused bits.
    assert.equal(document.readContents(rowAt(result, 14)), true);
    assert.equal(rowAt(result, 14).children[0].offset, 17);
    assert.match(detail(rowAt(result, 14), "Contents"), /unused bits/);
    // Under another tag it is not known to be one: the octet is passed over if it must be.
    const tagged = rowAt(result, 29);
    assert.equal(tagged.typeText, "primitive");
    assert.equal(document.readContents(tagged), true);
    assert.equal(tagged.children[0].offset, 32);
    assert.equal(tagged.typeText, "primitive, contents as nodes");

    // Contents that are not nodes: the row is left as it is, and nothing is kept.
    const text = rowAt(result, 22);
    assert.ok(canReadContents(text));
    assert.equal(document.readContents(text), false);
    assert.equal(text.children.length, 0);
    assert.equal(rowAt(document.decode(null, rules.Ber), 22).contentsRead, false);

    // Taken back: the value with its bytes alone, and so what was read inside it.
    document.closeContents(rowAt(result, 2));
    result = document.decode(null, rules.Ber);
    assert.equal(rowAt(result, 2).children.length, 0);
    assert.equal(rowAt(result, 9), undefined);
    assert.equal(rowAt(result, 14).contentsRead, true);

    // Other data: nothing of what was asked for the data before.
    document.setData(bytes(wrapped), "hexadecimal");
    assert.ok([...all(document.decode(null, rules.Ber).roots)].every(r => !r.contentsRead));
});

test("contents are read as nodes also with a type", { skip }, () => {
    const { all } = explorer;
    const rowAt = (result, offset) => [...all(result.roots)].find(r => r.offset === offset);
    const document = opened(
        "Wrapped DEFINITIONS ::= BEGIN T ::= SEQUENCE { a OCTET STRING, b BIT STRING, c OCTET STRING, d [0] IMPLICIT BIT STRING } END",
        wrapped);

    let result = document.decode("Wrapped.T", rules.Der);
    assert.ok(result.checks.every(c => c.ok));
    for (const offset of [2, 14, 29]) assert.equal(document.readContents(rowAt(result, offset)), true);
    assert.equal(document.readContents(rowAt(result, 22)), false);

    result = document.decode("Wrapped.T", rules.Der);
    assert.deepEqual(result.roots[0].children.map(c => c.name), ["a", "b", "c", "d"]);
    assert.equal(rowAt(result, 2).typeText, "OCTET STRING, contents as nodes");
    assert.deepEqual([2, 14, 29].map(o => rowAt(result, o).children[0].offset), [4, 17, 32]);
    assert.equal(rowAt(result, 32).name, "SEQUENCE");
    // The value is the one of the type all the same.
    assert.notEqual(result.json, null);

    // And without the type the same values are still read.
    result = document.decode(null, rules.Der);
    assert.equal([...all(result.roots)].filter(r => r.contentsRead).length, 3);
});

test("the page is published with the library beside it", { skip }, async () => {
    const { publish } = await import(new URL("publish.mjs", web).href);
    const folder = mkdtempSync(join(tmpdir(), "miniber-explorer-"));
    try {
        assert.deepEqual(publish(join(folder, "site")), ["index.html", "explorer.css", "app.js", "document.js"]);
        const page = readFileSync(join(folder, "site", "index.html"), "utf8");
        assert.match(page, /"miniber": "\.\/lib\/index\.js"/);
        assert.doesNotMatch(page, /MiniBer\.Js/);
        // Every file the page asks for is there, and the library is the one of the package.
        for (const [, file] of page.matchAll(/(?:href|src)="([^":]+)"/g)) {
            assert.equal(existsSync(join(folder, "site", file)), true, file);
        }
        const names = readdirSync(join(folder, "site", "lib"), { recursive: true }).map(String);
        assert.equal(names.includes("index.js"), true);
        assert.equal(names.some(name => name.endsWith(".d.ts")), false);
        for (const name of ["index.js", "node.js", join("schema", "schema.js")]) {
            assert.deepEqual(readFileSync(join(folder, "site", "lib", name)), readFileSync(new URL("../dist/" + name.replace("\\", "/"), import.meta.url)));
        }
    } finally {
        rmSync(folder, { recursive: true, force: true });
    }
});

test("names of files and text of modules stay in the comments they are written in", { skip }, () => {
    // What ends a line for TypeScript, and what may for something else that reads the file.
    const breaks = ["\n", "\r", "\u2028", "\u2029", "\u0085", "\u000b", "\u000c", "\u0000", "\u001b", "\u007f", "\u009f"];
    const document = sampleDocument();
    document.setData(bytes(explorer.sample.hex), "binary");
    for (const end of breaks) {
        const hostile = `x${end}process.exit(7);//`;
        assert.equal(explorer.inComment(hostile), "x process.exit(7);//");

        // The name of the file of the data: in a comment, and in a string of the program.
        const example = document.example("Demo.Signed", `${hostile}.der`, rules.Ber);
        const lines = example.split(/\r\n|[\n\r\u2028\u2029\u0085\u000b\u000c]/);
        assert.equal(lines[0], "// A program that reads x process.exit(7);//.der as Demo.Signed, with the types of the TypeScript tab.");
        assert.equal(lines.some(line => line.startsWith("process.exit")), false, JSON.stringify(end));
        assert.equal(/[\u0000-\u0009\u000b-\u001f\u007f-\u009f\u2028\u2029]/.test(example), false, JSON.stringify(end));
        const read = /^const data: Uint8Array = readFileSync\((".*")\);$/m.exec(example);
        assert.equal(JSON.parse(read[1]), `${hostile}.der`);
    }

    // The text of a module comes back in the warnings of the generator.
    for (const end of ["\u2028", "\u2029", "\u0085", "\u000b"]) {
        const hostile = new explorer.ExplorerDocument(miniber);
        // An object that is not written as its class says: the warning says what was found, a string.
        hostile.addModule(`a${end}b.asn`, "Hostile DEFINITIONS ::= BEGIN T ::= NULL C ::= CLASS { &a UTF8String } WITH SYNTAX { A &a }\n" +
            `c C ::= { "a${end}process.exit(7);//" } END`);
        hostile.setData(bytes("05 00"), "binary");
        const types = hostile.typeScript(null);
        const warning = types.split("\n")[0];
        assert.match(warning, /^\/\/ Warning: .*Information object c is not supported \(Expected A, found "a process\.exit\(7\);\/\/"\./);
        assert.equal(types.split(/[\n\r\u2028\u2029\u0085\u000b\u000c]/).some(line => /^\s*process\.exit/.test(line)), false);
        assert.equal(/[\u2028\u2029\u0085\u000b]/.test(types), false);
        const example = hostile.example("Hostile.T", null, rules.Ber);
        assert.equal(/[\u0000-\u0009\u000b-\u001f\u007f-\u009f\u2028\u2029]/.test(example), false);
    }
});

test("the names of the modules are single arguments of the suggested command, or are not in it", { skip }, () => {
    const { commandArgument } = explorer;
    // Letters, digits, "_", "." and "-": as they are.
    assert.equal(commandArgument("Rfc5280-2008.asn1"), "Rfc5280-2008.asn1");
    assert.equal(commandArgument("--out.asn"), "./--out.asn");
    // Nothing a shell reads between double quotes: one argument in sh, PowerShell and the command prompt.
    assert.equal(commandArgument("my module (1).asn"), '"my module (1).asn"');
    assert.equal(commandArgument("a&calc;b|c.asn"), '"a&calc;b|c.asn"');
    assert.equal(commandArgument("it's.asn"), '"it\'s.asn"');
    // $ and ` are read between double quotes, not between single ones. This name is one argument
    // that nothing is read in: without the quotes, sh would run curl.
    assert.equal(commandArgument("a.asn;curl${IFS}x;.asn"), "'a.asn;curl${IFS}x;.asn'");
    assert.equal(commandArgument("a`id`$(id).asn"), "'a`id`$(id).asn'");
    assert.equal(commandArgument("C:\\modules\\a b.asn"), "'C:\\modules\\a b.asn'");
    // No way to write these that every shell leaves alone: they are not written.
    for (const name of ["a$(id)&calc.asn", "a'$(id)'.asn", 'a"$(id)".asn', "a%PATH%.asn", "a$b|c.asn", "a\u2019;calc;\u2018$.asn", "a\u201d;calc.asn",
        "a\nb.asn", "a\u2028b.asn", "a\u0085b.asn", "a\u0000b.asn", ""]) {
        assert.equal(commandArgument(name), null, JSON.stringify(name));
    }

    const document = sampleDocument();
    document.addModule("a.asn;curl${IFS}x;.asn", "N DEFINITIONS ::= BEGIN Count ::= INTEGER END");
    document.addModule("two words.asn", "O DEFINITIONS ::= BEGIN Other ::= NULL END");
    document.addModule("a'$(id)'\u2028.asn", "P DEFINITIONS ::= BEGIN Last ::= NULL END");
    const example = document.example("Demo.Signed", null, rules.Ber);
    assert.ok(example.includes(
        "//   npx miniber generate M.asn 'a.asn;curl${IFS}x;.asn' \"two words.asn\" module-4.asn --out src/asn1\n" +
        "//\n" +
        "//   (module-4.asn: in place of a file whose name can't be written in a command as it is.)\n"), example);
    assert.equal(example.includes("$(id)"), false);

    // What sh makes of the command, where there is one: the arguments are the names, and nothing runs.
    const command = /^\/\/ {3}(npx miniber generate .*)$/m.exec(example)[1].replace("npx miniber generate", "printf '%s\\n'");
    let shown = null;
    try {
        shown = execFileSync("sh", ["-c", command], { encoding: "utf8", env: { ...process.env, IFS: " " } });
    } catch (ex) {
        if (ex.code !== "ENOENT") throw ex;
    }
    if (shown !== null) {
        assert.deepEqual(shown.split("\n"), ["M.asn", "a.asn;curl${IFS}x;.asn", "two words.asn", "module-4.asn", "--out", "src/asn1", ""]);
    }
});

test("data with more nodes than the page can show is refused, and said", { skip }, () => {
    assert.equal(explorer.mostNodes, 200_000);
    const empty = count => {
        const data = new Uint8Array(count * 2);
        for (let i = 0; i < data.length; i += 2) data[i] = 0x05;
        return data;
    };
    const document = new explorer.ExplorerDocument(miniber);
    document.addModule("M.asn", "M DEFINITIONS ::= BEGIN T ::= NULL L ::= SEQUENCE OF NULL END");
    document.setData(empty(explorer.mostNodes), "binary");
    let result = document.decode(null, rules.Der);
    assert.equal(result.roots.length, explorer.mostNodes);
    assert.deepEqual(result.checks, [{ ok: true, text: "Valid DER" }]);

    document.setData(empty(explorer.mostNodes + 1), "binary");
    assert.equal(document.matchingType(), null);
    for (const type of [null, "M.T"]) {
        result = document.decode(type, rules.Der);
        assert.deepEqual(result.roots, []);
        assert.equal(result.json, null);
        assert.deepEqual(result.checks, [{ ok: false, text: "Too much to show: the data has more than 200,000 nodes." }]);
    }

    // Inside one value too: 2,000,000 nodes in 4 MB are not read to the end.
    const inner = empty(2_000_000);
    const data = new Uint8Array(inner.length + 5);
    data.set([0x30, 0x83, inner.length >> 16, (inner.length >> 8) & 0xff, inner.length & 0xff]);
    data.set(inner, 5);
    document.setData(data, "binary");
    const started = Date.now();
    assert.equal(document.matchingType(), null);
    result = document.decode("M.L", rules.Ber);
    assert.deepEqual(result.roots, []);
    assert.deepEqual(result.checks, [{ ok: false, text: "Too much to show: the data has more than 200,000 nodes." }]);
    assert.ok(Date.now() - started < 2000, `${Date.now() - started} ms`);

    // Other data that is not BER is still said to be that.
    document.setData(bytes("30 05 02"), "binary");
    assert.match(document.decode(null, rules.Ber).checks[0].text, /^Not BER data: /);

    // Contents read as nodes when asked have the same limit.
    const octets = new Uint8Array(inner.length + 5);
    octets.set([0x04, 0x83, inner.length >> 16, (inner.length >> 8) & 0xff, inner.length & 0xff]);
    octets.set(inner, 5);
    document.setData(octets, "binary");
    const [row] = document.decode(null, rules.Ber).roots;
    assert.equal(document.readContents(row), false);
    assert.deepEqual(row.children, []);
});

test("the page loads its own files alone, and nothing written in it but the import map", { skip }, async () => {
    const { publish, hashOfImportMap } = await import(new URL("publish.mjs", web).href);
    const folder = mkdtempSync(join(tmpdir(), "miniber-explorer-"));
    try {
        publish(join(folder, "site"));
        const pages = [readFileSync(new URL("index.html", web), "utf8"), readFileSync(join(folder, "site", "index.html"), "utf8")];
        assert.notEqual(pages[0], pages[1]);
        for (const page of pages) {
            const policy = /<meta http-equiv="Content-Security-Policy" content="([^"]*)">/.exec(page);
            assert.notEqual(policy, null);
            // Before anything the page loads.
            assert.ok(policy.index < page.search(/<(link|script)\b/));
            const directives = Object.fromEntries(policy[1].split(";").map(d => d.trim().split(/\s+/)).map(([name, ...values]) => [name, values]));
            assert.deepEqual(Object.keys(directives).sort(), ["base-uri", "default-src", "form-action", "img-src", "script-src", "style-src"]);
            assert.deepEqual(directives["default-src"], ["'none'"]);
            assert.deepEqual(directives["style-src"], ["'self'"]);
            assert.deepEqual(directives["img-src"], ["'self'", "data:"]);
            assert.deepEqual(directives["base-uri"], ["'none'"]);
            assert.deepEqual(directives["form-action"], ["'none'"]);
            assert.equal(/unsafe|\*|https?:|blob:/.test(policy[1]), false);

            // The scripts: the import map, allowed by its hash, and files of the page.
            const scripts = [...page.matchAll(/<script\b([^>]*)>([\s\S]*?)<\/script>/g)];
            const written = scripts.filter(([, , text]) => text.length > 0);
            assert.equal(written.length, 1);
            assert.equal(written[0][1], ' type="importmap"');
            const hash = `'sha256-${createHash("sha256").update(written[0][2], "utf8").digest("base64")}'`;
            assert.equal(hashOfImportMap(page), hash);
            assert.deepEqual(directives["script-src"], ["'self'", hash]);
            for (const [, attributes, text] of scripts.filter(script => script !== written[0])) {
                assert.match(attributes, / src="[\w.]+\.js"/);
                assert.equal(text, "");
            }
            // Nothing else the policy would stop: styles and handlers written in the page.
            assert.equal(/<style\b|\sstyle=|\son[a-z]+=|javascript:/i.test(page), false);
            for (const [, address] of page.matchAll(/(?:href|src)="([^"]+)"/g)) {
                assert.equal(/^[\w.]+$/.test(address) || address === "https://github.com/spallaro/MiniBer", true, address);
            }
        }
        // The files of the page write no style or script as text either.
        for (const file of ["app.js", "document.js"]) {
            const text = readFileSync(new URL(file, web), "utf8");
            assert.equal(/innerHTML|outerHTML|insertAdjacentHTML|document\.write|setAttribute\("style"|\beval\(|new Function\(/.test(text), false, file);
        }
    } finally {
        rmSync(folder, { recursive: true, force: true });
    }
});
