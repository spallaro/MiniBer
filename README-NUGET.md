# MiniBer

Versatile **ASN.1** parser and encoder for .NET (BER/DER/CER/TLV).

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
