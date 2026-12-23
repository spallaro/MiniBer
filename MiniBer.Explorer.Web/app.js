/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

// The page: what the document reads is put on it, and what is done on it changes the document.

import * as miniber from "miniber";
import { ExplorerDocument, all, canReadContents, findAt, fromFile, pathTo, sample, tryFromText } from "./document.js";

// More bytes than these are read, but not all written in the page.
const shownBytes = 16 * 1024;
// A structure with more rows than these opens with its first levels alone.
const openRows = 300;

const $ = id => document.getElementById(id);
const explorer = new ExplorerDocument(miniber);
const rules = { ber: miniber.EncodingRules.Ber, der: miniber.EncodingRules.Der, cer: miniber.EncodingRules.Cer };

const state = {
    dataName: "",
    dataFile: null,      // the name of the file of the data, if it is from a file
    typeName: "",        // "" for the nodes alone
    tab: "structure",
    result: { checks: [], roots: [], json: null, xml: null },
    selected: null,
    open: new Set(),     // the rows that show the rows inside them
    marked: [],          // the bytes marked now
};

// ---------------------------------------------------------------
// Reading.
// ---------------------------------------------------------------

/** After the data or the modules have changed: the type the data is a value of, and the value. */
function opened() {
    state.typeName = explorer.matchingType() ?? "";
    read(true);
}

/** Decodes the data again and shows it. */
function read(newData) {
    state.result = explorer.decode(state.typeName === "" ? null : state.typeName, rules[$("rules").value]);
    const rows = [...all(state.result.roots)];
    state.open = new Set(rows.length <= openRows ? rows : state.result.roots.flatMap(root => [root, ...root.children]));
    state.selected = state.result.roots[0] ?? null;
    showTypes();
    if (newData) showBytes();
    showTree();
    showSelection();
    showChecks();
    showText();
    showStatus();
}

function setData(bytes, format, name) {
    explorer.setData(bytes, format);
    state.dataName = name;
    state.dataFile = null;
    opened();
}

async function openFiles(files, kind) {
    let changed = false;
    for (const file of files) {
        const isModule = kind === "modules" || (kind === "any" && /\.(asn1?|asn\.txt)$/i.test(file.name));
        if (isModule) {
            explorer.addModule(file.name, await file.text());
            changed = true;
        } else {
            const read = fromFile(new Uint8Array(await file.arrayBuffer()));
            explorer.setData(read.bytes, read.format);
            state.dataName = file.name;
            state.dataFile = file.name;
            changed = true;
        }
    }
    if (changed) opened();
}

/** A file that can't be read: said where the checks are summed up. */
function failed(error) {
    $("status-checks").textContent = `The file can't be read: ${error.message}`;
    $("status-checks").className = "some-failed";
}

function openSample() {
    explorer.clearModules();
    explorer.addModule(sample.moduleName, sample.module);
    const read = tryFromText(sample.hex);
    setData(read.bytes, "sample", "Sample");
}

// ---------------------------------------------------------------
// Showing.
// ---------------------------------------------------------------

function element(tag, className, text) {
    const made = document.createElement(tag);
    if (className) made.className = className;
    if (text !== undefined) made.textContent = text;
    return made;
}

function showTypes() {
    const select = $("type");
    const names = explorer.typeNames;
    select.replaceChildren(new Option(names.length === 0 ? "(no modules: the nodes)" : "(the nodes alone)", ""),
        ...names.map(name => new Option(name, name)));
    select.value = names.includes(state.typeName) ? state.typeName : "";
    select.disabled = names.length === 0;
    const modules = explorer.moduleNames;
    $("modules").textContent = modules.length === 0 ? "" : `Modules: ${modules.join(", ")}`;
    $("clear-modules").hidden = modules.length === 0;
}

function showTree() {
    const body = $("tree").tBodies[0];
    const rows = [];
    const add = (items, depth) => {
        for (const item of items) {
            const row = element("tr");
            row.item = item;
            row.setAttribute("aria-selected", String(item === state.selected));
            const name = element("td");
            name.style.paddingLeft = `${10 + depth * 18}px`;
            const toggle = element("span", "toggle", item.children.length === 0 ? "" : state.open.has(item) ? "▾" : "▸");
            name.append(toggle, element("span", "name", item.name));
            row.append(name,
                element("td", "", item.typeText),
                element("td", "number", item.offset < 0 ? "" : String(item.offset)),
                element("td", "number", item.offset < 0 ? "" : String(item.length)),
                element("td", "", item.valueText));
            rows.push(row);
            if (state.open.has(item)) add(item.children, depth + 1);
        }
    };
    add(state.result.roots, 0);
    // Not as arguments: the rows can be more than those a function takes.
    const fragment = document.createDocumentFragment();
    for (const row of rows) fragment.append(row);
    body.replaceChildren(fragment);
    const empty = explorer.data.length === 0;
    $("tree").hidden = empty;
    $("empty").hidden = !empty;
}

function select(item, reveal) {
    if (item === null) return;
    state.selected = item;
    let opened = false;
    for (const outer of pathTo(state.result.roots, item)) {
        opened = opened || !state.open.has(outer);
        state.open.add(outer);
    }
    if (opened) {
        showTree();
    } else {
        for (const row of $("tree").tBodies[0].rows) {
            row.setAttribute("aria-selected", String(row.item === item));
        }
    }
    showSelection();
    showStatus();
    if (reveal) {
        [...$("tree").tBodies[0].rows].find(row => row.item === item)?.scrollIntoView({ block: "nearest" });
    }
}

function showSelection() {
    const item = state.selected;
    $("details").replaceChildren(...(item === null ? [] : item.details.flatMap(
        ([name, value]) => [element("dt", "", name), element("dd", "", value)])));
    $("contents-box").hidden = item === null || !(item.contentsRead || canReadContents(item));
    $("contents").textContent = item?.contentsRead ? "Show contents as bytes" : "Read contents as nodes";
    $("contents-note").hidden = true;

    for (const byte of state.marked) byte.className = "";
    state.marked = [];
    if (item === null || item.offset < 0) return;
    const hexes = $("hex").querySelectorAll(".hexes b");
    const texts = $("hex").querySelectorAll(".texts b");
    const end = Math.min(item.offset + item.headerLength + item.length, hexes.length);
    for (let i = item.offset; i < end; i++) {
        const className = i < item.offset + item.headerLength ? "head" : "body";
        hexes[i].className = className;
        texts[i].className = className;
        state.marked.push(hexes[i], texts[i]);
    }
    hexes[item.offset]?.scrollIntoView({ block: "nearest" });
}

function showBytes() {
    const data = explorer.data;
    const shown = Math.min(data.length, shownBytes);
    const rows = [];
    for (let start = 0; start < shown; start += 16) {
        const hexes = element("span", "hexes");
        const texts = element("span", "texts");
        for (let i = start; i < Math.min(start + 16, shown); i++) {
            const b = data[i];
            hexes.append(element("b", "", b.toString(16).toUpperCase().padStart(2, "0")));
            texts.append(element("b", "", b >= 0x20 && b <= 0x7E ? String.fromCharCode(b) : "."));
        }
        // A last row that is not full keeps the text where the others have it.
        hexes.style.minWidth = "41ch";
        const row = element("div", "row");
        row.append(element("span", "offset", start.toString(16).toUpperCase().padStart(8, "0")), hexes, texts);
        rows.push(row);
    }
    $("hex").replaceChildren(...rows);
    state.marked = [];
    $("bytes-note").textContent = shown < data.length ? `the first ${shown} of ${data.length} bytes` : "";
}

function showChecks() {
    $("checks").replaceChildren(...state.result.checks.map(check => {
        const row = element("li", check.ok ? "ok" : "failed");
        row.append(element("span", "mark", check.ok ? "OK" : "NO"), element("span", "", check.text));
        return row;
    }));
}

/** The text of the tab that is open, for the tabs that are a text. */
function tabText() {
    const without = name => explorer.data.length === 0 ? "No data."
        : `${name} needs a type: add the ASN.1 modules of the data, and choose the type it is a value of.`;
    switch (state.tab) {
        case "json": return state.result.json ?? without("JSON");
        case "xml": return state.result.json === null ? without("XML") : state.result.xml;
        case "typescript":
            return explorer.typeScript(state.typeName === "" ? null : state.typeName)
                ?? (explorer.schemaError === null ? "Add ASN.1 modules to see the TypeScript types that are generated from them."
                    : `The modules can't be read: ${explorer.schemaError}`);
        case "example":
            return example() ?? "Open data, add ASN.1 modules and choose a type to see a TypeScript program that reads the data with the generated types.";
        default: return null;
    }
}

/** The program of the Example tab; null if there is none to write. */
function example() {
    return state.typeName === "" || state.result.json === null ? null
        : explorer.example(state.typeName, state.dataFile, rules[$("rules").value]);
}

function showText() {
    const text = tabText();
    for (const tab of document.querySelectorAll("[role=tab]")) {
        tab.setAttribute("aria-selected", String(tab.dataset.tab === state.tab));
    }
    $("structure").hidden = text !== null;
    $("text").hidden = text === null;
    $("text").textContent = text ?? "";
    const hasText = text !== null && (state.tab === "typescript" ? explorer.schema !== null
        : state.tab === "example" ? example() !== null : state.result.json !== null);
    $("copy-text").hidden = !hasText;
    $("save-text").hidden = !hasText;
}

function showStatus() {
    const data = explorer.data;
    $("status-data").textContent = data.length === 0 ? "No data"
        : `${state.dataName} · ${data.length} ${data.length === 1 ? "byte" : "bytes"} · ${explorer.format}`;
    const item = state.selected;
    $("status-selection").textContent = item === null || item.offset < 0 ? ""
        : `Offset ${item.offset} (0x${item.offset.toString(16).toUpperCase()}) · header ${item.headerLength} · contents ${item.length}`;
    const failed = state.result.checks.filter(check => !check.ok).length;
    const checks = $("status-checks");
    checks.textContent = state.result.checks.length === 0 ? ""
        : failed === 0 ? "All checks passed" : failed === 1 ? "1 check failed" : `${failed} checks failed`;
    checks.className = failed === 0 ? "all-ok" : "some-failed";
}

// ---------------------------------------------------------------
// What is done on the page.
// ---------------------------------------------------------------

$("open-data").addEventListener("click", () => $("data-file").click());
$("open-modules").addEventListener("click", () => $("module-files").click());
$("data-file").addEventListener("change", async event => {
    await openFiles(event.target.files, "data");
    event.target.value = "";
});
$("module-files").addEventListener("change", async event => {
    await openFiles(event.target.files, "modules");
    event.target.value = "";
});
$("clear-modules").addEventListener("click", () => {
    explorer.clearModules();
    opened();
});
$("open-sample").addEventListener("click", openSample);
$("empty-sample").addEventListener("click", openSample);

$("type").addEventListener("change", event => {
    state.typeName = event.target.value;
    read(false);
});
$("rules").addEventListener("change", () => read(false));

for (const tab of document.querySelectorAll("[role=tab]")) {
    tab.addEventListener("click", () => {
        state.tab = tab.dataset.tab;
        showText();
    });
}
$("copy-text").addEventListener("click", async () => {
    await navigator.clipboard.writeText(tabText());
    $("copy-text").textContent = "Copied";
    setTimeout(() => { $("copy-text").textContent = "Copy"; }, 1200);
});
$("save-text").addEventListener("click", () => {
    const kinds = { json: ["value.json", "application/json"], xml: ["value.xml", "application/xml"], typescript: ["types.ts", "text/plain"], example: ["example.ts", "text/plain"] };
    const [name, type] = kinds[state.tab];
    const link = element("a");
    link.href = URL.createObjectURL(new Blob([tabText()], { type }));
    link.download = name;
    link.click();
    URL.revokeObjectURL(link.href);
});

// The structure: a click selects, a click on the mark opens and closes; and the keys of a tree.
$("tree").addEventListener("click", event => {
    const row = event.target.closest("tbody tr");
    if (row === null) return;
    if (event.target.classList.contains("toggle") && row.item.children.length > 0) {
        toggle(row.item);
    }
    select(row.item, false);
});
$("tree").addEventListener("dblclick", event => {
    const row = event.target.closest("tbody tr");
    if (row !== null && row.item.children.length > 0 && !event.target.classList.contains("toggle")) toggle(row.item);
});
$("tree").addEventListener("keydown", event => {
    const rows = [...$("tree").tBodies[0].rows].map(row => row.item);
    const at = rows.indexOf(state.selected);
    const item = state.selected;
    if (item === null) return;
    switch (event.key) {
        case "ArrowDown": select(rows[Math.min(at + 1, rows.length - 1)], true); break;
        case "ArrowUp": select(rows[Math.max(at - 1, 0)], true); break;
        case "Home": select(rows[0], true); break;
        case "End": select(rows[rows.length - 1], true); break;
        case "ArrowRight":
            if (item.children.length > 0 && !state.open.has(item)) toggle(item);
            else if (item.children.length > 0) select(item.children[0], true);
            break;
        case "ArrowLeft":
            if (state.open.has(item) && item.children.length > 0) toggle(item);
            else select(pathTo(state.result.roots, item).at(-1) ?? item, true);
            break;
        default: return;
    }
    event.preventDefault();
});

function toggle(item) {
    if (state.open.has(item)) state.open.delete(item);
    else state.open.add(item);
    showTree();
}

// Where each row is: the places of the rows it is inside of, and its own. Reading the contents
// of a value as nodes gives new rows for the same values: this is how one is found again.
function places(items, prefix = "", into = new Map()) {
    items.forEach((item, index) => {
        into.set(item, prefix + index);
        places(item.children, prefix + index + ".", into);
    });
    return into;
}

// Nothing is read this way unless asked: bytes that are not an encoding can look like one.
$("contents").addEventListener("click", () => {
    const item = state.selected;
    if (item === null) return;
    if (item.contentsRead) {
        explorer.closeContents(item);
    } else if (!explorer.readContents(item)) {
        $("contents-note").hidden = false;
        return;
    }
    const before = places(state.result.roots);
    const open = new Set([...state.open].map(row => before.get(row)));
    const selected = before.get(item);

    state.result = explorer.decode(state.typeName === "" ? null : state.typeName, rules[$("rules").value]);
    state.open = new Set();
    state.selected = state.result.roots[0] ?? null;
    for (const [row, place] of places(state.result.roots)) {
        if (open.has(place)) state.open.add(row);
        if (place === selected) state.selected = row;
    }
    // The nodes that were read are shown, all of them.
    if (state.selected?.contentsRead) {
        for (const row of all([state.selected])) state.open.add(row);
    }
    showTree();
    showSelection();
    showChecks();
    showStatus();
    $("tree").focus();
});

// The bytes: a click selects the value the byte belongs to.
$("hex").addEventListener("click", event => {
    if (event.target.tagName !== "B") return;
    const row = event.target.closest(".row");
    const index = [...$("hex").children].indexOf(row) * 16 + [...event.target.parentElement.children].indexOf(event.target);
    select(findAt(state.result.roots, index), true);
});

// Pasting: in the dialog, or anywhere on the page.
$("paste-data").addEventListener("click", () => {
    $("paste-text").value = "";
    $("paste-error").hidden = true;
    $("paste-dialog").showModal();
});
$("paste-ok").addEventListener("click", event => {
    const read = tryFromText($("paste-text").value);
    if (read === null) {
        $("paste-error").hidden = false;
        event.preventDefault();
        return;
    }
    setData(read.bytes, read.format, "Pasted");
});
document.addEventListener("paste", event => {
    if (event.target instanceof HTMLTextAreaElement || event.target instanceof HTMLInputElement) return;
    if (event.clipboardData.files.length > 0) {
        event.preventDefault();
        openFiles([event.clipboardData.files[0]], "any").catch(failed);
        return;
    }
    const read = tryFromText(event.clipboardData.getData("text"));
    if (read !== null) {
        event.preventDefault();
        setData(read.bytes, read.format, "Pasted");
    }
});

// Dropping files: modules by their name, anything else is data.
document.addEventListener("dragover", event => {
    event.preventDefault();
    document.body.classList.add("dropping");
});
document.addEventListener("dragleave", () => document.body.classList.remove("dropping"));
document.addEventListener("drop", event => {
    event.preventDefault();
    document.body.classList.remove("dropping");
    openFiles(event.dataTransfer.files, "any").catch(failed);
});

read(true);
if (new URLSearchParams(location.search).has("sample")) {
    openSample();
}
