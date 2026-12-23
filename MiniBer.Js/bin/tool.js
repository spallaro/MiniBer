/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { mkdirSync, readFileSync, readdirSync, statSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { Asn1SchemaError, generateTypeScript } from "../dist/index.js";

const usage = `Usage: miniber generate <modules>... --out <folder> [--package <name>] [--import-extension <extension>]

Writes TypeScript for the types of ASN.1 modules: a file for each module, and asn1Schema.ts.

  <modules>            Files of ASN.1 modules, or folders: a folder stands for its .asn and .asn1 files.
                       Modules that import from each other are given together.
  --out                The folder to write the files in; it is created if it doesn't exist.
  --package            The name the library is imported with. Default: miniber.
  --import-extension   The extension the files import each other with. Default: .js; "" for a bundler.
`;

/** What is wrong with the command, to say and end with. */
class Refusal extends Error {
}

/**
 * The command of the package.
 * @param {string[]} args The arguments, after the name of the command.
 * @param {(text: string) => void} out Writes what the command says.
 * @param {(text: string) => void} err Writes errors and warnings.
 * @returns {number} The exit code.
 */
export function run(args, out, err) {
    try {
        generate(args, out, err);
        return 0;
    } catch (ex) {
        if (!(ex instanceof Refusal)) throw ex;
        err(ex.message + "\n");
        return 1;
    }
}

function generate(args, out, err) {
    if (args.length === 0 || args.includes("--help") || args.includes("-h")) {
        out(usage);
        return;
    }
    if (args[0] !== "generate") {
        throw new Refusal(`Unknown command: ${args[0]}.\n\n${usage}`);
    }
    const sources = [];
    const options = {};
    let folder = null;
    for (let i = 1; i < args.length; i++) {
        const arg = args[i];
        if (arg === "--out" || arg === "--package" || arg === "--import-extension") {
            if (i + 1 >= args.length) throw new Refusal(`${arg} needs a value.`);
            const value = args[++i];
            if (arg === "--out") folder = value;
            else if (arg === "--package") options.package = value;
            else options.importExtension = value;
        } else if (arg.startsWith("--")) {
            throw new Refusal(`Unknown option: ${arg}.\n\n${usage}`);
        } else {
            sources.push(arg);
        }
    }
    if (sources.length === 0) throw new Refusal("No modules given.");
    if (folder === null) throw new Refusal("--out is needed: the folder to write the files in.");

    const files = [];
    for (const source of sources) {
        let isFolder;
        try {
            isFolder = statSync(source).isDirectory();
        } catch {
            throw new Refusal(`${source}: not found.`);
        }
        if (isFolder) {
            const names = readdirSync(source).filter(name => /\.asn1?$/i.test(name)).sort();
            if (names.length === 0) throw new Refusal(`${source}: no .asn or .asn1 files.`);
            for (const name of names) files.push(join(source, name));
        } else {
            files.push(source);
        }
    }

    const texts = files.map(file => {
        try {
            return readFileSync(file, "utf8");
        } catch (ex) {
            if (!(ex instanceof Error) || typeof ex.code !== "string") throw ex;
            throw new Refusal(`${file}: it can't be read (${ex.code}).`);
        }
    });
    let code;
    try {
        code = generateTypeScript(texts, options);
    } catch (ex) {
        if (!(ex instanceof Asn1SchemaError)) throw ex;
        throw new Refusal(`error: ${ex.message}`);
    }
    for (const warning of code.warnings) {
        err(`warning: ${warning}\n`);
    }
    let isFile = false;
    try {
        isFile = !statSync(folder).isDirectory();
    } catch {
        // Not there: it is created.
    }
    if (isFile) throw new Refusal(`--out ${folder}: it is a file, not a folder.`);
    try {
        mkdirSync(folder, { recursive: true });
        for (const file of code.files) {
            writeFileSync(join(folder, file.name), file.text);
        }
    } catch (ex) {
        // What the file system refuses: a part of the path that is a file, no permission, no room.
        if (!(ex instanceof Error) || typeof ex.code !== "string") throw ex;
        throw new Refusal(`--out ${folder}: the files can't be written (${ex.code}).`);
    }
    out(`${code.files.length} files written in ${folder}.\n`);
}
