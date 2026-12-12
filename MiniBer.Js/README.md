# MiniBer for JavaScript and TypeScript

ASN.1 parser and encoder (BER/DER/CER and any TLV made the same way, JSON/JER, XML/XER), written in TypeScript and published as JavaScript with its type declarations. It is the same library as [MiniBer for .NET](https://github.com/spallaro/MiniBer#readme), and it is tested on the same data: what one makes of some bytes, the other does too.

* No dependencies.
* ES modules only.
* Node.js 22 or later, and current browsers.

```
npm install miniber
```

It works at three levels, each usable without the others:

1. **Nodes**: decode any BER, DER or CER data into a tree of nodes, navigate it, read typed values, build new nodes and encode them.
2. **Schema**: give the ASN.1 module text, and decode and encode values by type and component name, also as JSON and XML.
3. **Generated types**: the `miniber generate` tool writes TypeScript types for the modules, each with what decodes and encodes its values.

## A quick look

Nodes:

```ts
import { decode, encode, Node, Tag } from "miniber";

// SEQUENCE { INTEGER 5, UTF8String "ciao", [0] IMPLICIT BOOLEAN TRUE }
const data = Uint8Array.from([0x30, 0x0c, 0x02, 0x01, 0x05, 0x0c, 0x04, 0x63, 0x69, 0x61, 0x6f, 0x80, 0x01, 0xff]);

const sequence = decode(data).get(0)!;
const [number, text, flag] = sequence.nodes!;
number.readInteger();                     // 5n
text.readString();                        // "ciao"
flag.readBoolean();                       // true

const der = encode(Node.sequence(Node.integer(5), Node.boolean(true).implicit(Tag.context(0))));
```

With the text of an ASN.1 module:

```ts
import { Asn1Schema, DecodeOptions } from "miniber";

const schema = Asn1Schema.parse(`
    Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
        Order ::= SEQUENCE {
            number   INTEGER (1..99999),
            customer UTF8String,
            urgent   BOOLEAN DEFAULT FALSE,
            lines    SEQUENCE OF Line
        }
        Line ::= SEQUENCE { item UTF8String, quantity INTEGER (1..1000) }
    END`);

const bytes = schema.encode("Order", { number: 1042, customer: "Ada", lines: [{ item: "pen", quantity: 12 }] });

const order = schema.decode(bytes, "Order", DecodeOptions.RequireDer);
order.field("number")!.number;            // 1042
order.field("urgent")!.isDefault;         // true: not in the data
schema.toJson(order);                     // {"number":1042,"customer":"Ada","lines":[{"item":"pen","quantity":12}]}
```

With generated types (`npx miniber generate schemas --out src/asn1`):

```ts
import { Order } from "./asn1/Shop.js";

const order: Order = { number: 1042, customer: "Ada", lines: [{ item: "pen", quantity: 12 }] };
const bytes = Order.encode(order);
const back = Order.decode(bytes);         // an Order: plain objects, arrays, strings and numbers
```

## Documentation

The guide is the [wiki of the repository](https://github.com/spallaro/MiniBer/wiki), one for the two libraries: each chapter has its examples in C# and in JavaScript / TypeScript, and says where the two differ.

* [JavaScript and TypeScript](https://github.com/spallaro/MiniBer/wiki/JavaScript-and-TypeScript): how the names and the types of the .NET library become those of this one.
* [The chapters](https://github.com/spallaro/MiniBer/wiki): from tags and nodes to ASN.1 modules, JSON and XML.
* [Generated code](https://github.com/spallaro/MiniBer/wiki/Generated-code): the `miniber generate` tool and the TypeScript types it writes.
* [API Reference](https://github.com/spallaro/MiniBer/wiki/API-Reference): the members of the two libraries, side by side.
* [Building and testing](https://github.com/spallaro/MiniBer/wiki/Building-and-testing): how to build the package and run its tests.

**Versions.** From 4.4.2 the package has the version number of MiniBer for .NET, and the two are released together; the changes of each version are in the [CHANGELOG](https://github.com/spallaro/MiniBer/blob/main/CHANGELOG.md). The first version, 0.1.0, does what MiniBer 4.4.1 for .NET does.

## License

MIT. See [LICENSE](LICENSE).
