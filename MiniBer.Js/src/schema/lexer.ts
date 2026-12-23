/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { Asn1SchemaError } from "./errors.js";

// Splits ASN.1 text into tokens (X.680 12), skipping comments and white space.

export enum Asn1TokenKind {
    /** Type reference, value reference, keyword ("SEQUENCE", "id-pkix", "UTF8String"). */
    Identifier,
    /** Non-negative integer. */
    Number,
    /** Character string: "...". */
    CString,
    /** Binary string: '0101'B (the text has the digits only). */
    BString,
    /** Hexadecimal string: '0AFF'H (the text has the digits only). */
    HString,
    /** Symbols: ::= ... .. [[ ]] and single characters. */
    Symbol,
    EndOfText,
}

// Characters are taken one UTF-16 unit at a time, as the .NET library takes them.
const LETTER = /^\p{L}$/u;
const UPPER = /^\p{Lu}$/u;
const LOWER = /^\p{Ll}$/u;
const DIGIT = /^\p{Nd}$/u;

/** @internal */
export function isLetter(ch: string | undefined): boolean {
    return ch !== undefined && LETTER.test(ch);
}

/** @internal */
export function isUpper(ch: string | undefined): boolean {
    return ch !== undefined && UPPER.test(ch);
}

/** @internal */
export function isLower(ch: string | undefined): boolean {
    return ch !== undefined && LOWER.test(ch);
}

/** @internal */
// The digits of ASN.1 are 0 to 9 (X.680 12.8): not the digits of other scripts.
export function isDigit(ch: string | undefined): boolean {
    return ch !== undefined && ch >= "0" && ch <= "9";
}

/** A letter or a digit of any script. @internal */
export function isLetterOrDigit(ch: string | undefined): boolean {
    return isLetter(ch) || ch !== undefined && DIGIT.test(ch);
}

/** The digits a number can have in a module. @internal */
export const maxNumberDigits = 4096;

/** What .NET takes for white space. @internal */
export function isWhiteSpace(ch: string | undefined): boolean {
    if (ch === undefined) return false;
    const c = ch.charCodeAt(0);
    return (c >= 0x09 && c <= 0x0d) || c === 0x20 || c === 0x85 || c === 0xa0 || c === 0x1680 ||
        (c >= 0x2000 && c <= 0x200a) || c === 0x2028 || c === 0x2029 || c === 0x202f || c === 0x205f || c === 0x3000;
}

function isHexDigit(ch: string): boolean {
    const c = ch.charCodeAt(0);
    return (c >= 0x30 && c <= 0x39) || (c >= 0x41 && c <= 0x46) || (c >= 0x61 && c <= 0x66);
}

export class Asn1Token {
    constructor(
        readonly kind: Asn1TokenKind,
        readonly text: string,
        readonly line: number,
        readonly column: number,
        /** True if no other token precedes it on its line. */
        readonly firstOnLine: boolean) {
    }

    is(symbolOrWord: string): boolean {
        return (this.kind === Asn1TokenKind.Symbol || this.kind === Asn1TokenKind.Identifier) && this.text === symbolOrWord;
    }

    /** Type references start with an upper-case letter (X.680 12.2). */
    get isTypeReference(): boolean {
        return this.kind === Asn1TokenKind.Identifier && isUpper(this.text[0]);
    }

    /** Identifiers and value references start with a lower-case letter (X.680 12.3, 12.4). */
    get isValueReference(): boolean {
        return this.kind === Asn1TokenKind.Identifier && isLower(this.text[0]);
    }

    toString(): string {
        switch (this.kind) {
            case Asn1TokenKind.EndOfText: return "end of text";
            case Asn1TokenKind.BString: return `'${this.text}'B`;
            case Asn1TokenKind.HString: return `'${this.text}'H`;
            default: return `"${this.text}"`;
        }
    }
}

const MULTI_CHAR_SYMBOLS = ["::=", "...", "..", "[[", "]]"];

export function tokenize(text: string): Asn1Token[] {
    const tokens: Asn1Token[] = [];
    let pos = 0, line = 1, lineStart = 0, lastTokenLine = 0;
    const newLine = (at: number) => {
        line++;
        lineStart = at + 1;
    };
    const error = (message: string, errorLine: number, errorColumn: number) =>
        new Asn1SchemaError(message, null, errorLine, errorColumn);
    while (pos < text.length) {
        const c = text[pos]!;
        // White space.
        if (c === "\n") {
            newLine(pos);
            pos++;
            continue;
        }
        if (isWhiteSpace(c)) {
            pos++;
            continue;
        }
        // Comments: "--" up to the next "--" or the end of the line (12.6.3), "/* */" nested (12.6.4).
        if (c === "-" && text[pos + 1] === "-") {
            pos += 2;
            while (pos < text.length && text[pos] !== "\n") {
                if (text[pos] === "-" && text[pos + 1] === "-") {
                    pos += 2;
                    break;
                }
                pos++;
            }
            continue;
        }
        if (c === "/" && text[pos + 1] === "*") {
            let depth = 0;
            const startLine = line, startColumn = pos - lineStart + 1;
            do {
                if (pos + 1 >= text.length) {
                    throw error("Comment not closed.", startLine, startColumn);
                }
                if (text[pos] === "/" && text[pos + 1] === "*") { depth++; pos += 2; }
                else if (text[pos] === "*" && text[pos + 1] === "/") { depth--; pos += 2; }
                else {
                    if (text[pos] === "\n") newLine(pos);
                    pos++;
                }
            } while (depth > 0);
            continue;
        }
        const tokenLine = line, tokenColumn = pos - lineStart + 1;
        const first = tokenLine !== lastTokenLine;
        lastTokenLine = tokenLine;
        const add = (kind: Asn1TokenKind, value: string) => {
            tokens.push(new Asn1Token(kind, value, tokenLine, tokenColumn, first));
        };
        // Identifiers and references: letter, then letters, digits and single hyphens, not ending with a hyphen.
        if (isLetter(c)) {
            const start = pos++;
            while (pos < text.length) {
                const d = text[pos];
                if (isLetter(d) || isDigit(d)) {
                    pos++;
                } else if (d === "-" && pos + 1 < text.length && text[pos + 1] !== "-" &&
                    (isLetter(text[pos + 1]) || isDigit(text[pos + 1]))) {
                    pos++;
                } else {
                    break;
                }
            }
            add(Asn1TokenKind.Identifier, text.substring(start, pos));
            continue;
        }
        if (isDigit(c)) {
            const start = pos;
            while (pos < text.length && isDigit(text[pos])) pos++;
            if (pos - start > maxNumberDigits) {
                // Reading a number takes a time that grows with the square of its digits.
                throw error(`A number of more than ${maxNumberDigits} digits is not supported.`, tokenLine, tokenColumn);
            }
            add(Asn1TokenKind.Number, text.substring(start, pos));
            continue;
        }
        // "...", with "" for a quote; may span lines (12.14).
        if (c === '"') {
            pos++;
            let value = "";
            for (;;) {
                if (pos >= text.length) {
                    throw error("String not closed.", tokenLine, tokenColumn);
                }
                if (text[pos] === '"') {
                    if (text[pos + 1] === '"') {
                        value += '"';
                        pos += 2;
                        continue;
                    }
                    pos++;
                    break;
                }
                if (text[pos] === "\n") newLine(pos);
                value += text[pos++];
            }
            add(Asn1TokenKind.CString, value);
            continue;
        }
        // 'bits'B and 'hex'H (12.10, 12.12), white space allowed inside.
        if (c === "'") {
            pos++;
            let digits = "";
            while (pos < text.length && text[pos] !== "'") {
                if (text[pos] === "\n") newLine(pos);
                if (!isWhiteSpace(text[pos])) digits += text[pos];
                pos++;
            }
            if (pos + 1 >= text.length) {
                throw error("Binary or hexadecimal string not closed.", tokenLine, tokenColumn);
            }
            pos++;
            const suffix = text[pos++];
            if (suffix === "B" && [...digits].every(d => d === "0" || d === "1")) {
                add(Asn1TokenKind.BString, digits);
            } else if (suffix === "H" && digits.split("").every(isHexDigit)) {
                add(Asn1TokenKind.HString, digits.toUpperCase());
            } else {
                throw error("Invalid binary or hexadecimal string.", tokenLine, tokenColumn);
            }
            continue;
        }
        let symbol: string | null = null;
        for (const s of MULTI_CHAR_SYMBOLS) {
            if (text.startsWith(s, pos)) {
                symbol = s;
                break;
            }
        }
        if (symbol === null) {
            if (!"{}()[],;.|^<>@!:-*&=/".includes(c)) {
                throw error(`Unexpected character '${c}'.`, tokenLine, tokenColumn);
            }
            symbol = c;
        }
        pos += symbol.length;
        add(Asn1TokenKind.Symbol, symbol);
    }
    tokens.push(new Asn1Token(Asn1TokenKind.EndOfText, "", line, pos - lineStart + 1, true));
    return tokens;
}
