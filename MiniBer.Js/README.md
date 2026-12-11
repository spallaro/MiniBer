# MiniBer for JavaScript and TypeScript

ASN.1 parser and encoder (BER/DER/CER, and any TLV made the same way), written in TypeScript and published as JavaScript with its type declarations. It is the same library as [MiniBer for .NET](https://github.com/spallaro/MiniBer#readme), and it is tested on the same data: what one makes of some bytes, the other does too.

**In development.** It has the nodes (decoding, reading values, building, encoding, the strict DER and CER rules), the ASN.1 modules (reading them, decoding and encoding by type and component name, constraints, classes and open types) and JSON and XML. The generated types are in the .NET library and not here yet.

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

## ASN.1 modules

```ts
import { Asn1Schema, DecodeOptions } from "miniber";

const schema = Asn1Schema.parse(`
    Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
        Order ::= SEQUENCE {
            number   INTEGER (1..99999),
            customer UTF8String,
            ship-to  UTF8String OPTIONAL,
            urgent   BOOLEAN DEFAULT FALSE,
            lines    SEQUENCE OF Line
        }
        Line ::= SEQUENCE { item UTF8String, quantity INTEGER { one(1), dozen(12) } }
    END`);

const data = schema.encode("Order", {
    number: 1042,
    customer: "Ada",
    shipTo: "Via Roma 1",                 // ship-to: hyphens and case don't count in the names of members
    lines: [{ item: "pen", quantity: "dozen" }],
});                                       // DER; urgent is left out, as its DEFAULT

const order = schema.decode(data, "Order", DecodeOptions.RequireDer);
order.field("number")!.integer;           // 1042n
order.field("number")!.number;            // 1042
order.get("ship-to")!.text;               // "Via Roma 1"
order.field("urgent")!.isDefault;         // true: not in the data
order.get("lines")!.items[0]!.field("quantity")!.namedValue;   // "dozen"
order.toString();                         // the value in ASN.1 notation, for debugging
```

`Asn1Schema.parse` takes the text of one or more modules, which can import from each other, and throws `Asn1SchemaError` (with `moduleName`, `line` and `column`) for one that is not valid. What it can't use is not an error: `schema.diagnostics` lists it. The schema gives what it read: `modules`, and `getType`, `getValue`, `getClass`, `getObject`, `getObjectSet` by `"Name"` or `"Module.Name"` (the `tryGet` ones return `null` instead of throwing).

`schema.decode(data, type, options)` gives an `Asn1Element`: `kind`, `value`, `fields` (SEQUENCE and SET, with the DEFAULT values of absent components), `items` (SEQUENCE OF and SET OF), `choice` and `chosen` (CHOICE), `namedValue` and `namedBits`, `unknownExtensions`, and the `node` it came from. `field(name)` gives a component and `get("a.b.c")` one further down; `boolean`, `integer`, `number`, `text`, `bytes`, `bits`, `real`, `objectIdentifier`, `time` and `timeOfDay` read the value, and throw `TypeError` when the element is of another kind. With `RequireDer` or `RequireCer` the rules that need the schema are checked too: DEFAULT values not encoded, SET in tag order, the contents of implicitly tagged values. `CheckConstraints` checks the constraints: value ranges, sizes, permitted alphabets, `WITH COMPONENTS`, contained subtypes.

`schema.encode(type, value, rules, checkConstraints)` takes plain values:

| ASN.1 | Value |
|-------|-------|
| BOOLEAN | `boolean` |
| INTEGER, ENUMERATED | `bigint`, a `number` that is a safe integer, or the name of a named number or item |
| The character strings, OBJECT IDENTIFIER, RELATIVE-OID | `string` |
| OCTET STRING | `Uint8Array` |
| BIT STRING | `BitString`, `Uint8Array`, or an array with the names of the bits set |
| UTCTime, GeneralizedTime | `Asn1Time` or `Date` |
| REAL | `number` |
| NULL | `null` |
| SEQUENCE, SET | an object or a `Map` of names and values; `Asn1Fields` to carry unknown extensions too |
| SEQUENCE OF, SET OF | an array, or any iterable |
| CHOICE | `new Asn1Choice("alternative", value)`, or an object with that one member |
| ANY, open types | a `Node`, or its encoding as `Uint8Array` |

A decoded `Asn1Element` can stand for any value, so a decoded value is changed by giving `encode` an object with the elements to keep and the new values. `schema.encodeElement(element)` encodes one again, `schema.toNode(type, value)` gives the node instead of the bytes, and `schema.decodeNode(node, type)` decodes a node already read.

Information object classes, objects and object sets (X.681), parameterized types (X.683) and table constraints (X.682) are read: a value whose type depends on another component, like the value of an X.509 extension, is decoded with the type its object set gives for it, and found in `definedValue`; so is the value inside an `OCTET STRING (CONTAINING Type)`. For the older `ANY DEFINED BY`, give the types in `definedBy`:

```ts
const element = schema.decode(data, "AlgorithmIdentifier", {
    definedBy: { "1.2.840.113549.1.1.10": schema.getType("RSASSA-PSS-params") },
});
element.field("parameters")!.definedValue;
```

## JSON and XML

```ts
const json = schema.toJson("Order", { number: 1042, customer: "Ada", lines: [{ item: "pen", quantity: "dozen" }] });
// {"number":1042,"customer":"Ada","lines":[{"item":"pen","quantity":12}]}

const xml = schema.toXml(order, true);    // a decoded element, indented
// <Order>
//   <number>1042</number>
//   <customer>Ada</customer>
//   <ship-to>Via Roma 1</ship-to>
//   <lines>
//     <Line>
//       <item>pen</item>
//       <quantity><dozen/></quantity>
//     </Line>
//   </lines>
// </Order>

schema.fromJson(json, "Order");           // an Asn1Element, as from decode
schema.fromXml(xml, "Order", DecodeOptions.CheckConstraints);
schema.encodeElement(schema.fromJson(json, "Order"));   // from JSON to DER
```

`toJson` writes the JSON Encoding Rules (JER, X.697) and `toXml` the basic XML Encoding Rules (BASIC-XER, X.693); both take a decoded element, or a type and a value as `encode` does, and a last argument `true` for line breaks and indentation. `fromJson` and `fromXml` read them back and give an `Asn1Element`; a text that is not valid, or not a value of the type, throws `Asn1ParseError` with the position in the text.

| ASN.1 | JSON | XML |
|-------|------|-----|
| SEQUENCE, SET | an object; absent components and DEFAULT values are left out | an element for each component |
| SEQUENCE OF, SET OF | an array | an element for each item, named after its type |
| CHOICE | an object with one member, the alternative | the element of the alternative |
| BOOLEAN | `true`, `false` | `<true/>`, `<false/>` |
| INTEGER | a number, of any size | a number, or a named number as an empty element |
| ENUMERATED | the name of the item | the item as an empty element |
| REAL | a number; `"INF"`, `"-INF"`, `"NaN"`, `"-0"` | a number; `<PLUS-INFINITY/>`, `<MINUS-INFINITY/>`, `<NOT-A-NUMBER/>` |
| NULL | `null` | an empty element |
| OCTET STRING | hexadecimal digits | hexadecimal digits |
| BIT STRING | hexadecimal digits when a constraint fixes the size, otherwise `{"value": "...", "length": bits}` | binary digits |
| OBJECT IDENTIFIER, character strings, times | a string | text |

A value whose type the schema finds (table constraints, `CONTAINING`, a `definedBy` table) is written as that value; an ANY or open type without one as the hexadecimal digits of its BER encoding. Components of a later version are left out. The JSON and XML readers are part of the library: numbers keep their size, the XML reader refuses a DTD and reads no entities but the five of XML and the character references, and both stop at 64 levels of nesting. Characters that XML 1.0 can't hold are not written: `toXml` throws `RangeError` for a string with one.

## Names, compared with .NET

The library is the .NET one, with the names JavaScript expects: `Decoder.Decode` is `decode`, `Encoder.Encode` is `encode`, methods and properties begin with a lower-case letter. `Node.Class` is `tagClass`, `nodes[0]` is `nodes.get(0)`, `nodes.Count` is `nodes.length`, `TryParseSubNodes(out nodes)` returns the nodes or `null`, `byte[]` is `Uint8Array`, `BigInteger` is `bigint`, `DateTimeOffset` is `Asn1Time`, and `Asn1ParseException` is `Asn1ParseError`. With a schema, `element["name"]` is `element.field("name")`, `Int32` and `Int64` are `number`, `ObjectIdentifier` values are strings, a dictionary is an object or a `Map`, `Asn1SchemaException` is `Asn1SchemaError`, and a value that doesn't fit its type throws `TypeError` or `RangeError` where .NET throws `ArgumentException`. Error messages about the data and the modules are the same, word for word; those of the XML reader are its own, because in .NET they come from the reader of the framework.

## Building and testing

```
npm install
npm test
```

`npm install` gets the TypeScript compiler, the only thing needed to build. `npm test` compiles the sources to `dist` and runs the tests, which read two files of `../MiniBer.UnitTests/TestData`. `NodeVectors.txt` has about 1,300 cases, data to decode and nodes to build, each with what the .NET library makes of it. `SchemaVectors.txt` has ASN.1 modules (those of the RFCs in `../MiniBer.UnitTests/Asn1Modules`, and some written for the purpose) with what is read in them, and 165 values to decode with them, a certificate and a CMS message among them, with the decoded value or the error, its encodings and its JSON and XML forms, and about 240 JSON and XML texts to read, valid and not. The .NET tests check those files against the .NET library, these against this one.

## License

MIT. See [LICENSE](LICENSE).
