# MiniBer

Versatile **ASN.1** parser and encoder for .NET (BER/DER/CER/TLV, JSON/JER, XML/XER), also available for JavaScript and TypeScript.

[![NuGet version](https://img.shields.io/nuget/v/MiniBer.svg)](https://www.nuget.org/packages/MiniBer/)
[![npm version](https://img.shields.io/npm/v/miniber.svg)](https://www.npmjs.com/package/miniber)
[![Go: miniber-go](https://img.shields.io/badge/Go-miniber--go-blue.svg)](https://github.com/spallaro/miniber-go)
[![pub version](https://img.shields.io/pub/v/miniber.svg)](https://pub.dev/packages/miniber)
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

With a schema parsed at run time, values can also be read with the C# `dynamic` keyword (`order.customer`): see [Decoding with a schema](https://github.com/spallaro/MiniBer/wiki/Decoding-with-a-schema) in the wiki.

**JavaScript and TypeScript.** The same library is in a repository of its own, [miniber-js](https://github.com/spallaro/miniber-js), and on npm as [`miniber`](https://www.npmjs.com/package/miniber), for Node.js and browsers: the same three levels, with TypeScript types generated from the ASN.1 modules in place of C# classes, and tested on the same data as the .NET library. The guide is one for the two libraries: see [JavaScript and TypeScript](https://github.com/spallaro/MiniBer/wiki/JavaScript-and-TypeScript) in the wiki.

**Go.** The same library for Go is in a repository of its own, [miniber-go](https://github.com/spallaro/miniber-go) (`go get github.com/spallaro/miniber-go/v4`): the same three levels, with Go types generated from the ASN.1 modules, and tested on the same data. See [Go](https://github.com/spallaro/MiniBer/wiki/Go) in the wiki.

**Dart.** The same library for Dart and Flutter is in a repository of its own, [miniber-dart](https://github.com/spallaro/miniber-dart), and is the package [miniber](https://pub.dev/packages/miniber) of pub.dev (`dart pub add miniber`): the same three levels, with Dart classes generated from the ASN.1 modules, and tested on the same data. See [Dart](https://github.com/spallaro/MiniBer/wiki/Dart) in the wiki.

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
* **JavaScript and TypeScript**: the same library as an npm package, [miniber-js](https://github.com/spallaro/miniber-js), written in TypeScript.
* **Go**: the same library as a Go module, [miniber-go](https://github.com/spallaro/miniber-go).
* **Dart**: the same library as a Dart package, [miniber-dart](https://github.com/spallaro/miniber-dart), for Flutter and the web too.

## Installation

Install via NuGet:

```bash
dotnet add package MiniBer
```

For JavaScript and TypeScript, via npm:

```bash
npm install miniber
```

## A quick look

### Decoding and reading values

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

### With an ASN.1 schema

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

## Documentation

The guide is in the [wiki](https://github.com/spallaro/MiniBer/wiki). It is one for .NET, JavaScript and TypeScript: every example is in C# and in JavaScript / TypeScript.

1. [Tags, classes and nodes](https://github.com/spallaro/MiniBer/wiki/Tags,-classes-and-nodes): what a tag is, the classes, primitive and constructed nodes.
2. [Decoding](https://github.com/spallaro/MiniBer/wiki/Decoding): bytes to nodes, the options, parts of an array.
3. [Navigating nodes](https://github.com/spallaro/MiniBer/wiki/Navigating-nodes): finding nodes by tag, by position and by path.
4. [Encodings inside OCTET STRINGs](https://github.com/spallaro/MiniBer/wiki/Encodings-inside-OCTET-STRINGs): an encoding carried as the contents of another value.
5. [Reading values](https://github.com/spallaro/MiniBer/wiki/Reading-values): integers, strings, times, bit strings, object identifiers.
6. [Strict DER and CER](https://github.com/spallaro/MiniBer/wiki/Strict-DER-and-CER): refusing what is not valid DER or CER.
7. [Data without contents](https://github.com/spallaro/MiniBer/wiki/Data-without-contents): tags and lengths alone, for data too large to keep.
8. [Untrusted data and errors](https://github.com/spallaro/MiniBer/wiki/Untrusted-data-and-errors): limits, and the exceptions thrown.
9. [Building nodes](https://github.com/spallaro/MiniBer/wiki/Building-nodes): making nodes, and changed copies of them.
10. [Encoding](https://github.com/spallaro/MiniBer/wiki/Encoding): nodes to bytes, in BER, DER or CER.
11. [ASN.1 modules](https://github.com/spallaro/MiniBer/wiki/ASN.1-modules): what is read in an ASN.1 module, and what is not.
12. [Decoding with a schema](https://github.com/spallaro/MiniBer/wiki/Decoding-with-a-schema): values by type and component name, with constraints.
13. [Encoding with a schema](https://github.com/spallaro/MiniBer/wiki/Encoding-with-a-schema): values from dictionaries and objects, JSON and XML.
14. [Generated code](https://github.com/spallaro/MiniBer/wiki/Generated-code): C# classes from the source generator, TypeScript types from the `miniber generate` tool.
15. [Platforms, AOT and trimming](https://github.com/spallaro/MiniBer/wiki/Platforms,-AOT-and-trimming): the .NET frameworks, Native AOT, trimming; Node.js and browsers.

And also:

* [API Reference](https://github.com/spallaro/MiniBer/wiki/API-Reference): the classes and their members, in C# and in JavaScript / TypeScript, side by side.
* [Upgrading](https://github.com/spallaro/MiniBer/wiki/Upgrading): from version 3 and from version 2.
* [MiniBer Explorer](https://github.com/spallaro/MiniBer/wiki/MiniBer-Explorer): the Windows program and the web page that show what the library reads.
* [JavaScript and TypeScript](https://github.com/spallaro/MiniBer/wiki/JavaScript-and-TypeScript): the npm package, and how the names and the types of C# become those of JavaScript.
* [Go](https://github.com/spallaro/MiniBer/wiki/Go): MiniBer for Go, and how the names of C# become those of Go; the chapters have their examples in Go too.
* [Dart](https://github.com/spallaro/MiniBer/wiki/Dart): MiniBer for Dart, and how the names of C# become those of Dart; the chapters have their examples in Dart too.
* [Building and testing](https://github.com/spallaro/MiniBer/wiki/Building-and-testing): the examples, the tests, the packages, the data the libraries are tested on.

The wiki describes the latest version; the changes of each version are in the [CHANGELOG](CHANGELOG.md), and how to report a security problem in [SECURITY.md](SECURITY.md).

## MiniBer Explorer

`MiniBer.Explorer` is a Windows program to look into BER, DER and CER data: it shows what the library reads in them. It is in the repository, not in the package (`dotnet run --project MiniBer.Explorer`; it needs Windows and the .NET 10 SDK).

![MiniBer Explorer](MiniBer.Explorer/screenshot.png)

It shows the structure, the bytes, the checks, JSON and XML, the generated C# classes and an example that uses them: see [MiniBer Explorer](https://github.com/spallaro/MiniBer/wiki/MiniBer-Explorer) in the wiki.

### MiniBer Explorer for the web

MiniBer Explorer for the web is the same program as a web page, made with MiniBer for JavaScript: it runs in the browser, on any system, and what is opened in it is read there and sent nowhere. It has the data (a file, a drop, or pasted text in hexadecimal, Base64 or PEM), the ASN.1 modules and the choice of the type, the structure, the bytes, the checks, JSON and XML; in place of the C# classes and of the C# example, the TypeScript types that `miniber generate` writes for the modules and a TypeScript program that reads the open data with them. It has no menu, no list of recent files and no colors of the syntax.

It is a page, a style sheet and two scripts, without dependencies and with nothing to build. It is in the repository of MiniBer for JavaScript, [miniber-js](https://github.com/spallaro/miniber-js), in the folder `explorer`. To see it from there, compile the library (`npm install` and `npm run build`), serve the folder of the repository with any web server, and open `explorer/index.html`; `?sample` after the address opens the sample. To put it on a web server, `node explorer/publish.mjs <folder>` writes the page and the library in a folder that is complete in itself. What the page shows is made by `document.js`, which the tests of the package check (`test/explorer.test.js`).

## MiniBer for JavaScript and TypeScript

[miniber-js](https://github.com/spallaro/miniber-js) is the same library for JavaScript and TypeScript, in a repository of its own: one code base in TypeScript, without dependencies, for Node.js and browsers. It is on npm as [`miniber`](https://www.npmjs.com/package/miniber).

It has everything the .NET library has: the nodes, the ASN.1 modules, JSON and XML, and TypeScript types generated from the modules in place of the generated C# classes. The guide in the wiki is for both, with every example in the two languages: [JavaScript and TypeScript](https://github.com/spallaro/MiniBer/wiki/JavaScript-and-TypeScript) says how the names of one become those of the other.

The two libraries are tested on the same data, about 1,300 cases for the nodes and the modules of the RFCs with values to decode for the schema, so that what one makes of some bytes, the other does too: see [Building and testing](https://github.com/spallaro/MiniBer/wiki/Building-and-testing).
