# MiniBer

Versatile **ASN.1** parser and encoder for .NET (BER/DER/CER/TLV, JSON/JER, XML/XER).

> **Please note:** this project is AI-assisted.

**MiniBer** decodes, navigates and encodes ASN.1 data: from raw Tag-Length-Value nodes to typed values read with an ASN.1 schema, up to C# classes generated from ASN.1 modules. It targets the encoding rules used in cryptography, telecommunications and digital certificates.

## Features

* **Decoding**: BER, DER and CER data; optionally reject data that is not valid DER or CER, with the X.690 clause in the error.
* **Typed values**: BOOLEAN, INTEGER (any size), ENUMERATED, REAL, NULL, BIT STRING, OCTET STRING, OBJECT IDENTIFIER, character strings, UTCTime, GeneralizedTime, DATE, TIME-OF-DAY and DATE-TIME.
* **Encoding**: build nodes from typed values and encode them with BER, DER or CER; decoded data can be re-encoded byte for byte (BER) or normalized (DER). Nodes are read-only: a change is a new node.
* **ASN.1 modules**: parse ASN.1 module text (X.680, 1988 syntax included) into a schema, with references, imports, tags and OBJECT IDENTIFIER values resolved. Parameterized types, values, classes and sets of values (X.683, `SIGNED{TBSCertificate}`) are read where they are used. Information object classes, objects and object sets (X.681) are read too, and decoding finds in them the type of a value from its identifier: with modules like those of RFC 5912, the value of each extension of a certificate is decoded by itself (`extension["extnValue"].DefinedValue`), and written as such in JSON and XML. `INSTANCE OF`, `TYPE-IDENTIFIER`, `ABSTRACT-SYNTAX` and selection types (`number < Pick`) are supported. The ASN.1 modules of RFC 5911, RFC 5912 and RFC 6268 (CMS, S/MIME and PKIX) are read as they are, and classes are generated from them: `(BasicConstraints)extension.ExtnValueDecoded`.
* **Schema-driven decoding and encoding**: named, typed values that follow the schema (tags, OPTIONAL, DEFAULT, CHOICE, extensions).
* **Constraints**: optionally check values against the constraints of the schema, when decoding and when encoding: ranges, SIZE, permitted alphabets, inner subtyping, unions and intersections.
* **JSON and XML**: values written and read as JSON (JER, X.697) and as XML (BASIC-XER, X.693).
* **The dynamic keyword**: read decoded values as members (`order.customer`), and build values to encode the same way.
* **Generated C# classes**: a source generator, included in the package, turns ASN.1 modules into C# classes with typed properties, `Decode` and `Encode`.
* **Safe on untrusted data**: malformed lengths, excessive nesting and, on request, too many values throw `Asn1ParseException`, instead of exhausting memory or the stack. Tested on randomly altered data.
* **Compatibility**: .NET 10, 8 and 6, .NET Framework 4.7.2 and 4.6.2. No dependencies. Native AOT on .NET 8 and 10 (no reflection), trimming from .NET 6. Strong-named, with Source Link.

## Decoding and reading values

```csharp
byte[] data = [
    0x30, 0x14,
        0x06, 0x03, 0x55, 0x04, 0x03,                         // OBJECT IDENTIFIER 2.5.4.3
        0x0C, 0x07, 0x4D, 0x69, 0x6E, 0x69, 0x42, 0x65, 0x72, // UTF8String "MiniBer"
        0x80, 0x01, 0x05,                                     // [0] IMPLICIT INTEGER 5
        0x01, 0x01, 0xFF                                      // BOOLEAN TRUE
];

MiniBer.Nodes seq = MiniBer.Decoder.Decode(data)[0].Nodes!;

string oid = seq[0].ReadObjectIdentifier(); // "2.5.4.3"
string name = seq[1].ReadString();          // "MiniBer"
int number = seq[2].ReadInt32();            // 5
bool flag = seq[3].ReadBoolean();           // true

// Strict DER: anything else throws Asn1ParseException.
MiniBer.Decoder.Decode(data, MiniBer.DecodeOptions.RequireDer);
```

Large data can be decoded where it is, without the copy the decoder otherwise makes, also as a part of a larger array:

```csharp
MiniBer.Decoder.Decode(data, MiniBer.DecodeOptions.NoCopy);
MiniBer.Decoder.Decode(buffer, offset, count, MiniBer.DecodeOptions.NoCopy);
```

And only as far as it is looked at: with `Lazy` the inner nodes of a node are read the first time `Nodes` is asked for, which is also when data that is not valid throws, with the same exceptions:

```csharp
var nodes = MiniBer.Decoder.Decode(data, MiniBer.DecodeOptions.Lazy);
var entry = nodes[0].Nodes![4];   // the second level is read here
```

For data from the outside, the nesting and the number of values can be limited:

```csharp
MiniBer.Decoder.Decode(data, MiniBer.DecodeOptions.None, maxDepth: 32, maxNodes: 10000);
```

## Building and encoding

```csharp
MiniBer.Node node = MiniBer.Node.Sequence(
    MiniBer.Node.ObjectIdentifier("1.2.840.113549.1.1.1"),
    MiniBer.Node.Null(),
    MiniBer.Node.Real(1.5),
    MiniBer.Node.Integer(5).Implicit(MiniBer.Tag.Context(0)));

byte[] der = MiniBer.Encoder.Encode(node);                            // DER
byte[] cer = MiniBer.Encoder.Encode(node, MiniBer.EncodingRules.Cer); // CER
```

## With an ASN.1 schema

```csharp
var schema = MiniBer.Schema.Asn1Schema.Parse(@"
    Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
        Order ::= SEQUENCE {
            id       INTEGER (1..99999),
            customer UTF8String (SIZE (1..40)),
            express  BOOLEAN DEFAULT FALSE
        }
    END");

byte[] der = schema.Encode("Order", new Dictionary<string, object?>
{
    ["id"] = 42,
    ["customer"] = "Mario Rossi",
});

MiniBer.Schema.Asn1Element order = schema.Decode(der, "Order", MiniBer.DecodeOptions.RequireDer);
string customer = order["customer"]!.Text;   // "Mario Rossi"
bool express = order["express"]!.Boolean;    // false, from the DEFAULT
```

`DecodeOptions.CheckConstraints` also checks the values against the constraints of the schema: an `id` of 0, or an empty `customer`, throws `Asn1ParseException`.

```csharp
schema.Decode(der, "Order", MiniBer.DecodeOptions.CheckConstraints);
```

## As JSON or XML

```csharp
string json = schema.ToJson(order);               // {"id":42,"customer":"Mario Rossi"}
MiniBer.Schema.Asn1Element back = schema.FromJson(json, "Order");
byte[] again = schema.Encode(back);               // the same bytes as der
```

```csharp
string xml = schema.ToXml(order);                 // <Order><id>42</id><customer>Mario Rossi</customer></Order>
back = schema.FromXml(xml, "Order");
```

Generated classes have `ToJson()`, `FromJson(json)`, `ToXml()` and `FromXml(xml)` too.

## With the dynamic keyword

```csharp
dynamic order = schema.Decode(der, "Order").AsDynamic()!;

int id = order.id;                 // 42
string customer = order.customer;  // "Mario Rossi"

// And the other way: a value built with dynamic, then encoded.
dynamic built = new System.Dynamic.ExpandoObject();
built.id = 43;
built.customer = "Anna Bianchi";
byte[] encoded = schema.Encode("Order", (object)built);
```

Members give plain values (`int`, `string`, `bool`, lists...). An absent OPTIONAL component is `null`; a name that is not in the schema throws. This part is optional: `dynamic` is not available with Native AOT, and the rest of the library doesn't depend on it.

## Generated C# classes

Add ASN.1 modules to the project as `AdditionalFiles`: the classes are generated at compile time.

```xml
<ItemGroup>
  <AdditionalFiles Include="Schemas\*.asn" />
</ItemGroup>
```

```csharp
var order = new Order { Id = 42, Customer = "Mario Rossi" };
byte[] der = order.Encode();
Order back = Order.Decode(der, MiniBer.DecodeOptions.RequireDer);
```

The classes go in the namespace `<RootNamespace>.Asn1.<Module>` (or the MSBuild property `MiniBerNamespace`). ASN.1 errors are reported as compiler errors at the line of the `.asn` file. The generator needs the .NET 8 SDK or Visual Studio 17.8, or later.

## Upgrading from 3.x

Version 4 renames the classes generated for parameterized types: `Certificate ::= SIGNED{TBSCertificate}` gives a class `Certificate` (it was `SIGNED`), and a use inside another type is named after the type and its parameters, `PairBoolean` (it was `Pair`, `Pair2`). Nothing else needs changes. The [upgrade table](https://github.com/spallaro/MiniBer#upgrading-from-3x) is on GitHub.

## Upgrading from 2.x

Version 3 makes nodes read-only: `node.WithContents(...)` and `node.WithNodes(...)` give changed copies, and `node.TryParseSubNodes(out Nodes? inner)` gives the parsed nodes instead of changing the node. A REAL is a `double` in generated classes and dynamic values. The [upgrade table](https://github.com/spallaro/MiniBer#upgrading-from-2x) on GitHub lists every change.

## Documentation

The full guide, with the API reference, the supported ASN.1 constructs and the limits, is in the wiki of the repository: [github.com/spallaro/MiniBer/wiki](https://github.com/spallaro/MiniBer/wiki). The repository also has MiniBer Explorer, a Windows program that shows what the library reads in encoded data. MiniBer for JavaScript and TypeScript, the npm package [miniber](https://www.npmjs.com/package/miniber), is in the repository [miniber-js](https://github.com/spallaro/miniber-js), with MiniBer Explorer as a web page; MiniBer for Go is in the repository [miniber-go](https://github.com/spallaro/miniber-go), and MiniBer for Dart in [miniber-dart](https://github.com/spallaro/miniber-dart). Changes are listed in the [CHANGELOG](https://github.com/spallaro/MiniBer/blob/main/CHANGELOG.md).
