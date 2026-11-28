# MiniBer

Versatile **ASN.1** parser for .NET (BER/DER/CER/TLV).

[![NuGet version](https://img.shields.io/nuget/v/MiniBer.svg)](https://www.nuget.org/packages/MiniBer/)
![Target Framework](https://img.shields.io/badge/.NET-8.0%20%7C%20Standard%202.0-white)
[![License: MIT](https://img.shields.io/badge/License-MIT-white.svg)](https://opensource.org/licenses/MIT)

## Overview

**MiniBer** is a developer-friendly library designed to parse and navigate **ASN.1** binary structures. It provides a straightforward way to handle Tag-Length-Value (TLV) data, supporting the most common encoding rules used in cryptography, telecommunications, and digital certificates.

## Features

* **Multi-Standard Support**: decode data encoded with **BER** (Basic), **DER** (Distinguished), and **CER** (Canonical) rules.
* **TLV Navigation**: simple API to traverse complex and nested ASN.1 trees.
* **Typed values**: read BOOLEAN, INTEGER (any size), ENUMERATED, NULL, BIT STRING, OCTET STRING, OBJECT IDENTIFIER, character strings, UTCTime and GeneralizedTime.
* **Safe on untrusted data**: malformed lengths and excessive nesting throw `Asn1ParseException`, instead of exhausting memory or the stack.
* **Flexible Compatibility**: works with both modern `.NET 8.0+` applications and legacy `.NET Standard 2.0` projects.
* **AOT Ready**: works with projects published using AOT (Ahead-Of-Time), supports trimming.
* **Lightweight**: zero external dependencies.

## Installation

Install via NuGet:

```bash
dotnet add package MiniBer
```

## Usage

### Quick start: decoding data
```csharp
byte[] data = [
    0x01, 0x01, 0xFF,                        // ELEMENT #1
    0x9F, 0x1A, 0x02, 0x12, 0x34,            // ELEMENT #2
    0x5C, 0x00,                              // ELEMENT #3
    0xDF, 0x02, 0x81, 0x02, 0xAB, 0xCD,      // ELEMENT #4
    0xE1, 0x05, 0x30, 0x03, 0x02, 0x01, 0x01 // ELEMENT #5
];

MiniBer.Nodes nodes = MiniBer.Decoder.Decode(
    data: data);
```

Parsed nodes:
| TagNumber | IdentifierOctets | Class           | ContentType | Length | Contents                     |
|-----------|------------------|-----------------|-------------|--------|------------------------------|
| 0x01      | 0x01             | Universal       | Primitive   | 1      | 0xFF                         |
| 0x1A      | 0x9F, 0x1A       | ContextSpecific | Primitive   | 2      | 0x12, 0x34                   |
| 0x1C      | 0x5C             | Application     | Primitive   | 0      |                              |
| 0x02      | 0xDF, 0x02       | Private         | Primitive   | 2      | 0xAB, 0xCD                   |
| 0x01      | 0xE1             | Private         | Constructed | 5      | 0x30, 0x03, 0x02, 0x01, 0x01 |

### Searching nodes by TagNumber

Searches a `Nodes` objects, looking for nodes with a specific `TagNumber` property.

```csharp
MiniBer.Nodes foundNodes = nodes.Search(
    tagNumber: 0x01);
```
Found nodes:
| TagNumber | IdentifierOctets | Class           | ContentType | Length | Contents                     |
|-----------|------------------|-----------------|-------------|--------|------------------------------|
| 0x01      | 0x01             | Universal       | Primitive   | 1      | 0xFF                         |
| 0x01      | 0xE1             | Private         | Constructed | 5      | 0x30, 0x03, 0x02, 0x01, 0x01 |

### Searching nodes by IdentifierOctects

Searches a `Nodes` objects, looking for nodes with a specific `TagNumber` property.

```csharp
MiniBer.Nodes foundNodes1 = nodes.Search(
    identifierOctects: [0xDF, 0x02]);
```

Or:

```csharp
MiniBer.Nodes foundNodes2 = nodes[0xDF, 0x02];
```

Found node:
| TagNumber | IdentifierOctets | Class           | ContentType | Length | Contents                     |
|-----------|------------------|-----------------|-------------|--------|------------------------------|
| 0x02      | 0xDF, 0x02       | Private         | Primitive   | 2      | 0xAB, 0xCD                   |

### Looking for a subnode, knowing it's index

```csharp
MiniBer.Node? node = nodes.SearchPath(4, 0, 0);
```

Or:

```csharp
MiniBer.Node node2 = nodes[4].Nodes[0].Nodes[0];
```

Found node:
| TagNumber | IdentifierOctets | Class           | ContentType | Length | Contents                     |
|-----------|------------------|-----------------|-------------|--------|------------------------------|
| 0x02      | 0x02             | Universal       | Primitive   | 1      | 0x01                         |

### Searching by tag, at any depth

`Tag` identifies a node by class and number, like ASN.1 does: `Search(int tagNumber)` ignores the class, `Search(Tag)` doesn't.

```csharp
// All the INTEGERs, at any depth, in document order.
MiniBer.Nodes integers = nodes.Search(MiniBer.Tag.Integer, recursive: true);

// The first [0] context-specific node.
MiniBer.Node? first = nodes.First(MiniBer.Tag.Context(0), recursive: true);

// Every node, depth-first.
foreach (MiniBer.Node n in nodes.Descendants()) { /* ... */ }
```

### Reading values

Readers decode the contents of the universal types. They don't check the tag, so they also work on implicitly tagged values; invalid contents throw `Asn1ParseException`.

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
```

### Untrusted data

Nesting is limited to `Decoder.DefaultMaxDepth` levels (64): deeper data throws `Asn1ParseException`. Use `Decode(data, decodeOptions, maxDepth)` to change it.

Readers check sizes before building values: `ReadInt32()`/`ReadInt64()` reject too many octets without converting them, and an OBJECT IDENTIFIER subidentifier longer than `Node.MaxOidSubidentifierOctets` (64 octets) throws.


## API Reference

### Object MiniBer.Decoder
| Method | Return type | Description |
|--------|-------------|-------------|
| `Decode(byte[] data, DecodeOptions decodeOptions)` | `Nodes` | Decodes `data`, specifing decoding options. |
| `Decode(byte[] data, DecodeOptions decodeOptions, int maxDepth)` | `Nodes` | Decodes `data`, limiting nesting to `maxDepth` levels. |
| `Decode(byte[] data, DecodeOptions decodeOptions)` | `Nodes` | Same as `Decode(data, decodeOptions, DefaultMaxDepth)`. |
| `Decode(byte[] data)`                              | `Nodes` | Same as `Decode(data, DecodeOptions.None)`. |

| Constant | Value | Description |
|----------|-------|-------------|
| `DefaultMaxDepth` | `64` | Default maximum nesting level. |

### Object MiniBer.Nodes
| Method | Return type | Description |
|--------|-------------|-------------|
| `Search(int tagNumber)`                 | `Nodes` | Search all nodes based on `TagNumber` property. |
| `Search(byte[] identifierOctects)`      | `Nodes` | Search all nodes, based on `IdentifierOctects` property. |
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
| `IdentifierOctets`   | `List<byte>?`  | The original identifier octects. |
| `Class`              | `Classes`      | Class of the node. |
| `ContentType`        | `ContentTypes` | Content type of the node. |
| `Nodes`              | `Nodes?`       | Inner nodes of the node. |
| `Length`             | `int`          | The calculated length of the contents. |
| `IndefiniteLength`   | `bool`         | `true` if the length was encoded in the indefinite form (`0x80`). `Length` is then the length of the contents, without the end-of-contents octets. |
| `LengthOctets`       | `List<byte>?`  | The original length octets. |
| `Contents`           | `byte[]?`      | Data contents. |

| Method | Return type | Description |
|--------|-------------|-------------|
| `TryParseSubNodes(DecodeOptions decodeOptions)` | `bool` | Try parse `Contents` property to the `Nodes` property. |
| `TryParseSubNodes()` | `bool` | Same as `TryParseSubNodes(decodeOptions: DecodeOptions.None)`. |

`IndefinitiveLength` and `LengthOctects` still work, marked `[Obsolete]`.

| Reader | Return type | ASN.1 type |
|--------|-------------|------------|
| `ReadBoolean()` | `bool` | BOOLEAN |
| `ReadInteger()` | `BigInteger` | INTEGER |
| `ReadInt32()`, `ReadInt64()` | `int`, `long` | INTEGER (throws if it doesn't fit) |
| `ReadEnumerated()` | `int` | ENUMERATED |
| `ReadNull()` | | NULL |
| `ReadBitString()` | `BitString` | BIT STRING (primitive or constructed) |
| `ReadOctetString()` | `byte[]` | OCTET STRING (primitive or constructed) |
| `ReadObjectIdentifier()` | `string` | OBJECT IDENTIFIER, dotted (`1.2.840.113549`) |
| `ReadRelativeObjectIdentifier()` | `string` | RELATIVE-OID, dotted |
| `ReadString()` | `string` | Character string, by the node's universal tag |
| `ReadString(UniversalTypes stringType)` | `string` | Character string of the given type (implicitly tagged strings) |
| `ReadUtcTime()` | `DateTimeOffset` | UTCTime (years 50-99 are 19xx, 00-49 are 20xx) |
| `ReadGeneralizedTime()` | `DateTimeOffset` | GeneralizedTime (no zone: offset 0) |