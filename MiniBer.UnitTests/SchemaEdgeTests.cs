using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Edge cases of the schema: OBJECT IDENTIFIER names, DEFAULT values of every representable type,
    /// argument checks, SET and SET OF ties.
    /// </summary>
    [TestClass]
    public sealed class SchemaEdgeTests
    {
        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static Dictionary<string, object?> Fields(params KeyValuePair<string, object?>[] fields) =>
            fields.ToDictionary(f => f.Key, f => f.Value);

        private static KeyValuePair<string, object?> F(string name, object? value) => new(name, value);

        // ---------------------------------------------------------------
        // X.660 names of the first two arcs.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("{ itu-t recommendation 1 }", "0.0.1")]
        [DataRow("{ ccitt question 2 }", "0.1.2")]
        [DataRow("{ itu-t administration 3 }", "0.2.3")]
        [DataRow("{ itu-t network-operator 4 }", "0.3.4")]
        [DataRow("{ itu-t identified-organization 5 }", "0.4.5")]
        [DataRow("{ iso standard 8571 }", "1.0.8571")]
        [DataRow("{ iso registration-authority 6 }", "1.1.6")]
        [DataRow("{ iso member-body 7 }", "1.2.7")]
        [DataRow("{ iso identified-organization 8 }", "1.3.8")]
        [DataRow("{ joint-iso-itu-t 9 }", "2.9")]
        public void ObjectIdentifier_WellKnownNames(string value, string oid)
        {
            var schema = Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN x OBJECT IDENTIFIER ::= {value} END");

            Assert.AreEqual(oid, schema.GetValue("x").Value.ObjectIdentifier);
        }

        [TestMethod]
        [DataRow("{ joint-iso-itu-t standard 1 }")] // second-level names are only defined under itu-t and iso
        [DataRow("{ iso recommendation 1 }")]
        [DataRow("{ itu-t standard 1 }")]
        public void ObjectIdentifier_NameUnderTheWrongArc_Throws(string value)
        {
            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN x OBJECT IDENTIFIER ::= {value} END"));
        }

        // ---------------------------------------------------------------
        // DEFAULT values: left out when equal, kept otherwise.
        // ---------------------------------------------------------------

        private static readonly string[] BitsAC = ["a", "c"];
        private static readonly string[] BitsB = ["b"];

        private static readonly Lazy<Asn1Schema> Defaults = new(() => Asn1Schema.Parse(@"
            D DEFINITIONS IMPLICIT TAGS ::= BEGIN
                S ::= SEQUENCE {
                    oid   [0] OBJECT IDENTIFIER DEFAULT { 1 2 3 },
                    bytes [1] OCTET STRING DEFAULT 'ABCD'H,
                    bits  [2] BIT STRING { a(0), b(1), c(2) } DEFAULT '101'B,
                    flag  [3] BOOLEAN DEFAULT TRUE,
                    seq   [4] SEQUENCE { x INTEGER } DEFAULT { x 1 },
                    last  INTEGER
                }
            END"));

        [TestMethod]
        public void Default_EqualValues_AreLeftOut()
        {
            var encoded = Defaults.Value.Encode("S", Fields(
                F("oid", "1.2.3"),
                F("bytes", new byte[] { 0xAB, 0xCD }),
                F("bits", BitsAC),
                F("flag", true),
                F("last", 7)));

            Assert.AreEqual("30 03 02 01 07", Hex(encoded));

            var decoded = Defaults.Value.Decode(encoded, "S");
            Assert.AreEqual("1.2.3", decoded["oid"]!.ObjectIdentifier);
            CollectionAssert.AreEqual(new byte[] { 0xAB, 0xCD }, decoded["bytes"]!.Bytes);
            Assert.AreEqual("101", decoded["bits"]!.Bits.ToString());
            Assert.IsTrue(decoded["flag"]!.Boolean);
            Assert.IsTrue(decoded["seq"]!.IsDefault);
            Assert.IsNull(decoded["seq"]!.Value); // a SEQUENCE default can't be represented
        }

        [TestMethod]
        public void Default_DifferentValues_AreWritten()
        {
            var encoded = Defaults.Value.Encode("S", Fields(
                F("oid", "1.2.4"),
                F("bytes", new byte[] { 0xAB }),
                F("bits", BitsB),
                F("flag", false),
                F("seq", Fields(F("x", 1))),
                F("last", 7)));

            var decoded = Defaults.Value.Decode(encoded, "S", DecodeOptions.RequireDer);
            Assert.AreEqual("1.2.4", decoded["oid"]!.ObjectIdentifier);
            Assert.IsFalse(decoded["oid"]!.IsDefault);
            CollectionAssert.AreEqual(new byte[] { 0xAB }, decoded["bytes"]!.Bytes);
            CollectionAssert.AreEqual(BitsB, decoded["bits"]!.NamedBits.ToArray());
            Assert.IsFalse(decoded["flag"]!.Boolean);
            Assert.AreEqual(1, decoded["seq"]!["x"]!.Int32); // can't compare with the default: written
        }

        [TestMethod]
        public void Default_EqualValuesWritten_RejectedInStrictDer()
        {
            // oid [0] { 1 2 3 } written although equal to the DEFAULT.
            var data = Hex("30 07 80 02 2A 03 02 01 07");
            Assert.AreEqual("1.2.3", Defaults.Value.Decode(data, "S")["oid"]!.ObjectIdentifier);
            Assert.ThrowsException<Asn1ParseException>(() => Defaults.Value.Decode(data, "S", DecodeOptions.RequireDer));

            // bytes [1] 'ABCD'H written although equal to the DEFAULT.
            var bytes = Hex("30 07 81 02 AB CD 02 01 07");
            Assert.ThrowsException<Asn1ParseException>(() => Defaults.Value.Decode(bytes, "S", DecodeOptions.RequireDer));
        }

        // ---------------------------------------------------------------
        // BIT STRING with named bits: no trailing zero bits (X.690 11.2.2), whatever the value.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Flags = new(() => Asn1Schema.Parse(@"
            F DEFINITIONS ::= BEGIN
                F ::= BIT STRING { read(0), write(1), exec(2) }
                Sized ::= BIT STRING { a(0), b(1) } (SIZE (8))
            END"));

        [TestMethod]
        [DataRow(new byte[] { 0xA0 }, 0, "03 02 05 A0")] // 1010 0000: "101"
        [DataRow(new byte[] { 0xA0, 0x00 }, 3, "03 02 05 A0")]
        [DataRow(new byte[] { 0xA7 }, 3, "03 02 05 A0")]  // unused bits set: ignored
        [DataRow(new byte[] { 0x00 }, 0, "03 01 00")]     // no bit set: empty
        [DataRow(new byte[] { 0xE0 }, 5, "03 02 05 E0")]  // already without trailing zeros
        public void NamedBits_GivenAsBitString_LoseTrailingZeroBits(byte[] bytes, int unusedBits, string expected)
        {
            var encoded = Flags.Value.Encode("F", new BitString(bytes, unusedBits));

            Assert.AreEqual(expected, Hex(encoded));
            Flags.Value.Decode(encoded, "F", DecodeOptions.RequireDer); // valid DER
            Assert.AreEqual(expected, Hex(Flags.Value.Encode("F", new BitString(bytes, unusedBits), EncodingRules.Cer)));
        }

        [TestMethod]
        public void NamedBits_GivenAsBytesOrDecodedElement_LoseTrailingZeroBits()
        {
            Assert.AreEqual("03 02 05 A0", Hex(Flags.Value.Encode("F", new byte[] { 0xA0 })));

            // Decoded from BER with trailing zero bits, encoded again as DER.
            var element = Flags.Value.Decode(Hex("03 02 00 A0"), "F");
            Assert.AreEqual("03 02 05 A0", Hex(Flags.Value.Encode(element)));
        }

        [TestMethod]
        public void NamedBits_WithSizeConstraint_KeepTrailingZeroBits()
        {
            Assert.AreEqual("03 02 00 80", Hex(Flags.Value.Encode("Sized", new BitString([0x80], 0))));
        }

        // ---------------------------------------------------------------
        // Diagnostics.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Imports_ThroughAModuleThatImportsInTurn()
        {
            // X.680 13.13: a module exports what it imports too. In RFC 5912 PKIX1Implicit-2009 takes
            // ORAddress from PKIX1Explicit-2009, which imports it from PKIX-X400Address-2009.
            var schema = Asn1Schema.Parse(
                @"A DEFINITIONS ::= BEGIN
                    Address ::= SEQUENCE { street UTF8String }
                    limit INTEGER ::= 7
                    root OBJECT IDENTIFIER ::= { 1 2 }
                    KIND ::= CLASS { &id INTEGER UNIQUE, &Type OPTIONAL }
                    kind-a KIND ::= { &id 1, &Type BOOLEAN }
                    Kinds KIND ::= { kind-a }
                    Wrapped{T} ::= SEQUENCE { value T }
                END",
                "B DEFINITIONS ::= BEGIN IMPORTS Address, limit, root, KIND, kind-a, Kinds, Wrapped FROM A; Own ::= INTEGER END",
                "C DEFINITIONS ::= BEGIN IMPORTS Address, limit, root, KIND, kind-a, Kinds, Wrapped FROM B; END",
                @"D DEFINITIONS ::= BEGIN
                    IMPORTS Address, limit, root, KIND, kind-a, Kinds, Wrapped FROM C;
                    Person ::= SEQUENCE {
                        home   Address,
                        count  INTEGER (0..limit),
                        kind   KIND.&id({Kinds}),
                        value  KIND.&Type({Kinds}{@kind}),
                        box    Wrapped{Address}
                    }
                    mine OBJECT IDENTIFIER ::= { root 3 }
                    More KIND ::= { kind-a | { &id 2 } }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            var person = schema.GetType("Person");
            Assert.AreSame(schema.GetType("A.Address"), person.Components[0].Type.Resolve());
            Assert.AreEqual(7, person.Components[1].Type.RangeMaximum);
            Assert.AreSame(schema.GetObjectSet("Kinds"), person.Components[3].Type.ObjectSet);
            Assert.AreEqual(Asn1TypeKind.Sequence, person.Components[4].Type.Resolve()!.Kind);
            Assert.AreEqual("1.2.3", schema.GetValue("mine").Value.ObjectIdentifier);
            Assert.AreSame(schema.GetObject("kind-a"), schema.GetObjectSet("More").Objects[0]);
            Assert.AreEqual("A", schema.GetModule("D")!.Imports["Address"]); // the module that defines it

            // A name that no module of the chain defines is still an error, also when the chain is a ring.
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(
                "B DEFINITIONS ::= BEGIN IMPORTS Missing FROM C; END",
                "C DEFINITIONS ::= BEGIN IMPORTS Missing FROM B; END",
                "D DEFINITIONS ::= BEGIN IMPORTS Missing FROM C; X ::= Missing END"));
            StringAssert.Contains(ex.Message, "doesn't define it");
        }

        [TestMethod]
        public void Imports_ByTheIdentifierOfTheModule()
        {
            // A module is known by its name and by its identifier. RFC 5911 imports from
            // "PKIX-CommonTypes" with the identifier of PKIX-CommonTypes-2009.
            var schema = Asn1Schema.Parse(
                "Common-2009 { iso(1) member-body(2) 99 1 } DEFINITIONS ::= BEGIN Wide ::= INTEGER limit INTEGER ::= 7 END",
                "Other-2009 { 1 2 99 2 } DEFINITIONS ::= BEGIN Text ::= UTF8String END",
                @"M DEFINITIONS ::= BEGIN
                    IMPORTS Wide, limit FROM Common { iso(1) member-body(2) 99 1 }
                            Text FROM Other { 1 2 99 2 }
                            Far FROM Elsewhere { 1 2 99 3 }
                            Lost FROM Nameless;
                    S ::= SEQUENCE { a Wide (0..limit), b Text, c Far OPTIONAL, d Lost OPTIONAL }
                END");

            var module = schema.GetModule("M")!;
            Assert.AreEqual("Common-2009", module.Imports["Wide"]);
            Assert.AreEqual("Other-2009", module.Imports["Text"]);
            Assert.AreEqual("Elsewhere", module.Imports["Far"]); // no module has that name or that identifier
            var s = schema.GetType("S");
            Assert.AreSame(schema.GetType("Common-2009.Wide"), s.Components[0].Type.Resolve());
            Assert.AreEqual(7, s.Components[0].Type.RangeMaximum);
            Assert.AreEqual(UniversalTypes.Utf8String, s.Components[1].Type.Resolve()!.UniversalType);
            CollectionAssert.AreEquivalent(
                Arr.Of(
                    "Module Elsewhere is not given: types imported from it can't be resolved.",
                    "Module Nameless is not given: types imported from it can't be resolved."),
                schema.Diagnostics.Select(d => d.Message).ToArray());

            // The name comes first: a module with that name is the one, whatever its identifier.
            var named = Asn1Schema.Parse(
                "Common { 1 2 3 } DEFINITIONS ::= BEGIN Wide ::= INTEGER END",
                "Common-2009 { 1 2 99 1 } DEFINITIONS ::= BEGIN Wide ::= BOOLEAN END",
                "M DEFINITIONS ::= BEGIN IMPORTS Wide FROM Common { 1 2 99 1 }; S ::= Wide END");
            Assert.AreEqual(Asn1TypeKind.Integer, named.GetType("M.S").Resolve()!.Kind);

            // Two modules with the same identifier: none is chosen.
            var twice = Asn1Schema.Parse(
                "A-1 { 1 2 9 } DEFINITIONS ::= BEGIN Wide ::= INTEGER END",
                "A-2 { 1 2 9 } DEFINITIONS ::= BEGIN Wide ::= BOOLEAN END",
                "M DEFINITIONS ::= BEGIN IMPORTS Wide FROM A { 1 2 9 }; S ::= SEQUENCE { w Wide } END");
            Assert.AreEqual("Module A is not given: types imported from it can't be resolved.", twice.Diagnostics.Single().Message);
        }

        [TestMethod]
        public void ValueSet_IsTheTypeWithTheSetAsAConstraint()
        {
            // X.680 16.6. SCVP-2009 of RFC 5912 has CertCheckSet OBJECT IDENTIFIER ::= { ... }
            var schema = Asn1Schema.Parse(
                @"M DEFINITIONS ::= BEGIN
                    IMPORTS far, FAR-CLASS FROM Missing;
                    a OBJECT IDENTIFIER ::= { 1 2 }
                    b OBJECT IDENTIFIER ::= { 1 3 }
                    Ids OBJECT IDENTIFIER ::= {
                        a | b }
                    More OBJECT IDENTIFIER ::= { a, ... }
                    Small INTEGER ::= { 1 | 2 | 3 }
                    Named Level ::= { low | high }
                    Level ::= INTEGER { low(0), mid(1), high(2) }
                    Blobs OCTET STRING (SIZE (1..4)) ::= { '00'H }
                    Lists SEQUENCE OF INTEGER ::= { { 1, 2 } }
                    Tagged [0] IMPLICIT BIT STRING ::= { '1'B }
                    Other O.Wide ::= { 5 }
                    Use ::= SEQUENCE { id OBJECT IDENTIFIER (Ids | More), size Small }
                    Objects FAR-CLASS ::= { far }
                    Unknown NotDefined ::= { 1 }
                    After ::= BOOLEAN
                END",
                "O DEFINITIONS ::= BEGIN Wide ::= INTEGER (0..100) END");

            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);
            var ids = schema.GetType("Ids");
            Assert.AreEqual(Asn1TypeKind.ObjectIdentifier, ids.Kind);
            Assert.AreEqual("(a | b)", ids.Constraint);
            Assert.AreEqual("(1 | 2 | 3)", schema.GetType("Small").Constraint);
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("Named").Resolve()!.Kind);
            Assert.AreEqual(new Tag(Classes.ContextSpecific, 0), schema.GetType("Tagged").Tag);
            Assert.AreEqual("(5)", schema.GetType("Other").Constraint);

            // The values of the set are the values of the type, when constraints are checked.
            Assert.AreEqual("1.3", schema.Decode(Hex("06 01 2B"), "Ids", DecodeOptions.CheckConstraints).ObjectIdentifier);
            Assert.AreEqual("1.9", schema.Decode(Hex("06 01 31"), "Ids").ObjectIdentifier);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("06 01 31"), "Ids", DecodeOptions.CheckConstraints));
            Assert.AreEqual("1.9", schema.Decode(Hex("06 01 31"), "More", DecodeOptions.CheckConstraints).ObjectIdentifier); // extensible
            Assert.AreEqual(2, schema.Decode(Hex("02 01 02"), "Small", DecodeOptions.CheckConstraints).Int32);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("02 01 04"), "Small", DecodeOptions.CheckConstraints));
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("02 01 01"), "Named", DecodeOptions.CheckConstraints)); // mid is not in { low | high }
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("02 01 06"), "Other", DecodeOptions.CheckConstraints));

            // Used as a contained subtype, as in SCVP: OBJECT IDENTIFIER (CertCheckSet | ACertCheckSet, ...).
            schema.Decode(Hex("30 06 06 01 2B 02 01 03"), "Use", DecodeOptions.CheckConstraints);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("30 06 06 01 2B 02 01 09"), "Use", DecodeOptions.CheckConstraints));

            // What governs the set is not a type that is there: skipped and reported, as before.
            CollectionAssert.AreEquivalent(
                Arr.Of(
                    "Module Missing is not given: types imported from it can't be resolved.",
                    "Information object (set) Objects is not supported: skipped.",
                    "Information object (set) Unknown is not supported: skipped."),
                schema.Diagnostics.Select(d => d.Message).ToArray());
            Assert.IsFalse(schema.TryGetType("Objects", out _));

            // What is not a value set is still an error.
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse("M DEFINITIONS ::= BEGIN Ids OBJECT IDENTIFIER { 1 2 } END"));
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse("M DEFINITIONS ::= BEGIN Ids ::= INTEGER Ids INTEGER ::= { 1 } END"));
        }

        [TestMethod]
        public void Diagnostics_NameTheWholeClassField()
        {
            var schema = Asn1Schema.Parse(@"M DEFINITIONS ::= BEGIN
                ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL }
                Alg ::= SEQUENCE { id ALGORITHM.&id, params ALGORITHM.&Params OPTIONAL, other OTHER.&id, more OTHER.&Params.&Type OPTIONAL }
            END");

            // Of a class that is there, the fields are read; of one that is not, they are reported whole.
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.AreEqual(2, messages.Count, string.Join(" | ", messages));
            Assert.IsTrue(messages.Any(m => m.Contains("field OTHER.&id is not supported")), string.Join(" | ", messages));
            Assert.IsTrue(messages.Any(m => m.Contains("field OTHER.&Params.&Type is not supported")), string.Join(" | ", messages));
        }

        // ---------------------------------------------------------------
        // Arguments.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Parse_NullArguments_Throw()
        {
            Assert.ThrowsException<ArgumentNullException>(() => Asn1Schema.Parse((IEnumerable<string>)null!));
            Assert.ThrowsException<ArgumentNullException>(() => Asn1Schema.Parse(new string[] { null! }));
        }

        // ---------------------------------------------------------------
        // SET and SET OF with equal elements: stable order.
        // ---------------------------------------------------------------

        [TestMethod]
        public void SetAndSetOf_EqualElements_KeepTheirOrder()
        {
            // SET OF with duplicates: ties keep the given order.
            Assert.AreEqual("31 09 02 01 01 02 01 01 02 01 02",
                Hex(Encoder.Encode(Node.SetOf(Node.Integer(2), Node.Integer(1), Node.Integer(1)))));

            // SET with two components of the same tag (invalid ASN.1, but the encoder must not fail):
            // same tag, so ordered by encoding.
            Assert.AreEqual("31 06 02 01 01 02 01 05",
                Hex(Encoder.Encode(Node.Set(Node.Integer(5), Node.Integer(1)))));
        }
    }
}
