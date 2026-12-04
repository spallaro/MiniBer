using MiniBer.Schema;
using MiniBer.UnitTests.Generated.MiniBerChecks;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Parameterized types (X.683): read where they are used, with what is given for their parameters.
    /// </summary>
    [TestClass]
    public sealed class ParameterizedTests
    {
        private static readonly Lazy<Asn1Schema> Schema = new(() => Asn1Schema.Parse(@"
            Common DEFINITIONS IMPLICIT TAGS ::= BEGIN
                EXTENSION ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &ExtnType }
                    WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id }
                Extensions{EXTENSION:ExtensionSet} ::= SEQUENCE SIZE (1..MAX) OF Extension{{ExtensionSet}}
                Extension{EXTENSION:ExtensionSet} ::= SEQUENCE {
                    extnID     OBJECT IDENTIFIER,
                    critical   BOOLEAN DEFAULT FALSE,
                    extnValue  OCTET STRING (CONTAINING EXTENSION.&ExtnType({ExtensionSet}{@extnID}))
                }
                SIGNED{ToBeSigned} ::= SEQUENCE { toBeSigned ToBeSigned, algorithm OBJECT IDENTIFIER, signature BIT STRING }
                Bounded{INTEGER:ub, Element} ::= SEQUENCE SIZE (1..ub) OF Element
                Limited{INTEGER:max} ::= INTEGER (0..max)
                List{T} ::= SEQUENCE { head T, tail List{T} OPTIONAL }
                Tagged{T, Common.Kind:kind} ::= SEQUENCE { kind [0] Kind DEFAULT kind, value [1] T }
                Kind ::= ENUMERATED { plain(0), special(1) }
                Alias{T} ::= T
                Auto{T} ::= SEQUENCE { a T, b T OPTIONAL }
            END
            Demo DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                IMPORTS EXTENSION, Extensions, SIGNED, Bounded, Limited, List, Tagged, Alias FROM Common;
                ext-a EXTENSION ::= { SYNTAX KeyUsage IDENTIFIED BY { 2 5 29 15 } }
                ext-b EXTENSION ::= { SYNTAX BOOLEAN IDENTIFIED BY { 2 5 29 19 } }
                CertExtensions EXTENSION ::= { ext-a, ... }
                TBS ::= SEQUENCE { serial INTEGER, extensions [3] EXPLICIT Extensions{{CertExtensions}} OPTIONAL }
                Other ::= SEQUENCE { a Extensions{{CertExtensions}}, b Extensions{{ext-a | ext-b}}, c Extensions{{ CertExtensions }} }
                Cert ::= SIGNED{TBS}
                Names ::= Bounded{3, UTF8String}
                Small ::= Limited{limit}
                Ints ::= List{INTEGER}
                Flag ::= Tagged{BOOLEAN, special}
                Name ::= Alias{UTF8String}
                Local ::= Common.Auto{KeyUsage}
                Inline ::= SEQUENCE { x SIGNED{SEQUENCE { n INTEGER, s SIGNED{NULL} }} }
                KeyUsage ::= BIT STRING { digitalSignature(0), keyCertSign(5) }
                limit INTEGER ::= 9
            END"));

        [TestMethod]
        public void Parameterized_NoDiagnostics_AndNotTypesByThemselves()
        {
            var schema = Schema.Value;
            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.IsFalse(schema.TryGetType("SIGNED", out _));
            Assert.IsFalse(schema.GetModule("Common")!.Types.ContainsKey("Extensions"));
        }

        [TestMethod]
        public void TypeParameter_EncodeAndDecode()
        {
            var schema = Schema.Value;
            var cert = schema.GetType("Cert");
            Assert.AreEqual(Asn1TypeKind.Reference, cert.Kind);
            Assert.AreEqual("SIGNED", cert.ReferenceName);
            var signed = cert.Resolve()!;
            Assert.AreEqual(Asn1TypeKind.Sequence, signed.Kind);
            Assert.AreEqual("SIGNED", signed.Name);
            Assert.AreEqual("Common", signed.Module.Name);
            // The type given for the parameter, of the module it is given in.
            Assert.AreSame(schema.GetType("TBS"), signed.Components[0].Type.Resolve());
            Assert.IsNull(signed.Components[0].Type.Tag); // Common has IMPLICIT TAGS, not AUTOMATIC

            byte[] der = schema.Encode("Cert", new Dictionary<string, object?>
            {
                ["toBeSigned"] = new Dictionary<string, object?> { ["serial"] = 7 },
                ["algorithm"] = "1.2.3",
                ["signature"] = new byte[] { 1, 2 },
            });
            CollectionAssert.AreEqual(new byte[] { 0x30, 0x0E, 0x30, 0x03, 0x02, 0x01, 0x07, 0x06, 0x02, 0x2A, 0x03, 0x03, 0x03, 0x00, 0x01, 0x02 }, der);
            var decoded = schema.Decode(der, "Cert", DecodeOptions.RequireDer);
            Assert.AreEqual(7, decoded["toBeSigned"]!["serial"]!.Int32);
            Assert.AreEqual("1.2.3", decoded["algorithm"]!.ObjectIdentifier);
            Assert.AreEqual("""{"toBeSigned":{"serial":7},"algorithm":"1.2.3","signature":{"value":"0102","length":16}}""", schema.ToJson(decoded));
            CollectionAssert.AreEqual(der, schema.Encode("Cert", schema.FromJson(schema.ToJson(decoded), "Cert")));
            StringAssert.StartsWith(schema.ToXml(decoded), "<Cert><toBeSigned><serial>7</serial>");
        }

        [TestMethod]
        public void ValueParameter_InConstraintsAndDefaults()
        {
            var schema = Schema.Value;
            var names = schema.GetType("Names").Resolve()!;
            Assert.AreEqual("SIZE (1..3)", names.Constraint);
            Assert.AreEqual(UniversalTypes.Utf8String, names.ElementType!.Resolve()!.UniversalType);
            schema.Decode(schema.Encode("Names", new object[] { "a", "b", "c" }), "Names", DecodeOptions.CheckConstraints);
            var ex = Assert.ThrowsException<Asn1ParseException>(() =>
                schema.Decode(schema.Encode("Names", new object[] { "a", "b", "c", "d" }), "Names", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "SIZE (1..3)");

            // A value of the module that uses the type.
            Assert.AreEqual("(0..limit)", schema.GetType("Small").Resolve()!.Constraint);

            var flag = schema.GetType("Flag").Resolve()!;
            Assert.AreEqual(1, flag.Components[0].DefaultValue!.Number); // special, a named number of Kind
            var decoded = schema.Decode(schema.Encode("Flag", new Dictionary<string, object?> { ["value"] = true }), "Flag");
            Assert.AreEqual(1, decoded["kind"]!.Int32); // left out: the DEFAULT, which is the value given
            Assert.IsTrue(decoded["value"]!.Boolean);
        }

        [TestMethod]
        public void ObjectSetParameter_GivenToTheInnerType()
        {
            var schema = Schema.Value;
            var extensions = schema.GetType("TBS").Components[1].Type.Resolve()!;
            Assert.AreEqual(Asn1TypeKind.SequenceOf, extensions.Kind);
            Assert.AreEqual("Extensions", extensions.Name);
            Assert.AreEqual("SIZE (1..MAX)", extensions.Constraint);
            var extension = extensions.ElementType!.Resolve()!;
            Assert.AreEqual("Extension", extension.Name);
            CollectionAssert.AreEqual(Arr.Of("extnID", "critical", "extnValue"), extension.Components.Select(c => c.Name).ToArray());
            // The constraint names the object set that was given, not the parameter.
            Assert.AreEqual("(CONTAINING EXTENSION . & ExtnType ({ CertExtensions } { @ extnID }))", extension.Components[2].Type.Constraint);

            // The same set given again is the same type; another set, another type.
            var other = schema.GetType("Other");
            Assert.AreSame(extensions, other.Components[0].Type.Resolve());
            Assert.AreSame(extensions, other.Components[2].Type.Resolve());
            var b = other.Components[1].Type.Resolve()!;
            Assert.AreNotSame(extensions, b);
            Assert.AreEqual("(CONTAINING EXTENSION . & ExtnType ({ ext-a | ext-b } { @ extnID }))", b.ElementType!.Resolve()!.Components[2].Type.Constraint);

            byte[] der = schema.Encode("TBS", new Dictionary<string, object?>
            {
                ["serial"] = 1,
                ["extensions"] = new object[]
                {
                    new Dictionary<string, object?> { ["extnID"] = "2.5.29.15", ["critical"] = true, ["extnValue"] = new byte[] { 3, 2, 1, 6 } },
                },
            });
            var decoded = schema.Decode(der, "TBS", DecodeOptions.RequireDer);
            var first = decoded["extensions"]!.Items[0];
            Assert.AreEqual("2.5.29.15", first["extnID"]!.ObjectIdentifier);
            Assert.IsTrue(first["critical"]!.Boolean);
            CollectionAssert.AreEqual(new byte[] { 3, 2, 1, 6 }, first["extnValue"]!.Bytes);
        }

        [TestMethod]
        public void Parameterized_UsingItself_AndInPlace()
        {
            var schema = Schema.Value;
            var list = schema.GetType("Ints").Resolve()!;
            Assert.AreSame(list, list.Components[1].Type.Resolve()); // read once
            byte[] der = schema.Encode("Ints", new Dictionary<string, object?>
            {
                ["head"] = 1,
                ["tail"] = new Dictionary<string, object?> { ["head"] = 2, ["tail"] = new Dictionary<string, object?> { ["head"] = 3 } },
            });
            var decoded = schema.Decode(der, "Ints");
            Assert.AreEqual(3, decoded["tail"]!["tail"]!["head"]!.Int32);
            Assert.AreEqual("""{"head":1,"tail":{"head":2,"tail":{"head":3}}}""", schema.ToJson(decoded));
            Assert.AreEqual("<Ints><head>1</head><tail><head>2</head><tail><head>3</head></tail></tail></Ints>", schema.ToXml(decoded));

            Assert.AreEqual(UniversalTypes.Utf8String, schema.GetType("Name").Resolve()!.UniversalType);
            Assert.AreEqual("x", schema.Decode(schema.Encode("Name", "x"), "Name").Text);

            // Qualified with the module; AUTOMATIC TAGS are those of the module of the definition (none here).
            var local = schema.GetType("Local").Resolve()!;
            Assert.IsNull(local.Components[0].Type.Tag);
            Assert.AreEqual(Asn1TypeKind.BitString, local.Components[0].Type.Resolve()!.Kind);

            // Parameterized types inside what is given for a parameter.
            var inline = schema.GetType("Inline").Components[0].Type.Resolve()!;
            var inner = inline.Components[0].Type.Resolve()!;
            Assert.AreEqual(Asn1TypeKind.Sequence, inner.Kind);
            Assert.AreEqual(Asn1TypeKind.Null, inner.Components[1].Type.Resolve()!.Components[0].Type.Resolve()!.Kind);
            Assert.AreEqual(new Tag(Classes.ContextSpecific, 1), inner.Components[1].Type.Tag); // written in Demo: tagged automatically
        }

        [TestMethod]
        [DataRow("X ::= Pair{INTEGER}", "Expected \",\"")]
        [DataRow("X ::= Pair{INTEGER, BOOLEAN, NULL}", "found more")]
        [DataRow("X ::= Pair{INTEGER, 5}", "Expected a type")]
        [DataRow("X ::= WithSet{5}", "Expected a set of values in braces for Values")]
        [DataRow("X ::= WithLower{INTEGER}", "kind of the parameter lower is not supported")]
        [DataRow("X ::= WithObject{missing}", "missing is not available")]
        [DataRow("X ::= WithObjects{Things}", "object set in braces")]
        [DataRow("X ::= Broken{INTEGER}", "Expected")]
        [DataRow("X ::= Unknown{INTEGER}", "")]
        [DataRow("X ::= Missing.Pair{INTEGER, NULL}", "")]
        public void Parameterized_NotUnderstood_OpenTypeWithDiagnostic(string use, string reason)
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE }
                    Pair{A, B} ::= SEQUENCE { a A, b B }
                    WithSet{INTEGER:Values} ::= INTEGER (Values)
                    WithLower{lower} ::= INTEGER
                    WithObject{THING:thing} ::= INTEGER
                    WithObjects{THING:Things} ::= INTEGER
                    Broken{T} ::= SEQUENCE { a T b T }
                    " + use + @"
                    After ::= SEQUENCE { ok Pair{INTEGER, NULL} }
                END");

            Assert.AreEqual(Asn1TypeKind.OpenType, schema.GetType("X").Kind);
            Assert.AreEqual(Asn1TypeKind.Sequence, schema.GetType("After").Components[0].Type.Resolve()!.Kind);
            var message = schema.Diagnostics.Single().Message;
            StringAssert.StartsWith(message, "Parameterized type ");
            StringAssert.Contains(message, "is not supported");
            StringAssert.Contains(message, reason);
            StringAssert.EndsWith(message, ": its values are kept as plain nodes.");
            Assert.AreEqual(10, schema.Diagnostics[0].Line);

            // Kept as a node, as before.
            var decoded = schema.Decode([0x02, 0x01, 0x05], "X");
            Assert.AreEqual(5, ((Node)decoded.Value!).ReadInteger());
        }

        [TestMethod]
        [DataRow("value{INTEGER:n} ::= n", "Parameterized assignment value")]
        [DataRow("Odd{T, T} ::= SEQUENCE { a T }", "Parameterized assignment Odd")]
        [DataRow("Odd{} ::= INTEGER", "Parameterized assignment Odd")]
        [DataRow("Odd{INTEGER:} ::= INTEGER", "Parameterized assignment Odd")]
        [DataRow("Odd{A B} ::= INTEGER", "Parameterized assignment Odd")]
        public void OtherParameterizedAssignments_SkippedAsBefore(string assignment, string message)
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE }
                    a THING ::= { &id 1 }
                    Point ::= SEQUENCE { x INTEGER }
                    " + assignment + @"
                    After ::= BOOLEAN
                END");

            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);
            Assert.AreEqual(message + " is not supported: skipped.", schema.Diagnostics.Single().Message);
        }

        [TestMethod]
        public void ParameterizedObjectsAndObjectSets()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE, &Type OPTIONAL }
                    OTHER ::= CLASS { &id INTEGER UNIQUE }
                    a THING ::= { &id 1 }
                    b THING ::= { &id 2 }
                    c THING ::= { &id 3, &Type BOOLEAN }
                    AB THING ::= { a | b }

                    Pick{THING:one, THING:Others} THING ::= { one | Others EXCEPT a }
                    make{INTEGER:n, Kind} THING ::= { &id n, &Type Kind }
                    AllOf{KIND, KIND:Set} KIND ::= { Set, ... }
                    Twice{THING:Set} THING ::= { Pick{c, {Set}} }

                    Picked THING ::= { Pick{c, {AB}} | make{9, UTF8String} }
                    Again THING ::= { Pick{c, {AB}} }
                    Wrapped THING ::= { AllOf{THING, {AB}} }
                    Inner THING ::= { Twice{{AB}} | make{9, UTF8String} }
                    Message ::= SEQUENCE { id THING.&id, value THING.&Type({Pick{c, {make{7, INTEGER}}}}{@id}) }

                    Bad THING ::= { a | Pick{c} | Unknown{a} | make{1, 2} }
                END");

            int[] Ids(string name) => schema.GetObjectSet(name).Objects.Select(o => (int)o["id"]!.Value!.Number!.Value).ToArray();
            CollectionAssert.AreEqual(Arr.Of(3, 2, 9), Ids("Picked"));
            Assert.AreEqual(UniversalTypes.Utf8String, schema.GetObjectSet("Picked").Objects[2]["Type"]!.Type!.Resolve()!.UniversalType);
            Assert.IsNull(schema.GetObjectSet("Picked").Objects[2].Name);
            Assert.AreSame(schema.GetObjectSet("Picked").Objects[0], schema.GetObject("c"));
            CollectionAssert.AreEqual(Arr.Of(3, 2), Ids("Again"));
            CollectionAssert.AreEqual(Arr.Of(1, 2), Ids("Wrapped"));
            Assert.IsTrue(schema.GetObjectSet("Wrapped").IsExtensible);
            CollectionAssert.AreEqual(Arr.Of(3, 2, 9), Ids("Inner")); // a parameterized set that uses another

            // In a table constraint: the type of the value is the one the object made here gives.
            byte[] der = schema.Encode("Message", new Dictionary<string, object?> { ["id"] = 7, ["value"] = 42 });
            Assert.AreEqual(42, schema.Decode(der, "Message", DecodeOptions.CheckConstraints)["value"]!.DefinedValue!.Int32);
            der = schema.Encode("Message", new Dictionary<string, object?> { ["id"] = 3, ["value"] = true });
            Assert.IsTrue(schema.Decode(der, "Message")["value"]!.DefinedValue!.Boolean);

            // What can't be read is left out of the set, and reported.
            CollectionAssert.AreEqual(Arr.Of(1), Ids("Bad"));
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.AreEqual(3, messages.Count, string.Join("\n", messages));
            Assert.IsTrue(messages.Any(m => m.StartsWith("Parameterized Pick{...} is not supported (Expected \",\"") && m.EndsWith(": left out of the object set Bad.")));
            Assert.IsTrue(messages.Any(m => m.StartsWith("Parameterized make{...} is not supported (Expected a type")));
            CollectionAssert.Contains(messages, "Unknown{...} is not available: left out of the object set Bad.");

            // A parameterized set that is itself.
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE }
                    a THING ::= { &id 1 }
                    Loop{THING:x} THING ::= { x | Loop{x} }
                    Set THING ::= { Loop{a} }
                END"));
            StringAssert.Contains(ex.Message, "refers back to itself");

            // Objects of another class than the one given for the parameter.
            ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE }
                    OTHER ::= CLASS { &id INTEGER UNIQUE }
                    a THING ::= { &id 1 }
                    AllOf{KIND, KIND:Set} KIND ::= { Set }
                    Set THING ::= { a }
                    Wrong OTHER ::= { AllOf{OTHER, {Set}} }
                END"));
            StringAssert.Contains(ex.Message, "is of class THING, not OTHER");
        }

        [TestMethod]
        public void ParameterizedValues_InsideBraces()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    arc{INTEGER:last} OBJECT IDENTIFIER ::= { 1 2 last }
                    num{INTEGER:n} INTEGER ::= n
                    under OBJECT IDENTIFIER ::= { arc{3} 4 }
                    inside OBJECT IDENTIFIER ::= { 1 2 num{7} 8 }
                    both OBJECT IDENTIFIER ::= { arc{num{5}} num{6} }
                    Deep{INTEGER:k} ::= SEQUENCE { id OBJECT IDENTIFIER DEFAULT { 1 2 num{k} } }
                    UseDeep ::= Deep{9}

                    -- Braces after a name that is not a parameterized value: as before.
                    Point ::= SEQUENCE { x INTEGER, id OBJECT IDENTIFIER }
                    p Point ::= { x 1, id { 1 2 3 } }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.AreEqual("1.2.3.4", schema.GetValue("under").Value.ObjectIdentifier);
            Assert.AreEqual("1.2.7.8", schema.GetValue("inside").Value.ObjectIdentifier);
            Assert.AreEqual("1.2.5.6", schema.GetValue("both").Value.ObjectIdentifier);
            Assert.AreEqual("1.2.9", schema.GetType("UseDeep").Resolve()!.Components[0].DefaultValue!.ObjectIdentifier);
            Assert.AreEqual(2, schema.GetValue("p").Value.Elements.Count(e => e.Kind == Asn1ValueKind.Braces) + 1);

            // Not an INTEGER where one arc is expected.
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    arc{INTEGER:last} OBJECT IDENTIFIER ::= { 1 2 last }
                    bad OBJECT IDENTIFIER ::= { 1 2 arc{3} }
                END"));
            StringAssert.Contains(ex.Message, "arc{...} is not an INTEGER value");
        }

        [TestMethod]
        public void ParameterizedClass_FieldAsAType()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    TYPED{T} ::= CLASS { &id INTEGER UNIQUE, &value T, &Type }
                    Uses ::= SEQUENCE {
                        id    TYPED{BOOLEAN}.&id,
                        flag  TYPED{BOOLEAN}.&value,
                        text  TYPED{UTF8String}.&value,
                        open  TYPED{BOOLEAN}.&Type
                    }
                    Holder{T} ::= SEQUENCE { value TYPED{T}.&value }
                    Held ::= Holder{INTEGER}
                    Wrong ::= SEQUENCE { a TYPED{BOOLEAN}.&missing, b NOCLASS{BOOLEAN}.&id }
                END");

            var uses = schema.GetType("Uses");
            Assert.AreEqual(Asn1TypeKind.Integer, uses.Components[0].Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.Boolean, uses.Components[1].Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.CharacterString, uses.Components[2].Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.OpenType, uses.Components[3].Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("Held").Resolve()!.Components[0].Type.Resolve()!.Kind);

            var decoded = schema.Decode(schema.Encode("Uses", new Dictionary<string, object?>
            {
                ["id"] = 7, ["flag"] = true, ["text"] = "t", ["open"] = Node.Integer(1),
            }), "Uses");
            Assert.AreEqual(7, decoded["id"]!.Int32);
            Assert.IsTrue(decoded["flag"]!.Boolean);

            // A field, or a class, that is not there: an open type, and reported.
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.AreEqual(2, messages.Count, string.Join("\n", messages));
            Assert.IsTrue(messages.Any(m => m.Contains("TYPED{...}.&missing is not supported")));
            Assert.IsTrue(messages.Any(m => m.Contains("NOCLASS{...}.&id is not supported")));
            Assert.AreEqual(Asn1TypeKind.OpenType, schema.GetType("Wrong").Components[0].Type.Resolve()!.Kind);
        }

        [TestMethod]
        public void ValueSets_AsParameters_AndParameterized()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    WithSet{INTEGER:Values} ::= INTEGER (Values)
                    Small ::= WithSet{{1 | 2}}
                    Ranged ::= WithSet{{1..5 | 9}}
                    Without{INTEGER:Values} ::= INTEGER (0..10 EXCEPT Values)
                    Odd ::= Without{{2 | 4 | 6 | 8 | 10}}
                    Passed{INTEGER:Values} ::= SEQUENCE { n WithSet{{Values}} }
                    Through ::= Passed{{3 | 4}}

                    UpTo{INTEGER:max} INTEGER ::= { 1..max }
                    Ten ::= UpTo{10}
                    Sized{INTEGER:max} INTEGER (0..100) ::= { 5..max }
                    Fifty ::= Sized{50}
                    Both{INTEGER:Values, INTEGER:top} INTEGER ::= { Values | top }
                    Mixed ::= Both{{1 | 2}, 7}
                    Record ::= SEQUENCE { n UpTo{3}, m UpTo{3} }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.IsFalse(schema.TryGetType("UpTo", out _)); // without parameters, it is not a type

            void Check(string type, int[] accepted, int[] rejected)
            {
                foreach (int value in accepted)
                {
                    Assert.AreEqual(value, schema.Decode(schema.Encode(type, value), type, DecodeOptions.CheckConstraints).Int32, type);
                }
                foreach (int value in rejected)
                {
                    byte[] data = schema.Encode(type, value);
                    Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, type, DecodeOptions.CheckConstraints), $"{type} {value}");
                }
            }

            Check("Small", Arr.Of(1, 2), Arr.Of(0, 3));
            Check("Ranged", Arr.Of(1, 5, 9), Arr.Of(0, 6, 10));
            Check("Odd", Arr.Of(1, 3, 9), Arr.Of(2, 10, 11));
            Check("Ten", Arr.Of(1, 10), Arr.Of(0, 11));
            Check("Fifty", Arr.Of(5, 50), Arr.Of(4, 51));
            Check("Mixed", Arr.Of(1, 2, 7), Arr.Of(3, 6));

            byte[] through = schema.Encode("Through", new Dictionary<string, object?> { ["n"] = 4 });
            Assert.AreEqual(4, schema.Decode(through, "Through", DecodeOptions.CheckConstraints)["n"]!.Int32);
            byte[] outside = schema.Encode("Through", new Dictionary<string, object?> { ["n"] = 5 });
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(outside, "Through", DecodeOptions.CheckConstraints));

            // Used twice with the same parameters: one type.
            var record = schema.GetType("Record");
            Assert.AreSame(record.Components[0].Type.Target, record.Components[1].Type.Target);
            Assert.AreEqual(1, schema.GetType("Ten").Resolve()!.RangeMinimum);
            Assert.AreEqual(10, schema.GetType("Ten").Resolve()!.RangeMaximum);
        }

        [TestMethod]
        public void ParameterizedValues()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    limit{INTEGER:n} INTEGER ::= n
                    twice{INTEGER:n} INTEGER ::= limit{n}
                    arc{INTEGER:last} OBJECT IDENTIFIER ::= { 1 2 last }
                    point{INTEGER:n} Point ::= { x n }
                    Point ::= SEQUENCE { x INTEGER }

                    five INTEGER ::= limit{5}
                    six INTEGER ::= twice{6}
                    also INTEGER ::= limit{five}
                    oid OBJECT IDENTIFIER ::= arc{9}
                    p Point ::= point{3}
                    Size ::= SEQUENCE {
                        count  INTEGER DEFAULT limit{7},
                        id     OBJECT IDENTIFIER DEFAULT arc{4},
                        other  OBJECT IDENTIFIER DEFAULT oid
                    }
                    Holder{INTEGER:max} ::= SEQUENCE { n INTEGER DEFAULT limit{max} }
                    Use ::= Holder{11}
                    unknown INTEGER ::= nowhere{1}
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.IsFalse(schema.TryGetValue("limit", out _)); // without parameters, it is not a value
            Assert.AreEqual(5, schema.GetValue("five").Value.Number);
            Assert.AreEqual(6, schema.GetValue("six").Value.Number); // a parameterized value that uses another
            Assert.AreEqual(5, schema.GetValue("also").Value.Number);
            Assert.AreEqual("1.2.9", schema.GetValue("oid").Value.ObjectIdentifier);
            Assert.AreEqual(Asn1ValueKind.Identifier, schema.GetValue("p").Value.Kind);
            Assert.IsNull(schema.GetValue("unknown").Value.Number); // not defined: not resolved, like a value of another module

            // As a DEFAULT, and inside a parameterized type with its parameter.
            var size = schema.GetType("Size");
            Assert.AreEqual(7, size.Components[0].DefaultValue!.Number);
            Assert.AreEqual("1.2.4", size.Components[1].DefaultValue!.ObjectIdentifier);
            Assert.AreEqual("1.2.9", size.Components[2].DefaultValue!.ObjectIdentifier);
            var decoded = schema.Decode([0x30, 0x00], "Size");
            Assert.AreEqual(7, decoded["count"]!.Int32);
            Assert.AreEqual("1.2.4", decoded["id"]!.ObjectIdentifier);
            Assert.AreEqual(11, schema.Decode([0x30, 0x00], "Use")["n"]!.Int32);
            // A value equal to the DEFAULT is not encoded.
            CollectionAssert.AreEqual(new byte[] { 0x30, 0x00 }, schema.Encode("Size", new Dictionary<string, object?> { ["count"] = 7, ["id"] = "1.2.4" }));
        }

        [TestMethod]
        [DataRow("limit{INTEGER:n} INTEGER ::= n bad INTEGER ::= limit{1, 2}", "found more")]
        [DataRow("loop{INTEGER:n} INTEGER ::= loop{n} bad INTEGER ::= loop{1}", "refers back to itself")]
        [DataRow("arc{INTEGER:n} INTEGER ::= n bad OBJECT IDENTIFIER ::= arc{1}", "is not an OBJECT IDENTIFIER value")]
        [DataRow("bad OBJECT IDENTIFIER ::= nowhere{1}", "Parameterized value nowhere{...} is not defined")]
        [DataRow("limit{INTEGER:n} INTEGER ::= n limit{INTEGER:n} INTEGER ::= n", "defined twice")]
        [DataRow("NAME{T} ::= CLASS { &id T } NAME{T} ::= CLASS { &id T }", "defined twice")]
        public void ParameterizedValues_Wrong_Throw(string body, string reason)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse("M DEFINITIONS ::= BEGIN\n" + body.Replace(" bad ", "\nbad ").Replace(" limit{INTEGER:n} INTEGER ::= n", "\nlimit{INTEGER:n} INTEGER ::= n").Replace(" NAME{T} ::=", "\nNAME{T} ::=") + "\nEND"));
            StringAssert.Contains(ex.Message, reason);
        }

        [TestMethod]
        public void ParameterizedClasses()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    TYPED{T} ::= CLASS { &id INTEGER UNIQUE, &value T, &Type OPTIONAL }
                        WITH SYNTAX { ID &id VALUE &value [TYPE &Type] }
                    PAIR{T, INTEGER:size} ::= CLASS { &id INTEGER UNIQUE, &first T, &count INTEGER DEFAULT size }

                    t-one TYPED{BOOLEAN} ::= { ID 1 VALUE TRUE }
                    t-two TYPED{BOOLEAN} ::= { ID 2 VALUE FALSE TYPE UTF8String }
                    Flags TYPED{BOOLEAN} ::= { t-one | t-two, ... }
                    n-one TYPED{INTEGER} ::= { ID 1 VALUE 5 }
                    Numbers TYPED{INTEGER} ::= { n-one | { ID 2 VALUE 6 } }
                    p-one PAIR{Flag, 3} ::= { &id 1, &first TRUE }
                    Flag ::= BOOLEAN

                    Message ::= SEQUENCE { id INTEGER, value [0] ANY OPTIONAL }
                    After ::= BOOLEAN

                    bad-args TYPED{1} ::= { ID 1 VALUE TRUE }
                    BadSet TYPED{1} ::= { t-one }
                    no-class UNKNOWN{BOOLEAN} ::= { ID 1 VALUE TRUE }
                END");

            Assert.IsFalse(schema.TryGetClass("TYPED", out _)); // without parameters, it is not a class
            Assert.IsFalse(schema.TryGetType("TYPED", out _));
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);

            // The class is read once for each way it is used.
            var one = schema.GetObject("t-one");
            var flags = schema.GetObjectSet("Flags");
            Assert.AreEqual("TYPED", one.Class.Name);
            Assert.AreSame(one.Class, schema.GetObject("t-two").Class);
            Assert.AreSame(one.Class, flags.Class);
            Assert.AreNotSame(one.Class, schema.GetObject("n-one").Class);
            Assert.AreEqual(Asn1TypeKind.Boolean, one.Class.GetField("value")!.Type!.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetObject("n-one").Class.GetField("value")!.Type!.Resolve()!.Kind);
            Assert.AreEqual("ID &id VALUE &value [TYPE &Type]", string.Join(" ", one.Class.Syntax!));

            Assert.AreEqual("TRUE", one["value"]!.Value!.Text);
            Assert.AreEqual(UniversalTypes.Utf8String, schema.GetObject("t-two")["Type"]!.Type!.Resolve()!.UniversalType);
            Assert.AreEqual(2, flags.Objects.Count);
            Assert.IsTrue(flags.IsExtensible);
            Assert.AreEqual(5, schema.GetObject("n-one")["value"]!.Value!.Number);
            Assert.AreEqual(6, schema.GetObjectSet("Numbers").Objects[1]["value"]!.Value!.Number);

            // A type of the module and a value given for the parameters.
            var pair = schema.GetObject("p-one").Class;
            Assert.AreSame(schema.GetType("Flag"), pair.GetField("first")!.Type!.Resolve());
            Assert.AreEqual(3, pair.GetField("count")!.DefaultValue!.Number);

            // What can't be read is reported, and the rest of the module is read.
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.IsTrue(messages.Any(m => m.StartsWith("Information object bad-args is not supported (Expected a type")), string.Join("\n", messages));
            Assert.IsTrue(messages.Any(m => m.StartsWith("Information object set BadSet is not supported (Expected a type")), string.Join("\n", messages));
            Assert.IsTrue(messages.Any(m => m.StartsWith("Parameterized type UNKNOWN{...} is not supported")), string.Join("\n", messages));
            Assert.IsFalse(schema.TryGetObject("bad-args", out _));
            Assert.IsFalse(schema.TryGetObjectSet("BadSet", out _));

            // An object of the class read for other parameters is of another class.
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    TYPED{T} ::= CLASS { &id INTEGER UNIQUE, &value T }
                    n-one TYPED{INTEGER} ::= { &id 1, &value 5 }
                    Wrong TYPED{BOOLEAN} ::= { n-one }
                END"));
            StringAssert.Contains(ex.Message, "n-one is of class TYPED, not TYPED");
        }

        [TestMethod]
        public void ObjectParameters_GivenByNameAndInPlace()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE, &Type OPTIONAL }
                    a THING ::= { &id 1, &Type BOOLEAN }
                    Things THING ::= { a }
                    One{THING:thing} ::= SEQUENCE { id INTEGER, sets Many{{thing | { &id 3 }}} }
                    Many{THING:Set} ::= SEQUENCE { id INTEGER, again Leaf{{Set}} OPTIONAL }
                    Leaf{THING:Set} ::= INTEGER (1 | 2)
                    X ::= One{a}
                    Y ::= One{{ &id 2 }}
                    Z ::= Many{{Things | { &id 9, &Type NULL }}}
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.AreEqual(Asn1TypeKind.Sequence, schema.GetType("X").Resolve()!.Components[1].Type.Resolve()!.Kind);
            Assert.AreNotSame(schema.GetType("X").Resolve(), schema.GetType("Y").Resolve());
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("Z").Resolve()!.Components[1].Type.Resolve()!.Kind);
            byte[] der = schema.Encode("X", new Dictionary<string, object?>
            {
                ["id"] = 1,
                ["sets"] = new Dictionary<string, object?> { ["id"] = 2, ["again"] = 1 },
            });
            Assert.AreEqual(1, schema.Decode(der, "X", DecodeOptions.CheckConstraints)["sets"]!["again"]!.Int32);
        }

        [TestMethod]
        [DataRow("Grow{T} ::= SEQUENCE { a Grow{SEQUENCE OF T} OPTIONAL } X ::= Grow{INTEGER}", "never ends")]
        [DataRow("Pair{T} ::= INTEGER Pair{T} ::= BOOLEAN", "defined twice")]
        [DataRow("Pair ::= INTEGER Pair{T} ::= BOOLEAN", "defined twice")]
        [DataRow("Pair{T} ::= BOOLEAN Pair ::= INTEGER", "defined twice")]
        [DataRow("Pair{T} ::= SEQUENCE { a T } X ::= Pair{Missing}", "Missing is not defined")]
        [DataRow("Self{T} ::= CHOICE { a Self{T}, b T } X ::= Self{INTEGER}", "")]
        public void Parameterized_Wrong_Throws(string body, string reason)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse("M DEFINITIONS ::= BEGIN " + body + " END"));
            StringAssert.Contains(ex.Message, reason);
        }

        [TestMethod]
        public void ClassParameter_AsInTheAlgorithmIdentifierOfRfc5912()
        {
            // The first parameter stands for a class, and governs the second: the form of
            // AlgorithmIdentifier in RFC 5912, written here by hand.
            var schema = Asn1Schema.Parse(@"
                Common DEFINITIONS ::= BEGIN
                    AlgorithmIdentifier{ALGORITHM-TYPE, ALGORITHM-TYPE:AlgorithmSet} ::= SEQUENCE {
                        algorithm   ALGORITHM-TYPE.&id({AlgorithmSet}),
                        parameters  ALGORITHM-TYPE.
                                       &Params({AlgorithmSet}{@algorithm}) OPTIONAL
                    }
                    One{KIND, KIND:item} ::= SEQUENCE { id KIND.&id, inner AlgorithmIdentifier{KIND, {item}} }
                END
                M DEFINITIONS ::= BEGIN
                    IMPORTS AlgorithmIdentifier, One FROM Common;
                    SIGNATURE-ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL }
                        WITH SYNTAX { IDENTIFIER &id [PARAMS TYPE &Params] }
                    DIGEST-ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL }
                        WITH SYNTAX { IDENTIFIER &id [PARAMS TYPE &Params] }
                    sa-rsa SIGNATURE-ALGORITHM ::= { IDENTIFIER { 1 2 840 113549 1 1 11 } PARAMS TYPE NULL }
                    sa-pss SIGNATURE-ALGORITHM ::= { IDENTIFIER { 1 2 840 113549 1 1 10 } PARAMS TYPE INTEGER }
                    mda-sha256 DIGEST-ALGORITHM ::= { IDENTIFIER { 2 16 840 1 101 3 4 2 1 } }
                    SignatureAlgorithms SIGNATURE-ALGORITHM ::= { sa-rsa | sa-pss, ... }
                    Signed ::= SEQUENCE {
                        signature  AlgorithmIdentifier{SIGNATURE-ALGORITHM, {SignatureAlgorithms}},
                        again      AlgorithmIdentifier{M.SIGNATURE-ALGORITHM, {SignatureAlgorithms}},
                        digest     AlgorithmIdentifier{DIGEST-ALGORITHM, {mda-sha256}},
                        one        One{SIGNATURE-ALGORITHM, sa-pss} OPTIONAL
                    }
                END");
            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));

            var signed = schema.GetType("Signed");
            var signature = signed.Components[0].Type.Resolve()!;
            Assert.AreSame(signature, signed.Components[1].Type.Resolve()); // the same class and set: the same type
            Assert.AreNotSame(signature, signed.Components[2].Type.Resolve());
            Assert.AreEqual("SIGNATURE-ALGORITHM.&id", signature.Components[0].Type.ToString());
            Assert.AreSame(schema.GetClass("SIGNATURE-ALGORITHM").GetField("Params"), signature.Components[1].Type.ClassField);
            Assert.AreSame(schema.GetObjectSet("SignatureAlgorithms"), signature.Components[1].Type.ObjectSet);
            Assert.AreSame(schema.GetClass("DIGEST-ALGORITHM").GetField("id"), signed.Components[2].Type.Resolve()!.Components[0].Type.ClassField);

            byte[] der = schema.Encode("Signed", new Dictionary<string, object?>
            {
                ["signature"] = new Dictionary<string, object?> { ["algorithm"] = "1.2.840.113549.1.1.11", ["parameters"] = Node.Null() },
                ["again"] = new Dictionary<string, object?> { ["algorithm"] = "1.2.840.113549.1.1.10", ["parameters"] = 20 },
                ["digest"] = new Dictionary<string, object?> { ["algorithm"] = "2.16.840.1.101.3.4.2.1" },
                ["one"] = new Dictionary<string, object?>
                {
                    ["id"] = "1.2.3",
                    ["inner"] = new Dictionary<string, object?> { ["algorithm"] = "1.2.840.113549.1.1.10", ["parameters"] = 32 },
                },
            });
            var decoded = schema.Decode(der, "Signed", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual(Asn1TypeKind.Null, decoded["signature"]!["parameters"]!.DefinedValue!.Kind);
            Assert.AreEqual(20, decoded["again"]!["parameters"]!.DefinedValue!.Int32);
            Assert.IsNull(decoded["digest"]!["parameters"]);
            Assert.AreEqual(32, decoded["one"]!["inner"]!["parameters"]!.DefinedValue!.Int32); // the object given for a parameter, as a set
            CollectionAssert.AreEqual(der, schema.Encode(decoded));
        }

        [TestMethod]
        public void GeneratedClasses_OneClassForEachWayATypeIsUsed()
        {
            // Pair{BOOLEAN} twice is one class, Pair{UTF8String} another, beside the types of the module
            // and named after the type and what is given for its parameter.
            var holder = new Holder
            {
                Id = 5,
                Pair = new PairBoolean { First = true, Second = false },
                Same = new PairBoolean { First = false, Second = true },
                Other = new PairUTF8String { First = "a", Second = "b" },
            };
            byte[] der = holder.Encode();
            var back = Holder.Decode(der, DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual(5, back.Id);
            Assert.IsTrue(back.Pair.First);
            Assert.IsTrue(back.Same!.Second);
            Assert.AreEqual("b", back.Other!.Second);
            CollectionAssert.AreEqual(der, back.Encode());
            CollectionAssert.AreEqual(der, Holder.FromJson(holder.ToJson()).Encode());
            CollectionAssert.AreEqual(der, Holder.FromXml(holder.ToXml()).Encode());

            // A type that is a parameterized type with its parameters gives the class its name, with
            // Decode and Encode. This one uses itself: the class has a property of its own type.
            var numbers = new Numbers { Head = 1, Tail = new Numbers { Head = 2, Tail = new Numbers { Head = 3 } } };
            var chain = Numbers.Decode(numbers.Encode(), DecodeOptions.CheckConstraints);
            Assert.AreEqual(3, chain.Tail!.Tail!.Head);
            CollectionAssert.AreEqual(numbers.Encode(), MiniBerChecksModule.EncodeNumbers(MiniBerChecksModule.DecodeNumbers(numbers.Encode())));
            Assert.IsNull(chain.Tail.Tail.Tail);

            // A value given for a parameter is in the constraint: the property is an int.
            var capped = new Capped { Value = 1000, Values = [1, 2] };
            int read = Capped.Decode(capped.Encode(), DecodeOptions.CheckConstraints).Values[1];
            Assert.AreEqual(2, read);
            capped.Value = 1001;
            Assert.ThrowsException<Asn1ParseException>(() => Capped.Decode(capped.Encode(), DecodeOptions.CheckConstraints));
        }

        [TestMethod]
        public void GeneratedClasses_ValueSetsAndFieldsOfParameterizedClasses()
        {
            // A set of values given for a parameter, a parameterized set of values, a field of a
            // parameterized class: plain properties, with their constraints.
            var picked = new Picked { One = 2, Few = 5, Flag = true };
            var read = Picked.Decode(picked.Encode(), DecodeOptions.CheckConstraints);
            Assert.AreEqual(2, (int)read.One);
            Assert.AreEqual(5, (int)read.Few);
            Assert.IsTrue(read.Flag);

            picked.One = 4;
            Assert.ThrowsException<Asn1ParseException>(() => Picked.Decode(picked.Encode(), DecodeOptions.CheckConstraints));
            picked.One = 1;
            picked.Few = 6;
            Assert.ThrowsException<Asn1ParseException>(() => Picked.Decode(picked.Encode(), DecodeOptions.CheckConstraints));

            // A selection type: a property of the type of the alternative.
            var selected = Selected.Decode(new Selected { Count = 12 }.Encode());
            Assert.AreEqual(12, (int)selected.Count);
            Assert.IsNull(selected.Same);
        }
    }
}
