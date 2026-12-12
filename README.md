# MiniBer

Versatile **ASN.1** parser and encoder for .NET (BER/DER/CER/TLV, JSON/JER, XML/XER), also available for JavaScript and TypeScript.

[![NuGet version](https://img.shields.io/nuget/v/MiniBer.svg)](https://www.nuget.org/packages/MiniBer/)
[![npm version](https://img.shields.io/npm/v/miniber.svg)](https://www.npmjs.com/package/miniber)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.6.2%20|%204.7.2-white)](https://learn.microsoft.com/lifecycle/products/microsoft-net-framework)
[![Target Framework](https://img.shields.io/badge/.NET-6%20|%208%20|%2010-white)](https://dotnet.microsoft.com/platform/support/policy/dotnet-core)
[![License: MIT](https://img.shields.io/badge/License-MIT-white.svg)](https://opensource.org/licenses/MIT)
<!--[![Native AOT](https://img.shields.io/badge/.NET%20AOT-8%20|%2010-white)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)-->

> **Please note:** this project is AI-assisted.

## Overview

**MiniBer** is a developer-friendly library designed to parse and navigate **ASN.1** binary structures. It provides a straightforward way to handle Tag-Length-Value (TLV) data, supporting the most common encoding rules used in cryptography, telecommunications, and digital certificates.

It works at three levels, and each one can be used on its own:

1. **Nodes**: decode any BER, DER or CER data into a tree of Tag-Length-Value nodes, navigate it, read typed values, build new nodes and encode them.
2. **Schema**: give the ASN.1 module text, and decode and encode values by type and component name, with tags, OPTIONAL, DEFAULT, CHOICE and extensions handled for you.
3. **Generated classes**: add the ASN.1 modules to the project, and use C# classes with typed properties, `Decode` and `Encode`.

With a schema parsed at run time, values can also be read with the C# `dynamic` keyword (`order.customer`): see chapter 12.

**JavaScript and TypeScript.** The same library is on npm as [`miniber`](https://www.npmjs.com/package/miniber), for Node.js and browsers: the same three levels, with TypeScript types generated from the ASN.1 modules in place of C# classes, and tested on the same data as the .NET library. This guide is about .NET; the JavaScript one is in [MiniBer.Js](MiniBer.Js/README.md), and [a chapter below](#miniber-for-javascript-and-typescript) says how the two are kept the same.

**MiniBer Explorer.** The repository also has a program to look into encoded data with the library: the structure, the bytes, the checks, JSON and XML. It is a Windows program and a web page that reads everything in the browser; see [MiniBer Explorer](#miniber-explorer).

## Architecture

![MiniBer architecture: applications on top of the generated code, the schema and the nodes, each of which can be used on its own, over the encoded data, the ASN.1 modules and the JSON and XML texts](docs/architecture.svg)

The nodes read and write the encoded data, and know nothing of ASN.1 modules. The schema reads the modules and uses the nodes to decode and encode values by type and component name, and to write them as JSON and XML. The generated code (C# classes, or TypeScript types) uses the schema. An application takes the level it needs: the arrows from the top go to each of the three.

## Features

* **Multi-Standard Support**: decode data encoded with **BER** (Basic), **DER** (Distinguished), and **CER** (Canonical) rules; optionally reject data that is not valid DER or CER.
* **TLV Navigation**: simple API to traverse complex and nested ASN.1 trees.
* **Encoding**: build nodes from typed values and encode them with BER, DER or CER; decoded data can be re-encoded byte for byte (BER) or normalized (DER).
* **ASN.1 modules**: parse ASN.1 module text (X.680, 1988 syntax included) into a navigable schema, with references, imports, tags and OBJECT IDENTIFIER values resolved.
* **Schema-driven decoding and encoding**: decode data into named, typed values (`Asn1Element`) and encode values from dictionaries, following the types of the schema (tags, OPTIONAL, DEFAULT, CHOICE, extensions).
* **JSON and XML**: values written and read as JSON (JER, X.697) and as XML (BASIC-XER, X.693), from a schema or from generated classes.
* **Generated C# classes**: a source generator, included in the package, turns ASN.1 modules into C# classes with typed properties, `Decode` and `Encode` (no reflection: trimming and AOT safe).
* **Typed values**: read BOOLEAN, INTEGER (any size), ENUMERATED, NULL, BIT STRING, OCTET STRING, OBJECT IDENTIFIER, character strings, UTCTime and GeneralizedTime.
* **Safe on untrusted data**: malformed lengths and excessive nesting throw `Asn1ParseException`, instead of exhausting memory or the stack.
* **Flexible Compatibility**: builds for `.NET 10`, `.NET 8`, `.NET 6`, `.NET Framework 4.7.2` and `.NET Framework 4.6.2`, with no dependencies.
* **AOT Ready**: works with projects published using AOT (Ahead-Of-Time) on .NET 8 and 10, supports trimming on .NET 6 and later.
* **Large data**: decoded where it is, without a copy, and only as far as it is looked at (`DecodeOptions.Lazy`).
* **Lightweight**: zero external dependencies.
* **JavaScript and TypeScript**: the same library as an npm package, `miniber`, written in TypeScript.

## Installation

Install via NuGet:

```bash
dotnet add package MiniBer
```

For JavaScript and TypeScript, via npm (see [MiniBer.Js](MiniBer.Js/README.md)):

```bash
npm install miniber
```

## Guide

The examples assume `using MiniBer;` and, from chapter 11, `using MiniBer.Schema;`. In a file that also has `using System.Text;`, `Decoder` and `Encoder` are ambiguous with `System.Text.Decoder` and `System.Text.Encoder` (CS0104): write `MiniBer.Decoder` and `MiniBer.Encoder`, or add `using Decoder = MiniBer.Decoder;` and `using Encoder = MiniBer.Encoder;`. Hexadecimal output is written as space-separated bytes, as `BitConverter.ToString(bytes).Replace('-', ' ')` gives it.

1. [Tags, classes and nodes](#1-tags-classes-and-nodes)
2. [Decoding](#2-decoding)
3. [Navigating nodes](#3-navigating-nodes)
4. [Encodings inside OCTET STRINGs](#4-encodings-inside-octet-strings)
5. [Reading values](#5-reading-values)
6. [Strict DER and CER](#6-strict-der-and-cer)
7. [Data without contents](#7-data-without-contents)
8. [Untrusted data and errors](#8-untrusted-data-and-errors)
9. [Building nodes](#9-building-nodes)
10. [Encoding](#10-encoding)
11. [ASN.1 modules](#11-asn1-modules)
12. [Decoding with a schema](#12-decoding-with-a-schema)
13. [Encoding with a schema](#13-encoding-with-a-schema)
14. [Generated C# classes](#14-generated-c-classes)
15. [Platforms, AOT and trimming](#15-platforms-aot-and-trimming)

### 1. Tags, classes and nodes

Every BER value is a TLV: identifier octets (the **tag**: a class, a number, and whether the value is primitive or constructed), length octets, and the contents. A constructed value contains other TLVs.

`Tag` identifies a value by class and number, the way ASN.1 writes it:

```csharp
Tag.Context(0)                          // [0]
Tag.Application(1)                      // [APPLICATION 1]
Tag.Private(2)                          // [PRIVATE 2]
Tag.Universal(UniversalTypes.Utf8String) // [UNIVERSAL 12], same as Tag.Utf8String
new Tag(Classes.ContextSpecific, 3)     // [3]
```

`ToString()` gives exactly that notation. Tags are values: `==` compares class and number. Constants exist for the common universal types: `Tag.Boolean`, `Integer`, `BitString`, `OctetString`, `Null`, `ObjectIdentifier`, `Enumerated`, `Utf8String`, `Sequence`, `Set`, `PrintableString`, `IA5String`, `UtcTime`, `GeneralizedTime`, `BmpString`.

The enums behind them:

| Enum | Values |
|------|--------|
| `Classes` | `Universal`, `Application`, `ContextSpecific`, `Private` |
| `ContentTypes` | `Primitive`, `Constructed` |
| `UniversalTypes` | the universal tag numbers of X.680: `Boolean` (1), `Integer` (2), `BitString` (3), `OctetString` (4), `Null` (5), `ObjectIdentifier` (6), ... `Sequence` (16), `Set` (17), ... `BmpString` (30) |

A decoded value is a `Node`. Its main properties:

| Property | Meaning |
|----------|---------|
| `Tag`, `Class`, `TagNumber` | The tag. `TagNumber` alone ignores the class. |
| `ContentType`, `IsConstructed` | Primitive or constructed. |
| `Contents` | The contents octets. For a constructed node, the encoding of its inner nodes. |
| `Nodes` | The inner nodes of a constructed node (`null` for a primitive one). |
| `Length` | The length of the contents. |
| `IdentifierOctets`, `LengthOctets` | The octets as they were in the data, read-only. |
| `IndefiniteLength` | `true` if the length was in the indefinite form (`0x80` ... `00 00`). |
| `Offset` | Where the node starts in the decoded data. |

`ToString()` gives a one-line summary, e.g. `0x1A (9F 1A): Class=ContextSpecific, ContentType=Primitive, Length=2`.

Nodes don't change once made: every property is read-only, and so is a `Nodes` list. What a node says about itself (tag, length, contents, inner nodes) is therefore always consistent. To change a tree, build a new one: with the factory methods of chapter 9, or from an existing node with `WithContents` and `WithNodes`.

### 2. Decoding

`Decoder.Decode` reads all the TLVs in the data and returns them as a `Nodes` list (read-only: index, `Count`, `foreach`, LINQ):

```csharp
byte[] data = [
    0x01, 0x01, 0xFF,                        // ELEMENT #1
    0x9F, 0x1A, 0x02, 0x12, 0x34,            // ELEMENT #2
    0x5C, 0x00,                              // ELEMENT #3
    0xDF, 0x02, 0x81, 0x02, 0xAB, 0xCD,      // ELEMENT #4
    0xE1, 0x05, 0x30, 0x03, 0x02, 0x01, 0x01 // ELEMENT #5
];

Nodes nodes = Decoder.Decode(data);
```

Parsed nodes:

| Tag | TagNumber | IdentifierOctets | Class | ContentType | LengthOctets | Length | Contents | Offset |
|-----|-----------|------------------|-------|-------------|--------------|--------|----------|--------|
| `[UNIVERSAL 1]` | 0x01 | `01` | Universal | Primitive | `01` | 1 | `FF` | 0 |
| `[26]` | 0x1A | `9F 1A` | ContextSpecific | Primitive | `02` | 2 | `12 34` | 3 |
| `[APPLICATION 28]` | 0x1C | `5C` | Application | Primitive | `00` | 0 | | 8 |
| `[PRIVATE 2]` | 0x02 | `DF 02` | Private | Primitive | `81 02` | 2 | `AB CD` | 10 |
| `[PRIVATE 1]` | 0x01 | `E1` | Private | Constructed | `05` | 5 | `30 03 02 01 01` | 16 |

Constructed nodes are decoded recursively: `nodes[4].Nodes` holds the SEQUENCE, and its `Nodes` the INTEGER. Primitive nodes are not looked into (see chapter 4).

Overloads:

| Call | Meaning |
|------|---------|
| `Decode(data)` | Any BER. |
| `Decode(data, options)` | With `DecodeOptions`: `RequireDer` or `RequireCer` (chapter 6), `NoData` (chapter 7). |
| `Decode(data, options, maxDepth)` | With a nesting limit other than `Decoder.DefaultMaxDepth` (64, chapter 8). |
| `Decode(data, options, maxDepth, maxNodes)` | Also with a limit on the number of nodes (chapter 8). |
| `Decode(data, offset, count, options)` | A part of an array; with `maxDepth` and `maxNodes` too. Offsets of the nodes are counted from the start of the part. |
| `Decode(memory, options)` | A `ReadOnlyMemory<byte>` (.NET 6 and later); with `maxDepth` and `maxNodes` too. |

Indefinite lengths, constructed strings and long tag numbers are all decoded. Invalid data throws `Asn1ParseException` (chapter 8).

**Without copying.** The decoder copies the data once, so that the nodes never depend on the array it was given. `DecodeOptions.NoCopy` skips that copy: the nodes then refer to your array, which must not change while they are used.

```csharp
byte[] file = File.ReadAllBytes("large.der");
Nodes nodes = Decoder.Decode(file, DecodeOptions.NoCopy);              // no second copy of the file
Nodes part = Decoder.Decode(file, 128, 4096, DecodeOptions.NoCopy);    // a value inside a larger buffer
```

The option works wherever `DecodeOptions` are taken: `Asn1Schema.Decode`, generated classes, `TryParseSubNodes`. A `ReadOnlyMemory<byte>` that is not an array (native or pooled memory) is always copied, because the nodes need an array.

**Only what is looked at.** The decoder reads every node of the data. With `DecodeOptions.Lazy` it reads the first level, and the inner nodes of a node are read the first time `Nodes` is asked for: decoding large data costs what is looked at, not all of it.

```csharp
Nodes nodes = Decoder.Decode(file, DecodeOptions.Lazy);    // the first level alone
Node entry = nodes[0].Nodes![4];                           // the second level is read here
Nodes fields = entry.Nodes!;                               // and the inner nodes of this one here: the others are not read
```

Once read, the nodes are those of decoding without the option, and a node gives the same inner nodes every time, also to several threads. Data that is not valid is found when the part that is not valid is read: the exceptions are the same (`Asn1ParseException`, `UnexpectedEndOfStreamException`), but they come from `Nodes`, and from what reads it (searches, the encoder), instead of from `Decode`. So a part that is never read is never checked, also with `RequireDer` and `RequireCer`, and its nodes are not counted in the maximum number of nodes. The nodes inside an indefinite-length encoding are read with it, to find where it ends; a check that needs the inner nodes of a node (the order of a SET, the segments of a constructed string) reads them. With a schema (`Asn1Schema.Decode`, generated classes) every node that is needed is read at once: there the option has no effect.

### 3. Navigating nodes

By index, or by a path of indexes:

```csharp
Node integer = nodes[4].Nodes![0].Nodes![0]; // the INTEGER inside the SEQUENCE inside [PRIVATE 1]
Node? same = nodes.SearchPath(4, 0, 0);      // the same node; null if an index doesn't exist
```

By tag. `Search(Tag)` compares class and number; `Search(int)` compares the number only, whatever the class; `Search(byte[])` compares the identifier octets as they are. With `recursive: true` the inner nodes are searched too, in document order.

```csharp
Nodes ones = nodes.Search(0x01);                         // [UNIVERSAL 1] and [PRIVATE 1]
Nodes private2 = nodes.Search(identifierOctects: [0xDF, 0x02]); // [PRIVATE 2]; also nodes[0xDF, 0x02]
Nodes integers = nodes.Search(Tag.Integer, recursive: true);    // the INTEGER, at depth 3
Nodes private1 = nodes.Search(Classes.Private, 1);             // [PRIVATE 1]
Node? first = nodes.First(Tag.Context(26));                    // the first [26], or null

// Every node, depth-first in document order (7 for the data above).
foreach (Node n in nodes.Descendants()) { /* ... */ }
```

Searches return new `Nodes` lists, empty if nothing matches; the nodes themselves are not copied.

### 4. Encodings inside OCTET STRINGs

Some protocols put a whole encoding inside an OCTET STRING: X.509 extensions do (`extnValue`). The decoder doesn't look into primitive values, because their contents are not always TLVs. `TryParseSubNodes` tries, and gives the nodes it finds:

```csharp
Node extnValue = Decoder.Decode([0x04, 0x05, 0x30, 0x03, 0x02, 0x01, 0x07])[0]; // OCTET STRING { SEQUENCE { 7 } }

bool parsed = extnValue.TryParseSubNodes(out Nodes? inner); // true: inner holds the SEQUENCE
int value = inner![0].Nodes![0].ReadInt32();                // 7
```

It returns `false`, with `null` nodes, when the contents are not valid TLVs; nothing is logged. The node itself is not changed: `extnValue.Nodes` is still `null`. The contents are read where they are, in the data the node already refers to, without copying them. `TryParseSubNodes(options, out nodes)` takes the same `DecodeOptions` as `Decode`.

To change the inner value, build the OCTET STRING again from the changed nodes:

```csharp
Node changed = extnValue.WithContents(Encoder.Encode(inner[0].WithNodes(Node.Integer(8))));
// 04 05 30 03 02 01 08
```

### 5. Reading values

Readers decode the contents of the universal types. They don't check the tag, so they also work on implicitly tagged values (and on the wrong node, if you give them one); invalid contents throw `Asn1ParseException`.

```csharp
byte[] data = [
    0x30, 0x14,
        0x06, 0x03, 0x55, 0x04, 0x03,                         // OBJECT IDENTIFIER 2.5.4.3
        0x0C, 0x07, 0x4D, 0x69, 0x6E, 0x69, 0x42, 0x65, 0x72, // UTF8String "MiniBer"
        0x80, 0x01, 0x05,                                     // [0] IMPLICIT INTEGER 5
        0x01, 0x01, 0xFF                                      // BOOLEAN TRUE
];

Nodes seq = Decoder.Decode(data)[0].Nodes!;

string oid = seq[0].ReadObjectIdentifier(); // "2.5.4.3"
string name = seq[1].ReadString();          // "MiniBer"
int number = seq[2].ReadInt32();            // 5
bool flag = seq[3].ReadBoolean();           // true
```

| Reader | Returns | Notes |
|--------|---------|-------|
| `ReadBoolean()` | `bool` | Any non-zero octet is `true` (in BER). |
| `ReadInteger()` | `BigInteger` | Any size. |
| `ReadInt32()`, `ReadInt64()` | `int`, `long` | Throw if the value doesn't fit: `INTEGER of 9 octets doesn't fit an Int64`. |
| `ReadEnumerated()` | `int` | |
| `ReadNull()` | | Checks that the contents are empty. |
| `ReadReal()` | `double` | Binary (base 2, 8, 16) and decimal encodings, infinities, NaN, minus zero. Values beyond a double are rounded. |
| `ReadBitString()` | `BitString` | Primitive or constructed (BER segments are joined). |
| `ReadOctetString()` | `byte[]` | Primitive or constructed. The segments of a constructed string must be OCTET STRINGs (BIT STRINGs for a BIT STRING), or carry the tag of the string type itself: anything else throws. |
| `ReadObjectIdentifier()`, `ReadRelativeObjectIdentifier()` | `string` | Dotted: `1.2.840.113549`, `8571.3.2`. |
| `ReadString()` | `string` | By the node's universal tag: UTF8String, PrintableString, IA5String, BMPString, UniversalString... |
| `ReadString(UniversalTypes type)` | `string` | For implicitly tagged strings: `node.ReadString(UniversalTypes.IA5String)`. |
| `ReadUtcTime()` | `DateTimeOffset` | Years 50-99 are 19xx, 00-49 are 20xx. |
| `ReadGeneralizedTime()` | `DateTimeOffset` | Fractions of a second kept; without a zone, offset 0. |

**BIT STRING** values are `BitString` objects: the bits packed in `Bytes`, the first bit being the most significant bit of `Bytes[0]`, and `UnusedBits` (0 to 7) at the end of the last byte.

```csharp
BitString bits = Decoder.Decode([0x03, 0x02, 0x05, 0xA0])[0].ReadBitString();
bits.Length      // 3
bits[0]          // true
bits[1]          // false
bits.ToString()  // "101"

var four = new BitString([0xB0], unusedBits: 4); // "1011"; unusedBits out of 0..7 throws ArgumentOutOfRangeException
```

### 6. Strict DER and CER

By default the decoder accepts any BER. `DecodeOptions.RequireDer` and `DecodeOptions.RequireCer` reject data that breaks the DER or CER rules, with an `Asn1ParseException` naming the X.690 clause and the offset:

```csharp
// BOOLEAN TRUE must be 0xFF in DER.
Decoder.Decode([0x01, 0x01, 0x01], DecodeOptions.RequireDer);
// Asn1ParseException: Not valid DER: BOOLEAN TRUE must be 0xFF, found 0x01 (11.1) (offset 0).

Decoder.Decode([0x30, 0x80, 0x05, 0x00, 0x00, 0x00], DecodeOptions.RequireDer);
// Asn1ParseException: Not valid DER: lengths must use the definite form (10.1) (offset 0).

Decoder.Decode([0x30, 0x02, 0x05, 0x00], DecodeOptions.RequireCer);
// Asn1ParseException: Not valid CER: constructed encodings must use the indefinite length form (9.1) (offset 0).
```

`RequireDer | RequireCer` throws `ArgumentException`.

Checked rules:

* Identifier octets: single octet for tag numbers below 31, no leading `0x80` in long tag numbers.
* Lengths: minimum number of octets; DER: definite form only; CER: indefinite form for constructed encodings, definite for primitive ones.
* BOOLEAN `00` or `FF`; INTEGER and ENUMERATED in the minimum number of octets; NULL empty; OBJECT IDENTIFIER and RELATIVE-OID without empty, truncated or `0x80`-padded subidentifiers; primitive or constructed form of each universal type; no end-of-contents octets out of an indefinite length.
* Strings: DER: primitive; CER: primitive up to 1000 octets, otherwise 1000-octet primitive segments. BIT STRING unused bits set to zero.
* UTCTime `YYMMDDHHMMSSZ`; GeneralizedTime `YYYYMMDDHHMMSS[.f]Z`, without trailing zeros in the fraction.
* REAL: binary in base 2 without a scaling factor, with an odd mantissa and the exponent in the fewest octets; decimal in the NR3 form (X.690 11.3).
* Characters: valid UTF-8 for UTF8String; BMPString and UniversalString of the right length, without surrogates in a BMPString; only the allowed characters in NumericString, PrintableString, IA5String and VisibleString (e.g. no `@` in a PrintableString). This is not a rule of DER or CER alone, but strictly valid data can't hold characters its type doesn't allow. Without a strict option these are found only when the value is read (UTF-8, lengths) or not at all (character sets).
* With a schema: an INTEGER must be within its value range, when the constraint is a single range such as `(1..1000)`, `(0..MAX)` or `(0..maxValue)` (chapter 12).
* SET components in tag order or in encoding order. Without the schema, SET and SET OF look the same, so either order is accepted.

Rules on contents apply to universal nodes only: the type of an implicitly tagged node (e.g. `[0] IMPLICIT INTEGER`) is unknown without the schema, so only its identifier and length octets are checked. `Decoder` doesn't check the rules that need the schema: contents of implicitly tagged values, omission of DEFAULT values (11.5), trailing zero bits of named-bit BIT STRINGs (11.2.2), SET versus SET OF order. `Asn1Schema.Decode` with the same options checks them (chapter 12).

### 7. Data without contents

Some formats list tags and lengths without the values, e.g. EMV data object lists (DOL): `9F02 06` means "6 bytes of Amount, Authorised". `DecodeOptions.NoData` reads them:

```csharp
Nodes dol = Decoder.Decode([0x9F, 0x02, 0x06, 0x9F, 0x1A, 0x02, 0x95, 0x05], DecodeOptions.NoData);
// 9F 02, Length 6 / 9F 1A, Length 2 / 95, Length 5; Contents are empty

byte[] again = Encoder.Encode(dol, EncodingRules.Ber); // 9F 02 06 9F 1A 02 95 05
```

The encoder writes such nodes back as tags and declared lengths only.

### 8. Untrusted data and errors

The decoder is meant for data from the outside: lengths are checked against the data before anything is allocated, and nesting is limited.

* Nesting: at most `Decoder.DefaultMaxDepth` levels (64); deeper data throws `Asn1ParseException: Maximum nesting depth (64) exceeded`. `Decode(data, options, maxDepth)` changes the limit. The encoder has its own limit, `Encoder.MaxDepth` (1024), for nodes built in code.
* Lengths: a length beyond the end of the data throws `UnexpectedEndOfStreamException`, without allocating it.
* ASN.1 module text: types and values can be nested up to 100 levels; deeper text throws `Asn1SchemaException` instead of exhausting the stack. So does a value that refers to a value that refers to a value, for more than 100 levels.
* Memory: a decoded node takes about 72 bytes, whatever its size (a little more for one that has inner nodes), so data made only of empty values (2 bytes each) takes about 40 times its size once decoded. By default the number of nodes is not limited (`Decoder.NoNodeLimit`): for data from the outside, limit its size, or pass `maxNodes` to `Decode(data, options, maxDepth, maxNodes)`. More nodes throw `Asn1ParseException: Maximum number of nodes (1000) exceeded`. `Asn1Schema.Decode` has the same overload. The decoder copies the data once (not at all with `DecodeOptions.NoCopy`, chapter 2), and every node refers to that copy: keeping one node keeps all of it.
* Messages: text taken from the data (an invalid time value, for instance) is cut to 40 characters and to printable ASCII before it goes into an exception message.
* Readers check sizes before building values: `ReadInt32()`/`ReadInt64()` reject too many octets without converting them, and an OBJECT IDENTIFIER subidentifier longer than `Node.MaxOidSubidentifierOctets` (64 octets) throws.

Exceptions:

| Exception | When |
|-----------|------|
| `Asn1ParseException` | Invalid data: decoding, reading values, strict rules, schema decoding. The message ends with the offset in the data. |
| `UnexpectedEndOfStreamException` | Data ends before a value does (derives from `Asn1ParseException`, so catching that is enough). |
| `Asn1SchemaException` | Invalid ASN.1 module text, with `ModuleName`, `Line` and `Column` (chapter 11). |
| `ArgumentException` | Invalid values given to the library: a character not allowed in a PrintableString, a missing component or an unknown named number when encoding with a schema, `RequireDer \| RequireCer`. |
| `InvalidOperationException` | An `Asn1Element` read as the wrong type, e.g. `Boolean` on a string (chapter 12); a node with a negative `TagNumber` given to the encoder. |

```csharp
try
{
    Nodes nodes = Decoder.Decode(input, DecodeOptions.RequireDer);
}
catch (Asn1ParseException e) // UnexpectedEndOfStreamException included
{
    Console.WriteLine($"Rejected: {e.Message}");
}
```

### 9. Building nodes

Factory methods on `Node` build nodes with canonical (DER) contents:

```csharp
// AlgorithmIdentifier { rsaEncryption, NULL }, plus an implicitly tagged integer.
Node node = Node.Sequence(
    Node.Sequence(
        Node.ObjectIdentifier("1.2.840.113549.1.1.1"),
        Node.Null()),
    Node.Integer(5).Implicit(Tag.Context(0)));
```

| Factory method | ASN.1 type |
|----------------|------------|
| `Node.Boolean(bool)` | BOOLEAN |
| `Node.Integer(long)`, `Node.Integer(BigInteger)` | INTEGER (`-129` is `02 02 FF 7F`) |
| `Node.Enumerated(int)` | ENUMERATED |
| `Node.Null()` | NULL |
| `Node.Real(double)` | REAL, in the form DER and CER require: base 2 (`1.5` is `09 03 80 FF 03`), special octets for infinities, NaN and minus zero |
| `Node.BitString(BitString)`, `Node.BitString(byte[] bytes, int unusedBits = 0)` | BIT STRING |
| `Node.OctetString(byte[])` | OCTET STRING |
| `Node.ObjectIdentifier(string)`, `Node.RelativeObjectIdentifier(string)` | OBJECT IDENTIFIER, RELATIVE-OID |
| `Node.Utf8String`, `Node.PrintableString`, `Node.IA5String` | Character strings (`ArgumentException` for a character the type can't hold, an unpaired surrogate included) |
| `Node.String(UniversalTypes type, string)` | Any character string type, checked against its character set (`ArgumentException` otherwise) |
| `Node.UtcTime(DateTimeOffset)`, `Node.GeneralizedTime(DateTimeOffset)` | Times, written in UTC (`Z`); UTCTime only for years 1950 to 2049 |
| `Node.Sequence(...)`, `Node.Set(...)`, `Node.SetOf(...)` | SEQUENCE (also SEQUENCE OF), SET, SET OF |
| `Node.Create(Tag, byte[] contents)` | Any primitive value |
| `Node.Create(Tag, params Node[] nodes)` | Any constructed value |

The constructed factories take `params Node[]` or `IEnumerable<Node>`.

Tags:

```csharp
Node.Integer(5).Implicit(Tag.Context(0)); // [0] IMPLICIT INTEGER: 80 01 05
Node.Integer(5).Explicit(Tag.Context(1)); // [1] EXPLICIT INTEGER: A1 03 02 01 05
Node.Create(Tag.Application(5), [0x01, 0x02]);            // 45 02 01 02
Node.Create(Tag.Private(3), Node.Null(), Node.Boolean(false)); // E3 05 05 00 01 01 00
```

`Implicit` returns a copy with the tag replaced; `Explicit` wraps the node in a constructed one. `Node.Create(tag, contents)` copies the contents.

**Changing a tree.** Nodes don't change, so a change is a new node. `WithContents(bytes)` gives a primitive node with the same tag and other contents; `WithNodes(nodes)` a constructed node with the same tag and other inner nodes, with the length and the contents that follow from them. The node they are called on stays as it was.

```csharp
Node tree = Decoder.Decode(data)[0];                       // SEQUENCE { [0] { 5 }, SET { 7 } }
Node set = tree.Nodes![1];

Node changed = tree.WithNodes(
    tree.Nodes[0],                                         // kept: nodes can be shared between trees
    set.WithNodes(set.Nodes![0].WithContents([0x09]), Node.Integer(300)));

byte[] der = Encoder.Encode(changed);                      // 30 0E A0 03 02 01 05 31 07 02 01 09 02 02 01 2C
```

`Set` and `SetOf` differ only in the order DER and CER give them: SET components by tag, SET OF components by encoding.

```csharp
Node.SetOf(Node.Integer(300), Node.Integer(2)); // DER: 31 07 02 01 02 02 02 01 2C
Node.Set(Node.Utf8String("a"), Node.Boolean(true)); // DER: 31 06 01 01 FF 0C 01 61
```

### 10. Encoding

`Encoder` writes nodes with the chosen rules, DER by default:

```csharp
byte[] der = Encoder.Encode(node);                       // 30 12 30 0D 06 09 2A 86 48 86 F7 0D 01 01 01 05 00 80 01 05
byte[] cer = Encoder.Encode(node, EncodingRules.Cer);    // 30 80 30 80 06 09 ... 05 00 00 00 80 01 05 00 00
byte[] several = Encoder.Encode([Node.Null(), Node.Boolean(true)]); // 05 00 01 01 FF: one after another
```

CER writes constructed values with indefinite lengths, and strings over 1000 octets as 1000-octet segments: a 2500-byte OCTET STRING becomes `24 80 04 82 03 E8 ...` (2516 bytes). The segments are OCTET STRINGs for every string type but BIT STRING, character strings included (X.690 8.23.6): a long UTF8String is `2C 80 04 82 03 E8 ...`.

Decoded nodes can be encoded again:

| Rules | Result |
|-------|--------|
| `Ber` | The original bytes, unchanged (identifier octets, non-minimal and indefinite lengths, constructed strings are kept). |
| `Der` | Definite minimal lengths, primitive strings, SET components sorted by tag and SET OF components by encoding. A decoded SET whose components already are in encoding order is left as it is: it may be a SET OF, which the node doesn't say. |
| `Cer` | Indefinite lengths for constructed encodings, strings over 1000 octets in 1000-octet segments, sorted SETs. |

```csharp
Nodes ber = Decoder.Decode([0x30, 0x80, 0x01, 0x01, 0x01, 0x04, 0x81, 0x01, 0xAA, 0x00, 0x00]);

Encoder.Encode(ber, EncodingRules.Ber); // 30 80 01 01 01 04 81 01 AA 00 00: unchanged
Encoder.Encode(ber, EncodingRules.Der); // 30 06 01 01 01 04 01 AA: lengths normalized, BOOLEAN still 01
```

Notes:

* The encoder doesn't rewrite the contents of primitive nodes: a BOOLEAN `01` decoded from BER stays `01` in DER, as above. Nodes built with the factory methods always have canonical contents. To normalize the values too, decode with a schema and encode again (chapter 13).
* Rules that depend on the type (SET sorting, string forms) also apply under an implicit tag, for nodes built with `Implicit()`: `Node.SetOf(...).Implicit(Tag.Context(0))` is sorted in DER. A decoded implicitly tagged node keeps its form, because its type is unknown without the schema.
* Nodes decoded with `DecodeOptions.NoData` are written back as tags and declared lengths only.

### 11. ASN.1 modules

`Asn1Schema.Parse` reads ASN.1 module text (X.680) and resolves it: references and imports between the given modules, `COMPONENTS OF`, tags (`EXPLICIT`, `IMPLICIT` and `AUTOMATIC TAGS`), `OBJECT IDENTIFIER` and `INTEGER` values. The next chapters use this module, saved as `Shop.asn`:

```asn1
Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
    Order ::= SEQUENCE {
        id        INTEGER (0..4294967295),
        customer  UTF8String,
        express   BOOLEAN DEFAULT FALSE,
        status    Status,
        items     SEQUENCE OF Item,
        payment   Payment OPTIONAL,
        ...
    }
    Item ::= SEQUENCE { code PrintableString, quantity INTEGER (1..1000) }
    Status ::= ENUMERATED { received(0), shipped(1), delivered(2) }
    Payment ::= CHOICE { card OCTET STRING, cash NULL }
    id-shop OBJECT IDENTIFIER ::= { iso member-body 380 1 }
END
```

```csharp
using MiniBer.Schema;

Asn1Schema shop = Asn1Schema.Parse(File.ReadAllText("Shop.asn"));

Asn1Type order = shop.GetType("Order");   // or "Shop.Order"
foreach (Asn1Component c in order.Components)
{
    Console.WriteLine(c); // id [0] IMPLICIT INTEGER, customer [1] IMPLICIT UTF8String, express [2] IMPLICIT BOOLEAN DEFAULT FALSE, ...
}

string oid = shop.GetValue("id-shop").Value.ObjectIdentifier!; // "1.2.380.1"
```

`Parse` takes one or more texts (`params string[]` or `IEnumerable<string>`), each with one or more modules: modules that import from each other must be parsed together.

The model, to explore a schema:

| Object | Members |
|--------|---------|
| `Asn1Schema` | `Modules`, `Diagnostics`, `GetModule(name)`, `GetType(name)`/`TryGetType`, `GetValue(name)`/`TryGetValue`, `GetClass(name)`/`TryGetClass`, `GetObject(name)`/`TryGetObject`, `GetObjectSet(name)`/`TryGetObjectSet` (by `Name` or `Module.Name`) |
| `Asn1Module` | `Name`, `ObjectIdentifier`, `TagDefault`, `ExtensibilityImplied`, `Types`, `Values`, `Classes`, `Objects`, `ObjectSets`, `Imports` |
| `Asn1Type` | `Kind` (`Asn1TypeKind`), `Name`, `Module`, `UniversalType`, `Tag` and `TagMode` (here, after automatic tagging: `[0] IMPLICIT`), `Components`, `IsExtensible`, `ElementType` (SEQUENCE OF, SET OF), `NamedNumbers` (INTEGER, ENUMERATED, BIT STRING), `DefinedBy`, `Constraint` (as text, e.g. `(0..4294967295)`), `ReferenceName`, `Target` and `Resolve()` for references, `Line`, `Column` |
| `Asn1Component` | `Name`, `Type`, `IsOptional`, `DefaultValue`, `IsExtensionAddition`, `CanBeAbsent` |
| `Asn1ValueAssignment` | `Name`, `Type`, `Value` (`Asn1Value`: `Kind`, `Text`, `Number`, `ObjectIdentifier`, `Elements`), `Module` |
| `Asn1Class` | `Name`, `Module`, `Fields`, `GetField(name)`, `Syntax` (the `WITH SYNTAX`, as `Asn1SyntaxItem`: `Literal`, `Field` or `Group`), `Line`, `Column` |
| `Asn1ClassField` | `Name` (without the `&`), `Kind` (`Asn1FieldKind`), `Type`, `TypeField`, `ClassName` and `Class`, `IsUnique`, `IsOptional`, `HasDefault`, `DefaultValue`, `DefaultType`, `CanBeAbsent` |
| `Asn1Object` | `Name` (null if written in place), `Class`, `Module`, `Settings`, `object["field"]` (`Asn1FieldSetting`: `Field`, `Name`, `Type`, `Value`, `Object`, `ObjectSet`), `Line`, `Column` |
| `Asn1ObjectSet` | `Name` (null if written in place), `Class`, `Module`, `Objects`, `IsExtensible`, `Find(field, objectIdentifier)`, `Line`, `Column` |

`shop.GetType("Status").NamedNumbers` gives `received(0), shipped(1), delivered(2)`; the `status` component of `Order` is a reference (`Kind` `Reference`, `ReferenceName` `Status`) that `Resolve()` turns into the ENUMERATED type.

Supported:

* Types: BOOLEAN, INTEGER (named numbers), ENUMERATED, REAL, NULL, BIT STRING (named bits), OCTET STRING, OBJECT IDENTIFIER, RELATIVE-OID, character strings, time types, SEQUENCE, SET, SEQUENCE OF, SET OF, CHOICE, ANY and ANY DEFINED BY (1988), EXTERNAL, EMBEDDED PDV.
* OPTIONAL, DEFAULT, extension markers `...` and `[[ ]]` groups, `COMPONENTS OF`, `EXTENSIBILITY IMPLIED`.
* Components without a name (1988 syntax, `SEQUENCE { INTEGER, BOOLEAN, Time }`): the first one of a type has the empty name, `""`; the others take the name of their type with a small initial (`boolean`, `time`), and a number when another component has that name (`time2`). So each can be found in an element and given in a dictionary; the same for those that `COMPONENTS OF` brings into a type. In XML the one with the empty name is the element named after its type (`<INTEGER>5</INTEGER>`), as an element can't be without a name.
* Tags: `[n]`, `[APPLICATION n]`, `[UNIVERSAL n]`, `[PRIVATE n]` with `EXPLICIT`/`IMPLICIT`, module default `EXPLICIT`/`IMPLICIT`/`AUTOMATIC TAGS` (tags on untagged CHOICE and ANY stay explicit, X.680 31.2.7).
* `IMPORTS` between the given modules, also of a name the other module imports in turn (`Asn1Module.Imports` names the module that defines it), and from a module named differently but with the same identifier (`FROM PKIX-CommonTypes { ... id-mod-pkixCommon-02(57) }` is from `PKIX-CommonTypes-2009`, which has that identifier), `Module.Type` and `Module.value` references; local definitions take precedence over built-in names (e.g. PKIX redefines `UTF8String`).
* Value assignments: `OBJECT IDENTIFIER` values (including references to other values and well-known names like `iso`, `member-body`) and `INTEGER` values are resolved.
* Constraints are kept as text (`Asn1Type.Constraint`), not checked.
* A set of values of a type (X.680 16.6), `Small INTEGER ::= { 1 | 2 | 3 }` or `CertCheckSet OBJECT IDENTIFIER ::= { id-a | id-b, ... }`: the type with the set as a constraint, `INTEGER (1 | 2 | 3)`.
* Information object classes, objects and object sets (X.681): they are read and kept in the schema, and decoding finds in them the type of a value from its identifier (chapter 12, "Types found in the object sets").
* A field of a class as a type: `EXTENSION.&id` is a value of the type of the field, `EXTENSION.&ExtnType` an open type. Table constraints (X.682), `({ObjectSet}{@component})`, and contents constraints, `OCTET STRING (CONTAINING Type)`.
* The classes every module has, `TYPE-IDENTIFIER` and `ABSTRACT-SYNTAX` (X.681 annexes A and B), other names for a class (`OTHER-NAME ::= TYPE-IDENTIFIER`), and `INSTANCE OF CLASS`: a SEQUENCE with the tag of EXTERNAL, of `type-id` and `value`, the value of the type an object set gives for `type-id` (`INSTANCE OF OTHER-NAME({KnownNames})`).
* Parameterized types (X.683): `SIGNED{ToBeSigned} ::= SEQUENCE { ... }` is read where it is used (`Certificate ::= SIGNED{TBSCertificate}`), with what is given for its parameters: a type, a value, an object, an object set or a class (`AlgorithmIdentifier{SIGNATURE-ALGORITHM, {SignatureAlgorithms}}`, where the first parameter stands for a class and governs the second).

An information object class describes the rows of a table, an information object is a row, and an object set is the table: in the modules of RFC 5912, the extensions a certificate can have, each with its identifier and the type of its value.

```csharp
var pkix = Asn1Schema.Parse(@"
    M DEFINITIONS ::= BEGIN
        EXTENSION ::= CLASS {
            &id        OBJECT IDENTIFIER UNIQUE,
            &ExtnType,
            &Critical  BOOLEAN DEFAULT {TRUE | FALSE}
        } WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id [CRITICALITY &Critical] }

        ext-KeyUsage EXTENSION ::= { SYNTAX KeyUsage IDENTIFIED BY { 2 5 29 15 } }
        ext-BasicConstraints EXTENSION ::= { SYNTAX BasicConstraints IDENTIFIED BY { 2 5 29 19 } }
        CertExtensions EXTENSION ::= { ext-KeyUsage | ext-BasicConstraints, ... }

        KeyUsage ::= BIT STRING { digitalSignature(0), keyCertSign(5) }
        BasicConstraints ::= SEQUENCE { cA BOOLEAN DEFAULT FALSE, pathLen INTEGER OPTIONAL }
    END");

Asn1Class extension = pkix.GetClass("EXTENSION");
foreach (Asn1ClassField field in extension.Fields)
{
    Console.WriteLine($"{field.Name}: {field.Kind}"); // id: FixedTypeValue, ExtnType: Type, Critical: ValueSet
}
bool unique = extension.GetField("&id")!.IsUnique;    // true: &id identifies the row
```

The kind of a field (`Asn1FieldKind`) is `Type` (`&Type`), `FixedTypeValue` (`&id OBJECT IDENTIFIER`), `VariableTypeValue` (`&value &Type`), `ValueSet` (`&Values INTEGER`), `VariableTypeValueSet` (`&Values &Type`), `Object` (`&algorithm ALGORITHM`) or `ObjectSet` (`&Algorithms ALGORITHM`).

An object is read with the `WITH SYNTAX` of its class, or as a list of fields (`{ &id { 2 5 29 15 }, &ExtnType KeyUsage }`) if the class has none. It gives a setting for each field it writes: a type, a value, an object or an object set, as the kind of the field says.

```csharp
Asn1Object keyUsage = pkix.GetObject("ext-KeyUsage");
string oid = keyUsage["id"]!.Value!.ObjectIdentifier!;       // "2.5.29.15"
Asn1Type type = keyUsage["ExtnType"]!.Type!.Resolve()!;      // the BIT STRING
bool given = keyUsage["Critical"] != null;                   // false: left out (the DEFAULT of the class is not copied)

Asn1ObjectSet extensions = pkix.GetObjectSet("CertExtensions");
Console.WriteLine(extensions);                               // { ext-KeyUsage | ext-BasicConstraints, ... }
Asn1Object? found = extensions.Find("id", "2.5.29.19");      // ext-BasicConstraints: the row with that identifier
Asn1Type? valueType = found?["ExtnType"]?.Type;              // BasicConstraints: the type of the value of that extension
```

`Objects` of a set has each object once, those of the sets it names included (`{ OtherSet | ext-a }`) and those other objects give for a field (`{ sa-rsa.&smimeCaps | ... }`). Sets are joined with `|` or `UNION`, taken in common with `^` or `INTERSECTION`, taken away with `EXCEPT`, and grouped with parentheses: `{ (All EXCEPT ext-a) ^ Critical }`. `{ ALL EXCEPT ext-a }` is every object of the class that has a name in the modules given, without `ext-a`; such a set is open (`IsExtensible`), because objects that are not known can be met too. Two objects are the same if they have the same value in the `UNIQUE` field of their class. A parameterized object or object set is read where it is used, as a parameterized type is: `Pick{THING:one, THING:Others} THING ::= { one | Others }`, used as `{ Pick{a, {Rest}} }`; `IsExtensible` says whether the set ends with `...`, or is written with `ALL EXCEPT`. Objects and sets can be written in place, inside a set or in a field of another object: their `Name` is null. OBJECT IDENTIFIER and INTEGER values are resolved (`ObjectIdentifier`, `Number`); a value set (`&Critical`) is kept as written.

A parameterized type is not a type by itself (`GetType("SIGNED")` doesn't find it): each use is a reference to the type read with those parameters, named after the parameterized type.

```csharp
var signed = Asn1Schema.Parse(@"
    M DEFINITIONS ::= BEGIN
        SIGNED{ToBeSigned} ::= SEQUENCE { toBeSigned ToBeSigned, algorithm OBJECT IDENTIFIER, signature BIT STRING }
        Bounded{INTEGER:max, Element} ::= SEQUENCE SIZE (1..max) OF Element
        Order ::= SIGNED{Bounded{3, UTF8String}}
    END");

Asn1Type order = signed.GetType("Order").Resolve()!;           // the SEQUENCE, with Name "SIGNED"
Asn1Type items = order.Components[0].Type.Resolve()!;          // SEQUENCE OF UTF8String
string? constraint = items.Constraint;                         // "SIZE (1..3)": the value given for max
```

The same type is read once for uses that give the same parameters, so a parameterized type can use itself (`List{T} ::= SEQUENCE { head T, tail List{T} OPTIONAL }`). Tags follow the module of the definition; what is given for a parameter is read in the module that gives it. Parameterized types that never stop expanding are refused (`Asn1SchemaException`).

A type written as a field of a class says so: `Asn1Type.ClassField` is the field, `ObjectSet` the object set of its table constraint, `DefinedBy` the component that identifies the object (`@component`), and `Contained` the type of a contents constraint.

Parameterized values and classes are read where they are used too. A parameterized value, `limit{INTEGER:n} INTEGER ::= n`, where a value stands alone: after `::=` and after `DEFAULT` (`count INTEGER DEFAULT limit{7}`); its INTEGER or OBJECT IDENTIFIER value is resolved like that of any other value. A parameterized class, `TYPED{T} ::= CLASS { &id INTEGER UNIQUE, &value T }`, as the class of an object or of an object set: `one TYPED{BOOLEAN} ::= { &id 1, &value TRUE }`. The class is read once for each way it is used, and objects of `TYPED{BOOLEAN}` and of `TYPED{INTEGER}` are of different classes. Without parameters they are not values or classes: `GetValue("limit")` and `GetClass("TYPED")` don't find them. A parameterized value is read inside the braces of an OBJECT IDENTIFIER value too: `{ 1 2 num{7} 8 }`, and first, `{ arc{3} 4 }`, where it can be an OBJECT IDENTIFIER the other components follow. A field of a parameterized class is a type like that of any other class: `TYPED{BOOLEAN}.&id`, `TYPED{BOOLEAN}.&value`.

Sets of values (X.683) are read as well. A parameter that is a set of values of a type, `OneOf{INTEGER:Values} ::= INTEGER (Values)`, takes a set in braces, `OneOf{{1 | 2 | 3}}`: where the parameter is written in a constraint, it stands for the set. A parameterized set of values, `UpTo{INTEGER:max} INTEGER ::= { 1..max }`, is the type with the set as a constraint, read for each use: `UpTo{10}` is `INTEGER (1..10)`. `CheckConstraints` checks both.

A selection type (X.680 30), `number < Pick`, is the type of that alternative of the CHOICE, with its tag and its constraints: a value of `number < Pick` is encoded as the alternative `number` of `Pick` is. `Asn1Type.ReferenceName` is the selection as written, and `Resolve()` gives the type.

`INSTANCE OF` wants an information object class, which can be a parameterized one (`INSTANCE OF TYPED{BOOLEAN}`). The name of a type, or a type written in place (`INSTANCE OF INTEGER`), is an error: `Asn1Schema.Parse` throws `Asn1SchemaException`. A class of a module that is not given is reported, as below.

Not supported, reported in `Asn1Schema.Diagnostics` without failing: MACRO. A `Type{...}` that is not understood, and a field of a class that is not there (`MISSING.&Type`, also in `INSTANCE OF MISSING`) or that is not a type or a value (`CLASS.&Set`, `CLASS.&object.&field`) become `Asn1TypeKind.OpenType`. A table constraint can name more components, which together say which object it is (`{@code, @version}`), and components of an outer type: `{@.id}` is of the innermost SEQUENCE or SET, each dot more goes one level out (`{@..header.kind}`), and without dots the nearest type that has the component is taken (`{@header.kind}`). `Asn1Type.DefinedBy` is the component when it is one alone, of the same type. Also skipped and reported: a class, an object or an object set that is not understood (the message says why), `ALL EXCEPT` in an object set, and object sets of a class that is not there. An object or a set that is named but not available is left out of the set or of the field that names it, and reported. Imports from modules that were not given are reported too: their type references have a null `Target`, and values depending on them have a null `ObjectIdentifier`/`Number`.

```csharp
foreach (Asn1Diagnostic d in schema.Diagnostics)
{
    Console.WriteLine(d); // Information object (set) Small is not supported: skipped. (module M, line 2, column 3)
}
```

Syntax errors, unknown types and invalid values throw `Asn1SchemaException`, with module, line and column. So do types or values nested more than 100 levels, and a CHOICE that is one of its own alternatives without a tag in between (`A ::= CHOICE { x A, y INTEGER }`: no data could tell the levels apart):

```csharp
Asn1Schema.Parse("M DEFINITIONS ::= BEGIN\n  T ::= SEQUENCE { a Unknown }\nEND");
// Asn1SchemaException: Type Unknown is not defined. (module M, line 2, column 22)
```

The parser is tested on the modules of RFC 5280 (X.509), RFC 5652 (CMS), RFC 4511 (LDAP), RFC 4120 (Kerberos) and RFC 3416 (SNMP), and on the modules of RFC 5911, RFC 5912 and RFC 6268 (CMS, S/MIME and PKIX written with information objects, parameterized types and table constraints: 34 modules, read together without a diagnostic), which are also given to the generator; with these a certificate and a signed message made by OpenSSL are decoded. These modules are test data only, not part of the package: copy them from [MiniBer.UnitTests/Asn1Modules](MiniBer.UnitTests/Asn1Modules) or from the RFCs, keeping the notices of their RFCs (see [MiniBer.UnitTests/Asn1Modules/README.md](MiniBer.UnitTests/Asn1Modules/README.md)).

### 12. Decoding with a schema

`Asn1Schema.Decode` reads data as a value of a type and gives an `Asn1Element`: named fields, typed values, and the node each value came from.

```csharp
// data: the order encoded in chapter 13.
Asn1Element order = shop.Decode(data, "Order", DecodeOptions.RequireDer);

long id = order["id"]!.Int64;                          // 42
string customer = order["customer"]!.Text;             // "Mario Rossi"
bool express = order["express"]!.Boolean;              // false, from the DEFAULT (IsDefault is true)
string? status = order["status"]!.NamedValue;          // "shipped" (Int32: 1)
foreach (Asn1Element item in order["items"]!.Items)
{
    Console.WriteLine($"{item["code"]!.Text} x{item["quantity"]!.Int32}"); // A-100 x2, B-200 x1
}
string? paidWith = order["payment"]!.Choice;            // "cash"
string code = order.Get("items")!.Items[1]["code"]!.Text; // "B-200"
```

`Decode` also takes an `Asn1Type` instead of the type name. `Decode(node, type)` decodes a node already decoded, e.g. one of the nodes `TryParseSubNodes` gave for the contents of an OCTET STRING; `Decode(node, type, options)` does it with `RequireDer`, `RequireCer` or `CheckConstraints`, for the rules that need the schema.

What an `Asn1Element` gives:

| Member | Meaning |
|--------|---------|
| `Name` | The component name, or the type name for the outermost element. |
| `Type`, `Definition`, `Kind` | The type at this position (with its tag), the resolved definition, its kind. |
| `Node` | The node the value came from, with its `Offset`. |
| `Value` | The value as an object: `bool`, `BigInteger` (INTEGER and ENUMERATED), `string`, `byte[]`, `BitString`, `DateTimeOffset`, a `Node` for ANY and open types; `null` for NULL and for constructed types. |
| `Boolean`, `Integer`, `Int32`, `Int64`, `Text`, `Bytes`, `Bits`, `ObjectIdentifier`, `Time` | The value, typed. The wrong one throws `InvalidOperationException`: `customer is UTF8String, not BOOLEAN.` `Int32` and `Int64` throw `Asn1ParseException` when the INTEGER in the data doesn't fit them. |
| `NamedValue`, `NamedBits` | The name of an INTEGER or ENUMERATED value; the names of the bits set in a BIT STRING. |
| `Fields`, `this[name]` | SEQUENCE and SET components; `this[name]` is `null` for a name that doesn't exist. |
| `Items` | SEQUENCE OF and SET OF elements. |
| `Choice`, `Chosen` | The name of the chosen CHOICE alternative and its element. |
| `IsDefault` | `true` for an absent component given with its DEFAULT value. |
| `DefinedValue` | The value decoded with the type found for it: of an ANY DEFINED BY or an open type, and the value inside an OCTET STRING with `CONTAINING` (see below). |
| `UnknownExtensions` | Components of later versions of the type, as nodes. |
| `Get("a.b.c")` | An element by path; `null` if a step is missing. CHOICE alternatives are steps too: `order.Get("payment.cash")`. |

`Text` also works on time types, giving the encoded text (`20600101000000Z`). `ToString()` gives the whole value in a notation close to ASN.1, for logs and debugging; an INTEGER longer than 64 octets is written as its size (`<INTEGER, 300000 bytes>`).

* Tags: explicit and implicit tags of the schema are applied and checked, also through references; untagged CHOICE values are matched by tag. SEQUENCE, SET, SEQUENCE OF and SET OF values must be constructed, also under an implicit tag.
* OPTIONAL and DEFAULT: an absent OPTIONAL component is not in `Fields` (`this[name]` gives `null`); an absent DEFAULT component is given with its default value and `IsDefault`. The value is the one written in the module: a BOOLEAN, a number or a named number, an OBJECT IDENTIFIER, a string, the bits of a BIT STRING (digits or names), the bytes of an OCTET STRING, a REAL (`0`, `3.14`, `1.5E3`, `PLUS-INFINITY`, `{ mantissa 5, base 10, exponent -1 }`), and the values with other values inside: a SEQUENCE or SET (`{ x 1, y 2 }`), a list (`{ 1, 2, 3 }`), a CHOICE (`flag : TRUE`), also given by the name of a value of the module (`origin`). For a REAL and for the values with values inside, the element is read from a node built from the value, so it has `Fields`, `Items`, `Chosen` and `Node` as one in the data; a value equal to it is not written by `Encode`, and is refused by `RequireDer`. A DEFAULT that is not a value of its type gives an element without a value.
* Extensions: components and CHOICE alternatives of later versions are kept (`UnknownExtensions`, a `Chosen` with a null `Choice`) and encoded back.
* ENUMERATED: a value that is not one of the items throws, unless the type is extensible (`...`): then it is kept, with a null `NamedValue`.
* Errors name the path of the value, e.g. `Order: component customer ([1] IMPLICIT UTF8String) is missing (offset 0).`

**Strict rules.** With `RequireDer`/`RequireCer`, the rules that need the schema are checked too: contents of implicitly tagged values, DEFAULT values not encoded, named-bit BIT STRINGs without trailing zero bits (unless a SIZE constraint applies), SET components in tag order and SET OF components in encoding order, also under implicit tags (e.g. CMS `signedAttrs`). An INTEGER must also be within its value range: `INTEGER (1..1000)` rejects 5000 with `the INTEGER is out of the range (1..1000)`. Only single ranges are interpreted, with numbers, `MIN`, `MAX` or INTEGER value references as bounds, at the position and through references; extensible ranges (`(1..10, ...)`), unions and the other constraints are not.

```csharp
// S ::= SEQUENCE { a INTEGER, b BOOLEAN DEFAULT FALSE }, AUTOMATIC TAGS, with b written as FALSE.
schema.Decode([0x30, 0x06, 0x80, 0x01, 0x01, 0x81, 0x01, 0x00], "S", DecodeOptions.RequireDer);
// Asn1ParseException: S.b: Not valid DER: a value equal to the DEFAULT must not be encoded (11.5) (offset 5).
```

**Constraints.** `DecodeOptions.CheckConstraints` checks the values against the constraints of their types, with or without a strict option:

```csharp
// Key ::= OCTET STRING (SIZE (16)), given 2 octets.
schema.Decode(data, "Key", DecodeOptions.CheckConstraints);
// Asn1ParseException: Key: the size 2 is not allowed by the constraint (SIZE (16)) (offset 0).
```

| Constraint | Example | Checked on |
|------------|---------|------------|
| Single values and ranges | `(1..10)`, `(0 <.. 10)`, `("yes" \| "no")`, `(TRUE)` | INTEGER, character strings, BOOLEAN |
| SIZE | `(SIZE (16))`, `SEQUENCE (SIZE (1..5)) OF` | Octets, bits, characters, elements |
| Permitted alphabet | `(FROM ("A".."Z" \| "0".."9"))` | Every character of a string |
| Inner subtyping | `(WITH COMPONENT (0..9))`, `(WITH COMPONENTS { ..., age (18..MAX) PRESENT, email ABSENT })` | Elements of a list; components of a SEQUENCE, SET or CHOICE |
| Contained subtype | `(Small)`, `(INCLUDES Small \| 100..MAX)` | The constraints of the other type |
| Set arithmetic | `(1 \| 3 \| 5..7)`, `(SIZE (2..4) ^ FROM ("A".."Z"))`, `(10..19 EXCEPT 13)`, `(ALL EXCEPT 0)` | Unions, intersections, exclusions |

* Bounds and single values can be numbers, strings of one character, `MIN`, `MAX`, the named numbers of the type or the items of the ENUMERATED (`Level (low..mid)`, `Color (red | green)`), and the names of INTEGER or OBJECT IDENTIFIER values; a named number comes before a value with the same name. Constraints written at the position and at the types it refers to are all checked.
* The message says what was not allowed: `Plate: the character '1' is not allowed by the constraint (SIZE (2..4) ^ FROM ("A".."Z"))`.
* Only a definite violation rejects a value. What can't be decided is accepted: values outside the root of an extensible constraint (`(1..10, ...)`: they may come from a later version), `PATTERN`, user-defined (`CONSTRAINED BY`), contents (`CONTAINING`) and table constraints, and any text the parser doesn't understand.
* Generated classes take the option too: `Order.Decode(data, DecodeOptions.CheckConstraints)`. Without a schema (`Decoder.Decode`) it has no effect.
* When encoding, the same check is asked with a fourth argument: `schema.Encode("Order", value, EncodingRules.Der, checkConstraints: true)` throws `ArgumentException` for a value its constraints don't allow.

**REAL.** `Real` reads a REAL as a `double`: `element["weight"]!.Real` (`Value` is the node of the REAL). With `RequireDer` or `RequireCer` its encoding must be the canonical one: base 2, an odd mantissa, the exponent in the fewest octets.

**DATE, TIME-OF-DAY, DATE-TIME.** Their value is the text (`Text`); `Time` reads a DATE (at midnight) and a DATE-TIME as a `DateTimeOffset` with offset 0, and `TimeOfDay` a TIME-OF-DAY as a `TimeSpan`. The digits are read with or without the separators of the value notation (`1985-11-06` or `19851106`). To encode them, give the text. DURATION is text only.

**ANY DEFINED BY.** Without more information, an ANY value stays a node (`Value` is a `Node`). Pass `definedBy`, a table from the value of the identifying component (an OBJECT IDENTIFIER, or an INTEGER as text) to a type, to decode it:

```csharp
Asn1Schema alg = Asn1Schema.Parse(@"A DEFINITIONS ::= BEGIN
    AlgorithmIdentifier ::= SEQUENCE { algorithm OBJECT IDENTIFIER, parameters ANY DEFINED BY algorithm OPTIONAL }
    Curve ::= OBJECT IDENTIFIER
END");

var parameters = new Dictionary<string, Asn1Type>
{
    ["1.2.840.10045.2.1"] = alg.GetType("Curve"), // id-ecPublicKey: the parameters are a curve
};

Asn1Element a = alg.Decode(data, "AlgorithmIdentifier", definedBy: parameters);
string curve = a["parameters"]!.DefinedValue!.ObjectIdentifier; // "1.2.840.10045.3.1.7"
```

**Types found in the object sets.** Modules written with information objects (as those of RFC 5912) say themselves which type goes with which identifier: no table is needed. The value of an open type with a table constraint is decoded with the type the object set gives for the identifying component, and so is the value inside an `OCTET STRING (CONTAINING ...)`:

```csharp
Asn1Schema pkix = Asn1Schema.Parse(@"M DEFINITIONS ::= BEGIN
    EXTENSION ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &ExtnType }
        WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id }
    Extension ::= SEQUENCE {
        extnID     EXTENSION.&id({CertExtensions}),
        critical   BOOLEAN DEFAULT FALSE,
        extnValue  OCTET STRING (CONTAINING EXTENSION.&ExtnType({CertExtensions}{@extnID}))
    }
    ext-BasicConstraints EXTENSION ::= { SYNTAX BasicConstraints IDENTIFIED BY { 2 5 29 19 } }
    CertExtensions EXTENSION ::= { ext-BasicConstraints, ... }
    BasicConstraints ::= SEQUENCE { cA BOOLEAN DEFAULT FALSE, pathLenConstraint INTEGER (0..MAX) OPTIONAL }
END");

Asn1Element extension = pkix.Decode(data, "Extension");
string id = extension["extnID"]!.ObjectIdentifier;                 // "2.5.29.19"
byte[] bytes = extension["extnValue"]!.Bytes;                      // the OCTET STRING, as always
bool ca = extension["extnValue"]!.DefinedValue!["cA"]!.Boolean;    // the BasicConstraints inside it
```

`Value` (and `Bytes`) is what it was: the node of an open type, the bytes of an OCTET STRING. `DefinedValue` is the value read with the type found, or null when there is none: an identifier the set doesn't have, an object without that type. The same holds for `values SET OF ATTRIBUTE.&Type({Set}{@type})` (each item has its `DefinedValue`), for a contents constraint with a plain type (`OCTET STRING (CONTAINING BasicConstraints)`, also on a BIT STRING of whole octets), and inside parameterized types (`Extensions{{CertExtensions}}`). A `definedBy` table given to `Decode` is asked first, also for open types.

`FromJson` and `FromXml` read these values back: the type is found the same way, from the identifying component, wherever it is in the text. Where a value is expected, the hexadecimal digits of an encoding are still read (in JSON, when the type has no values that are strings: there a string is the value).

A value that is not of the type found doesn't stop decoding: `DefinedValue` stays null. With `DecodeOptions.CheckConstraints` it is an error, as is an identifier that is not in an object set without `...`. Contents constraints inside one another are followed for 16 levels.

**With the dynamic keyword.** `AsDynamic()` gives the same value for C# `dynamic`: components are read as members, and give plain values instead of elements.

```csharp
dynamic order = shop.Decode(data, "Order").AsDynamic()!;

int id = order.id;                        // 42
string customer = order.customer;         // "Mario Rossi"
bool express = order.express;             // false, from the DEFAULT
string status = order.status;             // "shipped": an ENUMERATED is the name of its item
foreach (dynamic item in order.items)     // a List
{
    Console.WriteLine($"{item.code} x{item.quantity}");
}
string? paidWith = order.payment?.Choice; // "cash"; order.payment is null when absent
```

| ASN.1 | Value |
|-------|-------|
| SEQUENCE, SET, CHOICE | `Asn1Dynamic`: a member per component or alternative |
| SEQUENCE OF, SET OF | `List<object?>` of the values |
| INTEGER | `int` when it fits, else `long`, else `BigInteger`: assigning it to an `int`, a `long` or a `BigInteger` works whenever the value fits |
| ENUMERATED | The name of the item (`string`); the number for an item of a later version |
| BOOLEAN, NULL | `bool`, `Asn1Null.Value` |
| Character strings, OBJECT IDENTIFIER, RELATIVE-OID | `string` |
| OCTET STRING | `byte[]` |
| BIT STRING | `BitString`; with named bits, the `List<string>` of the bits set |
| UTCTime, GeneralizedTime | `DateTimeOffset` |
| REAL | `double` |
| ANY, open types | A `Node`, or the decoded value with a `definedBy` table or an object set of the schema |

* A name that is not a C# identifier is written with an underscore for the hyphen, or as the generated classes spell it: `ship-to` is `order.ship_to`, `order.shipTo` or `order.ShipTo`.
* An absent OPTIONAL component is `null`, and so is a CHOICE alternative that was not chosen. A name that is not a component of the type throws `RuntimeBinderException`: a typo is an error, not an absent value.
* `Asn1Dynamic` has two members of its own: `Choice`, the name of the chosen alternative of a CHOICE, and `Element`, the `Asn1Element` behind it (to encode the value again, or to reach the node and the type).
* This part is optional, and has a cost: nothing is checked at compile time, and `dynamic` doesn't work in applications published with Native AOT (the compiler warns, IL3050, where `AsDynamic()` is called). On .NET Framework the project needs a reference to `Microsoft.CSharp`, as for any use of `dynamic`. The rest of the library doesn't depend on it.

**A real example: an X.509 certificate**, with the RFC 5280 modules:

```csharp
Asn1Schema pkix = Asn1Schema.Parse(
    File.ReadAllText("PKIX1Explicit88.asn"),
    File.ReadAllText("PKIX1Implicit88.asn"));

Asn1Element certificate = pkix.Decode(cert.RawData, "Certificate", DecodeOptions.RequireDer);

int version = certificate.Get("tbsCertificate.version")!.Int32;                    // 2 (NamedValue: "v3")
DateTimeOffset notAfter = certificate.Get("tbsCertificate.validity.notAfter")!.Time; // through the Time CHOICE
foreach (Asn1Element extension in certificate.Get("tbsCertificate.extensions")!.Items)
{
    string id = extension["extnID"]!.ObjectIdentifier;
    bool critical = extension["critical"]!.Boolean;                                // FALSE if absent (IsDefault)
}
```

Values of open types (information object fields: see "Types found in the object sets" below), of types from modules not given, of EXTERNAL and EMBEDDED PDV are kept as nodes. The other constraints are checked with `DecodeOptions.CheckConstraints` (below), and when encoding only if asked. The character sets of PrintableString, IA5String and the like are checked only with `RequireDer`/`RequireCer` (chapter 6), also under implicit tags. An OPTIONAL ANY or open type followed by other components takes the next value, whatever its tag.

### 13. Encoding with a schema

`Asn1Schema.Encode` writes a value of a type from plain .NET values, with the tags, the order and the rules of the schema:

```csharp
byte[] der = shop.Encode("Order", new Dictionary<string, object?>
{
    ["id"] = 42,
    ["customer"] = "Mario Rossi",
    ["status"] = "shipped",                           // or 1
    ["items"] = new[]
    {
        new Dictionary<string, object?> { ["code"] = "A-100", ["quantity"] = 2 },
        new Dictionary<string, object?> { ["code"] = "B-200", ["quantity"] = 1 },
    },
    ["payment"] = new Asn1Choice("cash", Asn1Null.Value),
    // express is left out: absent, so FALSE, its DEFAULT
});
// 30 31 80 01 2A 81 0B 4D 61 72 69 6F 20 52 6F 73 73 69 83 01 01 A4 18 30 0A 80 05 41 2D 31 30 30 81 01 02 30 0A ...
```

| ASN.1 type | .NET value |
|------------|------------|
| SEQUENCE, SET | `IDictionary<string, object?>` of component names (or `Asn1Fields`, below) |
| SEQUENCE OF, SET OF | Any `IEnumerable` of the element values |
| CHOICE | `new Asn1Choice("alternative", value)` |
| BOOLEAN | `bool` |
| INTEGER, ENUMERATED | Any integer type or `BigInteger`; or the name of a named number (`"shipped"`) |
| NULL | `Asn1Null.Value` |
| BIT STRING | `BitString`, `byte[]`; with named bits, also the names of the bits set (`new[] { "read", "exec" }`) |
| OCTET STRING | `byte[]`; with `CONTAINING`, also the value of the type inside it (encoded with DER) |
| OBJECT IDENTIFIER, RELATIVE-OID, character strings | `string` |
| UTCTime, GeneralizedTime | `DateTimeOffset`, or `DateTime` (taken as UTC if its `Kind` is unspecified) |
| REAL | `double`, `float`, `decimal`, `int`, `long`; or a `Node` |
| ANY, open types, EXTERNAL... | A `Node`, or the encoded bytes; for an open type whose type an object set gives, also a value of that type |
| Any type | A value read with `AsDynamic()` |
| Any type | An `Asn1Element` decoded before |

Absent OPTIONAL components are left out of the dictionary (or given as `null`). DEFAULT components can be left out too; a value equal to the DEFAULT is not written (X.690 11.5). For a BIT STRING without named bits, trailing zero bits are part of the value: `'1010'B` is not the DEFAULT `'101'B`. A BIT STRING with named bits is always written without trailing zero bits (11.2.2), whether it is given as bit names, a `BitString` or `byte[]`: `new[] { "read", "exec" }` and `new BitString([0xA0], 0)` both give `03 02 05 A0`. With a SIZE constraint the bits are written as given, because the constraint can require trailing zeros. A missing required component, an unknown named number or an invalid value throw `ArgumentException`, naming the path: `Order: component customer is missing.`

`Encode` also takes an `Asn1Type`, a third argument for the rules (`shop.Encode("Item", value, EncodingRules.Cer)`) and a fourth to check the constraints of the schema before encoding (`checkConstraints: true`, chapter 12).

**From dynamic values.** A SEQUENCE or SET can also be an `ExpandoObject` (it is a dictionary of its members), so a value can be built with `dynamic`, and values read with `AsDynamic()` can be put in it:

```csharp
dynamic item = new ExpandoObject();
item.code = "A-100";
item.quantity = 2;

dynamic order = new ExpandoObject();
order.id = 42;
order.customer = "Mario Rossi";
order.status = "shipped";
order.items = new List<object> { item };

byte[] der = shop.Encode("Order", (object)order);
```

Keys that are not ASN.1 names are matched as in chapter 12: `ship_to`, `shipTo` and `ShipTo` are `ship-to`; a key that matches no component throws `ArgumentException`. A CHOICE can be a dictionary or an `ExpandoObject` with one member, the alternative. Anonymous types (`new { id = 42 }`) are not accepted: reading them needs reflection.

**JSON.** `ToJson` writes a value with the JSON Encoding Rules (JER, X.697), and `FromJson` reads it back: a way to show ASN.1 values, to store them as text, or to exchange them with systems that speak JSON.

```csharp
Asn1Element order = shop.Decode(der, "Order");

string json = shop.ToJson(order);
// {"id":42,"customer":"Mario Rossi","status":"shipped","items":[{"code":"A-100","quantity":2},{"code":"B-200","quantity":1}],"payment":{"cash":null}}

Asn1Element back = shop.FromJson(json, "Order");
byte[] again = shop.Encode(back);                       // the same bytes as der

string fromValues = shop.ToJson("Item", new Dictionary<string, object?> { ["code"] = "C-1", ["quantity"] = 3 }, indented: true);
```

| ASN.1 | JSON |
|-------|------|
| SEQUENCE, SET | An object; absent components, and those with their DEFAULT value, are left out |
| SEQUENCE OF, SET OF | An array |
| CHOICE | An object with one member, the alternative: `{"cash":null}` |
| BOOLEAN, NULL | `true`, `false`, `null` |
| INTEGER | A number, of any size |
| REAL | A number, with the shortest digits that give it back (the same on every framework); `"INF"`, `"-INF"`, `"NaN"` and `"-0"` for the special values |
| ENUMERATED | The name of the item: `"shipped"` (the number, for an item of a later version) |
| OBJECT IDENTIFIER, character strings, time types | A string: `"1.2.840.113549"`, `"20261130100000Z"` |
| OCTET STRING | Hexadecimal digits: `"01AB"`; with `CONTAINING`, the value inside it, when it is one of the type |
| BIT STRING | With a size fixed by a constraint, hexadecimal digits; otherwise `{"value":"A0","length":3}` |
| ANY, open types | The value, if a type was found for it (a `definedBy` table, or an object set of the schema); otherwise the hexadecimal digits of its BER encoding |

* `FromJson(json, type, DecodeOptions.CheckConstraints)` also checks the constraints of the schema.
* Text that is not JSON, or not a value of the type, throws `Asn1ParseException`, with the path and the position: `Item.quantity: an integer expected, found a string (position 27).` Nesting is limited to 64 levels.
* A value without its type has no JSON form in X.697: the hexadecimal BER encoding used for it here is this library's own choice, read back by `FromJson`. Components of a later version of an extensible type are left out of the JSON, and skipped when reading.
* The JSON reader and writer are part of the library: no dependency, and nothing that Native AOT or trimming can't handle.

**XML.** `ToXml` and `FromXml` do the same with the basic XML Encoding Rules (BASIC-XER, X.693):

```csharp
string xml = shop.ToXml(order);
// <Order><id>42</id><customer>Mario Rossi</customer><status><shipped/></status><items><Item><code>A-100</code><quantity>2</quantity></Item>...</items><payment><cash/></payment></Order>

Asn1Element back = shop.FromXml(xml, "Order");
```

| ASN.1 | XML |
|-------|-----|
| The value itself | An element named after its type: `<Order>` |
| SEQUENCE, SET | An element per component, named after it; absent components, and those with their DEFAULT value, are left out |
| SEQUENCE OF, SET OF | An element per item, named after its type (`<Item>`, `<INTEGER>`) or after the identifier written before the type |
| CHOICE | The element of the alternative: `<payment><cash/></payment>` |
| BOOLEAN, ENUMERATED | An empty element: `<true/>`, `<shipped/>` |
| NULL | An element without contents: `<note/>` |
| INTEGER | A number; a named number, an empty element with its name: `<high/>` |
| REAL | A number, with the shortest digits that give it back; `<PLUS-INFINITY/>`, `<MINUS-INFINITY/>`, `<NOT-A-NUMBER/>` |
| BIT STRING, OCTET STRING | Binary digits (`101`), hexadecimal digits (`01AB`); an OCTET STRING with `CONTAINING`, the value inside it as an element named after its type |
| OBJECT IDENTIFIER, character strings, time types | Text |
| ANY, open types | As for JSON: the value, as an element named after its type, or the hexadecimal digits of its BER encoding |

* In a SEQUENCE OF or SET OF, a BOOLEAN, an ENUMERATED, a NULL and a CHOICE are not wrapped in an element of their type, because their value already is one: `<flags><true/><false/></flags>`.
* `FromXml` also reads the forms other encoders write: `true` and `false` as text, an ENUMERATED item as text, a named number as its number, named bits as empty elements. Components can come in any order; comments and processing instructions are skipped; a DTD is refused.
* Invalid XML, or XML that is not a value of the type, throws `Asn1ParseException` with the path and the line. The checks of `FromJson` apply: `CheckConstraints`, 64 levels of nesting.
* Only BASIC-XER: the encoding instructions of EXTENDED-XER are not supported. Strings can't hold the characters XML 1.0 can't (most control characters): `ToXml` throws `ArgumentException` for them.

**Changing a decoded value.** Elements are read-only. Give `Encode` a dictionary that mixes decoded elements and new values:

```csharp
Asn1Element order = shop.Decode(der, "Order");

byte[] changed = shop.Encode("Order", new Dictionary<string, object?>
{
    ["id"] = order["id"],
    ["customer"] = "Anna Bianchi",                    // the new value
    ["status"] = order["status"],
    ["items"] = order["items"],
});

byte[] same = shop.Encode(order);                    // a decoded element, encoded again
```

`Encode(element)` builds the encoding from the values, so it is canonical for the rules: a DEFAULT value written out in BER doesn't come back. For a byte-for-byte copy of BER data, use `Encoder.Encode(element.Node, EncodingRules.Ber)`.

**Keeping extensions.** An extensible type (`...`) decoded with an older version of the schema keeps the newer components in `UnknownExtensions`. `Encode(element)` writes them back; to write them with changed values, use `Asn1Fields`, a dictionary that carries them:

```csharp
Asn1Element old = shop.Decode(dataFromANewerVersion, "Order"); // old.UnknownExtensions: the unknown "note" component

var fields = new Asn1Fields
{
    ["id"] = 8,
    ["customer"] = old["customer"],
    ["status"] = old["status"],
    ["items"] = old["items"],
};
fields.UnknownExtensions.AddRange(old.UnknownExtensions); // written after the known components

byte[] updated = shop.Encode("Order", fields);           // the newer version still reads its "note"
```

**Nodes from values.** `ToNode(type, value)` builds the node instead of the bytes, to nest it in nodes built by hand:

```csharp
Node item = shop.ToNode(shop.GetType("Item"), new Dictionary<string, object?> { ["code"] = "C-1", ["quantity"] = 3 });
byte[] both = Encoder.Encode(Node.Sequence(item, Node.Null())); // 30 0C 30 08 80 03 43 2D 31 81 01 03 05 00
```

### 14. Generated C# classes

The package includes a source generator: add ASN.1 modules to a project as `AdditionalFiles` (`.asn` or `.asn1`), and it generates a C# class for each type at compile time.

```xml
<ItemGroup>
  <PackageReference Include="MiniBer" Version="4.5.0" />
  <AdditionalFiles Include="Schemas\*.asn" />
</ItemGroup>
<PropertyGroup>
  <!-- Optional: the namespace of the generated classes (default: RootNamespace + ".Asn1"). -->
  <MiniBerNamespace>MyApp.Asn1</MiniBerNamespace>
</PropertyGroup>
```

The generator needs the .NET 8 SDK (8.0.100) or Visual Studio 17.8, or later; the project itself can target any of the supported frameworks. All the modules in `AdditionalFiles` are parsed together, so they can import from each other.

Each module gets a namespace (`MyApp.Asn1.Shop`), with:

* a class per SEQUENCE, SET and CHOICE, with `static Decode(byte[] data, DecodeOptions options = None)`, `static Decode(data, options, maxDepth, maxNodes)` (the limits of chapter 8), `Encode(EncodingRules rules = Der)`, and `ToJson`/`FromJson` and `ToXml`/`FromXml` for the JSON and XML forms of chapter 13;
* an enum per ENUMERATED and per BIT STRING with named bits;
* a static class named after the module (`ShopModule`) with the OBJECT IDENTIFIER values as `const string`, the INTEGER values as `const long`, and `Decode...`/`Encode...` methods for every type, also those that have no class (`ShopModule.EncodeStatus(Status.Delivered)`).

With `Shop.asn` from chapter 11:

```csharp
using MyApp.Asn1.Shop;

var order = new Order
{
    Id = 42,
    Customer = "Mario Rossi",
    Status = Status.Shipped,
    Items = [new Item { Code = "A-100", Quantity = 2 }, new Item { Code = "B-200", Quantity = 1 }],
    Payment = new Payment { Cash = Asn1Null.Value },
};

byte[] der = order.Encode();                         // the same bytes as shop.Encode in chapter 13
Order back = Order.Decode(der, DecodeOptions.RequireDer);
string id = ShopModule.IdShop;                       // "1.2.380.1"
```

A required SEQUENCE OF or SET OF (`Items`) starts as an empty list, so `Items = { ... }` and `order.Items.Add(...)` work as well as `Items = [...]`; an OPTIONAL one starts as `null`, which means absent. The other required components of reference types (`Customer`) start as `null` and must be set.

| ASN.1 | C# |
|-------|----|
| SEQUENCE, SET | `sealed partial class`, a property per component (nullable if OPTIONAL; DEFAULT values as initial values) |
| CHOICE | `sealed partial class` with `Choice` (an enum of the alternatives) and a nullable property per alternative: setting one chooses it |
| SEQUENCE OF, SET OF | `List<T>` |
| ENUMERATED | `enum : long` |
| BIT STRING with named bits | `[Flags] enum : ulong`; a bit that is set and has no name is kept as its value (`(Rights)(1UL << 5)`) |
| BOOLEAN, NULL | `bool`, `Asn1Null` |
| INTEGER | `int` or `long` when a range constraint fits (also with value references, e.g. `(0..maxInt)`), otherwise `BigInteger`: `id INTEGER (0..4294967295)` is `long`, `quantity INTEGER (1..1000)` is `int` |
| OCTET STRING, BIT STRING | `byte[]`, `BitString` |
| OBJECT IDENTIFIER, RELATIVE-OID, character strings | `string` |
| UTCTime, GeneralizedTime | `DateTimeOffset` |
| REAL | `double` |
| ANY, open types, types of modules not given, EXTERNAL | `Node` |
| Parameterized types (`Pair{BOOLEAN}`) | A class for each way the type is used; the same parameters give the same class. A type that is such a use gives the class its name, with `Decode` and `Encode`: `Certificate ::= SIGNED{TBSCertificate}` is `Certificate`. Otherwise the class is beside the types of the module that uses it, named after the parameterized type and what is given for its parameters: `PairBoolean`, `PairUTF8String`, `AlgorithmIdentifierSignatureAlgorithms`, `DirectoryStringUbName`; a set written in place has no name, and the class takes that of the ASN.1 class (`AlgorithmIdentifierDigestAlgorithm`) or a number (`Extension2`) |
| Open types whose type an object set gives, OCTET STRING with `CONTAINING` | `Node` and `byte[]`, as they are encoded, and one more read-only property with the value as it was decoded, named after the first with `Decoded`: `extension.ExtnValueDecoded`. Its type is the one the schema says for a contents constraint with a plain type (`OCTET STRING (CONTAINING Level)` gives a `Level?`); for a type found in an object set it depends on the data, and the property is an `object?` to cast: `(BasicConstraints)extension.ExtnValueDecoded!`. A list of such values (`values SET OF ATTRIBUTE.&Type(...)`) gives a `List<object?>`. The property is null if no type was found, or if the object was not decoded; it is not used to encode: set the first one, e.g. `extension.ExtnValue = basicConstraints.Encode()` |

Names follow C#: `tbsCertificate` becomes `TbsCertificate`, `KDC-REQ` becomes `KDCREQ`, `id-shop` becomes `IdShop`; a name already taken gets a number (`Name2`): a CHOICE alternative called `none` becomes `None2`, because `Alternatives.None` means that nothing is chosen.

**Values out of their types.** `Decode` throws `Asn1ParseException` when an INTEGER doesn't fit the `int` or `long` of its property, when an ENUMERATED is not one of the items (an extensible ENUMERATED keeps it, as an enum value without a name), and when a BIT STRING with named bits has a bit set after the first 64, which its enum can't hold. A value that fits the property but is out of its range, such as 5000 for `INTEGER (1..1000)`, is rejected only with `DecodeOptions.RequireDer` or `RequireCer`. `Encode` doesn't check ranges.

**CHOICE.** `Choice` says which alternative is set (`None` if none is); setting an alternative chooses it and clears the others; setting the chosen one to `null` goes back to `None`.

```csharp
var payment = new Payment { Card = [0x01, 0x02] }; // Choice: Payment.Alternatives.Card
payment.Cash = Asn1Null.Value;                     // Choice: Cash; Card is now null
payment.Cash = null;                               // Choice: None
```

**Extensions.** Classes of extensible types (with `...`) keep what later versions add: SEQUENCE and SET classes in `UnknownExtensions`, CHOICE classes in `UnknownAlternative`; both are encoded back.

**Inner types.** A CHOICE or SEQUENCE written inside a component becomes a nested class, named after the component (`LDAPMessage.ProtocolOpChoice`). Components included with `COMPONENTS OF` are copies, so their inner types are generated again in each class: `BindResponse.ResultCodeKind` and `LDAPResult.ResultCodeKind` are different enums. OCTET STRINGs implicitly tagged as a string type, as in 1988 modules (`UTF8String ::= [UNIVERSAL 12] IMPLICIT OCTET STRING`), are `string`.

**Adding members.** The classes are `partial`, so they can be extended in the same namespace:

```csharp
namespace MyApp.Asn1.Shop
{
    public sealed partial class Order
    {
        public string Summary() => $"#{Id} {Customer}, {Items.Count} items";
    }
}
```

**A real example: an X.509 certificate**, with the RFC 5280 modules as `AdditionalFiles`:

```csharp
using MyApp.Asn1.PKIX1Explicit88;
using MyApp.Asn1.PKIX1Implicit88;

Certificate certificate = Certificate.Decode(cert.RawData, DecodeOptions.RequireDer);
DateTimeOffset notAfter = certificate.TbsCertificate.Validity.NotAfter.UtcTime!.Value;
foreach (Extension extension in certificate.TbsCertificate.Extensions!)
{
    if (extension.ExtnID == PKIX1Implicit88Module.IdCeKeyUsage)
    {
        KeyUsage usage = PKIX1Implicit88Module.DecodeKeyUsage(extension.ExtnValue); // DigitalSignature, KeyCertSign
    }
}

var keyUsage = new Extension
{
    ExtnID = PKIX1Implicit88Module.IdCeKeyUsage,
    ExtnValue = PKIX1Implicit88Module.EncodeKeyUsage(KeyUsage.DigitalSignature | KeyUsage.KeyCertSign),
};
byte[] der = keyUsage.Encode(); // 30 0B 06 03 55 1D 0F 04 04 03 02 02 84
```

**Diagnostics.** Problems in the modules are reported by the compiler, at the line of the `.asn` file:

| Id | Severity | Meaning |
|----|----------|---------|
| MBG001 | Error | ASN.1 error: syntax, unknown type, invalid value. |
| MBG002 | Warning | Construct not supported (parameterization, table constraints...), or an import from a module not given. |
| MBG003 | Warning | Part of a type not generated, e.g. two components without a name that `COMPONENTS OF` brings into one type. |
| MBG900 | Error | The generator itself failed: please report it. |

An expected MBG002 (a module imported but not needed) can be silenced with `<NoWarn>$(NoWarn);MBG002</NoWarn>`.

The classes are generated from the modules embedded in the assembly, and decode and encode through `Asn1Schema`: they follow the same rules as chapters 12 and 13.

**Referencing the generator from source.** With the package, nothing else is needed. When building against the MiniBer repository instead (`ProjectReference`), reference the generator as an analyzer and make the namespace properties visible to it, as `MiniBer.UnitTests` does:

```xml
<ItemGroup>
  <ProjectReference Include="..\MiniBer\MiniBer.csproj" />
  <ProjectReference Include="..\MiniBer.Generator\MiniBer.Generator.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <CompilerVisibleProperty Include="MiniBerNamespace" />
  <CompilerVisibleProperty Include="RootNamespace" />
</ItemGroup>
```

### 15. Platforms, AOT and trimming

The package targets .NET 10, 8 and 6, and .NET Framework 4.7.2 and 4.6.2, with no dependencies. The same API is available on all of them.

* **Native AOT** (.NET 8 and 10): the library is marked AOT compatible, and nothing uses reflection, generated classes included. The one exception is `Asn1Element.AsDynamic()`, for the `dynamic` keyword: it is marked as not AOT and not trimming safe, so the compiler warns only where it is called.
  The examples publish as a Native AOT executable that checks its own output: see "Examples and tests".
* **Trimming** (.NET 6 and later): the library is marked trimmable and passes the trim analyzer.
* **Debugging**: the PDBs are embedded in the assemblies, with the sources; from 2.0.3 they also carry Source Link, so a debugger can step into the MiniBer sources on GitHub.

## API Reference

### Object MiniBer.Decoder
| Method | Return type | Description |
|--------|-------------|-------------|
| `Decode(byte[] data, DecodeOptions decodeOptions, int maxDepth, int maxNodes)` | `Nodes` | Decodes `data`, limiting nesting to `maxDepth` levels and the nodes, inner ones included, to `maxNodes`. |
| `Decode(byte[] data, DecodeOptions decodeOptions, int maxDepth)` | `Nodes` | Same as `Decode(data, decodeOptions, maxDepth, NoNodeLimit)`. |
| `Decode(byte[] data, int offset, int count, DecodeOptions decodeOptions[, int maxDepth, int maxNodes])` | `Nodes` | Decodes a part of an array. |
| `Decode(ReadOnlyMemory<byte> data, DecodeOptions decodeOptions[, int maxDepth, int maxNodes])` | `Nodes` | Decodes a block of memory (.NET 6 and later). |
| `Decode(byte[] data, DecodeOptions decodeOptions)` | `Nodes` | Same as `Decode(data, decodeOptions, DefaultMaxDepth)`. |
| `Decode(byte[] data)`                              | `Nodes` | Same as `Decode(data, DecodeOptions.None)`. |

| Field | Value | Description |
|-------|-------|-------------|
| `DefaultMaxDepth` | `64` | Default maximum nesting level. |
| `NoNodeLimit` | `int.MaxValue` | The `maxNodes` of no limit: the default. |

### Enum MiniBer.DecodeOptions
| Value | Description |
|-------|-------------|
| `None`       | Any BER. |
| `NoData`     | The data has tags and lengths only, without contents (e.g. EMV data object lists). |
| `RequireDer` | Data must be valid DER. |
| `RequireCer` | Data must be valid CER. Can't be combined with `RequireDer`. |
| `CheckConstraints` | With a schema: values must satisfy the constraints of their types. |
| `NoCopy` | The data is read where it is: the nodes refer to the given array, which must not change while they are used. |
| `Lazy` | The inner nodes of a node are read the first time `Nodes` is asked for: data that is not valid is found then, with the same exceptions. No effect with a schema. |

### Object MiniBer.Encoder
| Method | Return type | Description |
|--------|-------------|-------------|
| `Encode(Node node, EncodingRules rules = Der)` | `byte[]` | Encodes a node. |
| `Encode(IEnumerable<Node> nodes, EncodingRules rules = Der)` | `byte[]` | Encodes nodes one after another (e.g. the result of `Decode`). |

| Field | Value | Description |
|-------|-------|-------------|
| `MaxDepth` | `1024` | Maximum nesting level of encoded nodes. |

### Enum MiniBer.EncodingRules
| Value | Description |
|-------|-------------|
| `Ber` | Decoded nodes keep their original form; built nodes get minimal definite lengths and primitive strings, as in DER, but SET and SET OF components stay in the given order. |
| `Der` | Distinguished Encoding Rules (the default). |
| `Cer` | Canonical Encoding Rules. |

### Object MiniBer.Nodes
A read-only list of nodes (`IReadOnlyList<Node>`: index, `Count`, `foreach`), with `Nodes.Empty` and:

| Method | Return type | Description |
|--------|-------------|-------------|
| `Search(int tagNumber)`                 | `Nodes` | Search all nodes based on `TagNumber` property. |
| `Search(byte[] identifierOctects)`      | `Nodes` | Search all nodes, based on `IdentifierOctets` property. |
| `this[params byte[] identifierOctects]` | `Nodes` | Same as `Search(byte[] identifierOctects)`. |
| `SearchPath(params int[] path)`         | `Node?` | Searches a node on a path of indexes. Returns `null` if the path is empty or an index doesn't exist. |
| `Search(int tagNumber, bool recursive)` | `Nodes` | Same as `Search(int)`, also on inner nodes if `recursive`. |
| `Search(byte[] identifierOctects, bool recursive)` | `Nodes` | Same as `Search(byte[])`, also on inner nodes if `recursive`. |
| `Search(Tag tag, bool recursive = false)` | `Nodes` | Search all nodes with the given class and number. |
| `Search(Classes tagClass, int tagNumber, bool recursive = false)` | `Nodes` | Same as `Search(new Tag(tagClass, tagNumber), recursive)`. |
| `First(Tag tag, bool recursive = false)` | `Node?` | First node with the given tag, or `null`. |
| `Descendants()`                         | `IEnumerable<Node>` | All the nodes and their inner nodes, depth-first in document order. |

### Object MiniBer.Node
| Property | Type | Description |
|----------|------|-------------|
| `TagNumber`          | `int`          | The elaborated tag number. |
| `Tag`                | `Tag`          | Class and tag number. |
| `IsConstructed`      | `bool`         | `true` if `ContentType` is `Constructed`. |
| `Offset`             | `int`          | Offset of the node on the decoded data. |
| `IdentifierOctets`   | `IReadOnlyList<byte>?` | The original identifier octets. |
| `Class`              | `Classes`      | Class of the node. |
| `ContentType`        | `ContentTypes` | Content type of the node. |
| `Nodes`              | `Nodes?`       | Inner nodes of the node. |
| `Length`             | `int`          | The calculated length of the contents. |
| `IndefiniteLength`   | `bool`         | `true` if the length was encoded in the indefinite form (`0x80`). `Length` is then the length of the contents, without the end-of-contents octets. |
| `LengthOctets`       | `IReadOnlyList<byte>?` | The original length octets. |
| `Contents`           | `byte[]?`      | Data contents. |

| Field | Value | Description |
|-------|-------|-------------|
| `MaxOidSubidentifierOctets` | `64` | Longest OBJECT IDENTIFIER subidentifier the readers accept. |

| Method | Return type | Description |
|--------|-------------|-------------|
| `TryParseSubNodes(DecodeOptions decodeOptions, out Nodes? nodes)` | `bool` | Tries to read `Contents` as nodes; the node is not changed. |
| `TryParseSubNodes(out Nodes? nodes)` | `bool` | Same, with `DecodeOptions.None`. |
| `WithContents(byte[] contents)` | `Node` | A primitive node with the same tag and the given contents. |
| `WithNodes(IEnumerable<Node> nodes)`, `WithNodes(params Node[] nodes)` | `Node` | A constructed node with the same tag and the given inner nodes. |
| `Implicit(Tag tag)` | `Node` | A copy with the tag replaced (`[n] IMPLICIT`). |
| `Explicit(Tag tag)` | `Node` | A constructed node with the given tag, wrapping this one (`[n] EXPLICIT`). |

All the properties are read-only: nodes are made by the decoder and by the factory methods below.

| Factory method | ASN.1 type |
|----------------|------------|
| `Node.Create(Tag tag, byte[] contents)` | Any primitive node |
| `Node.Create(Tag tag, params Node[] nodes)`, `Node.Create(Tag tag, IEnumerable<Node> nodes)` | Any constructed node |
| `Node.Sequence(params Node[] nodes)` | SEQUENCE, SEQUENCE OF |
| `Node.Set(params Node[] nodes)` | SET (DER/CER: sorted by tag) |
| `Node.SetOf(params Node[] nodes)` | SET OF (DER/CER: sorted by encoding) |
| `Node.Boolean(bool value)` | BOOLEAN |
| `Node.Integer(long value)`, `Node.Integer(BigInteger value)` | INTEGER |
| `Node.Enumerated(int value)` | ENUMERATED |
| `Node.Null()` | NULL |
| `Node.Real(double value)` | REAL |
| `Node.BitString(BitString value)`, `Node.BitString(byte[] bytes, int unusedBits = 0)` | BIT STRING |
| `Node.OctetString(byte[] value)` | OCTET STRING |
| `Node.ObjectIdentifier(string value)` | OBJECT IDENTIFIER |
| `Node.RelativeObjectIdentifier(string value)` | RELATIVE-OID |
| `Node.Utf8String(string value)`, `Node.PrintableString(string value)`, `Node.IA5String(string value)` | Character strings |
| `Node.String(UniversalTypes stringType, string value)` | Any character string type (checked against its character set) |
| `Node.UtcTime(DateTimeOffset value)` | UTCTime (years 1950 to 2049) |
| `Node.GeneralizedTime(DateTimeOffset value)` | GeneralizedTime |

`Sequence`, `Set` and `SetOf` also take an `IEnumerable<Node>`.

| Reader | Return type | ASN.1 type |
|--------|-------------|------------|
| `ReadBoolean()` | `bool` | BOOLEAN |
| `ReadInteger()` | `BigInteger` | INTEGER |
| `ReadInt32()`, `ReadInt64()` | `int`, `long` | INTEGER (throws if it doesn't fit) |
| `ReadEnumerated()` | `int` | ENUMERATED |
| `ReadNull()` | | NULL |
| `ReadReal()` | `double` | REAL |
| `ReadBitString()` | `BitString` | BIT STRING (primitive or constructed) |
| `ReadOctetString()` | `byte[]` | OCTET STRING (primitive or constructed) |
| `ReadObjectIdentifier()` | `string` | OBJECT IDENTIFIER, dotted (`1.2.840.113549`) |
| `ReadRelativeObjectIdentifier()` | `string` | RELATIVE-OID, dotted |
| `ReadString()` | `string` | Character string, by the node's universal tag |
| `ReadString(UniversalTypes stringType)` | `string` | Character string of the given type (implicitly tagged strings) |
| `ReadUtcTime()` | `DateTimeOffset` | UTCTime (years 50-99 are 19xx, 00-49 are 20xx) |
| `ReadGeneralizedTime()` | `DateTimeOffset` | GeneralizedTime (no zone: offset 0) |

### Struct MiniBer.Tag
| Member | Description |
|--------|-------------|
| `Tag(Classes tagClass, int number)` | A tag. |
| `Class`, `Number` | Class and number. |
| `Universal(UniversalTypes)`, `Application(int)`, `Context(int)`, `Private(int)` | Tags of each class. |
| `Boolean`, `Integer`, `BitString`, `OctetString`, `Null`, `ObjectIdentifier`, `Enumerated`, `Utf8String`, `Sequence`, `Set`, `PrintableString`, `IA5String`, `UtcTime`, `GeneralizedTime`, `BmpString` | Universal tags. |
| `==`, `!=`, `Equals` | Same class and number. |
| `ToString()` | ASN.1 notation: `[UNIVERSAL 16]`, `[APPLICATION 1]`, `[3]`, `[PRIVATE 2]`. |

### Object MiniBer.BitString
| Member | Type | Description |
|--------|------|-------------|
| `BitString(byte[] bytes, int unusedBits)` | | Throws `ArgumentOutOfRangeException` if `unusedBits` is not 0 to 7, or not 0 for empty `bytes`. |
| `Bytes` | `byte[]` | The bits, packed: the first bit is the most significant bit of `Bytes[0]`. |
| `UnusedBits` | `int` | Unused bits at the end of the last byte. |
| `Length` | `int` | Number of bits. |
| `this[int index]` | `bool` | A bit (0 = first). |
| `ToString()` | `string` | The bits as `0` and `1`. |

### Exceptions
| Exception | Description |
|-----------|-------------|
| `MiniBer.Asn1ParseException` | Invalid data. |
| `MiniBer.UnexpectedEndOfStreamException` | The data ends too early. Derives from `Asn1ParseException`. |
| `MiniBer.Schema.Asn1SchemaException` | Invalid ASN.1 module text. `ModuleName`, `Line`, `Column`. |

### Object MiniBer.Schema.Asn1Schema
| Member | Type | Description |
|--------|------|-------------|
| `Parse(params string[] texts)`, `Parse(IEnumerable<string> texts)` | `Asn1Schema` | Parses and resolves modules (one or more per text). |
| `Modules` | `IReadOnlyList<Asn1Module>` | The modules, with `Types`, `Values`, `Imports`, `TagDefault`, `ObjectIdentifier`. |
| `Diagnostics` | `IReadOnlyList<Asn1Diagnostic>` | Unsupported constructs, imports from missing modules (`Message`, `ModuleName`, `Line`, `Column`). |
| `GetType(string name)`, `TryGetType(...)` | `Asn1Type` | A type by `Name` or `Module.Name`. |
| `GetValue(string name)`, `TryGetValue(...)` | `Asn1ValueAssignment` | A value by `name` or `Module.name`. |
| `GetClass(string name)`, `TryGetClass(...)` | `Asn1Class` | An information object class by `NAME` or `Module.NAME`. |
| `GetObject(string name)`, `TryGetObject(...)` | `Asn1Object` | An information object by `name` or `Module.name`. |
| `GetObjectSet(string name)`, `TryGetObjectSet(...)` | `Asn1ObjectSet` | An information object set by `Name` or `Module.Name`. |
| `GetModule(string name)` | `Asn1Module?` | A module by name. |
| `Decode(byte[] data, string typeName, DecodeOptions options = None, definedBy = null)` | `Asn1Element` | Decodes data as a value of the type. |
| `Decode(byte[] data, Asn1Type type, DecodeOptions options = None, definedBy = null)` | `Asn1Element` | Same, with the type. |
| `Decode(byte[] data, string typeName or Asn1Type type, DecodeOptions options, int maxDepth, int maxNodes, definedBy = null)` | `Asn1Element` | Same, with the limits of `Decoder.Decode`. |
| `Decode(byte[] data, int offset, int count, string typeName, DecodeOptions options = None, definedBy = null)` | `Asn1Element` | A part of an array; with an `Asn1Type` and the limits too. |
| `Decode(Node node, Asn1Type type, definedBy = null)` | `Asn1Element` | Decodes an already decoded node. |
| `Decode(Node node, Asn1Type type, DecodeOptions options, definedBy = null)` | `Asn1Element` | Same, with the strict rules that need the schema and the constraints. |
| `Encode(string typeName, object? value, EncodingRules rules = Der)` | `byte[]` | Encodes a value of the type. |
| `Encode(Asn1Type type, object? value, EncodingRules rules = Der)` | `byte[]` | Same, with the type. |
| `Encode(string typeName or Asn1Type type, object? value, EncodingRules rules, bool checkConstraints)` | `byte[]` | Same, checking the constraints first if asked. |
| `Encode(Asn1Element element, EncodingRules rules = Der)` | `byte[]` | Encodes a decoded element again. |
| `ToNode(Asn1Type type, object? value)` | `Node` | Builds the node of a value, to nest or encode later. |
| `ToJson(Asn1Element element, bool indented = false)` | `string` | The value as JSON (JER). |
| `ToJson(string typeName or Asn1Type type, object? value, bool indented = false)` | `string` | Same, from a value given as for `Encode`. |
| `FromJson(string json, string typeName or Asn1Type type, DecodeOptions options = None)` | `Asn1Element` | Reads JSON (JER) as a value of the type. |
| `ToXml(Asn1Element element, bool indented = false)`, `ToXml(typeName or type, value, indented)` | `string` | The value as XML (BASIC-XER). |
| `FromXml(string xml, string typeName or Asn1Type type, DecodeOptions options = None)` | `Asn1Element` | Reads XML (BASIC-XER) as a value of the type. |

`definedBy` is an `IReadOnlyDictionary<string, Asn1Type>`.

`Asn1Element` has `Name`, `Type`, `Definition`, `Kind`, `Node`, `IsDefault`, `Value`; `Boolean`, `Integer`, `Int32`, `Int64`, `Real`, `Text`, `TimeOfDay`, `Bytes`, `Bits`, `NamedBits`, `NamedValue`, `ObjectIdentifier`, `Time`; `Fields` and `this[name]` (SEQUENCE, SET), `Items` (SEQUENCE OF, SET OF), `Choice` and `Chosen` (CHOICE), `DefinedValue` (ANY DEFINED BY), `UnknownExtensions`, and `Get("a.b.c")` for paths.

`Asn1Element.AsDynamic()` gives the value for the C# `dynamic` keyword: an `Asn1Dynamic` (members by component name, plus `Element` and `Choice`) for SEQUENCE, SET and CHOICE, a list for SEQUENCE OF and SET OF, plain values for the other types (chapter 12).

`Asn1Type` has `Kind`, `UniversalType`, `Tag` and `TagMode`, `Components` (with `Name`, `Type`, `IsOptional`, `DefaultValue`, `IsExtensionAddition`), `IsExtensible`, `ElementType`, `NamedNumbers`, `DefinedBy`, `Constraint`, and for references `ReferenceName`, `Target` and `Resolve()`.

Values for `Encode`: `Asn1Choice(string alternative, object? value)` for a CHOICE, `Asn1Null.Value` for NULL, `Asn1Fields` (a `Dictionary<string, object?>` with `UnknownExtensions`) for a SEQUENCE or SET with components of later versions.

## Upgrading from 3.x

Version 4 changes the names of the classes generated for parameterized types (`SIGNED{TBSCertificate}`, chapter 14). Nothing else needs changes: the library itself, and the classes generated for the other types, are used as before. The compiler points at every name that changed.

| 3.x | 4.0 |
|-----|-----|
| The class of a type that is a parameterized type with its parameters, `Certificate ::= SIGNED{TBSCertificate}`: `SIGNED` (then `SIGNED2`, `SIGNED3` for the other uses), decoded with `DecodeCertificate` of the module class | `Certificate`, with `Certificate.Decode(data)` and `Encode()` like the other classes; `DecodeCertificate` of the module class is still there, and gives a `Certificate` |
| The class of a use inside another type, `pair Pair{BOOLEAN}`: `Pair` (then `Pair2` for `Pair{UTF8String}`) | `PairBoolean`, `PairUTF8String`: the type and what is given for its parameters |
| These classes are beside the types of the module that defines the parameterized type | They are beside the types of the module that uses it: their namespace can change |

Other changes of behavior:

* **Sets of values are types.** `Small INTEGER ::= { 1 | 2 | 3 }` was skipped with a diagnostic; it is now a type of the module, with `Decode...` and `Encode...` methods in generated code, and `DecodeOptions.CheckConstraints` checks its values.
* **Object sets that were skipped are read.** Sets written with `EXCEPT`, `INTERSECTION` or parameterized objects are in the schema, and the types that depend on them are found when decoding: where `DefinedValue` was null, it can now have the value.

## Upgrading from 2.x

Version 3 makes nodes read-only. Code that only decodes, reads and encodes compiles as it is; code that changed nodes in place needs the changes below. The compiler points at every one of them.

| 2.x | 3.0 |
|-----|-----|
| `node.TryParseSubNodes()` then `node.Nodes` | `node.TryParseSubNodes(out Nodes? inner)` then `inner`: the node is not changed |
| `node.Contents = bytes` | `node.WithContents(bytes)`, a new node |
| `node.Nodes.Add(x)`, `node.Nodes[i] = x`, `node.Nodes = ...` | `node.WithNodes(...)`, a new node with those inner nodes |
| `node.TagNumber = ...`, `node.Class = ...` | `node.Implicit(tag)`, or `Node.Create(tag, ...)` |
| `new Node { ... }` | `Node.Create(tag, contents)`, `Node.Create(tag, nodes)` or the factory methods (`Node.Integer`, `Node.Sequence`...) |
| `new Nodes()` | `Nodes.Empty`; a list of nodes of your own is a `List<Node>` |
| `List<Node> list = nodes` | `Nodes list = nodes`, or `nodes.ToList()` for a list to change |
| `node.IdentifierOctets`, `node.LengthOctets` as `List<byte>` | `IReadOnlyList<byte>`: add `.ToArray()` or `.ToList()` where a list or an array is needed |
| `node.IndefinitiveLength`, `node.LengthOctects` (obsolete since 2.0) | `node.IndefiniteLength`, `node.LengthOctets` |

Other changes of behavior:

* **REAL is a number.** In generated classes a REAL property is a `double` (it was a `Node`), and so is a REAL read with `AsDynamic()`. `Asn1Element.Value` of a REAL is still its node; `Asn1Element.Real` gives the number.
* **Strict decoding checks REAL.** `RequireDer` and `RequireCer` reject a REAL that is not in the canonical form (X.690 11.3).
* **Constraints.** `DecodeOptions.CheckConstraints` interprets the whole constraint notation (chapter 12): permitted alphabets, inner subtyping and the others were not read in 2.4.

## MiniBer Explorer

`MiniBer.Explorer` is a Windows program to look into BER, DER and CER data: it shows what the library reads in them. It is in the repository, not in the package (`dotnet run --project MiniBer.Explorer`; it needs Windows and the .NET 10 SDK).

![MiniBer Explorer](MiniBer.Explorer/screenshot.png)

* **Data.** Open a file (Ctrl+O), drop it on the window, or paste (Ctrl+V): the bytes as they are, or their text in hexadecimal, Base64 or PEM. Ctrl+M adds ASN.1 modules. The File menu lists the files opened last, and F5 reads the data and the modules again from their files: after a change to a module, the value is shown as the new module reads it.
* **Structure.** Without a type, the nodes: tags, lengths and the values of the universal types. With ASN.1 modules and one of their types (the program chooses the first one the data is a value of), the names of the components and the values as the schema reads them: named numbers and bits, times, the types of open types found from their table constraints. The rows are in columns, whatever their depth: name, type, offset, length, value; the columns of the names and of the types are made wider or narrower by dragging their right edge.
* **Bytes.** The data as a hex editor shows it: offsets, sixteen bytes a row in hexadecimal, and the same bytes as characters. The bytes of the selected value are marked in both: tag and length, then contents. A click on a byte selects the value it belongs to.
* **Checks.** Whether the data follows BER, DER or CER, as chosen (BER at the start), whether it is a value of the type, and whether the constraints are met. A value that breaks a constraint is still shown.
* **JSON and XML.** The value written in both, as `ToJson` and `ToXml` give it; the File menu saves them.
* **C#.** The classes that the source generator writes for the modules: those of the module of the chosen type, or of all the modules without a type. 
* **Example C#.** A small program that reads the open data as the chosen type with those classes: what to put in the project, how to decode, the properties of the value, how to encode it again.

  JSON, XML and C# are shown with the colors of their syntax.
* **Copy.** The value of the selected row (Ctrl+C), or its bytes in hexadecimal (Ctrl+Shift+C): with tag and length, or the contents alone.

It starts empty; Help has a sample to open, a small module and a value of it. On the command line it takes the files to open (`.asn` and `.asn1` files as modules, another file as data) and `--type Module.Type`. `--sample` opens the sample, and `--select 7` selects the value that starts at that offset of the data, `--tab C#` shows one of the tabs. `--about` opens the About window. `--screenshot picture.png` saves the window as a picture and ends, and `--theme light` or `--theme dark` chooses the colors: the picture above is made this way.

### MiniBer Explorer for the web

`MiniBer.Explorer.Web` is the same program as a web page, made with MiniBer for JavaScript: it runs in the browser, on any system, and what is opened in it is read there and sent nowhere. It has the data (a file, a drop, or pasted text in hexadecimal, Base64 or PEM), the ASN.1 modules and the choice of the type, the structure, the bytes, the checks, JSON and XML; in place of the C# classes and of the C# example, the TypeScript types that `miniber generate` writes for the modules and a TypeScript program that reads the open data with them. It has no menu, no list of recent files and no colors of the syntax.

It is a page, a style sheet and two scripts, without dependencies and with nothing to build. To see it from the repository, compile the library (`npm install` and `npm run build` in `MiniBer.Js`), serve the folder of the repository with any web server, and open `MiniBer.Explorer.Web/index.html`; `?sample` after the address opens the sample. To put it on a web server, `node MiniBer.Explorer.Web/publish.mjs <folder>` writes the page and the library in a folder that is complete in itself. What the page shows is made by `document.js`, which the tests of `MiniBer.Js` check (`test/explorer.test.js`).

## MiniBer for JavaScript and TypeScript

`MiniBer.Js` is the same library for JavaScript and TypeScript: one code base in TypeScript, without dependencies, for Node.js and browsers. It is on npm as `miniber`; from 4.4.2 it has the version number of the NuGet package, and the two are released together. It is in development: it has the nodes (chapters 1 to 10 of the guide: decoding, reading values, strict DER and CER, building and encoding) the ASN.1 modules (reading them, decoding and encoding by type and component name, constraints, classes and open types), JSON and XML (JER and BASIC-XER), and TypeScript types generated from the modules, the counterpart of the generated C# classes of chapter 14. Its guide is in [MiniBer.Js/README.md](MiniBer.Js/README.md).

The two libraries are tested on the same data. `MiniBer.UnitTests/TestData/NodeVectors.txt` holds about 1,300 cases, data to decode and nodes to build, each followed by what comes of it: nodes, values, encodings in BER, DER and CER, errors with their messages. `NodeVectorTests.cs` checks the file against the .NET library, and the tests of `MiniBer.Js` (`npm test`, in its folder) against the JavaScript one. After adding cases, the .NET tests write the results again when they run with the environment variable `MINIBER_WRITE_VECTORS` set to the path of the file.

`MiniBer.UnitTests/TestData/SchemaVectors.txt` does the same for the modules: the RFC modules of the tests and some written for the purpose, each followed by what is read in them (types, values, classes, objects, object sets, warnings, errors), and data to decode with them, each followed by the decoded value or the error, by its encodings and by its JSON and XML forms, read back; then JSON and XML texts to read, valid and not. `SchemaVectorTests.cs` and the tests of `MiniBer.Js` check it; `MINIBER_WRITE_SCHEMA_VECTORS` writes its results again. The tests of `MiniBer.Js` also generate the TypeScript types of all those modules, compile them together with a program that uses them, and run it.

## Examples and tests

`MiniBer.Examples` is a console program with one example per chapter of the guide (`dotnet run --project MiniBer.Examples -f net8.0`). Its output is in `MiniBer.Examples/expected-output.txt`: run it with `-- --verify expected-output.txt` to compare, and with `-- --write expected-output.txt` after changing the examples.

`MiniBer.UnitTests` holds the tests (`dotnet test MiniBer.sln`). `InteropTests.cs` holds JSON and XML as another implementation writes them (the forms the test suite of [asn1tools](https://github.com/eerimoq/asn1tools) expects), which MiniBer must read and write the same. They also include tests on altered data (`FuzzTests.cs`): valid data and ASN.1 modules with bytes changed at random, from a fixed seed, must give a value or the documented exception, never another one.

**Native AOT, locally.** The examples publish as a native executable for `net8.0` and `net10.0`; run with `--verify`, the executable checks its own output:

```powershell
$env:PATH += ";C:\Program Files (x86)\Microsoft Visual Studio\Installer"
dotnet publish MiniBer.Examples -c Release -f net8.0 -r win-x64 -o aot
.\aot\MiniBer.Examples.exe --verify MiniBer.Examples\expected-output.txt
```

On Windows the native link step needs the Visual Studio C++ build tools, and `vswhere.exe` on the `PATH` (the first line; a Visual Studio Developer PowerShell already has it). No AOT or trim warning is expected.

Tests and the Native AOT check are run locally, before every release: there is no CI workflow in the repository.

## Building the package

The release notes of the package are `CHANGELOG-NUGET.md`: the versions of the current major version, taken as they are from `CHANGELOG.md`, which has them all (NuGet takes 35,000 characters at most). The two are kept together: a change goes in both, and a test (`ChangelogTests`) fails if they don't say the same.

The package is created by the build (`GeneratePackageOnBuild`): use `dotnet build -c Release`, not `dotnet pack`, which doesn't rebuild the library for each target framework. `AssemblyVersion` follows `Version`, so for a prerelease package set `PackageVersion` (e.g. `-p:PackageVersion=2.0.0-beta.1`).

Published packages are strong-name signed (public key token `cf4485e69f785a73`): the release build passes `SignAssembly=true` and the key, which is not in the repository. `InternalsVisibleTo` for the tests applies only to unsigned builds, so the tests always run against an unsigned build.

Release builds are deterministic and carry Source Link (`Directory.Build.props`): the PDBs, embedded in the assemblies, map every source file to its address on GitHub at the built commit, so a debugger can step into the sources, and two builds of the same commit give the same bytes in any folder. The line endings are part of that output, because the sources are embedded too: `.gitattributes` gives every checkout CRLF, whatever `core.autocrlf` says. Build the package from a clean working copy at a pushed commit, otherwise the Source Link addresses point to sources that are not on GitHub.

## Static analysis

The repository is analyzed with a local SonarQube (project key `MiniBer`), including test coverage. From PowerShell, with an analysis token in `$token`:

```powershell
dotnet-sonarscanner begin /k:"MiniBer" /n:"MiniBer" /d:sonar.host.url="http://localhost:9000" /d:sonar.token="$token" /d:sonar.cs.vscoveragexml.reportsPaths="MiniBer.UnitTests/bin/**/TestResults/coverage.xml" /d:sonar.javascript.lcov.reportPaths="MiniBer.Js/lcov.info" /d:sonar.coverage.exclusions="MiniBer.Examples/**,MiniBer.Explorer/**,MiniBer.Js/test/**"
dotnet build MiniBer.sln --no-incremental
dotnet test MiniBer.sln --no-build -- --coverage --coverage-output-format xml --coverage-output coverage.xml
dotnet-sonarscanner end /d:sonar.token="$token"
```

`MiniBer.Examples` is left out of the coverage: it is a demo program, run by hand, not code under test. So is `MiniBer.Explorer`: what it does without a window is tested (`ExplorerTests.cs`), but those sources are compiled into the test assembly, which the coverage does not measure.

The coverage of `MiniBer.Js` comes from its own tests: run `npm run coverage` in that folder first, which writes `MiniBer.Js/lcov.info` (it needs Node.js 22).

From Git Bash, set `MSYS_NO_PATHCONV=1` first: otherwise arguments like `/k:` are turned into paths.
