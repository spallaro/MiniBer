/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { test } from "node:test";
import * as miniber from "../dist/index.js";

// The guide is in the wiki of the repository, which is a repository of its own: the examples of
// JavaScript and TypeScript in its pages are run here, when the wiki is cloned beside the
// repository (or MINIBER_WIKI says where it is), and what their comments say is checked.
const wiki = process.env.MINIBER_WIKI !== undefined
    ? pathToFileURL(join(process.env.MINIBER_WIKI, "/"))
    : new URL("../../../MiniBer.wiki/", import.meta.url);
const skip = !existsSync(new URL("Home.md", wiki)) && "the wiki is not cloned beside the repository";
const repository = new URL("../../", import.meta.url);

const page = name => readFileSync(new URL(name + ".md", wiki), "utf8").replaceAll("\r\n", "\n");
const blocks = (text, language) => [...text.matchAll(new RegExp("^```" + language + "\\n(.*?)^```", "gms"))].map(m => m[1]);

// What the examples of a page are run with, besides the library.
const hex = bytes => [...bytes].map(b => b.toString(16).toUpperCase().padStart(2, "0")).join(" ");
function same(actual, expected) {
    assert.equal(String(actual), expected);
}
function expectThrow(action, name, message) {
    assert.throws(action, e => {
        assert.equal(`${e.constructor.name}: ${e.message}`, `${name}: ${message}`);
        return true;
    });
}
const read = (path, encoding) => readFileSync(new URL(path, repository), encoding);
const orderValue = {
    id: 42, customer: "Mario Rossi", status: "shipped",
    items: [{ code: "A-100", quantity: 2 }, { code: "B-200", quantity: 1 }], payment: { cash: null },
};
const withNote = text => text.replace("...", "..., note UTF8String");

// For each page, how many examples it has, what an example assumes ("before") and what its
// comments say ("after"), by the position of the example in the page. An example added to a page
// changes the count, and the test fails until it is looked at.
const pages = {
    "Tags,-classes-and-nodes": { count: 1 },
    "Decoding": {
        count: 4,
        before: {
            2: "var file = Uint8Array.from([0x30, 0x7E, ...Array(4).fill([5, 0]).flat(), 0x30, 0x74, ...Array(58).fill([5, 0]).flat(), ...Array(2048).fill([5, 0]).flat()]);",
        },
        after: {
            0: `same(nodes.length, "5");`,
            1: `var part = decode(der.subarray(2, 5)).get(0); same([decode(der).get(0).nodes.length, part.readInt32(), part.offset].join("|"), "2|5|0"); expectThrow(() => decode(data, DecodeOptions.RequireDer), "Asn1ParseError", "Not valid DER: tag numbers below 31 must use a single identifier octet (8.1.2.2) (offset 3).");`,
            3: `same(fields.length, "58");`,
        },
    },
    "Navigating-nodes": {
        count: 2,
        before: { 0: "var nodes = decode(Uint8Array.of(0x01, 0x01, 0xFF, 0x9F, 0x1A, 0x02, 0x12, 0x34, 0x5C, 0x00, 0xDF, 0x02, 0x81, 0x02, 0xAB, 0xCD, 0xE1, 0x05, 0x30, 0x03, 0x02, 0x01, 0x01));" },
        after: {
            0: `same(integer === same_ && integer.readInt32() === 1, "true");`,
            1: `same([ones.length, private2.length, integers.length, private1.length, first.tag, [...nodes.descendants()].length].join("|"), "2|1|1|1|[26]|7");`,
        },
    },
    "Encodings-inside-OCTET-STRINGs": {
        count: 2,
        after: {
            0: `same(value, "7");`,
            1: `same(hex(changed.identifierOctets) + " " + hex(changed.lengthOctets) + " " + hex(changed.contents), "04 05 30 03 02 01 08");`,
        },
    },
    "Reading-values": {
        count: 3,
        after: {
            0: `same([oid, name, number, flag].join("|"), "2.5.4.3|MiniBer|5|true");`,
            1: `same([time.date.toISOString(), time.offsetMinutes, time].join("|"), "2026-11-30T10:00:00.000Z|0|2026-11-30T10:00:00Z");`,
            2: `same([bits.length, bits.get(0), bits.get(1), bits, four].join("|"), "3|true|false|101|1011");`,
        },
    },
    "Strict-DER-and-CER": { count: 1 },
    "Data-without-contents": { count: 1, after: { 0: `same(hex(again), "9F 02 06 9F 1A 02 95 05");` } },
    "Untrusted-data-and-errors": { count: 1, before: { 0: "var input = Uint8Array.of(0x01, 0x01, 0x01);" } },
    "Building-nodes": {
        count: 4,
        before: { 2: "var data = Uint8Array.of(0x30, 0x0A, 0xA0, 0x03, 0x02, 0x01, 0x05, 0x31, 0x03, 0x02, 0x01, 0x07);" },
        after: {
            1: `same([Node.integer(5).implicit(Tag.context(0)), Node.integer(5).explicit(Tag.context(1)), Node.create(Tag.application(5), Uint8Array.of(1, 2)), Node.create(Tag.private(3), Node.null(), Node.boolean(false))].map(n => hex(encode(n))).join("|"), "80 01 05|A1 03 02 01 05|45 02 01 02|E3 05 05 00 01 01 00");`,
            2: `same(hex(der), "30 0E A0 03 02 01 05 31 07 02 01 09 02 02 01 2C");`,
            3: `same(hex(encode(Node.setOf(Node.integer(300), Node.integer(2)))) + "|" + hex(encode(Node.set(Node.utf8String("a"), Node.boolean(true)))), "31 07 02 01 02 02 02 01 2C|31 06 01 01 FF 0C 01 61");`,
        },
    },
    "Encoding": {
        count: 2,
        before: { 0: `var node = Node.sequence(Node.sequence(Node.objectIdentifier("1.2.840.113549.1.1.1"), Node.null()), Node.integer(5).implicit(Tag.context(0)));` },
        after: {
            0: `same(hex(der) + "|" + hex(several) + "|" + hex(cer).slice(0, 17), "30 12 30 0D 06 09 2A 86 48 86 F7 0D 01 01 01 05 00 80 01 05|05 00 01 01 FF|30 80 30 80 06 09");`,
            1: `same(hex(encode(ber, EncodingRules.Ber)) + "|" + hex(encode(ber, EncodingRules.Der)), "30 80 01 01 01 04 81 01 AA 00 00|30 06 01 01 01 04 01 AA");`,
        },
    },
    "ASN.1-modules": {
        count: 6,
        before: { 4: `var schema = Asn1Schema.parse("M DEFINITIONS ::= BEGIN IMPORTS X FROM Other; T ::= INTEGER END");` },
        after: {
            0: `same(oid + "|" + order.components.slice(0, 3).join(", "), "1.2.380.1|id [0] IMPLICIT INTEGER, customer [1] IMPLICIT UTF8String, express [2] IMPLICIT BOOLEAN DEFAULT FALSE");`,
            1: "same(unique + \"|\" + extension.fields.map(f => `${f.name}: ${Asn1FieldKind[f.kind]}`).join(\", \"), \"true|id: FixedTypeValue, ExtnType: Type, Critical: ValueSet\");",
            2: `same([oid, given, extensions, found.name, valueType].join("|"), "2.5.29.15|false|{ ext-KeyUsage | ext-BasicConstraints, ... }|ext-BasicConstraints|BasicConstraints");`,
            3: `same([order.name, items, constraint].join("|"), "SIGNED|SEQUENCE OF UTF8String|SIZE (1..3)");`,
            4: `same(schema.diagnostics.length > 0, "true");`,
        },
    },
    "Decoding-with-a-schema": {
        count: 7,
        before: {
            0: `var shop = Asn1Schema.parse(shopText); var data = shop.encode("Order", orderValue);`,
            1: `var schema = Asn1Schema.parse("M DEFINITIONS AUTOMATIC TAGS ::= BEGIN S ::= SEQUENCE { a INTEGER, b BOOLEAN DEFAULT FALSE } Key ::= OCTET STRING (SIZE (16)) END");`,
            2: "var data = Uint8Array.of(0x04, 0x02, 0x01, 0x02);",
            3: "var data = Uint8Array.of(0x30, 0x13, 0x06, 0x07, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x02, 0x01, 0x06, 0x08, 0x2A, 0x86, 0x48, 0xCE, 0x3D, 0x03, 0x01, 0x07);",
            4: "var data = Uint8Array.of(0x30, 0x0C, 0x06, 0x03, 0x55, 0x1D, 0x13, 0x04, 0x05, 0x30, 0x03, 0x01, 0x01, 0xFF);",
            5: `var data = shop.encode("Order", orderValue);`,
            6: `var explicit88 = read("MiniBer.UnitTests/Asn1Modules/PKIX1Explicit88.asn", "utf8"); var implicit88 = read("MiniBer.UnitTests/Asn1Modules/PKIX1Implicit88.asn", "utf8"); var der = read("MiniBer.UnitTests/TestData/SelfSigned.cer");`,
        },
        after: {
            0: `same([id, customer, express, order.field("express").isDefault, status, order.field("status").number, paidWith, code, order.get("payment.cash") !== null].join("|"), "42|Mario Rossi|false|true|shipped|1|cash|B-200|true");`,
            3: `same(curve, "1.2.840.10045.3.1.7");`,
            4: `same([id, hex(bytes), ca].join("|"), "2.5.29.19|30 03 01 01 FF|true");`,
            5: `same([order.customer, order.express, order.status, order.items[1].code, "cash" in order.payment, shop.decode(again, "Order").field("customer").text].join("|"), "Mario Rossi|false|shipped|B-200|true|Anna Bianchi");`,
            6: `same(version + "|" + (notAfter instanceof Date) + "|" + certificate.get("tbsCertificate.version").namedValue, "2|true|v3");`,
        },
    },
    "Encoding-with-a-schema": {
        count: 6,
        before: {
            0: "var shop = Asn1Schema.parse(shopText);",
            4: `var dataFromANewerVersion = Asn1Schema.parse(withNote(shopText)).encode("Order", { ...orderValue, note: "fragile" });`,
        },
        after: {
            0: `same(hex(der).slice(0, 110), "30 31 80 01 2A 81 0B 4D 61 72 69 6F 20 52 6F 73 73 69 83 01 01 A4 18 30 0A 80 05 41 2D 31 30 30 81 01 02 30 0A"); same(hex(shop.encode("Order", { ...orderValue, status: 1 })), hex(der));`,
            1: "same(json, `{\"id\":42,\"customer\":\"Mario Rossi\",\"status\":\"shipped\",\"items\":[{\"code\":\"A-100\",\"quantity\":2},{\"code\":\"B-200\",\"quantity\":1}],\"payment\":{\"cash\":null}}`); same(hex(again), hex(der)); same(fromValues.includes(\"\\n\"), \"true\");",
            2: `same(xml, "<Order><id>42</id><customer>Mario Rossi</customer><status><shipped/></status><items><Item><code>A-100</code><quantity>2</quantity></Item><Item><code>B-200</code><quantity>1</quantity></Item></items><payment><cash/></payment></Order>"); same(hex(shop.encodeElement(back)), hex(der));`,
            3: `same(hex(same_), hex(der)); same(shop.decode(changed, "Order").field("customer").text, "Anna Bianchi");`,
            4: `same(old.unknownExtensions.length + "|" + Asn1Schema.parse(withNote(shopText)).decode(updated, "Order").field("note").text, "1|fragile");`,
            5: `same(hex(both), "30 0C 30 08 80 03 43 2D 31 81 01 03 05 00");`,
        },
    },
    // Types and a program in TypeScript: compiled and run below.
    "Generated-code": { count: 2, typeScript: true },
    // A line that imports the library.
    "JavaScript-and-TypeScript": { count: 1, typeScript: true },
};

/** An example as it is run: an error in a comment is checked, and names can be declared again by the next example. */
function runnable(block) {
    const lines = block.split("\n");
    const result = [];
    for (let i = 0; i < lines.length; i++) {
        const error = /^\/\/ (\w*Error): (.*)$/.exec(lines[i + 1] ?? "");
        if (error !== null && lines[i].trimEnd().endsWith(";")) {
            result.push(`expectThrow(() => { ${lines[i]} }, ${JSON.stringify(error[1])}, ${JSON.stringify(error[2])});`);
            i++;
            continue;
        }
        let line = lines[i].replace(/^(const|let) /, "var ");
        if (/^var same\b/.test(line)) line = line.replace(/\bsame\b/, "same_");
        result.push(line);
    }
    return result.join("\n");
}

test("guide: the pages with examples are those looked at here", { skip }, () => {
    const found = {};
    for (const file of readdirSync(wiki)) {
        if (!file.endsWith(".md")) continue;
        const count = blocks(page(file.slice(0, -3)), "ts").length;
        if (count > 0) found[file.slice(0, -3)] = count;
    }
    assert.deepEqual(found, Object.fromEntries(Object.entries(pages).map(([name, p]) => [name, p.count]).sort(([a], [b]) => a < b ? -1 : 1)));
});

test("guide: the examples of JavaScript give what their comments say", { skip }, async () => {
    const shopText = blocks(page("ASN.1-modules"), "asn1")[0];
    const given = { ...miniber, hex, same, expectThrow, read, orderValue, withNote, shopText, console: { log() { } } };
    const AsyncFunction = (async () => { }).constructor;
    for (const [name, { before = {}, after = {}, typeScript }] of Object.entries(pages)) {
        if (typeScript) continue;
        const source = blocks(page(name), "ts").flatMap((block, i) => [before[i] ?? "", runnable(block), after[i] ?? ""]).join("\n");
        try {
            await new AsyncFunction(...Object.keys(given), source)(...Object.values(given));
        } catch (ex) {
            assert.fail(`${name}: ${ex.message}`);
        }
    }
});

test("guide: the generated types are those of the page, and its program compiles and runs", { skip }, () => {
    const shopText = blocks(page("ASN.1-modules"), "asn1")[0];
    const [types, program] = blocks(page("Generated-code"), "ts");
    const files = miniber.generateTypeScript([shopText]).files;
    // The page shows the file without the comments that give the ASN.1 of each type.
    const shown = files.find(f => f.name === "Shop.ts").text.replaceAll("\r\n", "\n").replaceAll(/^\/\*\* .*\*\/\n/gm, "");
    assert.ok(shown.includes(types.trim()), "Shop.ts is not as the page shows it");

    const root = fileURLToPath(new URL("..", import.meta.url));
    const folder = join(root, "test-types", "guide");
    rmSync(folder, { recursive: true, force: true });
    try {
        mkdirSync(join(folder, "asn1"), { recursive: true });
        for (const file of files) writeFileSync(join(folder, "asn1", file.name), file.text);
        writeFileSync(join(folder, "main.ts"), blocks(page("JavaScript-and-TypeScript"), "ts")[0].replace("import {", "import type {") + program + `
declare const console: { log(...values: unknown[]): void };
const hex = (bytes: Uint8Array) => [...bytes].map(b => b.toString(16).toUpperCase().padStart(2, "0")).join(" ");
console.log([hex(der), back.express, Order.toJson(order), hex(Status.encode("delivered")), idShop].join("\\n"));
`);
        writeFileSync(join(folder, "tsconfig.json"), JSON.stringify({
            compilerOptions: {
                target: "ES2022", module: "NodeNext", moduleResolution: "NodeNext", lib: ["ES2022"], strict: true,
                exactOptionalPropertyTypes: true, rootDir: ".", outDir: "out", types: [],
            },
            include: ["*.ts", "asn1"],
        }));
        try {
            execFileSync(process.execPath, [join(root, "node_modules", "typescript", "bin", "tsc"), "-p", join(folder, "tsconfig.json")], { cwd: root, encoding: "utf8" });
        } catch (ex) {
            assert.fail(`The program of the page doesn't compile:\n${ex.stdout}`);
        }
        const shop = miniber.Asn1Schema.parse(shopText);
        assert.equal(execFileSync(process.execPath, [join(folder, "out", "main.js")], { cwd: folder, encoding: "utf8" }), [
            hex(shop.encode("Order", orderValue)), "false", shop.toJson(shop.decode(shop.encode("Order", orderValue), "Order")), "0A 01 02", "1.2.380.1", "",
        ].join("\n"));
    } finally {
        rmSync(folder, { recursive: true, force: true });
    }
});
