# MiniBer

Versatile **ASN.1** parser and encoder for .NET (BER/DER/CER/TLV).

[![NuGet version](https://img.shields.io/nuget/v/MiniBer.svg)](https://www.nuget.org/packages/MiniBer/)
[![.NET Framework](https://img.shields.io/badge/.NET%20Framework-4.6.2%20|%204.7.2-white)](https://learn.microsoft.com/lifecycle/products/microsoft-net-framework)
[![Target Framework](https://img.shields.io/badge/.NET-6%20|%208%20|%2010-white)](https://dotnet.microsoft.com/platform/support/policy/dotnet-core)
[![License: MIT](https://img.shields.io/badge/License-MIT-white.svg)](https://opensource.org/licenses/MIT)
<!--[![Native AOT](https://img.shields.io/badge/.NET%20AOT-8%20|%2010-white)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)-->

## Overview

**MiniBer** is a developer-friendly library designed to parse and navigate **ASN.1** binary structures. It provides a straightforward way to handle Tag-Length-Value (TLV) data, supporting the most common encoding rules used in cryptography, telecommunications, and digital certificates.

## Features

* **Multi-Standard Support**: decode data encoded with **BER** (Basic), **DER** (Distinguished), and **CER** (Canonical) rules; optionally reject data that is not valid DER or CER.
* **TLV Navigation**: simple API to traverse complex and nested ASN.1 trees.
* **Encoding**: build nodes from typed values and encode them with BER, DER or CER; decoded data can be re-encoded byte for byte (BER) or normalized (DER).
* **ASN.1 modules**: parse ASN.1 module text (X.680, 1988 syntax included) into a navigable schema, with references, imports, tags and OBJECT IDENTIFIER values resolved.
* **Schema-driven decoding and encoding**: decode data into named, typed values (`Asn1Element`) and encode values from dictionaries, following the types of the schema (tags, OPTIONAL, DEFAULT, CHOICE, extensions).
* **Generated C# classes**: a source generator, included in the package, turns ASN.1 modules into C# classes with typed properties, `Decode` and `Encode` (no reflection: trimming and AOT safe).
* **Typed values**: read BOOLEAN, INTEGER (any size), ENUMERATED, NULL, BIT STRING, OCTET STRING, OBJECT IDENTIFIER, character strings, UTCTime and GeneralizedTime.
* **Safe on untrusted data**: malformed lengths and excessive nesting throw `Asn1ParseException`, instead of exhausting memory or the stack.
* **Flexible Compatibility**: builds for `.NET 10`, `.NET 8`, `.NET 6`, `.NET Framework 4.7.2` and `.NET Framework 4.6.2`, with no dependencies.
* **AOT Ready**: works with projects published using AOT (Ahead-Of-Time) on .NET 8 and 10, supports trimming on .NET 6 and later.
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

### Strict DER and CER

By default the decoder accepts any BER. `DecodeOptions.RequireDer` and `DecodeOptions.RequireCer` reject data that breaks the DER or CER rules, with an `Asn1ParseException` naming the X.690 clause and the offset:

```csharp
// BOOLEAN TRUE must be 0xFF in DER.
MiniBer.Decoder.Decode([0x01, 0x01, 0x01], MiniBer.DecodeOptions.RequireDer);
// Asn1ParseException: Not valid DER: BOOLEAN TRUE must be 0xFF, found 0x01 (11.1) (offset 0).
```

Checked rules:

* Identifier octets: single octet for tag numbers below 31, no leading `0x80` in long tag numbers.
* Lengths: minimum number of octets; DER: definite form only; CER: indefinite form for constructed encodings, definite for primitive ones.
* BOOLEAN `00` or `FF`; INTEGER and ENUMERATED in the minimum number of octets; NULL empty; OBJECT IDENTIFIER and RELATIVE-OID without empty, truncated or `0x80`-padded subidentifiers; primitive or constructed form of each universal type; no end-of-contents octets out of an indefinite length.
* Strings: DER: primitive; CER: primitive up to 1000 octets, otherwise 1000-octet primitive segments. BIT STRING unused bits set to zero.
* UTCTime `YYMMDDHHMMSSZ`; GeneralizedTime `YYYYMMDDHHMMSS[.f]Z`, without trailing zeros in the fraction.
* SET components in tag order or in encoding order. Without the schema, SET and SET OF look the same, so either order is accepted.

Rules on contents apply to universal nodes only: the type of an implicitly tagged node (e.g. `[0] IMPLICIT INTEGER`) is unknown without the schema, so only its identifier and length octets are checked. `Decoder` doesn't check the rules that need the schema: contents of implicitly tagged values, omission of DEFAULT values (11.5), trailing zero bits of named-bit BIT STRINGs (11.2.2), SET versus SET OF order. `Asn1Schema.Decode` with the same options checks them (see below).

### Untrusted data

Nesting is limited to `Decoder.DefaultMaxDepth` levels (64): deeper data throws `Asn1ParseException`. Use `Decode(data, decodeOptions, maxDepth)` to change it.

Readers check sizes before building values: `ReadInt32()`/`ReadInt64()` reject too many octets without converting them, and an OBJECT IDENTIFIER subidentifier longer than `Node.MaxOidSubidentifierOctets` (64 octets) throws.

### Building and encoding

Factory methods on `Node` build nodes with canonical (DER) contents; `Encoder` writes them with the chosen rules.

```csharp
// AlgorithmIdentifier { rsaEncryption, NULL }, plus an implicitly tagged integer.
MiniBer.Node node = MiniBer.Node.Sequence(
    MiniBer.Node.Sequence(
        MiniBer.Node.ObjectIdentifier("1.2.840.113549.1.1.1"),
        MiniBer.Node.Null()),
    MiniBer.Node.Integer(5).Implicit(MiniBer.Tag.Context(0)));

byte[] der = MiniBer.Encoder.Encode(node);                              // 30 12 30 0D 06 09 2A 86 48 86 F7 0D 01 01 01 05 00 80 01 05
byte[] cer = MiniBer.Encoder.Encode(node, MiniBer.EncodingRules.Cer);   // 30 80 30 80 06 09 ... 05 00 00 00 80 01 05 00 00
```

Decoded nodes can be encoded again:

| Rules | Result |
|-------|--------|
| `Ber` | The original bytes, unchanged (identifier octets, non-minimal and indefinite lengths, constructed strings are kept). |
| `Der` | Definite minimal lengths, primitive strings, SET components sorted by tag and SET OF components by encoding. |
| `Cer` | Indefinite lengths for constructed encodings, strings over 1000 octets in 1000-octet segments, sorted SETs. |

Notes:

* The encoder doesn't rewrite the contents of primitive nodes: a BOOLEAN `01` decoded from BER stays `01` in DER. Nodes built with the factory methods always have canonical contents.
* Rules that depend on the type (SET sorting, string forms) also apply under an implicit tag, for nodes built with `Implicit()`: `Node.SetOf(...).Implicit(Tag.Context(0))` is sorted in DER. A decoded implicitly tagged node keeps its form, because its type is unknown without the schema.
* Nodes decoded with `DecodeOptions.NoData` are written back as tags and declared lengths only.
* A primitive node whose inner nodes were parsed with `TryParseSubNodes()` (e.g. an X.509 extension value) is encoded from `Contents`: after changing the inner nodes, rebuild it with `Node.OctetString(Encoder.Encode(inner))`.
* Built constructed nodes keep a copy of their DER contents in `Contents`, computed when they are created.


### ASN.1 modules

`MiniBer.Schema.Asn1Schema` reads ASN.1 module text (X.680) and resolves it: references and imports between the given modules, `COMPONENTS OF`, tags (`EXPLICIT`, `IMPLICIT` and `AUTOMATIC TAGS`), `OBJECT IDENTIFIER` and `INTEGER` values.

```csharp
using MiniBer.Schema;

Asn1Schema schema = Asn1Schema.Parse(
    File.ReadAllText("PKIX1Explicit88.asn"),
    File.ReadAllText("PKIX1Implicit88.asn"));

Asn1Type tbs = schema.GetType("TBSCertificate");
foreach (Asn1Component c in tbs.Components)
{
    Console.WriteLine(c); // version [0] EXPLICIT Version DEFAULT v1, serialNumber CertificateSerialNumber, ...
}

string oid = schema.GetValue("id-ce-subjectKeyIdentifier").Value.ObjectIdentifier; // "2.5.29.14"
```

Supported:

* Types: BOOLEAN, INTEGER (named numbers), ENUMERATED, REAL, NULL, BIT STRING (named bits), OCTET STRING, OBJECT IDENTIFIER, RELATIVE-OID, character strings, time types, SEQUENCE, SET, SEQUENCE OF, SET OF, CHOICE, ANY and ANY DEFINED BY (1988), EXTERNAL, EMBEDDED PDV.
* OPTIONAL, DEFAULT, extension markers `...` and `[[ ]]` groups, `COMPONENTS OF`, `EXTENSIBILITY IMPLIED`.
* Tags: `[n]`, `[APPLICATION n]`, `[UNIVERSAL n]`, `[PRIVATE n]` with `EXPLICIT`/`IMPLICIT`, module default `EXPLICIT`/`IMPLICIT`/`AUTOMATIC TAGS` (tags on untagged CHOICE and ANY stay explicit, X.680 31.2.7).
* `IMPORTS` between the given modules, `Module.Type` and `Module.value` references; local definitions take precedence over built-in names (e.g. PKIX redefines `UTF8String`).
* Value assignments: `OBJECT IDENTIFIER` values (including references to other values and well-known names like `iso`, `member-body`) and `INTEGER` values are resolved.
* Constraints are kept as text (`Asn1Type.Constraint`), not checked.

Not supported, reported in `Asn1Schema.Diagnostics` without failing: information object classes and object sets (X.681), constraints with table references (X.682), parameterization (X.683), MACRO. Types depending on them (`CLASS.&field`, `Type{...}`, `INSTANCE OF`) become `Asn1TypeKind.OpenType`. Information objects (values of a class, e.g. `rsa ALGORITHM ::= {...}`, also of `TYPE-IDENTIFIER`) are skipped. Imports from modules that were not given are reported too: their type references have a null `Target`, and values depending on them have a null `ObjectIdentifier`/`Number`.

Syntax errors, unknown types and invalid values throw `Asn1SchemaException`, with module, line and column.

The parser is tested on the modules of RFC 5280 (X.509), RFC 5652 (CMS), RFC 4511 (LDAP), RFC 4120 (Kerberos) and RFC 3416 (SNMP). These modules are test data only, not part of the package, and keep the notices of their RFCs: see [MiniBer.UnitTests/Asn1Modules/README.md](MiniBer.UnitTests/Asn1Modules/README.md).

### Decoding and encoding with a schema

`Asn1Schema.Decode` reads data as a value of a type and gives an `Asn1Element`: named fields, typed values, the node each value came from.

```csharp
Asn1Element certificate = schema.Decode(cert.RawData, "Certificate", MiniBer.DecodeOptions.RequireDer);

int version = certificate.Get("tbsCertificate.version")!.Int32;               // 2 (NamedValue: "v3")
DateTimeOffset notAfter = certificate.Get("tbsCertificate.validity.notAfter")!.Time; // through the Time CHOICE
foreach (Asn1Element extension in certificate.Get("tbsCertificate.extensions")!.Items)
{
    string id = extension["extnID"]!.ObjectIdentifier;
    bool critical = extension["critical"]!.Boolean;                           // FALSE if absent (IsDefault)
}
```

`Asn1Schema.Encode` writes a value of a type from plain .NET values: dictionaries of field names for SEQUENCE and SET, enumerables for SEQUENCE OF and SET OF, `Asn1Choice` for CHOICE, and `bool`, integers, `string`, `byte[]`, `BitString`, `DateTimeOffset` for the simple types. An `Asn1Element` can be given at any level, so a decoded value can be encoded again.

```csharp
byte[] der = schema.Encode("Extension", new Dictionary<string, object?>
{
    ["extnID"] = "2.5.29.15",
    ["critical"] = false,                          // equal to the DEFAULT: not encoded
    ["extnValue"] = schema.Encode("KeyUsage", new[] { "digitalSignature", "keyCertSign" }),
});
```

* Tags: explicit and implicit tags of the schema are applied and checked, also through references; untagged CHOICE values are matched by tag.
* OPTIONAL and DEFAULT: absent DEFAULT components are given with their default value (`IsDefault`); the encoder leaves out values equal to their DEFAULT (X.690 11.5), and BIT STRINGs with named bits without trailing zero bits (11.2.2).
* Extensions: components and CHOICE alternatives of later versions are kept (`UnknownExtensions`, a `Chosen` with a null `Choice`) and encoded back.
* ANY DEFINED BY: pass `definedBy`, a table from the value of the identifying component (OBJECT IDENTIFIER or INTEGER) to a type, to get `DefinedValue`; otherwise ANY values stay nodes.
* With `RequireDer`/`RequireCer`, the rules that need the schema are checked too: contents of implicitly tagged values, DEFAULT values not encoded, named-bit BIT STRINGs without trailing zero bits (unless a SIZE constraint applies), SET components in tag order and SET OF components in encoding order, also under implicit tags (e.g. CMS `signedAttrs`).
* Errors name the path of the value, e.g. `S.b: Not valid DER: BOOLEAN TRUE must be 0xFF`.

* `Encode(element)` builds the encoding from the values, so it is canonical for the rules: a DEFAULT value written out in BER doesn't come back. For a byte-for-byte copy of BER data, use `Encoder.Encode(element.Node, EncodingRules.Ber)`. Elements are read-only: to change a value, give `Encode` a dictionary mixing decoded elements and new values. A `DateTime` without a kind is taken as UTC.

Values of open types (information object fields, parameterized types), of types from modules not given, of REAL, EXTERNAL and EMBEDDED PDV are kept as nodes. Constraints are not checked, nor are the character sets of PrintableString, IA5String and the like when decoding. An OPTIONAL ANY or open type followed by other components takes the next value, whatever its tag.

### Generated C# classes

The package includes a source generator: add ASN.1 modules to a project as `AdditionalFiles` (`.asn` or `.asn1`), and it generates a C# class for each type.

```xml
<ItemGroup>
  <PackageReference Include="MiniBer" Version="2.0.2" />
  <AdditionalFiles Include="Schemas\*.asn" />
</ItemGroup>
<PropertyGroup>
  <!-- Optional: the namespace of the generated classes (default: RootNamespace + ".Asn1"). -->
  <MiniBerNamespace>MyApp.Asn1</MiniBerNamespace>
</PropertyGroup>
```

Each module gets a namespace (`MyApp.Asn1.PKIX1Explicit88`), with a class per SEQUENCE, SET and CHOICE, an enum per ENUMERATED and BIT STRING with named bits, and a static class (`PKIX1Explicit88Module`) with the OBJECT IDENTIFIER and INTEGER values and `Decode...`/`Encode...` methods for every type.

```csharp
using MyApp.Asn1.PKIX1Explicit88;
using MyApp.Asn1.PKIX1Implicit88;

Certificate certificate = Certificate.Decode(cert.RawData, MiniBer.DecodeOptions.RequireDer);
DateTimeOffset notAfter = certificate.TbsCertificate.Validity.NotAfter.UtcTime!.Value;
foreach (Extension extension in certificate.TbsCertificate.Extensions!)
{
    if (extension.ExtnID == PKIX1Implicit88Module.IdCeKeyUsage)
    {
        KeyUsage usage = PKIX1Implicit88Module.DecodeKeyUsage(extension.ExtnValue); // [Flags] enum
    }
}

var keyUsage = new Extension
{
    ExtnID = PKIX1Implicit88Module.IdCeKeyUsage,
    ExtnValue = PKIX1Implicit88Module.EncodeKeyUsage(KeyUsage.DigitalSignature | KeyUsage.KeyCertSign),
};
byte[] der = keyUsage.Encode(); // 30 0B 06 03 55 1D 0F 04 04 03 02 02 84
```

| ASN.1 | C# |
|-------|----|
| SEQUENCE, SET | `sealed partial class`, a property per component (nullable if OPTIONAL; DEFAULT values as initial values) |
| CHOICE | `sealed partial class` with `Choice` (an enum of the alternatives) and a nullable property per alternative: setting one chooses it |
| SEQUENCE OF, SET OF | `List<T>` |
| ENUMERATED | `enum : long` |
| BIT STRING with named bits | `[Flags] enum : ulong` (other bits are not kept) |
| BOOLEAN, NULL | `bool`, `Asn1Null` |
| INTEGER | `int` or `long` when a range constraint fits (also with value references, e.g. `(0..maxInt)`), otherwise `BigInteger` |
| OCTET STRING, BIT STRING | `byte[]`, `BitString` |
| OBJECT IDENTIFIER, RELATIVE-OID, character strings | `string` |
| UTCTime, GeneralizedTime | `DateTimeOffset` |
| ANY, open types, types of modules not given, REAL, EXTERNAL | `Node` |

Inner types (a CHOICE or SEQUENCE written inside a component) become nested classes, named after the component (`LDAPMessage.ProtocolOpChoice`). Components included with `COMPONENTS OF` are copies, so their inner types are generated again in each class: `BindResponse.ResultCodeKind` and `LDAPResult.ResultCodeKind` are different enums. Extensible types keep the components and alternatives of later versions (`UnknownExtensions`, `UnknownAlternative`) and encode them back. OCTET STRINGs implicitly tagged as a string type, as in 1988 modules (`UTF8String ::= [UNIVERSAL 12] IMPLICIT OCTET STRING`), are `string`.

ASN.1 errors are reported as compiler errors (MBG001) at the line of the `.asn` file; unsupported constructs and imports from modules not given as warnings (MBG002). The generator needs the .NET 8 SDK (8.0.100) or Visual Studio 17.8, or later. The classes are generated from the modules embedded in the assembly and decode and encode through `Asn1Schema`.

## API Reference

### Object MiniBer.Decoder
| Method | Return type | Description |
|--------|-------------|-------------|
| `Decode(byte[] data, DecodeOptions decodeOptions, int maxDepth)` | `Nodes` | Decodes `data`, limiting nesting to `maxDepth` levels. |
| `Decode(byte[] data, DecodeOptions decodeOptions)` | `Nodes` | Same as `Decode(data, decodeOptions, DefaultMaxDepth)`. |
| `Decode(byte[] data)`                              | `Nodes` | Same as `Decode(data, DecodeOptions.None)`. |

| Constant | Value | Description |
|----------|-------|-------------|
| `DefaultMaxDepth` | `64` | Default maximum nesting level. |

### Enum MiniBer.DecodeOptions
| Value | Description |
|-------|-------------|
| `None`       | Any BER. |
| `NoData`     | The data has tags and lengths only, without contents (e.g. EMV data object lists). |
| `RequireDer` | Data must be valid DER. |
| `RequireCer` | Data must be valid CER. Can't be combined with `RequireDer`. |

### Object MiniBer.Schema.Asn1Schema
| Member | Type | Description |
|--------|------|-------------|
| `Parse(params string[] texts)` | `Asn1Schema` | Parses and resolves modules (one or more per text). |
| `Modules` | `IReadOnlyList<Asn1Module>` | The modules, with `Types`, `Values`, `Imports`, `TagDefault`, `ObjectIdentifier`. |
| `Diagnostics` | `IReadOnlyList<Asn1Diagnostic>` | Unsupported constructs, imports from missing modules. |
| `GetType(string name)`, `TryGetType(...)` | `Asn1Type` | A type by `Name` or `Module.Name`. |
| `GetValue(string name)`, `TryGetValue(...)` | `Asn1ValueAssignment` | A value by `name` or `Module.name`. |
| `GetModule(string name)` | `Asn1Module?` | A module by name. |
| `Decode(byte[] data, string typeName, DecodeOptions options = None, definedBy = null)` | `Asn1Element` | Decodes data as a value of the type. |
| `Decode(Node node, Asn1Type type, definedBy = null)` | `Asn1Element` | Decodes an already decoded node. |
| `Encode(string typeName, object? value, EncodingRules rules = Der)` | `byte[]` | Encodes a value of the type. |
| `Encode(Asn1Element element, EncodingRules rules = Der)` | `byte[]` | Encodes a decoded element again. |
| `ToNode(Asn1Type type, object? value)` | `Node` | Builds the node of a value, to nest or encode later. |

`Asn1Element` has `Name`, `Type`, `Definition`, `Kind`, `Node`, `IsDefault`, `Value`; `Boolean`, `Integer`, `Int32`, `Int64`, `Text`, `Bytes`, `Bits`, `NamedBits`, `NamedValue`, `ObjectIdentifier`, `Time`; `Fields` and `this[name]` (SEQUENCE, SET), `Items` (SEQUENCE OF, SET OF), `Choice` and `Chosen` (CHOICE), `DefinedValue` (ANY DEFINED BY), `UnknownExtensions`, and `Get("a.b.c")` for paths.

`Asn1Type` has `Kind`, `UniversalType`, `Tag` and `TagMode`, `Components` (with `Name`, `Type`, `IsOptional`, `DefaultValue`, `IsExtensionAddition`), `ElementType`, `NamedNumbers`, `DefinedBy`, `Constraint`, and for references `ReferenceName`, `Target` and `Resolve()`.

### Object MiniBer.Encoder
| Method | Return type | Description |
|--------|-------------|-------------|
| `Encode(Node node, EncodingRules rules = Der)` | `byte[]` | Encodes a node. |
| `Encode(IEnumerable<Node> nodes, EncodingRules rules = Der)` | `byte[]` | Encodes nodes one after another (e.g. the result of `Decode`). |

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

| Factory method | ASN.1 type |
|----------------|------------|
| `Node.Create(Tag tag, byte[] contents)` | Any primitive node |
| `Node.Create(Tag tag, params Node[] nodes)` | Any constructed node |
| `Node.Sequence(params Node[] nodes)` | SEQUENCE, SEQUENCE OF |
| `Node.Set(params Node[] nodes)` | SET (DER/CER: sorted by tag) |
| `Node.SetOf(params Node[] nodes)` | SET OF (DER/CER: sorted by encoding) |
| `Node.Boolean(bool value)` | BOOLEAN |
| `Node.Integer(long value)`, `Node.Integer(BigInteger value)` | INTEGER |
| `Node.Enumerated(int value)` | ENUMERATED |
| `Node.Null()` | NULL |
| `Node.BitString(BitString value)`, `Node.BitString(byte[] bytes, int unusedBits = 0)` | BIT STRING |
| `Node.OctetString(byte[] value)` | OCTET STRING |
| `Node.ObjectIdentifier(string value)` | OBJECT IDENTIFIER |
| `Node.RelativeObjectIdentifier(string value)` | RELATIVE-OID |
| `Node.Utf8String(string value)`, `Node.PrintableString(string value)`, `Node.IA5String(string value)` | Character strings |
| `Node.String(UniversalTypes stringType, string value)` | Any character string type (checked against its character set) |
| `Node.UtcTime(DateTimeOffset value)` | UTCTime (years 1950 to 2049) |
| `Node.GeneralizedTime(DateTimeOffset value)` | GeneralizedTime |

| Method | Return type | Description |
|--------|-------------|-------------|
| `Implicit(Tag tag)` | `Node` | A copy with the tag replaced (`[n] IMPLICIT`). |
| `Explicit(Tag tag)` | `Node` | A constructed node with the given tag, wrapping this one (`[n] EXPLICIT`). |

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

## Building the package

The package is created by the build (`GeneratePackageOnBuild`): use `dotnet build -c Release`, not `dotnet pack`, which doesn't rebuild the library for each target framework. `AssemblyVersion` follows `Version`, so for a prerelease package set `PackageVersion` (e.g. `-p:PackageVersion=2.0.0-beta.1`).

Published packages are strong-name signed (public key token `cf4485e69f785a73`): the release build passes `SignAssembly=true` and the key, which is not in the repository. `InternalsVisibleTo` for the tests applies only to unsigned builds, so the tests always run against an unsigned build.

Release builds are deterministic and carry Source Link (`Directory.Build.props`): the PDBs, embedded in the assemblies, map every source file to its address on GitHub at the built commit, so a debugger can step into the sources, and two builds of the same commit give the same bytes in any folder. The line endings are part of that output, because the sources are embedded too: `.gitattributes` gives every checkout CRLF, whatever `core.autocrlf` says. Build the package from a clean working copy at a pushed commit, otherwise the Source Link addresses point to sources that are not on GitHub.

## Static analysis

The repository is analyzed with a local SonarQube (project key `MiniBer`), including test coverage. From PowerShell, with an analysis token in `$token`:

```powershell
dotnet-sonarscanner begin /k:"MiniBer" /n:"MiniBer" /d:sonar.host.url="http://localhost:9000" /d:sonar.token="$token" /d:sonar.cs.vscoveragexml.reportsPaths="MiniBer.UnitTests/bin/**/TestResults/coverage.xml"
dotnet build MiniBer.sln --no-incremental
dotnet test MiniBer.sln --no-build -- --coverage --coverage-output-format xml --coverage-output coverage.xml
dotnet-sonarscanner end /d:sonar.token="$token"
```

From Git Bash, set `MSYS_NO_PATHCONV=1` first: otherwise arguments like `/k:` are turned into paths.
