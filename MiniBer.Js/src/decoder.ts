/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
import { DEFAULT_MAX_DEPTH, INT32_MAX } from "./internal.js";
import { Nodes } from "./node.js";
import { readNodes } from "./tlvReader.js";
import { DecodeOptions } from "./types.js";

/** Maximum nesting level of constructed nodes, when none is given. */
export const defaultMaxDepth = DEFAULT_MAX_DEPTH;

/** The value of maxNodes that sets no limit. */
export const noNodeLimit = INT32_MAX;

/** How to decode: every setting has a default. */
export interface DecodeSettings {
    /** Flags of DecodeOptions, combined with `|`. None by default. */
    options?: DecodeOptions;
    /** Maximum nesting level of constructed nodes: deeper data throws Asn1ParseError. 64 by default. */
    maxDepth?: number;
    /** Maximum number of nodes, inner ones counted: more throw Asn1ParseError. No limit by default. */
    maxNodes?: number;
}

/**
 * Decodes binary data (BER, DER, CER, or any TLV made the same way) to nodes.
 * @param data The data: one or more values, one after another. Null or empty gives no nodes.
 * @param settings Flags of DecodeOptions, or the settings in full.
 * @throws Asn1ParseError if the data is not valid, or breaks the rules the options require.
 */
export function decode(data: Uint8Array | null | undefined, settings: DecodeOptions | DecodeSettings = DecodeOptions.None): Nodes {
    const all: DecodeSettings = typeof settings === "number" ? { options: settings } : settings ?? {};
    return readNodes(data, 0, data?.length ?? 0, 0,
        all.options ?? DecodeOptions.None, all.maxDepth ?? DEFAULT_MAX_DEPTH, all.maxNodes ?? INT32_MAX);
}
