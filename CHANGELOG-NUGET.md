# Changelog for MiniBer

Versions 4.x. The changes of the earlier versions are in the full changelog:
https://github.com/spallaro/MiniBer/blob/main/CHANGELOG.md

## Unreleased

### Changed

- MiniBer for JavaScript and TypeScript and MiniBer Explorer for the web are now in a repository of their own, [miniber-js](https://github.com/spallaro/miniber-js), with their history. The npm package is the same.

## 4.8.0

### Fixed

- `Asn1Schema.Parse` reads the assignment written on the same line after one that is skipped: in `T{X Y} ::= INTEGER U ::= BOOLEAN`, `U` was lost, with a warning about an information object named `INTEGER`. Also in MiniBer for JavaScript.
- `Asn1Schema.Parse` reads an object whose class has a `WITH SYNTAX` with an optional group that begins with a field, when the group is not there: with `WITH SYNTAX { [&Type] IDENTIFIED BY &id }`, the object `{ IDENTIFIED BY 4 }` was skipped with a warning. Also in MiniBer for JavaScript.
- A bracket that is not closed in an assignment that is skipped gives an error that says which bracket and where, as in `"(" is not closed.`, not `Module M has no END.` Also in MiniBer for JavaScript.

## 4.7.1

A version of the npm package alone: the NuGet package has no changes, and stays at 4.7.0.

### Fixed

- MiniBer for JavaScript: `fromXml` reads the XML declaration, and refuses one that is not valid, as the .NET library does: a version that is not `1.0`, no version, `standalone` that is not `yes` or `no`, an attribute it doesn't have, one written twice or out of order, no white space between two, a value without quotes. Before, anything up to `?>` was taken.
- MiniBer for JavaScript: the modules in the code that `generateTypeScript` writes keep a line break written as carriage return and line feed inside a quoted string, as in `"a\r\nb"`: the value of the string, or of a `DEFAULT`, is the one the module gives. Before, the generated code read it with a line feed alone.
- MiniBer Explorer for the web: data with very many values, 200,000 of them, is shown at once: the rows of the structure are put in the page as they are scrolled to, not all when the data is opened, which took ten seconds.

## 4.7.0

### Changed

- With `RequireDer` or `RequireCer`, a REAL in decimal form is valid only in the one form of X.690 11.3.2: NR3, a mantissa without leading or trailing zeros, `.E`, and the exponent without what can be left out (`15.E-1`, `1.E+0`). Without those options a decimal REAL is read only if it is a number of ISO 6093: `NaN`, `Infinity` and the like, which the parser of the framework took, throw `Asn1ParseException`. Also in MiniBer for JavaScript.
- With `RequireDer` or `RequireCer`, EXTERNAL, EMBEDDED PDV and CHARACTER STRING in primitive form are refused, as a primitive SEQUENCE is; TIME, DATE, TIME-OF-DAY, DATE-TIME, DURATION, OID-IRI and RELATIVE-OID-IRI must be primitive, the first five with contents of visible ASCII characters and not empty, the last two of valid UTF-8; universal tag numbers that no type has (15, and 37 and above) are refused. Also in MiniBer for JavaScript.
- With `RequireCer`, a string in segments whose last segment is empty is refused (X.690 9.2). Also in MiniBer for JavaScript.
- `NoData` together with `RequireDer` or `RequireCer` checks what identifier and length octets say by themselves: the form of each universal type, the length of BOOLEAN, INTEGER, ENUMERATED, NULL and BIT STRING, the strings of CER longer than 1000 octets, the end-of-contents octets out of place. Before, only the form of the lengths was checked. Also in MiniBer for JavaScript.
- `Asn1Schema.Decode` with `RequireDer` or `RequireCer` refuses a component equal to its `DEFAULT` also when it is a UTCTime or GeneralizedTime (whatever way the module writes the time), a RELATIVE-OID, or an OCTET STRING whose `DEFAULT` is written in binary digits; `Encode` leaves those out. Also in MiniBer for JavaScript.
- `Asn1Schema.Parse` has limits where a short module gave a schema without end: 10,000 components in a type that has `COMPONENTS OF`, 16 levels of parameterized types used one in the other, 1,000,000 objects in all the object sets, 100 levels of object sets or values that refer to one another, 256 components in an OBJECT IDENTIFIER value, 4096 digits in a number, 1,048,575 as the number of a named bit. Beyond them it throws `Asn1SchemaException`. Also in MiniBer for JavaScript.
- `FromJson` and `FromXml` read 1,000,000 values at most (elements, for XML): beyond them they throw `Asn1ParseException`. Also in MiniBer for JavaScript.
- `FromXml` refuses a text with more than 64 levels of elements also where the deeper ones are of a later version of the type: those were passed over, whatever their depth. Also in MiniBer for JavaScript.

### Fixed

- The limits `maxDepth` and `maxNodes` of `Asn1Schema.Decode` hold also for the value inside an `OCTET STRING (CONTAINING T)` or `BIT STRING (CONTAINING T)`: its levels go on from the string, its nodes count with the others. `Node.TryParseSubNodes` has an overload with the two limits. Also in MiniBer for JavaScript.
- `ToJson` and `ToXml` throw `Asn1ParseException` at once for an INTEGER or ENUMERATED of more than 4096 characters, the most that `FromJson` and `FromXml` read. Before, a number of megabytes was turned into digits, in a time that grows with the square of its length. Also in MiniBer for JavaScript.
- An arc of an OBJECT IDENTIFIER or RELATIVE-OID given as text (`Node.ObjectIdentifier`, JSON, XML, a module) with more digits than 64 octets can hold is refused before it is read as a number: a megabyte of digits took minutes. Also in MiniBer for JavaScript.
- `FromXml` refuses a text with more than 64 levels of elements while it reads it, before anything is built from it, and reads hexadecimal digits in a time in proportion to their number. Also in MiniBer for JavaScript.
- `ToXml` and `ToJson` of an element decoded from data throw `Asn1ParseException`, not `ArgumentException`, when the data holds what can't be written, as a UTF8String with the character U+0001 for XML. So does `Encode` of such an element. Values given by the caller still throw `ArgumentException`. Also in MiniBer for JavaScript.
- Error messages quote at most 64 characters of a name or a value given as text. Also in MiniBer for JavaScript.
- `Asn1Schema.Parse` throws `Asn1SchemaException` for a constraint that includes the type it is written for, as in `D ::= INTEGER (D)`. Constraints that include the same type many times, and CHOICE types with the same CHOICE in many alternatives, are looked at once: every level of them doubled the time of decoding. Also in MiniBer for JavaScript.
- `Asn1Schema.Parse` reads in a time in proportion to the text many components without a name, and long chains of object sets and of OBJECT IDENTIFIER values. Object sets written each before the one it includes, 100,000 of them, no longer end the process. Also in MiniBer for JavaScript.
- `Asn1Schema.Parse` takes as digits those of ASCII alone: a digit of another script, as U+0663 where a number is expected, throws `Asn1SchemaException`, not `FormatException`. Also in MiniBer for JavaScript.
- The generated classes compile when a type has the name of a member that its class has already, as `Decode` or `ToJson`: the class takes another name (`Decode2`). The generated decoder of a type that is `NULL` checks the data, as the others do.
- MiniBer Explorer, the Windows program: text with many `-----BEGIN` lines and no end is read in a time in proportion to its length, and no longer ends the program; data with more than 200,000 values is not shown, and says so; an error that nothing else takes is shown in a message, and the program stays open.
- MiniBer for JavaScript: `decode` given a `Buffer` of Node.js copies the data, as it does for a `Uint8Array`, unless `NoCopy` is asked. Before, the nodes kept the octets of the `Buffer`, and changed when it did.
- MiniBer for JavaScript: a SEQUENCE or SET decoded with very many components of a later version, 300,000 of them, is written again by `encodeElement` and by the codecs of the generated types. Before, they threw a `RangeError` of the engine.
- MiniBer for JavaScript: `fromXml` refuses an XML declaration that is not at the start of the text, and `]]>` in text, as an XML reader does.
- MiniBer for JavaScript: an encoding started while another is being written, by a getter of a node, no longer changes the header that was being written.
- MiniBer for JavaScript: `generateTypeScript` gives files names that are different also for a file system that takes `Foo.ts` and `FOO.ts` as one file: the modules `Foo` and `FOO`, or a module `Asn1Schema` and the file `asn1Schema.ts`, no longer write over each other. The schema in the generated code is the one the code was written from also when a comment of a module holds a carriage return alone.
- MiniBer for JavaScript: `miniber generate` with `--out` that names a file, or a folder that can't be written, ends with one line that says so, not with a stack trace.
- MiniBer for JavaScript: the npm package is compiled again when it is packed, so that it can't hold the code of an earlier build.
- In the repository, not in the packages: MiniBer Explorer for the web writes the names of the files and the text of the modules in the comments of the example without the characters that end a comment, and quotes the names of the files in the `miniber generate` command it suggests; data with more than 200,000 values is not shown, and says so; the page has a content security policy that lets it load only its own files.

## 4.6.0

### Fixed

- `Asn1Schema.Parse` throws `Asn1SchemaException`, with the position, for an information object class written where a type is expected inside a parameterized type, as in `T{X} ::= SEQUENCE { a CLASS { ... } }` once `T` is used. Before, an exception that is not of the library came out. Also in MiniBer for JavaScript, where it was an `Error` that is not `Asn1SchemaError`.
- `Encoder.Encode` with CER, or with BER for a node that keeps its indefinite length, throws `Asn1ParseException` for an inner node `[UNIVERSAL 0]` without contents. Its octets, `00 00`, are those that end an indefinite length: the data written before was read back without that node and with two octets left over. Also in MiniBer for JavaScript (`Asn1ParseError`).
- `Asn1Schema.Parse` throws `Asn1SchemaException` for a `COMPONENTS OF` that refers back to its own type through a type written inside another, as in `B ::= SEQUENCE { b SEQUENCE { COMPONENTS OF B } }`, and for more than 100 of them one inside the other. Before, the first was read without end. Also in MiniBer for JavaScript.
- `Asn1Schema.Parse` throws `Asn1SchemaException` for a `DEFAULT` that holds its own component, as in `A ::= SEQUENCE { a A DEFAULT {} }`: the value has no end. Before, the module was read and decoding with it ended the process. Also in MiniBer for JavaScript, where it was a `RangeError`.
- `Asn1Schema.Parse` throws `Asn1SchemaException` for `INSTANCE OF` written more than 100 times in a row, as for the other types nested too deep. Also in MiniBer for JavaScript.
- With a type that is its own contents, as in `A ::= OCTET STRING (CONTAINING A)`, `FromJson` and `Encode` given plain values read the value inside the value for 16 levels, as decoding does, and then take the octets. Before, they went on until the process ended. Also in MiniBer for JavaScript.
- The generated classes keep on one line the text of a type in their comments: a line end written inside a string of the module, also U+0085, U+2028 and U+2029, no longer ends the comment.
- The generator reports `MBG001` for a type that is a list of itself, as in `T ::= SEQUENCE OF T`, which has no C# type. Before, the compiler ended.
- MiniBer for JavaScript: an INTEGER of many octets is read and written in a time that grows with its length, not with the square of it; 200,000 octets took ten seconds.

## 4.5.2

### Fixed

- `Asn1Schema.Parse` no longer reads without end a module that is not valid, where a `}` with no `{` of its own comes before `::=` after an information object class that is not understood: it throws `Asn1SchemaException`. Also in MiniBer for JavaScript.

## 4.5.1

### Added

- MiniBer Explorer, the Windows program and the web page (in the repository, not in the packages): the contents of a primitive value can be read as nodes, when asked. Some values hold a whole encoding, as the OCTET STRING of an X.509 extension and the BIT STRING of a public key do: *Read contents as nodes* (Ctrl+R in the program, a button beside the selected value in the page) shows the nodes inside the row, with their bytes marked like the others. Nothing is read this way unless asked, and what was read can be taken back.

### Changed

- Generated classes: `Decode` throws `Asn1ParseException` when a BIT STRING with named bits has a bit set after the first 64, which its `[Flags]` enum can't hold. Before, the bit was lost without a word.
- The guide, with the API reference, is in the [wiki of the repository](https://github.com/spallaro/MiniBer/wiki), a page for each chapter. It is one for the two libraries: every example is in C# and in JavaScript / TypeScript, each chapter says where the two differ, and the API reference lists the members of both side by side. The README of the repository and that of the npm package keep the overview, a quick look and the list of the pages.
- npm package: encoding is faster, about twice for nodes and three times for JSON on a certificate. Nothing changes in what is written.
- MiniBer Explorer for Windows has the version number of the library, in place of one of its own (it was 0.1.0): its About window shows it.

### Fixed

- Components without a name brought into a type by `COMPONENTS OF` (1988 syntax) are named as those written in the type: the first one keeps the empty name, the others take the name of their type (`t3`, `integer3`). Before they all had the empty name, and only one could be found or given.

## 4.5.0

### Added

- `DecodeOptions.Lazy`: the decoder reads the first level of the data, and the inner nodes of a node are read the first time `Node.Nodes` is asked for. Decoding large data costs what is looked at, not all of it. Data that is not valid is found when the part that is not valid is read, with the exceptions of decoding without the option; a part that is never read is never checked. With a schema the option has no effect. The same option is in the npm package (`node.nodes`).
- The DEFAULT of a REAL, and of a type with values inside (SEQUENCE, SET, SEQUENCE OF, SET OF, CHOICE), is given when the component is absent: the element has the value written in the module, also when it is the name of a value of the module, with its fields, items and node. Generated classes and generated TypeScript types have the property set. A value equal to such a DEFAULT is not encoded, and `RequireDer` refuses it in the data. Before, the element had no value and the property was left unset.
- Real numbers in ASN.1 modules: `3.14`, `1.5E3`, `25E-1` (`Asn1ValueKind.Real`). Before, a module with one was refused.
- In the repository, not in the packages: MiniBer Explorer for the web (`MiniBer.Explorer.Web`), the page that shows what the library reads in encoded data, as MiniBer Explorer does on Windows. It is made with MiniBer for JavaScript and reads everything in the browser.
- In the repository, not in the packages: MiniBer Explorer for the web has an Example tab, with a TypeScript program that reads the open data with the generated types, as the Windows program has one in C#.

### Changed

- Components without a name (1988 syntax): the first one of a type keeps the empty name; the others now take the name of their type with a small initial (`boolean`, `time`, `time2`). Before they all had the empty name, so only the first could be found in an element, given in a dictionary, or written in JSON and XML; generated classes and generated TypeScript types left the others out.
- npm package, generated TypeScript types: a BIT STRING with named bits also gives the bits that are set and have no name, as their numbers, and takes them when encoding. The type of the property is `("read" | "write" | number)[]` instead of `("read" | "write")[]`: code that assigns it to an array of the names alone needs to be changed.
- A decoded node takes about 72 bytes instead of 120 (.NET): decoding large data is faster, about twice on a list of 40,000 nodes, and takes a third less memory. Nothing changes in what a node gives.

### Fixed

- XML of a component without a name (1988 syntax): `ToXml` wrote an element without a name, `<>5</>`, which is not XML and could not be read back. The element is now named after the type of the component (`<INTEGER>5</INTEGER>`, `<Time>...</Time>`), and `FromXml` reads it; the same for an alternative without a name of a CHOICE.
- Generated classes: a BIT STRING with named bits lost the bits that are set and have no name. They are kept in the `[Flags]` enum as their values, for the first 64 bits, and written back.
- In the repository, not in the packages: MiniBer Explorer for Windows stopped with an error on a value with a REAL that is not a number. The value is shown, and a check says that JSON and XML can't be written.

## 4.4.2

### Changed

- From this version, the npm package `miniber` (MiniBer for JavaScript and TypeScript) has the version number of the NuGet package, and the two are released together. Its first version, 0.1.0, was published with a number of its own: it does what 4.4.1 does.

### Fixed

- REAL in JSON and XML, on .NET Framework (4.6.2 and 4.7.2). `ToJson` and `ToXml` wrote other digits than on .NET 6 and later (`0.79999999999999993` for `0.7999999999999999`, `1E+15` for `1000000000000000`), and for some numbers digits that don't give the number back (`0.84551240822557` for `0.8455124082255701`). `FromJson` and `FromXml` gave, for some numbers, the double next to the nearest one. The library now writes and reads the digits itself: the shortest that give the number back, and the nearest number, the same on every framework and in MiniBer for JavaScript.

## 4.4.1

### Fixed

- Absent components with a DEFAULT, in `Asn1Element` and in generated classes:
  - a BIT STRING with named bits had no `NamedBits`, so the property of a generated class was `None` instead of the DEFAULT, and encoding the object again wrote an empty BIT STRING;
  - a DEFAULT of a character string (`note UTF8String DEFAULT "none"`) had no value: `Decode` of a generated class threw `InvalidOperationException`. The element now has the string, and with `RequireDer` a string equal to the DEFAULT is refused when encoded, as for the other types;
  - a BIT STRING DEFAULT written by the names of its bits (`{ read, run }`) or in hexadecimal (`'A0'H`) had no value: it has now;
  - a DEFAULT that can't be given as a value (of a REAL, of a SEQUENCE) made `Decode` of a generated class throw: the property is left as it is.

## 4.4.0

### Added

- `Asn1Null` has the operators `==` and `!=`, which say what `Equals` says: NULL has one value.
- In the repository, not in the package: MiniBer Explorer, a Windows program that shows what the library reads in encoded data (structure with or without a schema, bytes of each value, encoding rules and constraints, JSON and XML).

## 4.3.1

### Fixed

- Asn1Schema.Parse: INTEGER and OBJECT IDENTIFIER values that refer to other values through very many levels (a = b, b = c and so on, some thousands of times) exhausted the stack and ended the process. So did a parameterized value that refers to itself with other arguments, v{T} ::= v{SEQUENCE OF T}. A value is followed through 100 levels, then an Asn1SchemaException is thrown.

## 4.3.0

### Added

- Object sets: ALL EXCEPT (X.680 50.3), { ALL EXCEPT b }, also in parentheses among the other operations. ALL is every object of the class that has a name in the modules given; the set is open (Asn1ObjectSet.IsExtensible), because objects that are not known can be met too. The set was skipped and reported.
- Selection types (X.680 30), number < Pick: the type of that alternative of the CHOICE, with its tag and its constraints, also in generated classes. They were kept as plain nodes and reported.
- INSTANCE OF a parameterized class: INSTANCE OF TYPED{BOOLEAN}. It was kept as a plain node and reported.

### Changed

- INSTANCE OF something that is not an information object class is an error: for the name of a type, or a type written in place (INSTANCE OF INTEGER), Asn1Schema.Parse throws Asn1SchemaException. It was reported in Diagnostics, and the values kept as plain nodes. A class of a module that is not given is still reported.

## 4.2.0

### Added

- A parameterized value inside the braces of an OBJECT IDENTIFIER value: { 1 2 num{7} 8 }, and first, { arc{3} 4 }, where it can be an OBJECT IDENTIFIER the other components follow. The value was refused as an unknown component.
- A field of a parameterized class as a type: TYPED{BOOLEAN}.&id, TYPED{BOOLEAN}.&value. It was kept as a plain node and reported.
- Parameters that are sets of values of a type (X.683), OneOf{INTEGER:Values} ::= INTEGER (Values), used as OneOf{{1 | 2 | 3}}. The use was kept as a plain node and reported.
- Parameterized sets of values (X.683), UpTo{INTEGER:max} INTEGER ::= { 1..max }: UpTo{10} is INTEGER (1..10). They were skipped and reported.

### Changed

- ToXml writes a named number of an INTEGER as an empty element with its name, <high/>, as it does for the items of an ENUMERATED; the other values are still written as numbers. FromXml reads both forms, as before.
- Asn1Type.ToString() gives OID-IRI and RELATIVE-OID-IRI for those types (it gave OidIri and RelativeOidIri).
- New icon of the package: the tree of three nodes of the old logo, white on black.

## 4.1.0

### Added

- Parameterized values (X.683), limit{INTEGER:n} INTEGER ::= n, read where they are used with what is given for their parameters: after "::=" and after DEFAULT (count INTEGER DEFAULT limit{7}). They were skipped and reported.
- Parameterized classes (X.683), TYPED{T} ::= CLASS { ... }, as the class of an object or of an object set: one TYPED{BOOLEAN} ::= { ... }. They were skipped and reported.
- Constraints: the named numbers of an INTEGER and the items of an ENUMERATED are interpreted, as single values and as bounds: Level (low | high), Level (low..mid), Color (ALL EXCEPT red). They never rejected. A range with named numbers is also what strict decoding checks (RangeMinimum, RangeMaximum).
- A DEFAULT of an OBJECT IDENTIFIER that is the name of a value is resolved (Asn1Component.DefaultValue.ObjectIdentifier, and the value a decoded element gives for an absent component).

### Fixed

- An import from a module that no given module is named as, with the identifier of one that is given (FROM PKIX-CommonTypes { ... 57 }, where the module is PKIX-CommonTypes-2009), was reported as from a module not given, and its types were not resolved. The module with that identifier is taken. Found with RFC 5911.

### Changed

- The release notes of the package are CHANGELOG-NUGET.md: the versions of the current major version, as they are in CHANGELOG.md, which stays complete on GitHub. The whole changelog was close to the 35,000 characters NuGet takes.
- Tests: the ten ASN.1 modules of RFC 5911 (CMS and S/MIME with information objects) and the module of RFC 5083 are among the test data. With those of RFC 5912 and RFC 6268 they are 34 modules that import nothing from elsewhere: they are read together without a diagnostic, and classes are generated from them.

## 4.0.0

### Breaking changes (see "Upgrading from 3.x" in the README)

- Generated classes of parameterized types have other names (since 3.0.0 they were the name of the type, with a number after the first: `SIGNED`, `SIGNED2`). A type that is a parameterized type with its parameters gives the class its name, and the class has Decode and Encode: Certificate ::= SIGNED{TBSCertificate} is `Certificate`. The others are named after the type and what is given for its parameters (`PairBoolean`, `AlgorithmIdentifierSignatureAlgorithms`), and are beside the types of the module that uses them, no longer of the module of the parameterized type. Code that names these classes has to be updated.

### Added

- A set of values of a type (X.680 16.6), `Small INTEGER ::= { 1 | 2 | 3 }`, is the type with the set as a constraint; it was skipped and reported. DecodeOptions.CheckConstraints checks its values, and a constraint can name it as a contained subtype: OBJECT IDENTIFIER (CertCheckSet | ACertCheckSet, ...).
- Constraints: a single value that is the name of an OBJECT IDENTIFIER value is interpreted (it never rejected).
- Object sets: INTERSECTION (or "^"), EXCEPT and parentheses, beside UNION; the set was skipped and reported. Two objects are the same if they have the same value in the UNIQUE field of their class. ALL EXCEPT is still reported.
- Parameterized objects and object sets (X.683), read where they are used with what is given for their parameters: Pick{THING:one, THING:Others} THING ::= { one | Others }. They were skipped and reported. Parameterized classes and values still are.
- Generated classes: a component whose type is found when decoding (in an object set, or in a contents constraint) has one more read-only property with the value as it was decoded, named after the component with Decoded: ExtnValueDecoded, ParametersDecoded, ContentDecoded. It is the generated class, enum or value of the type found, as an object to cast; for OCTET STRING (CONTAINING Type) with a plain type, it is of that type. The component itself is still a Node or a byte[].
- Table constraints with more than one identifying component ({@code, @version}), and with components of an outer type ({@..header.kind}, {@header.kind}): the value was kept as a node. Also in Encode, FromJson and FromXml.

### Changed

- Tests: the nine ASN.1 modules of RFC 6268 (CMS with information objects) are among the test data, read with those of RFC 5912; a signed message made by OpenSSL is decoded with them, and classes are generated from them. No defect was found.
