# Changelog for MiniBer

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

## 3.1.0

Found by reading the ASN.1 modules of RFC 5912 as they are published: the fifteen modules are now read together, and a certificate is decoded with them. The modules are among the test data, and classes are generated from them.

### Added

- A class given for a parameter of a parameterized type, which can govern the parameters after it: `AlgorithmIdentifier{ALGORITHM-TYPE, ALGORITHM-TYPE:AlgorithmSet}`, used as `AlgorithmIdentifier{SIGNATURE-ALGORITHM, {SignatureAlgorithms}}`. It was reported, and the values kept as nodes.
- In an object set, the objects another object gives for a field: `{ sa-rsaWithSHA1.&smimeCaps | ... }`. The set was skipped and reported.

### Fixed

- A name imported from a module that imports it in turn (X.680 13.13) was an error ("... is imported from B, but B doesn't define it"). It is taken from the module that defines it, which is the one Asn1Module.Imports now names.
- A set of values of a type written with more than one word (CertCheckSet OBJECT IDENTIFIER ::= { ... }) was an error. It is skipped and reported, like the other value sets.

## 3.0.0

### Breaking changes (see "Upgrading from 2.x" in the README)

- Nodes are read-only. The properties of Node have no public setter, Node has no public constructor, and Nodes is a read-only list (`IReadOnlyList<Node>`), no longer a `List<Node>`. A node can't say inconsistent things about itself any more (a length that is not the one of its contents, a negative tag number).
- Node.TryParseSubNodes takes an out parameter for the nodes it finds, and doesn't change the node: TryParseSubNodes(out Nodes? nodes), TryParseSubNodes(options, out Nodes? nodes).
- Node.IdentifierOctets and Node.LengthOctets are `IReadOnlyList<byte>`, no longer `List<byte>`.
- The obsolete Node.IndefinitiveLength and Node.LengthOctects are removed: use IndefiniteLength and LengthOctets.
- REAL is a double in generated classes (it was a Node) and in values read with AsDynamic().
- Strict decoding (RequireDer, RequireCer) rejects a REAL that is not in the canonical form of X.690 11.3: base 2, no scaling factor, an odd mantissa, the exponent in the fewest octets; NR3 for the decimal form.

### Removed

- The GitHub Actions workflow added in 2.2.0: tests and the Native AOT check are run locally (see "Examples and tests" in the README).

### Added

- Information object classes (X.681): the definition of a class (CLASS { ... } WITH SYNTAX { ... }) is read and kept in the schema, no longer skipped with a diagnostic. Asn1Schema.GetClass and TryGetClass, Asn1Module.Classes; Asn1Class with its fields (Asn1ClassField: kind, type, UNIQUE, OPTIONAL, DEFAULT) and its syntax (Asn1SyntaxItem). 
- Information objects and object sets (X.681): read with the WITH SYNTAX of their class, or as a list of fields, and kept in the schema, no longer skipped with a diagnostic. Asn1Schema.GetObject, TryGetObject, GetObjectSet and TryGetObjectSet, Asn1Module.Objects and ObjectSets; Asn1Object with what it gives for each field (Asn1FieldSetting: a type, a value, an object or an object set); Asn1ObjectSet with its objects, those of the sets it names included, and Find(field, objectIdentifier). Objects and sets written in place, objects imported from other modules and Module.name references are read. 
- Types found in the object sets (table constraints, X.682): the value of an open type CLASS.&Type({ObjectSet}{@component}) is decoded with the type the object set gives for the identifying component, and given in Asn1Element.DefinedValue, with no definedBy table; also for SET OF and SEQUENCE OF such values, and inside parameterized types. Encode builds such a value from plain values, when the identifying component is given. A definedBy table given to Decode is asked first, and now also for open types.
- JSON and XML write the values found this way as values (the value of an open type, the value inside an OCTET STRING with CONTAINING), no longer as the hexadecimal digits of their encoding, and FromJson and FromXml read them back; the digits are still read.
- TYPE-IDENTIFIER and ABSTRACT-SYNTAX (X.681 annexes A and B) are classes of every module: their objects and object sets are read, and Asn1Schema.GetClass gives them. Another name for a class (OTHER-NAME ::= TYPE-IDENTIFIER) is read as the class. INSTANCE OF CLASS is the SEQUENCE of X.681 annex C, with type-id and value, no longer an open type kept as a node; with an object set, the value is of the type the set gives for type-id.
- Contents constraints (X.682): the value inside an OCTET STRING (CONTAINING Type), or a BIT STRING of whole octets, is decoded and given in DefinedValue; Encode takes the value in place of the bytes, and encodes it with DER. A value that is not of the type is an error only with DecodeOptions.CheckConstraints. With ENCODED BY the contents are not looked into.
- A field of a class as a type: CLASS.&id is a value of the type of the field (it was an open type, kept as a node), and in generated classes a property of that type (it was a Node). Asn1Type.ClassField, ObjectSet and Contained; DefinedBy also for open types.
- Parameterized types (X.683): Name{parameters} ::= Type is read where it is used (Name{...}), with what is given for its parameters (a type, a value, an object or an object set), no longer skipped with a diagnostic; its values are decoded and encoded like those of any other type, no longer kept as nodes. The same parameters give the same type, so a parameterized type can use itself. Other parameterized assignments (objects, object sets, classes, values) and parameters that are sets of values are still reported. Generated classes have a class for each way a parameterized type is used, named after it (Pair, Pair2); these properties were a Node.
- XML Encoding Rules (BASIC-XER, X.693): Asn1Schema.ToXml and FromXml, and ToXml() and FromXml(xml) on generated classes. A DTD is refused; nesting is limited to 64 levels. EXTENDED-XER is not supported.
- Node.WithContents(bytes) and Node.WithNodes(nodes): copies of a node with other contents or other inner nodes, to change a tree. Nodes.Empty.
- JSON Encoding Rules (JER, X.697): Asn1Schema.ToJson writes a decoded value, or a value given as for Encode, as JSON; Asn1Schema.FromJson reads it back, optionally checking the constraints. Generated classes get ToJson() and FromJson(json). The JSON reader and writer are part of the library: no dependency, AOT safe. Checked against the forms the asn1tools test suite expects for the same types and values, as is the XML of BASIC-XER.
- DecodeOptions.NoCopy: the data is decoded where it is, without the copy the decoder otherwise makes; the nodes refer to the given array. Taken wherever DecodeOptions are: Decoder, Asn1Schema.Decode, generated classes.
- Decoder.Decode(data, offset, count, options[, maxDepth, maxNodes]): a part of an array. Decoder.Decode(`ReadOnlyMemory<byte>`, ...) on .NET 6 and later. Asn1Schema.Decode(data, offset, count, ...).
- Asn1Schema.Encode(type, value, rules, checkConstraints): the constraints of the schema checked before encoding, on request.
- Asn1Schema.Decode(node, type, options): an already decoded node (e.g. the contents of an OCTET STRING) decoded with RequireDer, RequireCer or CheckConstraints.
- Asn1Element.Time also reads DATE and DATE-TIME values, and the new Asn1Element.TimeOfDay reads TIME-OF-DAY, with or without the separators of the value notation. Their Value is still the text.
- Tests on altered data: certificates, random bytes and ASN.1 modules changed at random must give a value or the documented exception. No defect was found.
- MiniBer.Examples: an example for REAL values and constraints; its output is kept in expected-output.txt, and the program, also published with Native AOT, compares its own output with it (the verify option).

### Changed

- Node.TryParseSubNodes reads the contents of a decoded node where they are, without copying them twice.
- DecodeOptions.CheckConstraints now interprets the whole constraint notation of X.680 49 to 51, not only values, ranges and SIZE: permitted alphabets (FROM), inner subtyping (WITH COMPONENT, WITH COMPONENTS), contained subtypes, intersections, EXCEPT, ALL EXCEPT, open bounds, single values of strings and BOOLEAN. Data that breaks one of these, accepted with the option in 2.4.0, is now rejected. Extensible, PATTERN and user-defined constraints still never reject.
- NuGet README: brought up to the current features (it was last updated for 2.0.1).

## 2.4.0

### Added

- DecodeOptions.CheckConstraints: with a schema, values are checked against the constraints of their types that are values, ranges, sizes and unions of them (INTEGER (1 | 3 | 5..7), OCTET STRING (SIZE (16)), SEQUENCE (SIZE (1..MAX)) OF). Extensible constraints, permitted alphabets and the other kinds are not interpreted. Generated classes take the option too.
- REAL: Node.ReadReal() reads the binary (base 2, 8, 16) and decimal encodings and the special values as a double; Node.Real(double) writes the DER/CER form; Asn1Element.Real; Asn1Schema.Encode takes a number for a REAL.
- Asn1Schema.Encode takes dynamic values: an ExpandoObject for a SEQUENCE, SET or CHOICE, and values read with AsDynamic(). Keys that are not ASN.1 names are matched without hyphens, underscores and case (ship_to is ship-to), for dictionaries too.
- Generated classes: Decode(data, options, maxDepth, maxNodes), on the classes and on the module class.
- The tests workflow publishes MiniBer.Examples with Native AOT and runs it.

## 2.3.0

### Added

- Asn1Element.AsDynamic(): decoded values for the C# dynamic keyword. Components are read as members (order.customer, order.items[0].quantity) and give plain values: int, long or BigInteger for INTEGER, the item name for ENUMERATED, a list for SEQUENCE OF. An absent OPTIONAL component is null, an unknown name throws RuntimeBinderException. Optional: marked as not usable with Native AOT and trimming, the rest of the library does not depend on it.

## 2.2.0

### Added

- Decoder.Decode(data, options, maxDepth, maxNodes): a limit on the number of decoded nodes, inner ones included, for data from the outside (a node takes about 120 bytes whatever its size). Decoder.NoNodeLimit, the default, is no limit. Asn1Schema.Decode has the same overloads, with maxDepth and maxNodes.
- A GitHub Actions workflow builds the solution and runs the tests at every push and pull request.

### Changed

- Generated classes: a required SEQUENCE OF or SET OF property starts as an empty list instead of null, so it can be filled with a collection initializer or Add. An object encoded without setting it now writes an empty list, where it threw before. OPTIONAL lists still start as null.
- The package has its project URL (the GitHub repository).
- MiniBer.Examples follows the guide of the README: one example per chapter, generated classes included.

## 2.1.0

No change to the public API, but decoding is stricter in several places and CER output changed for long character strings: read the "Changed" list before updating.

### Changed

- Strict decoding (RequireDer, RequireCer) checks the characters of the string types: valid UTF-8, BMPString and UniversalString lengths, no surrogates in a BMPString, the character sets of NumericString, PrintableString, IA5String and VisibleString. With a schema, also under implicit tags. Data with such characters, accepted before, is now rejected in strict mode.
- Asn1Schema.Decode: an ENUMERATED value that is not one of the items throws Asn1ParseException, unless the type is extensible. It was accepted before, and became an undefined enum value in generated classes.
- Strict decoding with a schema checks INTEGER value ranges written as a single range: (1..1000), (0..MAX), (0..maxValue). Extensible ranges, unions and the other constraints are still not interpreted.
- Asn1Element.Int32 and Int64 throw Asn1ParseException, not OverflowException, when the INTEGER in the data doesn't fit them; so does Decode of a generated class.
- Node.Utf8String, and Asn1Schema.Encode of a UTF8String, throw ArgumentException for an unpaired surrogate, instead of writing U+FFFD in its place.
- Node.Create(tag, contents) copies the contents, like Node.OctetString.
- Encoder.Encode throws InvalidOperationException for a node with a negative TagNumber, instead of writing a wrong identifier octet.
- Generated classes: a CHOICE alternative called "none" is now None2 (it didn't compile before, see Fixed).
- Memory: a decoded node no longer holds two lists for its identifier and length octets; they are read from the decoded data when asked for. Data made of very many small values takes about half the memory (245 MB instead of 443 MB for 2 million empty values).
- Encoder: constructed values are written straight into the output, without a buffer per node (re-encoding 2 MB under 60 nested SEQUENCEs allocates 9 MB instead of 349 MB).
- Encoder, DER and CER: a decoded SET whose components already are in the order of their encodings is left as it is. It may be a SET OF (the node doesn't say), and it was re-sorted by tag before, changing valid data.
- Schema decoding computes the tags a type can start with once per type.
- Asn1Element.ToString writes an INTEGER longer than 64 octets as its size: writing it in decimal took seconds for large values (6 s for 300 KB).
- Exception messages quote at most 40 characters of text taken from the data, in printable ASCII only.
- Node.TryParseSubNodes returns false only for contents that are not TLVs (Asn1ParseException); it no longer catches other exceptions, nor writes to System.Diagnostics.Trace.
- Constructed strings: the segments must be OCTET STRINGs (BIT STRINGs for a BIT STRING) or carry the tag of the string type itself. Other values among the segments, read as contents before, throw Asn1ParseException.

### Fixed

- Asn1Schema.Parse: types or values nested very deeply (some hundreds of levels) exhausted the stack and ended the process. Nesting is limited to 100 levels, with an Asn1SchemaException.
- Asn1Schema.Parse: a CHOICE that is one of its own alternatives without a tag (A ::= CHOICE { x A, y INTEGER }) was accepted, and decoding with it exhausted the stack. It is an Asn1SchemaException.
- CER: the segments of a character string longer than 1000 octets were written with the tag of the string type (e.g. 0C for a UTF8String) instead of OCTET STRING (04, X.690 8.23.6), and strict CER decoding expected the same. Other implementations (System.Formats.Asn1 among them) reject such data. Both now use OCTET STRING; segments with the old tags are still read as BER.
- Asn1Schema.Encode: a BIT STRING without named bits that differed from its DEFAULT only by trailing zero bits ('1010'B against DEFAULT '101'B) was taken as equal and left out, so the value was lost. Trailing zero bits are ignored only with named bits. Strict decoding compares the same way.
- Generator: a CHOICE with an alternative called "none" didn't compile (CS0102).
- Asn1Schema.Decode: a SEQUENCE, SET, SEQUENCE OF or SET OF in the primitive form was read as empty and its contents ignored, also with RequireDer under an implicit tag. It throws Asn1ParseException.

## 2.0.3

### Changed

- Source Link: the PDBs map the sources to GitHub at the built commit, so a debugger can step into them; the package metadata names the repository and the commit.
- Deterministic release builds: the same commit gives the same assemblies in any folder and checkout (fixed copyright year, normalized paths, line endings pinned by .gitattributes).
- README: a complete guide, in 15 chapters, to all the features (nodes, reading values, strict DER/CER, untrusted data, building and encoding, ASN.1 modules, schema decoding and encoding, generated classes), with every example checked by running it; API reference completed.

### Fixed

- Asn1Schema.Encode: a BIT STRING with named bits given as a BitString or byte[] (or a decoded element) kept its trailing zero bits, so the DER and CER output was rejected by Decode with RequireDer/RequireCer (X.690 11.2.2). It is now written without them, as when given as bit names; unchanged with a SIZE constraint.
- Asn1Schema.Diagnostics: the message for an information object class field named only the class ("ALGORITHM.&"): it now names the field ("ALGORITHM.&id").

## 2.0.2

### Changed

- The assemblies in the package are strong-name signed (public key token cf4485e69f785a73): MiniBer.dll for every target framework and the MiniBer.Generator analyzer. Versions up to 2.0.1 were not signed.

### Fixed

- Packing without building (pack with the no-build option) failed with NETSDK1085, because the package target asked to build the generator.

## 2.0.1

### Changed

- NuGet README: installation, examples (decoding and typed values, encoding, ASN.1 schema, generated C# classes) and links to the full documentation on GitHub.

### Fixed

- Tests: code coverage is collected on net8.0 and net10.0 too (PublishAot removed from the test project); new tests for OBJECT IDENTIFIER names, DEFAULT values and SET ordering. No change to the library.

## 2.0.0

### Breaking changes

- Target frameworks: net462, net472, net6.0, net8.0 and net10.0 (were netstandard2.0 and net8.0). Platforms that only consume .NET Standard libraries (Mono, Unity, Xamarin) are no longer supported.
- TagNumber of tags with three or more identifier octets: multi-octet tag numbers were summed instead of composed in base 128 (e.g. DF 81 04 is now 132, was 5). Searches by IdentifierOctets are not affected.
- Length of an indefinite-length node is the length of its contents, without the end-of-contents octets (was 128).
- Nesting is limited to Decoder.DefaultMaxDepth (64) levels: deeper data throws Asn1ParseException (use Decode(data, options, maxDepth) to change it).
- IndefinitiveLength and LengthOctects are [Obsolete]: use IndefiniteLength and LengthOctets.

### Added

- Tag struct (class and number) and UniversalTypes enum; Node.Tag, Node.IsConstructed, public Node.Offset.
- Nodes.Search(Tag), Search(Classes, int), recursive overloads of every Search, First(), Descendants().
- Typed readers on Node: ReadBoolean, ReadInteger (BigInteger), ReadInt32, ReadInt64, ReadEnumerated, ReadNull, ReadBitString, ReadOctetString, ReadObjectIdentifier, ReadRelativeObjectIdentifier, ReadString, ReadUtcTime, ReadGeneralizedTime; constructed (BER) strings are concatenated.
- Encoder.Encode(node or nodes, EncodingRules): BER (decoded data re-encoded byte for byte), DER (minimal lengths, primitive strings, sorted SET and SET OF) and CER (indefinite lengths, 1000-octet string segments).
- Factory methods on Node: Create, Sequence, Set, SetOf, Boolean, Integer, Enumerated, Null, BitString, OctetString, ObjectIdentifier, RelativeObjectIdentifier, Utf8String, PrintableString, IA5String, String, UtcTime, GeneralizedTime; Implicit() and Explicit() tagging.
- DecodeOptions.RequireDer and DecodeOptions.RequireCer: data that breaks the DER or CER rules throws Asn1ParseException, naming the X.690 clause and the offset.
- MiniBer.Schema.Asn1Schema.Parse(): ASN.1 module text (X.680, 1988 syntax included) into a schema, with IMPORTS, COMPONENTS OF, EXPLICIT/IMPLICIT/AUTOMATIC TAGS, extension markers, OBJECT IDENTIFIER and INTEGER values; unsupported constructs (information object classes, parameterization, MACRO) reported in Diagnostics; errors with module, line and column.
- Asn1Schema.Decode and Asn1Schema.Encode: values of schema types as Asn1Element trees (named fields, CHOICE alternatives, DEFAULT values, ANY DEFINED BY through a table, unknown extensions kept) and from dictionaries, enumerables, Asn1Choice and .NET values; with RequireDer/RequireCer, the rules that need the schema are checked too (implicitly tagged contents, DEFAULT values, named bits, SET and SET OF order).
- MiniBer.Generator, a source generator in the package: ASN.1 modules given as AdditionalFiles (`*.asn`, `*.asn1`) become C# classes, enums and a static class per module with values and Decode.../Encode... methods; errors and unsupported constructs reported as compiler diagnostics (MBG001, MBG002) at the line of the .asn file.
- Asn1Fields and Asn1Null, for Asn1Schema.Encode and the generated classes.
- MiniBer.Examples Example03 (reading values), Example04 (encoding), Example05 (schema).
- Tests on every target framework, on the ASN.1 modules of RFC 5280, 5652, 4511, 4120 and 3416, and on a self-signed X.509 certificate.

### Changed

- The input is copied once and nested nodes share it; Node.Contents is copied out on first access, and is safe to read from several threads.
- Still no dependencies; trimming from net6.0, AOT analysis on net8.0 and net10.0.
- Lazy parsing of Nodes removed: it never had any effect (nodes were always parsed at construction).

### Fixed

- A definite length of 128 (81 80) was taken for an indefinite length.
- Indefinite-length encodings never decoded: contents are read as nested TLVs up to the end-of-contents octets, instead of scanning for the first 00 00 bytes.
- Indefinite length on a primitive encoding, lengths over int.MaxValue and the reserved length octet 0xFF throw Asn1ParseException, instead of silently skipping the contents.
- SearchPath() returns null for an empty path or an out-of-range index at any level, and can walk into nodes parsed with TryParseSubNodes().
- Node offsets include identifier and length octets.
- Decoder.Decode() accepts a null array without nullable warnings.
- ReadInt32/ReadInt64 and OBJECT IDENTIFIER subidentifiers (at most 64 octets) can't cost quadratic time on crafted values.
- Wrong lengths in MiniBer.Examples Example02.

## 1.0.3

- FIX: removed unused DecodeOptions.SmartDecode.
- FIX: CHANGELOG file format to txt.
- FIX: created README-NUGET.md for NuGet package.
- FIX: check end of stream while parsing data.
- EVO: review of test methods.
- EVO: added an example project: MiniBer.Examples.

## 1.0.2

- FIX: stop Nodes.Parse() if Data is empty.
- FIX: removed test TLV_Error01().

## 1.0.1

- Updated README.md

## 1.0.0

- First released version