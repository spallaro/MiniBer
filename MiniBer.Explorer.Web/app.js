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
// More rows than these are not all put in the page: those in view are, and those near them, a
// piece at a time as the rows are scrolled.
const mostRowsAtOnce = 2000;
const rowsInPiece = 100;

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

// The rows of the structure: those of the values that are open, in order, each with its level.
// When they are many, the page has the rows of some pieces alone, between two rows that take the
// place of the others.
const tree = {
    rows: [],            // { item, depth }
    index: new Map(),    // where each item is among the rows
    inPieces: false,
    pieces: new Map(),   // the pieces in the page: the number of each, and its rows
    heights: [],         // the height of each piece that has been in the page
    rowHeight: 24,       // of a row that has not been in the page yet: the mean of those that have
    measured: [0, 0],    // the rows that gave the mean, and their height
    before: null,        // the rows that take the place of the pieces before and after
    after: null,
    waiting: false,
};

function rowOf({ item, depth }) {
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
    return row;
}

/** The row of the page for a row of the structure; null if it is not in the page now. */
function rowAt(at) {
    return tree.inPieces
        ? tree.pieces.get(Math.floor(at / rowsInPiece))?.[at % rowsInPiece] ?? null
        : $("tree").tBodies[0].rows[at] ?? null;
}

/** Where a row of the page is, from the top of what is seen of the structure. */
function placeOf(row) {
    return row.getBoundingClientRect().top - $("structure").getBoundingClientRect().top;
}

/** A row that is seen, and where: the selected one, or the first. Null if there is none. */
function rowInView() {
    const pane = $("structure");
    if (pane.clientHeight === 0) return null;
    const from = pane.getBoundingClientRect().top;
    let found = null;
    for (const row of $("tree").tBodies[0].rows) {
        if (row.item === undefined) continue;
        const box = row.getBoundingClientRect();
        if (box.bottom <= from || box.top >= from + pane.clientHeight) continue;
        if (found === null || row.item === state.selected) found = { item: row.item, place: box.top - from };
        if (row.item === state.selected) break;
    }
    return found;
}

function showTree() {
    const body = $("tree").tBodies[0];
    // A row that is seen stays where it is, whatever opens or closes around it.
    const kept = rowInView();
    tree.rows = [];
    const add = (items, depth) => {
        for (const item of items) {
            tree.rows.push({ item, depth });
            if (state.open.has(item)) add(item.children, depth + 1);
        }
    };
    add(state.result.roots, 0);
    tree.index = new Map(tree.rows.map((row, at) => [row.item, at]));
    tree.inPieces = tree.rows.length > mostRowsAtOnce;
    tree.pieces = new Map();
    tree.heights = [];
    const empty = explorer.data.length === 0;
    $("tree").hidden = empty;
    $("empty").hidden = !empty;

    const at = kept === null ? undefined : tree.index.get(kept.item);
    if (!tree.inPieces) {
        // Not as arguments: the rows can be more than those a function takes.
        const fragment = document.createDocumentFragment();
        for (const row of tree.rows) fragment.append(rowOf(row));
        body.replaceChildren(fragment);
        if (at !== undefined) $("structure").scrollTop += placeOf(rowAt(at)) - kept.place;
        return;
    }
    const rest = () => {
        const row = element("tr", "rest");
        row.append(element("td"));
        row.firstChild.colSpan = 5;
        return row;
    };
    tree.before = rest();
    tree.after = rest();
    body.replaceChildren(tree.before, tree.after);
    if (at !== undefined) showPiecesAt(at, kept.place);
    else showPieces();
}

/** Where each piece starts, from the first row, and where the last one ends. */
function pieceStarts() {
    const starts = [0];
    for (let piece = 0, rows = tree.rows.length; rows > 0; piece++, rows -= rowsInPiece) {
        starts.push(starts[piece] + (tree.heights[piece] ?? Math.min(rows, rowsInPiece) * tree.rowHeight));
    }
    return starts;
}

/** Puts in the page the pieces that are seen and those next to them, and takes away the others. */
function showPieces(again = 0) {
    const pane = $("structure");
    // Nothing can be measured while another tab is open.
    if (!tree.inPieces || pane.clientHeight === 0) return;
    const body = $("tree").tBodies[0];
    const atEnd = pane.scrollTop > 0 && pane.scrollTop + pane.clientHeight >= pane.scrollHeight - 1;
    let starts = pieceStarts();
    const count = starts.length - 1;
    // What is seen, counted from the first row, and as much again before and after.
    const top = pane.scrollTop - (placeOf(tree.before) + pane.scrollTop);
    let first = 0;
    while (first + 1 < count && starts[first + 1] <= top - pane.clientHeight) first++;
    let last = first;
    while (last + 1 < count && starts[last + 1] < top + 2 * pane.clientHeight) last++;

    // A piece that stays keeps its place, whatever the height of the pieces that come in before it.
    let kept = null;
    for (const [piece, rows] of tree.pieces) {
        if (piece < first || piece > last) {
            for (const row of rows) row.remove();
            tree.pieces.delete(piece);
        } else if (kept === null) {
            kept = { row: rows[0], place: placeOf(rows[0]) };
        }
    }
    let next = tree.after;
    for (let piece = last; piece >= first; piece--) {
        let rows = tree.pieces.get(piece);
        if (rows === undefined) {
            rows = tree.rows.slice(piece * rowsInPiece, (piece + 1) * rowsInPiece).map(rowOf);
            const fragment = document.createDocumentFragment();
            for (const row of rows) fragment.append(row);
            body.insertBefore(fragment, next);
            tree.pieces.set(piece, rows);
        }
        next = rows[0];
    }
    // The heights the pieces have, now that they are in the page.
    for (let piece = first; piece <= last; piece++) {
        const rows = tree.pieces.get(piece);
        const height = rows.at(-1).nextElementSibling.getBoundingClientRect().top - rows[0].getBoundingClientRect().top;
        if (tree.heights[piece] === undefined) {
            tree.measured = [tree.measured[0] + rows.length, tree.measured[1] + height];
        }
        tree.heights[piece] = height;
    }
    // The mean changes where the pieces not yet seen are thought to be: not when the rows were put
    // where the pane has been scrolled to by that, with no row that stays to tell where they were.
    if (tree.measured[1] > 0 && (kept !== null || first === 0)) tree.rowHeight = tree.measured[1] / tree.measured[0];
    starts = pieceStarts();
    tree.before.firstChild.style.height = `${starts[first]}px`;
    tree.after.firstChild.style.height = `${starts[count] - starts[last + 1]}px`;
    if (kept !== null) {
        const moved = placeOf(kept.row) - kept.place;
        if (Math.abs(moved) >= 0.5) pane.scrollTop += moved;
    }
    // The end is the end: the heights of the rows before the last ones are known only in part.
    if (atEnd && again < 3 && pane.scrollTop + pane.clientHeight < pane.scrollHeight - 1) {
        pane.scrollTop = pane.scrollHeight;
        showPieces(again + 1);
    }
}

/** Shows the pieces around a row, with the row at a place from the top of what is seen. */
function showPiecesAt(at, place) {
    const pane = $("structure");
    if (pane.clientHeight === 0) return;
    const starts = pieceStarts();
    const piece = Math.floor(at / rowsInPiece);
    // Where the row is thought to be, then where it is.
    tree.before.firstChild.style.height = "0";
    tree.after.firstChild.style.height = `${starts.at(-1)}px`;
    for (const rows of tree.pieces.values()) {
        for (const row of rows) row.remove();
    }
    tree.pieces = new Map();
    const head = placeOf(tree.before) + pane.scrollTop;
    pane.scrollTop = head + starts[piece] + (at % rowsInPiece) * tree.rowHeight - place;
    showPieces();
    const row = rowAt(at);
    if (row !== null) {
        pane.scrollTop += placeOf(row) - place;
        showPieces();
    }
}

/** Scrolls the least that brings a row of the structure in view. */
function reveal(item) {
    const at = tree.index.get(item);
    if (at === undefined) return;
    if (rowAt(at) === null && tree.inPieces) {
        // Not in the page: brought to the top if it is before the rows that are, to the bottom if after.
        const pane = $("structure");
        const before = at < Math.min(...tree.pieces.keys()) * rowsInPiece;
        showPiecesAt(at, before ? placeOf(tree.before) + pane.scrollTop : pane.clientHeight - 2 * tree.rowHeight);
    }
    rowAt(at)?.scrollIntoView({ block: "nearest" });
}

$("structure").addEventListener("scroll", () => {
    if (!tree.inPieces || tree.waiting) return;
    tree.waiting = true;
    requestAnimationFrame(() => {
        tree.waiting = false;
        showPieces();
    });
}, { passive: true });
window.addEventListener("resize", () => showPieces());

function select(item, inView) {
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
            if (row.item !== undefined) row.setAttribute("aria-selected", String(row.item === item));
        }
    }
    showSelection();
    showStatus();
    if (inView) reveal(item);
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
    // The rows that were not put in the page while the structure was not shown.
    showPieces();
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
    if (row === null || row.item === undefined) return;
    if (event.target.classList.contains("toggle") && row.item.children.length > 0) {
        toggle(row.item);
    }
    select(row.item, false);
});
$("tree").addEventListener("dblclick", event => {
    const row = event.target.closest("tbody tr");
    if (row !== null && row.item !== undefined && row.item.children.length > 0 && !event.target.classList.contains("toggle")) toggle(row.item);
});
$("tree").addEventListener("keydown", event => {
    const rows = tree.rows.map(row => row.item);
    const at = tree.index.get(state.selected) ?? -1;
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
