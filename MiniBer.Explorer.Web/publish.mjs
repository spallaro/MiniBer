/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// Writes the page and the library in a folder that can be put on a web server as it is:
//     node MiniBer.Explorer.Web/publish.mjs <folder>
// The library is the compiled one of MiniBer.Js (npm run build there, first).

import { createHash } from "node:crypto";
import { cpSync, existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const here = fileURLToPath(new URL(".", import.meta.url));
const library = fileURLToPath(new URL("../MiniBer.Js/dist", import.meta.url));
const inRepository = '"miniber": "../MiniBer.Js/dist/index.js"';
const importMap = /<script type="importmap">(.*?)<\/script>/s;
const importMapHash = /'sha256-[A-Za-z0-9+\/]+=*'/;

/**
 * The hash the Content-Security-Policy of a page must have for its import map, the only script
 * written in the page: with another, the browser doesn't read the map, and the page doesn't work.
 * @param {string} page The text of index.html.
 * @returns {string} 'sha256-...', with the quotes.
 */
export function hashOfImportMap(page) {
    const found = importMap.exec(page);
    if (found === null) {
        throw new Error("index.html has no import map.");
    }
    return `'sha256-${createHash("sha256").update(found[1], "utf8").digest("base64")}'`;
}

/**
 * @param {string} folder The folder to write in; it is created if it doesn't exist.
 * @returns {string[]} The files of the page, without those of the library.
 */
export function publish(folder) {
    if (!existsSync(join(library, "index.js"))) {
        throw new Error(`The library is not compiled: ${library} has no index.js. Run "npm run build" in MiniBer.Js.`);
    }
    const page = readFileSync(join(here, "index.html"), "utf8");
    if (!page.includes(inRepository)) {
        throw new Error("index.html doesn't say where the library is in the way this script expects.");
    }
    if (!page.includes(hashOfImportMap(page))) {
        throw new Error("The Content-Security-Policy of index.html doesn't have the hash of its import map.");
    }
    // The import map changes, and its hash in the policy with it.
    const published = page.replace(inRepository, '"miniber": "./lib/index.js"');
    mkdirSync(folder, { recursive: true });
    writeFileSync(join(folder, "index.html"), published.replace(importMapHash, hashOfImportMap(published)));
    const files = ["explorer.css", "app.js", "document.js"];
    for (const file of files) {
        cpSync(join(here, file), join(folder, file));
    }
    // The library as the browser needs it: the JavaScript, without the type declarations.
    cpSync(library, join(folder, "lib"), { recursive: true, filter: source => !source.endsWith(".d.ts") });
    return ["index.html", ...files];
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
    const folder = process.argv[2];
    if (folder === undefined) {
        console.error("Usage: node publish.mjs <folder>");
        process.exitCode = 1;
    } else {
        try {
            const files = publish(folder);
            console.log(`${files.length} files and the library written in ${folder}.`);
        } catch (ex) {
            console.error(ex.message);
            process.exitCode = 1;
        }
    }
}
