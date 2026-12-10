# MiniBer for JavaScript and TypeScript

ASN.1 parser and encoder (BER/DER/CER, and any TLV made the same way), written in TypeScript and published as JavaScript with its type declarations. It is the same library as [MiniBer for .NET](https://github.com/spallaro/MiniBer#readme), and it is tested on the same data: what one makes of some bytes, the other does too.

**In development.** This first part has the nodes: decoding, reading values, building, encoding, the strict DER and CER rules. ASN.1 modules, decoding with a schema, JSON and XML are in the .NET library and not here yet.

* No dependencies.
* ES modules only.
* Node.js 22 or later, and current browsers.

## Decoding and reading values

```ts
import { decode, Tag } from "miniber";

// SEQUENCE { INTEGER 5, UTF8String "ciao", [0] IMPLICIT BOOLEAN TRUE }
const data = Uint8Array.from([0x30, 0x0c, 0x02, 0x01, 0x05, 0x0c, 0x04, 0x63, 0x69, 0x61, 0x6f, 0x80, 0x01, 0xff]);

const nodes = decode(data);               // every value in the data, one after another
const sequence = nodes.get(0)!;

sequence.tag.toString();                  // "[UNIVERSAL 16]"
sequence.isConstructed;                   // true
sequence.offset;                          // 0: where it begins in the data
sequence.length;                          // 12: octets of its contents

const [number, text, flag] = sequence.nodes!;
number.readInteger();                     // 5n
number.readNumber();                      // 5
text.readString();                        // "ciao"
flag.readBoolean();                       // true: the readers don't look at the tag

nodes.first(Tag.utf8String, true);        // the first UTF8String, at any depth
nodes.searchPath(0, 1);                   // the second node inside the first
[...nodes.descendants()];                 // all of them, in the order of the data
```

An INTEGER is read as a `bigint`, whatever its size. `readNumber()` gives a `number` and throws if the value is not one a number holds exactly; `readInt32()` and `readInt64()` throw beyond 32 and 64 bits. Tag numbers, lengths and offsets are always numbers.

| To read | Method | Result |
|---------|--------|--------|
| BOOLEAN | `readBoolean()` | `boolean` |
| INTEGER | `readInteger()`, `readInt64()`, `readInt32()`, `readNumber()` | `bigint`, `bigint`, `number`, `number` |
| ENUMERATED | `readEnumerated()` | `number` |
| NULL | `readNull()` | nothing: it throws if there are contents |
| BIT STRING | `readBitString()` | `BitString`: `bytes`, `unusedBits`, `length`, `get(index)` |
| OCTET STRING | `readOctetString()` | `Uint8Array` |
| OBJECT IDENTIFIER, RELATIVE-OID | `readObjectIdentifier()`, `readRelativeObjectIdentifier()` | `string`, as `"1.2.840.113549"` |
| REAL | `readReal()` | `number` |
| The character strings | `readString()`, or `readString(UniversalTypes.Utf8String)` under an implicit tag | `string` |
| UTCTime, GeneralizedTime | `readUtcTime()`, `readGeneralizedTime()` | `Asn1Time` |

`Asn1Time` keeps what a `Date` would lose: the instant to the tenth of a microsecond (`unixTicks`, a `bigint`) and the offset from UTC the value was written with (`offsetMinutes`). Its `date` is the `Date`.

Strings and BIT STRINGs in the constructed form of BER are read as one value. Some types carry a whole encoding inside a primitive value, like the OCTET STRING of an X.509 extension: `node.tryParseSubNodes()` gives its nodes, or `null` if the contents are not one.

## Options, limits and errors

```ts
import { decode, DecodeOptions, Asn1ParseError } from "miniber";

decode(data, DecodeOptions.RequireDer);                    // the data must be DER: otherwise it throws
decode(data, DecodeOptions.RequireCer);                    // the same, for CER
decode(data, DecodeOptions.NoData);                        // the data has only tags and lengths
decode(data, DecodeOptions.NoCopy);                        // the nodes refer to the array given, without copying it
decode(data, { options: DecodeOptions.RequireDer, maxDepth: 16, maxNodes: 10_000 });

try {
    decode(untrusted);
} catch (error) {
    if (error instanceof Asn1ParseError) {
        error.message;                                     // "Length too large (offset 12)."
    }
}
```

Data that is not valid throws `Asn1ParseError` (`UnexpectedEndOfStreamError`, which is one too, when the data ends too soon), with the offset of the node at fault. Nothing else is thrown for what is in the data. Nesting deeper than `maxDepth` (64 unless said otherwise) is refused, and so are more nodes than `maxNodes` (no limit unless said).

## Building and encoding

```ts
import { encode, EncodingRules, Node, Tag } from "miniber";

const node = Node.sequence(
    Node.integer(5),
    Node.utf8String("ciao"),
    Node.boolean(true).implicit(Tag.context(0)),
    Node.set(Node.objectIdentifier("1.2.840.113549.1.1.11"), Node.null()).explicit(Tag.context(1)));

encode(node);                             // DER
encode(node, EncodingRules.Cer);          // CER
encode(decode(data), EncodingRules.Ber);  // BER: decoded data comes back byte for byte
```

Nodes don't change once made. To change a tree, build the new one from the old: `node.withNodes(...)` and `node.withContents(...)` give a node with the same tag and other contents. The factory methods are `Node.boolean`, `integer`, `enumerated`, `null`, `bitString`, `octetString`, `objectIdentifier`, `relativeObjectIdentifier`, `real`, `utf8String`, `printableString`, `ia5String`, `string` (any string type), `utcTime`, `generalizedTime`, `sequence`, `set`, `setOf` and `create` (any tag).

DER and CER sort the components of a SET by tag and those of a SET OF by encoding, write strings in the primitive form (CER: in segments of 1000 octets when longer) and lengths as each requires. BER keeps decoded nodes in the form they had.

## Names, compared with .NET

The library is the .NET one, with the names JavaScript expects: `Decoder.Decode` is `decode`, `Encoder.Encode` is `encode`, methods and properties begin with a lower-case letter. `Node.Class` is `tagClass`, `nodes[0]` is `nodes.get(0)`, `nodes.Count` is `nodes.length`, `TryParseSubNodes(out nodes)` returns the nodes or `null`, `byte[]` is `Uint8Array`, `BigInteger` is `bigint`, `DateTimeOffset` is `Asn1Time`, and `Asn1ParseException` is `Asn1ParseError`. Error messages are the same, word for word.

## Building and testing

```
npm install
npm test
```

`npm install` gets the TypeScript compiler, the only thing needed to build. `npm test` compiles the sources to `dist` and runs the tests, which read `../MiniBer.UnitTests/TestData/NodeVectors.txt`: about 1,300 cases, data to decode and nodes to build, each with what the .NET library makes of it. The .NET tests check that file against the .NET library, these against this one.

## License

MIT. See [LICENSE](LICENSE).
