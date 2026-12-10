// The text encoding API, as much of it as the library uses: Node.js and browsers both have it, but
// it is in neither's part of the standard library of TypeScript that the library is compiled with.

declare class TextDecoder {
    constructor(label?: string, options?: { fatal?: boolean; ignoreBOM?: boolean });
    decode(input?: Uint8Array): string;
}

declare class TextEncoder {
    encode(input?: string): Uint8Array;
}
