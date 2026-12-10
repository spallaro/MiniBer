/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

function format(message: string, moduleName: string | null, line: number, column: number): string {
    return moduleName === null
        ? `${message} (line ${line}, column ${column})`
        : `${message} (module ${moduleName}, line ${line}, column ${column})`;
}

/** An error in ASN.1 module text: syntax errors, unknown references, invalid values. */
export class Asn1SchemaError extends Error {
    /** The module where the error is, if known. */
    readonly moduleName: string | null;

    /** Line of the error (1 = first line of the text). */
    readonly line: number;

    /** Column of the error (1 = first character of the line). */
    readonly column: number;

    constructor(message: string, moduleName: string | null, line: number, column: number) {
        super(format(message, moduleName, line, column));
        this.name = "Asn1SchemaError";
        this.moduleName = moduleName;
        this.line = line;
        this.column = column;
    }
}

/**
 * A warning about a module: a construct MiniBer doesn't support, an import from a module that was
 * not given. Parsing goes on: unsupported types become Asn1TypeKind.OpenType.
 */
export class Asn1Diagnostic {
    readonly message: string;
    readonly moduleName: string | null;
    readonly line: number;
    readonly column: number;

    /** @internal */
    constructor(message: string, moduleName: string | null, line: number, column: number) {
        this.message = message;
        this.moduleName = moduleName;
        this.line = line;
        this.column = column;
    }

    toString(): string {
        return format(this.message, this.moduleName, this.line, this.column);
    }
}
