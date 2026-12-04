using System.Numerics;
using MiniBer.Schema;

// The dynamic keyword is not for Native AOT or trimming: the tests don't run that way.
#pragma warning disable IL2026, IL3050

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Table constraints and contents constraints (X.682 10 and 11): the type of a value found in an
    /// object set by the value of another component, and the value encoded in an OCTET STRING.
    /// </summary>
    [TestClass]
    public sealed class TableTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static readonly Lazy<Asn1Schema> Schema = new(() => Asn1Schema.Parse(@"
            Common DEFINITIONS IMPLICIT TAGS ::= BEGIN
                EXTENSION ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &ExtnType }
                    WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id }
                Extensions{EXTENSION:ExtensionSet} ::= SEQUENCE SIZE (1..MAX) OF Extension{{ExtensionSet}}
                Extension{EXTENSION:ExtensionSet} ::= SEQUENCE {
                    extnID     EXTENSION.&id({ExtensionSet}),
                    critical   BOOLEAN DEFAULT FALSE,
                    extnValue  OCTET STRING (CONTAINING EXTENSION.&ExtnType({ExtensionSet}{@extnID}))
                }
                ATTRIBUTE ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type OPTIONAL }
                    WITH SYNTAX { [TYPE &Type] IDENTIFIED BY &id }
                Attribute{ATTRIBUTE:AttrSet} ::= SEQUENCE {
                    type    ATTRIBUTE.&id({AttrSet}),
                    values  SET OF ATTRIBUTE.&Type({AttrSet}{@type})
                }
                Single{ATTRIBUTE:AttrSet} ::= SEQUENCE {
                    type   ATTRIBUTE.&id({AttrSet}),
                    value  [0] ATTRIBUTE.&Type({AttrSet}{@.type})
                }
            END
            Demo DEFINITIONS IMPLICIT TAGS ::= BEGIN
                IMPORTS EXTENSION, Extensions, ATTRIBUTE, Attribute, Single FROM Common;
                ext-KeyUsage EXTENSION ::= { SYNTAX KeyUsage IDENTIFIED BY { 2 5 29 15 } }
                ext-Basic EXTENSION ::= { SYNTAX BasicConstraints IDENTIFIED BY { 2 5 29 19 } }
                CertExtensions EXTENSION ::= { ext-KeyUsage | ext-Basic, ... }
                at-name ATTRIBUTE ::= { TYPE UTF8String IDENTIFIED BY { 2 5 4 3 } }
                at-number ATTRIBUTE ::= { TYPE INTEGER (0..99) IDENTIFIED BY { 2 5 4 99 } }
                at-flag ATTRIBUTE ::= { IDENTIFIED BY { 2 5 4 100 } }
                Attrs ATTRIBUTE ::= { at-name | at-number | at-flag }

                TBS ::= SEQUENCE {
                    serial      INTEGER,
                    name        Single{{Attrs}},
                    attrs       Attribute{{Attrs}} OPTIONAL,
                    extensions  [3] EXPLICIT Extensions{{CertExtensions}} OPTIONAL
                }
                KeyUsage ::= BIT STRING { digitalSignature(0), keyCertSign(5) }
                BasicConstraints ::= SEQUENCE { cA BOOLEAN DEFAULT FALSE, pathLen INTEGER (0..MAX) OPTIONAL }

                -- Contents constraints by themselves.
                Envelope ::= OCTET STRING (CONTAINING BasicConstraints)
                BitEnvelope ::= BIT STRING (CONTAINING INTEGER)
                Outer ::= SEQUENCE { id INTEGER, body Envelope OPTIONAL, bits [1] BitEnvelope OPTIONAL }
                Elsewhere ::= OCTET STRING (CONTAINING INTEGER ENCODED BY { 2 1 2 1 })
                Russian ::= OCTET STRING (CONTAINING Russian)

                -- A class identified by a number, and a value of the type the object gives.
                OPERATION ::= CLASS { &code INTEGER UNIQUE, &Argument OPTIONAL, &sample &Argument OPTIONAL }
                op-add OPERATION ::= { &code 1, &Argument SEQUENCE { a INTEGER, b INTEGER } }
                op-ping OPERATION ::= { &code 2 }
                Operations OPERATION ::= { op-add | op-ping }
                Invoke ::= SEQUENCE {
                    code      INTEGER,
                    argument  OPERATION.&Argument({Operations}{@code}) OPTIONAL,
                    sample    [5] OPERATION.&sample({Operations}{@code}) OPTIONAL
                }
            END"));

        // JSON text, with apostrophes for the quotation marks.
        private static string Q(string text) => text.Replace('\'', '"');

        private static Dictionary<string, object?> Values(params (string Name, object? Value)[] fields) =>
            fields.ToDictionary(f => f.Name, f => f.Value);

        [TestMethod]
        public void Schema_NoDiagnostics_AndWhatTheTypesSay()
        {
            var schema = Schema.Value;
            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));

            var extension = schema.GetType("TBS").Components[3].Type.Resolve()!.ElementType!.Resolve()!;
            var id = extension.Components[0].Type;
            Assert.AreEqual(Asn1TypeKind.Reference, id.Kind); // a value of the type of the field
            Assert.AreEqual(Asn1TypeKind.ObjectIdentifier, id.Resolve()!.Kind);
            Assert.AreEqual("EXTENSION.&id", id.ToString());
            Assert.AreSame(schema.GetClass("EXTENSION").GetField("id"), id.ClassField);
            Assert.AreSame(schema.GetObjectSet("CertExtensions"), id.ObjectSet);
            Assert.IsNull(id.DefinedBy);

            var value = extension.Components[2].Type;
            Assert.AreEqual(Asn1TypeKind.OctetString, value.Kind);
            var contained = value.Contained!;
            Assert.AreEqual(Asn1TypeKind.OpenType, contained.Kind);
            Assert.AreEqual("EXTENSION.&ExtnType", contained.ToString());
            Assert.AreSame(schema.GetClass("EXTENSION").GetField("ExtnType"), contained.ClassField);
            Assert.AreSame(schema.GetObjectSet("CertExtensions"), contained.ObjectSet);
            Assert.AreEqual("extnID", contained.DefinedBy);

            Assert.AreEqual(Asn1TypeKind.Sequence, schema.GetType("Envelope").Contained!.Resolve()!.Kind);
            Assert.IsNull(schema.GetType("Elsewhere").Contained); // ENCODED BY: not BER
            Assert.IsNull(schema.GetType("TBS").Contained);
        }

        [TestMethod]
        public void Decode_FindsTheTypesInTheObjectSets()
        {
            var schema = Schema.Value;
            byte[] der = schema.Encode("TBS", Values(
                ("serial", 7),
                ("name", Values(("type", "2.5.4.3"), ("value", "Mario"))),
                ("attrs", Values(("type", "2.5.4.99"), ("values", new object[] { 1, 2 }))),
                ("extensions", new object[]
                {
                    Values(("extnID", "2.5.29.19"), ("critical", true), ("extnValue", Values(("cA", true), ("pathLen", 3)))),
                    Values(("extnID", "2.5.29.15"), ("extnValue", Arr.Of("keyCertSign"))),
                    Values(("extnID", "1.2.3"), ("extnValue", new byte[] { 5, 0 })),
                })));
            CollectionAssert.AreEqual(Hex(
                "30 51 02 01 07 30 0E 06 03 55 04 03 A0 07 0C 05 4D 61 72 69 6F 30 0D 06 03 55 04 63 31 06 02 01 01 02 01 02 " +
                "A3 2D 30 2B 30 12 06 03 55 1D 13 01 01 FF 04 08 30 06 01 01 FF 02 01 03 30 0B 06 03 55 1D 0F 04 04 03 02 02 04 " +
                "30 08 06 02 2A 03 04 02 05 00"), der);

            var tbs = schema.Decode(der, "TBS", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);

            // An open type: the node, and the value of the type the object set gives for the identifier.
            var name = tbs["name"]!["value"]!;
            Assert.AreEqual(Asn1TypeKind.OpenType, name.Kind);
            Assert.IsInstanceOfType<Node>(name.Value);
            Assert.AreEqual("Mario", name.DefinedValue!.Text);

            // SET OF open type: each value.
            var numbers = tbs["attrs"]!["values"]!.Items;
            CollectionAssert.AreEqual(Arr.Of(1, 2), numbers.Select(i => i.DefinedValue!.Int32).ToArray());

            // OCTET STRING (CONTAINING ...): the bytes, and the value encoded in them.
            var extensions = tbs["extensions"]!.Items;
            var basic = extensions[0]["extnValue"]!;
            CollectionAssert.AreEqual(Hex("30 06 01 01 FF 02 01 03"), basic.Bytes);
            Assert.IsTrue(basic.DefinedValue!["cA"]!.Boolean);
            Assert.AreEqual(3, basic.DefinedValue["pathLen"]!.Int32);
            CollectionAssert.AreEqual(Arr.Of("keyCertSign"), extensions[1]["extnValue"]!.DefinedValue!.NamedBits.ToArray());

            // An identifier the set doesn't have (it is extensible): the bytes alone.
            Assert.IsNull(extensions[2]["extnValue"]!.DefinedValue);
            CollectionAssert.AreEqual(new byte[] { 5, 0 }, extensions[2]["extnValue"]!.Bytes);

            StringAssert.Contains(tbs.ToString(), "extnValue '30060101FF020103'H -- {");
            dynamic read = tbs.AsDynamic()!;
            Assert.AreEqual("Mario", (string)read.name.value); // the value, not the node

            // Encoded again from the decoded value: the same bytes.
            CollectionAssert.AreEqual(der, schema.Encode(tbs));
        }

        [TestMethod]
        public void Decode_WhatIsNotFound_StaysAsItIs()
        {
            var schema = Schema.Value;

            // An object without the type field: nothing to decode with.
            byte[] noType = schema.Encode("TBS", Values(("serial", 1), ("name", Values(("type", "2.5.4.100"), ("value", Node.Null())))));
            Assert.IsNull(schema.Decode(noType, "TBS", DecodeOptions.CheckConstraints)["name"]!["value"]!.DefinedValue);

            // A value that is not of the type found: left as a node, an error only when constraints are checked.
            byte[] wrong = schema.Encode("TBS", Values(("serial", 1), ("name", Values(("type", "2.5.4.3"), ("value", Node.Integer(5))))));
            Assert.IsNull(schema.Decode(wrong, "TBS")["name"]!["value"]!.DefinedValue);
            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(wrong, "TBS", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "TBS.name.value");

            // The constraint of the type found is checked too.
            byte[] big = schema.Encode("TBS", Values(("serial", 1), ("name", Values(("type", "2.5.4.99"), ("value", 100)))));
            Assert.AreEqual(100, schema.Decode(big, "TBS")["name"]!["value"]!.DefinedValue!.Int32);
            ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(big, "TBS", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "(0..99)");

            // An identifier that is not in a set that can't have others: an error when constraints are checked.
            byte[] unknown = schema.Encode("TBS", Values(("serial", 1), ("name", Values(("type", "2.5.4.7"), ("value", Node.Integer(5))))));
            Assert.IsNull(schema.Decode(unknown, "TBS")["name"]!["value"]!.DefinedValue);
            ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(unknown, "TBS", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "the value of type is not of an object of the set Attrs");

            // Contents that are not a value of the type: the bytes alone, or an error.
            byte[] broken = schema.Encode("TBS", Values(
                ("serial", 1),
                ("name", Values(("type", "2.5.4.100"), ("value", Node.Null()))),
                ("extensions", new object[] { Values(("extnID", "2.5.29.19"), ("extnValue", new byte[] { 0x30, 0x03, 0x01, 0x01 })) })));
            Assert.IsNull(schema.Decode(broken, "TBS")["extensions"]!.Items[0]["extnValue"]!.DefinedValue);
            ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(broken, "TBS", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "extnValue");
        }

        [TestMethod]
        public void DefinedByTable_GivenByTheCaller_ComesFirst()
        {
            var schema = Schema.Value;
            byte[] der = schema.Encode("TBS", Values(("serial", 1), ("name", Values(("type", "2.5.4.7"), ("value", Node.Integer(5))))));

            // An identifier the object set doesn't have: the caller's table says what it is.
            var table = new Dictionary<string, Asn1Type> { ["2.5.4.7"] = schema.GetType("BasicConstraints").Components[1].Type };
            Assert.AreEqual(5, schema.Decode(der, "TBS", DecodeOptions.None, table)["name"]!["value"]!.DefinedValue!.Int32);

            // The table of the caller is asked first, and a value that is not of its type is an error, as it always was.
            byte[] name = schema.Encode("TBS", Values(("serial", 1), ("name", Values(("type", "2.5.4.3"), ("value", "x")))));
            table["2.5.4.3"] = schema.GetType("KeyUsage");
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(name, "TBS", DecodeOptions.None, table));
            Assert.AreEqual("x", schema.Decode(name, "TBS", DecodeOptions.None, new Dictionary<string, Asn1Type>())["name"]!["value"]!.DefinedValue!.Text);
        }

        [TestMethod]
        public void ContentsConstraint_ByItself()
        {
            var schema = Schema.Value;

            // Given the value, the OCTET STRING holds its DER encoding; given bytes, those.
            byte[] der = schema.Encode("Envelope", Values(("cA", true), ("pathLen", 2)));
            CollectionAssert.AreEqual(Hex("04 08 30 06 01 01 FF 02 01 02"), der);
            CollectionAssert.AreEqual(der, schema.Encode("Envelope", Hex("30 06 01 01 FF 02 01 02")));

            var envelope = schema.Decode(der, "Envelope", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual(Asn1TypeKind.OctetString, envelope.Kind);
            Assert.AreEqual(8, envelope.Bytes.Length);
            Assert.AreEqual(2, envelope.DefinedValue!["pathLen"]!.Int32);
            CollectionAssert.AreEqual(der, schema.Encode(envelope));

            // Through a reference, in a SEQUENCE, and in a BIT STRING.
            byte[] outer = schema.Encode("Outer", Values(("id", 1), ("body", Values(("pathLen", 9))), ("bits", new BitString(Hex("02 01 2A"), 0))));
            var decoded = schema.Decode(outer, "Outer", DecodeOptions.CheckConstraints);
            Assert.AreEqual(9, decoded["body"]!.DefinedValue!["pathLen"]!.Int32);
            Assert.IsFalse(decoded["body"]!.DefinedValue!["cA"]!.Boolean);
            Assert.AreEqual(42, decoded["bits"]!.DefinedValue!.Int32);

            // Contents that are not one value of the type.
            foreach (string contents in Arr.Of("04 01 FF", "04 03 02 01 05", "04 04 30 00 30 00", "04 00"))
            {
                Assert.IsNull(schema.Decode(Hex(contents), "Envelope").DefinedValue, contents);
                var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex(contents), "Envelope", DecodeOptions.CheckConstraints), contents);
                StringAssert.StartsWith(ex.Message, "Envelope: ");
            }

            // A BIT STRING that is not whole octets, another encoding: not looked into.
            Assert.IsNull(schema.Decode(Hex("03 02 04 20"), "BitEnvelope", DecodeOptions.CheckConstraints).DefinedValue);
            Assert.IsNull(schema.Decode(Hex("04 03 02 01 05"), "Elsewhere", DecodeOptions.CheckConstraints).DefinedValue);

            // Strict decoding is asked of the contents too.
            Assert.IsNotNull(schema.Decode(Hex("04 05 30 03 01 01 01"), "Envelope").DefinedValue);
            Assert.IsNull(schema.Decode(Hex("04 05 30 03 01 01 01"), "Envelope", DecodeOptions.RequireDer).DefinedValue); // TRUE is FF in DER
        }

        [TestMethod]
        public void ContentsConstraint_InsideItself_HasALimit()
        {
            var schema = Schema.Value;
            byte[] data = [];
            for (int i = 0; i < 40; i++)
            {
                data = Encoder.Encode(Node.OctetString(data), EncodingRules.Der);
            }

            var decoded = schema.Decode(data, "Russian");
            int depth = 0;
            for (var e = decoded; e.DefinedValue != null; e = e.DefinedValue)
            {
                depth++;
            }
            Assert.AreEqual(16, depth);
            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "Russian", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "nested more than 16 levels");
        }

        [TestMethod]
        public void NumberAsIdentifier_AndValueOfTheTypeGiven()
        {
            var schema = Schema.Value;
            Assert.AreEqual(0, schema.Diagnostics.Count);

            byte[] add = schema.Encode("Invoke", Values(
                ("code", 1),
                ("argument", Values(("a", 2), ("b", 3))),
                ("sample", Values(("a", 0), ("b", 0)))));
            var decoded = schema.Decode(add, "Invoke", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual(3, decoded["argument"]!.DefinedValue!["b"]!.Int32);
            Assert.AreEqual(0, decoded["sample"]!.DefinedValue!["a"]!.Int32); // OPERATION.&sample: a value of &Argument
            CollectionAssert.AreEqual(add, schema.Encode(decoded));

            // A long, a BigInteger and a decoded element identify as an int does.
            foreach (object code in new object[] { 1L, new BigInteger(1), decoded["code"]! })
            {
                CollectionAssert.AreEqual(add, schema.Encode("Invoke", Values(
                    ("code", code), ("argument", Values(("a", 2), ("b", 3))), ("sample", Values(("a", 0), ("b", 0))))));
            }

            // No type for this operation, or no such operation: a value can't be built, a node is taken.
            var ex = Assert.ThrowsException<ArgumentException>(() => schema.Encode("Invoke", Values(("code", 2), ("argument", 5))));
            StringAssert.Contains(ex.Message, "Invoke.argument");
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("Invoke", Values(("code", 9), ("argument", 5))));
            byte[] raw = schema.Encode("Invoke", Values(("code", 9), ("argument", Node.Integer(5))));
            Assert.IsNull(schema.Decode(raw, "Invoke")["argument"]!.DefinedValue);
            ex = Assert.ThrowsException<ArgumentException>(() => schema.Encode("Invoke", Values(("code", 9), ("argument", Node.Integer(5))), EncodingRules.Der, checkConstraints: true));
            StringAssert.Contains(ex.Message, "is not of an object of the set Operations");
        }

        [TestMethod]
        public void Encode_ValuesAlreadyEncoded_AreLeftAsTheyAre()
        {
            var schema = Schema.Value;
            byte[] expected = schema.Encode("TBS", Values(
                ("serial", 1),
                ("name", Values(("type", "2.5.4.3"), ("value", "x"))),
                ("attrs", Values(("type", "2.5.4.3"), ("values", new object[] { "a", "b" })))));

            CollectionAssert.AreEqual(expected, schema.Encode("TBS", Values(
                ("serial", 1),
                ("name", Values(("type", "2.5.4.3"), ("value", Node.String(UniversalTypes.Utf8String, "x")))),
                ("attrs", Values(("type", "2.5.4.3"), ("values", new object[] { Node.String(UniversalTypes.Utf8String, "a"), "b" }))))));

            // A value of the wrong kind for the type found.
            var ex = Assert.ThrowsException<ArgumentException>(() => schema.Encode("TBS", Values(
                ("serial", 1), ("name", Values(("type", "2.5.4.3"), ("value", 5))))));
            StringAssert.Contains(ex.Message, "TBS.name.value");
        }

        [TestMethod]
        public void WhatIsNotUnderstood_IsAnOpenTypeWithADiagnostic()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE, &Type OPTIONAL, &Set INTEGER OPTIONAL, &inner THING OPTIONAL }
                    a THING ::= { &id 1, &Type BOOLEAN }
                    Things THING ::= { a }
                    S ::= SEQUENCE {
                        id       THING.&id,
                        plain    [0] THING.&Type OPTIONAL,
                        noAt     [1] THING.&Type({Things}) OPTIONAL,
                        twoAt    [2] THING.&Type({Things}{@id, @plain}) OPTIONAL,
                        deep     [3] THING.&Type({Things}{@id.sub}) OPTIONAL,
                        bad      [4] THING.&Type({ALL EXCEPT a}{@id}) OPTIONAL,
                        noField  [5] THING.&Missing OPTIONAL,
                        aSet     [6] THING.&Set OPTIONAL,
                        nested   [7] THING.&inner.&id OPTIONAL,
                        noClass  [8] UNKNOWN.&Type OPTIONAL,
                        builtin  [9] TYPE-IDENTIFIER.&Type OPTIONAL
                    }
                END");

            var s = schema.GetType("S");
            Assert.AreEqual(Asn1TypeKind.Integer, s.Components[0].Type.Resolve()!.Kind);
            Assert.IsNull(s.Components[0].Type.ObjectSet);
            Assert.IsTrue(s.Components.Skip(1).All(c => c.Type.Kind == Asn1TypeKind.OpenType));
            Assert.IsTrue(s.Components.Skip(1).All(c => c.Type.DefinedBy == null));
            Assert.AreSame(schema.GetObjectSet("Things"), s.Components[2].Type.ObjectSet);
            Assert.AreSame(schema.GetObjectSet("Things"), s.Components[3].Type.ObjectSet);
            Assert.IsNull(s.Components[5].Type.ObjectSet);
            Assert.IsNotNull(s.Components[1].Type.ClassField);
            Assert.IsNull(s.Components[6].Type.ClassField);

            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.AreEqual(5, messages.Count, string.Join("\n", messages));
            Assert.IsTrue(messages.Any(m => m.StartsWith("The table constraint of THING.&Type is not supported (")));
            foreach (string field in Arr.Of("THING.&Missing", "THING.&Set", "THING.&inner.&id", "UNKNOWN.&Type"))
            {
                CollectionAssert.Contains(messages, $"Information object class field {field} is not supported: its values are kept as plain nodes.");
            }

            // Nothing identifies the type: nodes.
            var decoded = schema.Decode(Hex("30 0D 02 01 01 A0 03 01 01 FF A1 03 01 01 FF"), "S", DecodeOptions.CheckConstraints);
            Assert.IsTrue(decoded.Fields.Skip(1).All(f => f.DefinedValue == null && f.Value is Node));
        }

        [TestMethod]
        public void JsonAndXml_WriteTheValuesFound_AndReadThemBack()
        {
            var schema = Schema.Value;
            byte[] der = schema.Encode("TBS", Values(
                ("serial", 7),
                ("name", Values(("type", "2.5.4.3"), ("value", "CAFE"))), // a text that could be hexadecimal digits
                ("attrs", Values(("type", "2.5.4.99"), ("values", new object[] { 1, 2 }))),
                ("extensions", new object[]
                {
                    Values(("extnID", "2.5.29.19"), ("critical", true), ("extnValue", Values(("cA", true), ("pathLen", 3)))),
                    Values(("extnID", "2.5.29.15"), ("extnValue", Arr.Of("keyCertSign"))),
                    Values(("extnID", "1.2.3"), ("extnValue", new byte[] { 5, 0 })),
                })));
            var tbs = schema.Decode(der, "TBS");

            string json = schema.ToJson(tbs);
            StringAssert.Contains(json, Q("'name':{'type':'2.5.4.3','value':'CAFE'}"));
            StringAssert.Contains(json, Q("'attrs':{'type':'2.5.4.99','values':[1,2]}"));
            StringAssert.Contains(json, """{"extnID":"2.5.29.19","critical":true,"extnValue":{"cA":true,"pathLen":3}}""");
            StringAssert.Contains(json, """{"extnID":"1.2.3","extnValue":"0500"}"""); // not in the set: the bytes
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromJson(json, "TBS", DecodeOptions.CheckConstraints)));

            string xml = schema.ToXml(tbs);
            StringAssert.Contains(xml, "<name><type>2.5.4.3</type><value><UTF8String>CAFE</UTF8String></value></name>");
            StringAssert.Contains(xml, "<extnValue><BasicConstraints><cA><true/></cA><pathLen>3</pathLen></BasicConstraints></extnValue>");
            StringAssert.Contains(xml, "<extnID>1.2.3</extnID><extnValue>0500</extnValue>");
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(xml, "TBS", DecodeOptions.CheckConstraints)));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(schema.ToXml(tbs, indented: true), "TBS")));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromJson(schema.ToJson(tbs, indented: true), "TBS")));

            // The encoding is still read where a value could be written, when it can be told from one.
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromJson(json.Replace("""{"cA":true,"pathLen":3}""", "\"30060101FF020103\""), "TBS")));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(
                xml.Replace("<BasicConstraints><cA><true/></cA><pathLen>3</pathLen></BasicConstraints>", "30060101FF020103")
                   .Replace("<UTF8String>CAFE</UTF8String>", "0C0443414645"), "TBS")));

            // A value that is not of the type found: an error of the text.
            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson(json.Replace(Q("'pathLen':3"), Q("'pathLen':'x'")), "TBS"));
            StringAssert.Contains(ex.Message, "extnValue.pathLen");
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml(xml.Replace("<UTF8String>CAFE</UTF8String>", "<INTEGER>5</INTEGER><INTEGER>6</INTEGER>"), "TBS"));

            // A contents constraint by itself, a number that identifies, INSTANCE OF.
            var envelope = schema.Decode(Hex("04 08 30 06 01 01 FF 02 01 02"), "Envelope");
            Assert.AreEqual("""{"cA":true,"pathLen":2}""", schema.ToJson(envelope));
            Assert.AreEqual("<Envelope><BasicConstraints><cA><true/></cA><pathLen>2</pathLen></BasicConstraints></Envelope>", schema.ToXml(envelope));
            CollectionAssert.AreEqual(envelope.Bytes, schema.FromJson(schema.ToJson(envelope), "Envelope").Bytes);
            CollectionAssert.AreEqual(envelope.Bytes, schema.FromXml(schema.ToXml(envelope), "Envelope").Bytes);
            CollectionAssert.AreEqual(envelope.Bytes, schema.FromJson("\"30060101FF020102\"", "Envelope").Bytes);
            CollectionAssert.AreEqual(envelope.Bytes, schema.FromXml("<Envelope>30060101FF020102</Envelope>", "Envelope").Bytes);
            Assert.AreEqual("\"FF\"", schema.ToJson(schema.Decode(Hex("04 01 FF"), "Envelope"))); // not a value of the type: the bytes

            byte[] invoke = schema.Encode("Invoke", Values(("code", 1), ("argument", Values(("a", 2), ("b", 3)))));
            string invokeJson = schema.ToJson(schema.Decode(invoke, "Invoke"));
            Assert.AreEqual("""{"code":1,"argument":{"a":2,"b":3}}""", invokeJson);
            CollectionAssert.AreEqual(invoke, schema.Encode(schema.FromJson(invokeJson, "Invoke")));
            // The identifying component can come after the value it identifies.
            CollectionAssert.AreEqual(invoke, schema.Encode(schema.FromJson("""{"argument":{"a":2,"b":3},"code":1}""", "Invoke")));
            CollectionAssert.AreEqual(invoke, schema.Encode(schema.FromXml(schema.ToXml(schema.Decode(invoke, "Invoke")), "Invoke")));
        }

        [TestMethod]
        public void MoreIdentifyingComponents_AndOfOuterTypes()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    OPERATION ::= CLASS { &code INTEGER, &version INTEGER, &Argument OPTIONAL }
                    op-a1 OPERATION ::= { &code 1, &version 1, &Argument BOOLEAN }
                    op-a2 OPERATION ::= { &code 1, &version 2, &Argument UTF8String }
                    op-b1 OPERATION ::= { &code 2, &version 1 }
                    Operations OPERATION ::= { op-a1 | op-a2 | op-b1 }
                    Invoke ::= SEQUENCE {
                        code      OPERATION.&code({Operations}),
                        version   OPERATION.&version({Operations}),
                        argument  OPERATION.&Argument({Operations}{@code, @.version}) OPTIONAL
                    }

                    KIND ::= CLASS { &id INTEGER UNIQUE, &Type }
                    k-flag KIND ::= { &id 1, &Type BOOLEAN }
                    k-text KIND ::= { &id 2, &Type UTF8String }
                    Kinds KIND ::= { k-flag | k-text }
                    Outer ::= SEQUENCE {
                        header  SEQUENCE { kind KIND.&id({Kinds}), note UTF8String OPTIONAL },
                        body    SEQUENCE {
                            value  KIND.&Type({Kinds}{@header.kind}),
                            again  [0] KIND.&Type({Kinds}{@..header.kind}) OPTIONAL,
                            list   [1] SEQUENCE OF SEQUENCE { item KIND.&Type({Kinds}{@...header.kind}) } OPTIONAL,
                            wrong  [2] KIND.&Type({Kinds}{@.header.kind}) OPTIONAL
                        }
                    }
                END");
            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.IsNull(schema.GetType("Invoke").Components[2].Type.DefinedBy); // more than one: not one component
            Assert.AreSame(schema.GetObjectSet("Operations"), schema.GetType("Invoke").Components[2].Type.ObjectSet);

            // Two components together say which object: the same code, another version, another type.
            byte[] first = schema.Encode("Invoke", Values(("code", 1), ("version", 1), ("argument", true)));
            byte[] second = schema.Encode("Invoke", Values(("code", 1), ("version", 2), ("argument", "x")));
            Assert.IsTrue(schema.Decode(first, "Invoke", DecodeOptions.CheckConstraints)["argument"]!.DefinedValue!.Boolean);
            Assert.AreEqual("x", schema.Decode(second, "Invoke", DecodeOptions.CheckConstraints)["argument"]!.DefinedValue!.Text);
            CollectionAssert.AreEqual(second, schema.Encode(schema.FromJson(schema.ToJson(schema.Decode(second, "Invoke")), "Invoke")));
            CollectionAssert.AreEqual(second, schema.Encode(schema.FromXml(schema.ToXml(schema.Decode(second, "Invoke")), "Invoke")));
            // No object has this pair, and the set can't have others.
            byte[] none = schema.Encode("Invoke", Values(("code", 2), ("version", 2), ("argument", Node.Null())));
            Assert.IsNull(schema.Decode(none, "Invoke")["argument"]!.DefinedValue);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(none, "Invoke", DecodeOptions.CheckConstraints));

            // A component of an outer type: by the path from it, or by the levels to go out.
            byte[] outer = schema.Encode("Outer", Values(
                ("header", Values(("kind", 2))),
                ("body", Values(
                    ("value", "one"),
                    ("again", "two"),
                    ("list", new object[] { Values(("item", "three")) })))));
            var decoded = schema.Decode(outer, "Outer", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual("one", decoded["body"]!["value"]!.DefinedValue!.Text);
            Assert.AreEqual("two", decoded["body"]!["again"]!.DefinedValue!.Text);
            Assert.AreEqual("three", decoded["body"]!["list"]!.Items[0]["item"]!.DefinedValue!.Text);
            CollectionAssert.AreEqual(outer, schema.Encode(decoded));
            CollectionAssert.AreEqual(outer, schema.Encode(schema.FromJson(schema.ToJson(decoded), "Outer")));
            CollectionAssert.AreEqual(outer, schema.Encode(schema.FromXml(schema.ToXml(decoded), "Outer")));

            // "@.header" is of the innermost type, which has no header: nothing identifies the value.
            byte[] wrong = schema.Encode("Outer", Values(
                ("header", Values(("kind", 1))),
                ("body", Values(("value", true), ("wrong", Node.Boolean(true))))));
            Assert.IsNull(schema.Decode(wrong, "Outer", DecodeOptions.CheckConstraints)["body"]!["wrong"]!.DefinedValue);
        }

        [TestMethod]
        public void BuiltinClasses_AndInstanceOf()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS IMPLICIT TAGS ::= BEGIN
                    OTHER-NAME ::= TYPE-IDENTIFIER
                    STILL-OTHER ::= OTHER-NAME
                    on-upn OTHER-NAME ::= { UTF8String IDENTIFIED BY { 1 3 6 1 4 1 311 20 2 3 } }
                    on-number TYPE-IDENTIFIER ::= { INTEGER IDENTIFIED BY { 1 2 3 } }
                    KnownNames STILL-OTHER ::= { on-upn | on-number }
                    GeneralName ::= CHOICE { otherName [0] INSTANCE OF OTHER-NAME({KnownNames}), dNSName [2] IA5String }
                    Anything ::= INSTANCE OF TYPE-IDENTIFIER
                    syntax ABSTRACT-SYNTAX ::= { INTEGER IDENTIFIED BY { 1 2 4 } HAS PROPERTY { handles-invalid-encodings } }
                    Holder ::= SEQUENCE { id TYPE-IDENTIFIER.&id, value TYPE-IDENTIFIER.&Type }
                END");
            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));

            // The classes every module has, and other names for them.
            var typeIdentifier = schema.GetClass("TYPE-IDENTIFIER");
            CollectionAssert.AreEqual(Arr.Of("id", "Type"), typeIdentifier.Fields.Select(f => f.Name).ToArray());
            Assert.IsTrue(typeIdentifier.GetField("id")!.IsUnique);
            Assert.AreEqual("&Type IDENTIFIED BY &id", string.Join(" ", typeIdentifier.Syntax!));
            Assert.AreSame(typeIdentifier, schema.GetClass("OTHER-NAME"));
            Assert.AreSame(typeIdentifier, schema.GetClass("M.STILL-OTHER"));
            Assert.IsFalse(schema.TryGetType("OTHER-NAME", out _));
            Assert.AreEqual(3, schema.GetClass("ABSTRACT-SYNTAX").Fields.Count);
            Assert.IsTrue(schema.TryGetClass("ABSTRACT-SYNTAX", out _));
            Assert.AreEqual("1.2.4", schema.GetObject("syntax")["id"]!.Value!.ObjectIdentifier);
            Assert.IsNotNull(schema.GetObject("syntax")["property"]);
            Assert.AreEqual(2, schema.GetObjectSet("KnownNames").Objects.Count);
            Assert.AreEqual(Asn1TypeKind.ObjectIdentifier, schema.GetType("Holder").Components[0].Type.Resolve()!.Kind);

            // INSTANCE OF: [UNIVERSAL 8] IMPLICIT SEQUENCE { type-id, value [0] EXPLICIT }.
            var anything = schema.GetType("Anything");
            Assert.AreEqual(Asn1TypeKind.Sequence, anything.Kind);
            Assert.AreEqual(Tag.Universal(UniversalTypes.External), anything.Tag);
            CollectionAssert.AreEqual(Arr.Of("type-id", "value"), anything.Components.Select(c => c.Name).ToArray());
            var raw = schema.Decode(Hex("28 09 06 02 2A 03 A0 03 02 01 05"), "Anything", DecodeOptions.RequireDer);
            Assert.AreEqual("1.2.3", raw["type-id"]!.ObjectIdentifier);
            Assert.IsNull(raw["value"]!.DefinedValue); // no object set says what it is

            // With an object set, the value is of the type the set gives for type-id.
            byte[] der = schema.Encode("GeneralName", new Asn1Choice("otherName", Values(
                ("type-id", "1.3.6.1.4.1.311.20.2.3"), ("value", "a@b"))));
            CollectionAssert.AreEqual(Hex("A0 13 06 0A 2B 06 01 04 01 82 37 14 02 03 A0 05 0C 03 61 40 62"), der);
            var name = schema.Decode(der, "GeneralName", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual("otherName", name.Choice);
            Assert.AreEqual("a@b", name["value"]!.DefinedValue!.Text);
            CollectionAssert.AreEqual(der, schema.Encode(name));
            Assert.AreEqual(7, schema.Decode(schema.Encode("GeneralName", new Asn1Choice("otherName", Values(
                ("type-id", "1.2.3"), ("value", 7)))), "GeneralName")["value"]!.DefinedValue!.Int32);

            // A class that is not there, a module with a TYPE-IDENTIFIER of its own.
            var other = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    X ::= INSTANCE OF MISSING
                    TYPE-IDENTIFIER ::= CLASS { &code INTEGER UNIQUE }
                    mine TYPE-IDENTIFIER ::= { &code 5 }
                END");
            Assert.AreEqual("INSTANCE OF MISSING is not supported: its values are kept as plain nodes.", other.Diagnostics.Single().Message);
            Assert.AreEqual(1, other.GetClass("TYPE-IDENTIFIER").Fields.Count);
            Assert.AreEqual(5, other.GetObject("mine")["code"]!.Value!.Number);
        }

        [TestMethod]
        public void GeneratedClasses_FieldsOfAClass()
        {
            // OPTION.&id is the type of the field; the open type and the OCTET STRING are a Node and
            // bytes, as before: the generated classes don't look the types up.
            var choice = new Generated.MiniBerChecks.Choice { Id = 1, Value = Node.Create(Tag.Enumerated, [1]) };
            var back = Generated.MiniBerChecks.Choice.Decode(choice.Encode(), DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual(1, back.Id);
            Assert.AreEqual(Tag.Enumerated, back.Value!.Tag);

            // The constraints of the schema are still checked, the type found included.
            choice.Value = Node.Boolean(true);
            Assert.ThrowsException<Asn1ParseException>(() =>
                Generated.MiniBerChecks.Choice.Decode(choice.Encode(), DecodeOptions.CheckConstraints));
            Assert.IsNotNull(Generated.MiniBerChecks.Choice.Decode(choice.Encode()).Value);

            var boxed = new Generated.MiniBerChecks.Boxed { Level = [0x0A, 0x01, 0x01] };
            CollectionAssert.AreEqual(boxed.Level, Generated.MiniBerChecks.Boxed.Decode(boxed.Encode(), DecodeOptions.CheckConstraints).Level);

            // One more property has the value decoded, when the object comes from decoding: of the
            // type the schema says for a contents constraint, an object for a type found in an object set.
            Assert.IsNull(boxed.LevelDecoded);
            Generated.MiniBerChecks.Level? level = Generated.MiniBerChecks.Boxed.Decode(boxed.Encode()).LevelDecoded;
            Assert.AreEqual(Generated.MiniBerChecks.Level.High, level);
            choice.Value = Node.Create(Tag.Enumerated, [0]);
            Assert.IsNull(choice.ValueDecoded);
            object? found = Generated.MiniBerChecks.Choice.Decode(choice.Encode()).ValueDecoded;
            Assert.AreEqual(Generated.MiniBerChecks.Level.Low, found); // option-level: its type is Level
            choice.Id = 2;
            choice.Value = null;
            Assert.IsNull(Generated.MiniBerChecks.Choice.Decode(choice.Encode()).ValueDecoded);
            Assert.AreEqual(found, Generated.MiniBerChecks.Choice.FromJson(new Generated.MiniBerChecks.Choice { Id = 1, Value = Node.Create(Tag.Enumerated, [0]) }.ToJson()).ValueDecoded);
            boxed.Level = [0x02, 0x01, 0x05];
            Assert.ThrowsException<Asn1ParseException>(() =>
                Generated.MiniBerChecks.Boxed.Decode(boxed.Encode(), DecodeOptions.CheckConstraints));
        }

        // ---------------------------------------------------------------
        // A certificate, with modules in the style of RFC 5912 written by hand for this test, against
        // the 1988 modules of RFC 5280.
        // ---------------------------------------------------------------

        private const string Modern = @"
            PkixCommon DEFINITIONS EXPLICIT TAGS ::= BEGIN
                ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL }
                    WITH SYNTAX { IDENTIFIER &id [PARAMS TYPE &Params] }
                AlgorithmIdentifier{ALGORITHM:AlgorithmSet} ::= SEQUENCE {
                    algorithm   ALGORITHM.&id({AlgorithmSet}),
                    parameters  ALGORITHM.&Params({AlgorithmSet}{@algorithm}) OPTIONAL
                }
                ATTRIBUTE ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type }
                    WITH SYNTAX { TYPE &Type IDENTIFIED BY &id }
                SingleAttribute{ATTRIBUTE:AttrSet} ::= SEQUENCE {
                    type   ATTRIBUTE.&id({AttrSet}),
                    value  ATTRIBUTE.&Type({AttrSet}{@type})
                }
                EXTENSION ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &ExtnType }
                    WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id }
                Extensions{EXTENSION:ExtensionSet} ::= SEQUENCE SIZE (1..MAX) OF Extension{{ExtensionSet}}
                Extension{EXTENSION:ExtensionSet} ::= SEQUENCE {
                    extnID     EXTENSION.&id({ExtensionSet}),
                    critical   BOOLEAN DEFAULT FALSE,
                    extnValue  OCTET STRING (CONTAINING EXTENSION.&ExtnType({ExtensionSet}{@extnID}))
                }
            END
            Modern DEFINITIONS EXPLICIT TAGS ::= BEGIN
                IMPORTS ALGORITHM, AlgorithmIdentifier, ATTRIBUTE, SingleAttribute, EXTENSION, Extensions FROM PkixCommon;

                Certificate ::= SEQUENCE {
                    tbsCertificate      TBSCertificate,
                    signatureAlgorithm  AlgorithmIdentifier{{SignatureAlgorithms}},
                    signature           BIT STRING
                }
                TBSCertificate ::= SEQUENCE {
                    version               [0] INTEGER { v1(0), v2(1), v3(2) } DEFAULT v1,
                    serialNumber          INTEGER,
                    signature             AlgorithmIdentifier{{SignatureAlgorithms}},
                    issuer                Name,
                    validity              SEQUENCE { notBefore Time, notAfter Time },
                    subject               Name,
                    subjectPublicKeyInfo  SEQUENCE { algorithm AlgorithmIdentifier{{PublicKeyAlgorithms}}, subjectPublicKey BIT STRING },
                    issuerUniqueID        [1] IMPLICIT BIT STRING OPTIONAL,
                    subjectUniqueID       [2] IMPLICIT BIT STRING OPTIONAL,
                    extensions            [3] Extensions{{CertExtensions}} OPTIONAL
                }
                Time ::= CHOICE { utcTime UTCTime, generalTime GeneralizedTime }
                Name ::= CHOICE { rdnSequence SEQUENCE OF SET SIZE (1..MAX) OF SingleAttribute{{NameAttributes}} }

                sa-sha256WithRSA ALGORITHM ::= { IDENTIFIER { 1 2 840 113549 1 1 11 } PARAMS TYPE NULL }
                SignatureAlgorithms ALGORITHM ::= { sa-sha256WithRSA, ... }
                pk-rsa ALGORITHM ::= { IDENTIFIER { 1 2 840 113549 1 1 1 } PARAMS TYPE NULL }
                PublicKeyAlgorithms ALGORITHM ::= { pk-rsa, ... }

                at-country ATTRIBUTE ::= { TYPE PrintableString (SIZE (2)) IDENTIFIED BY { 2 5 4 6 } }
                at-organization ATTRIBUTE ::= { TYPE DirectoryString IDENTIFIED BY { 2 5 4 10 } }
                at-commonName ATTRIBUTE ::= { TYPE DirectoryString IDENTIFIED BY { 2 5 4 3 } }
                NameAttributes ATTRIBUTE ::= { at-country | at-organization | at-commonName, ... }
                DirectoryString ::= CHOICE {
                    printableString PrintableString, utf8String UTF8String, teletexString TeletexString,
                    bmpString BMPString, universalString UniversalString }

                ext-BasicConstraints EXTENSION ::= { SYNTAX BasicConstraints IDENTIFIED BY { 2 5 29 19 } }
                ext-KeyUsage EXTENSION ::= { SYNTAX KeyUsage IDENTIFIED BY { 2 5 29 15 } }
                CertExtensions EXTENSION ::= { ext-BasicConstraints | ext-KeyUsage, ... }
                BasicConstraints ::= SEQUENCE { cA BOOLEAN DEFAULT FALSE, pathLenConstraint INTEGER (0..MAX) OPTIONAL }
                KeyUsage ::= BIT STRING {
                    digitalSignature(0), nonRepudiation(1), keyEncipherment(2), dataEncipherment(3), keyAgreement(4),
                    keyCertSign(5), cRLSign(6), encipherOnly(7), decipherOnly(8) }
            END";

        [TestMethod]
        public void Certificate_SameValuesAsWithThe1988Modules()
        {
            byte[] der = TestCertificates.SelfSignedDer();
            var modern = Asn1Schema.Parse(Modern);
            Assert.AreEqual(0, modern.Diagnostics.Count, string.Join("\n", modern.Diagnostics));
            var rfc = Asn1Schema.Parse(Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "PKIX*.asn")
                .Select(File.ReadAllText));

            var now = modern.Decode(der, "Certificate", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            var then = rfc.Decode(der, "PKIX1Explicit88.Certificate", DecodeOptions.RequireDer);

            // The parameters of the algorithms: found to be NULL.
            Assert.AreEqual(Asn1TypeKind.Null, now["signatureAlgorithm"]!["parameters"]!.DefinedValue!.Kind);
            Assert.AreEqual(Asn1TypeKind.Null, now["tbsCertificate"]!["signature"]!["parameters"]!.DefinedValue!.Kind);
            Assert.AreEqual(Asn1TypeKind.Null, now["tbsCertificate"]!["subjectPublicKeyInfo"]!["algorithm"]!["parameters"]!.DefinedValue!.Kind);

            // The names: each attribute decoded by itself here, by hand there.
            foreach (string who in Arr.Of("issuer", "subject"))
            {
                var nowName = now["tbsCertificate"]![who]!.Chosen!.Items;
                var thenName = then["tbsCertificate"]![who]!.Chosen!.Items;
                Assert.AreEqual(3, nowName.Count);
                for (int i = 0; i < nowName.Count; i++)
                {
                    var nowAttribute = nowName[i].Items[0];
                    var thenAttribute = thenName[i].Items[0];
                    Assert.AreEqual(thenAttribute["type"]!.ObjectIdentifier, nowAttribute["type"]!.ObjectIdentifier);
                    string expected = ((Node)thenAttribute["value"]!.Value!).ReadString(UniversalTypes.PrintableString);
                    Assert.AreEqual(expected, nowAttribute["value"]!.DefinedValue!.Text);
                }
            }

            // The extensions: the value in each OCTET STRING, decoded by itself here, by hand there.
            var nowExtensions = now["tbsCertificate"]!["extensions"]!.Items;
            var thenExtensions = then["tbsCertificate"]!["extensions"]!.Items;
            Assert.AreEqual(2, nowExtensions.Count);
            var types = new Dictionary<string, string>
            {
                ["2.5.29.19"] = "PKIX1Implicit88.BasicConstraints",
                ["2.5.29.15"] = "PKIX1Implicit88.KeyUsage",
            };
            for (int i = 0; i < nowExtensions.Count; i++)
            {
                string id = thenExtensions[i]["extnID"]!.ObjectIdentifier;
                Assert.AreEqual(id, nowExtensions[i]["extnID"]!.ObjectIdentifier);
                var byHand = rfc.Decode(thenExtensions[i]["extnValue"]!.Bytes, types[id], DecodeOptions.RequireDer);
                Assert.AreEqual(byHand.ToString(), nowExtensions[i]["extnValue"]!.DefinedValue!.ToString());
            }
            Assert.IsTrue(nowExtensions[0]["extnValue"]!.DefinedValue!["cA"]!.Boolean);
            CollectionAssert.AreEqual(Arr.Of("digitalSignature", "keyCertSign"), nowExtensions[1]["extnValue"]!.DefinedValue!.NamedBits.ToArray());

            // Encoded again: the certificate, byte for byte. Also through JSON and XML, which have the
            // values found: the names as text, the extensions as their values.
            CollectionAssert.AreEqual(der, modern.Encode(now));
            string json = modern.ToJson(now);
            StringAssert.Contains(json, """{"extnID":"2.5.29.19","critical":true,"extnValue":{"cA":true}}""");
            StringAssert.Contains(json, Q("'parameters':null"));
            CollectionAssert.AreEqual(der, modern.Encode(modern.FromJson(json, "Certificate", DecodeOptions.CheckConstraints)));
            string xml = modern.ToXml(now);
            StringAssert.Contains(xml, "<extnValue><BasicConstraints><cA><true/></cA></BasicConstraints></extnValue>");
            CollectionAssert.AreEqual(der, modern.Encode(modern.FromXml(xml, "Certificate", DecodeOptions.CheckConstraints)));

            // And the extensions built from their values give the same bytes as those of the certificate.
            var built = modern.Encode(modern.GetType("TBSCertificate").Components.Single(c => c.Name == "extensions").Type, new object[]
            {
                new Dictionary<string, object?> { ["extnID"] = "2.5.29.19", ["critical"] = true, ["extnValue"] = new Dictionary<string, object?> { ["cA"] = true } },
                new Dictionary<string, object?> { ["extnID"] = "2.5.29.15", ["critical"] = true, ["extnValue"] = Arr.Of("digitalSignature", "keyCertSign") },
            });
            CollectionAssert.AreEqual(Encoder.Encode(now["tbsCertificate"]!["extensions"]!.Node!, EncodingRules.Ber), built);
        }
    }
}
