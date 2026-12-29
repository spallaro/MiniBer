using System.Numerics;
using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Forms of the notation that are seldom written, and what is answered to wrong arguments and
    /// wrong values: the branches the other tests don't reach.
    /// </summary>
    [TestClass]
    public sealed class CornerCaseTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static Asn1Schema Module(string body) => Asn1Schema.Parse("M DEFINITIONS ::= BEGIN\n" + body + "\nEND");

        private static string Fails(params string[] texts) => Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(texts)).Message;

        // ---------------------------------------------------------------
        // Modules.
        // ---------------------------------------------------------------

        [TestMethod]
        public void ModuleHeader_IriAndEncodingInstructions()
        {
            var schema = Asn1Schema.Parse(
                "A { 1 2 3 } \"/ISO/Member-Body/3\" DEFINITIONS ::= BEGIN X ::= INTEGER END",
                "B DEFINITIONS XER INSTRUCTIONS AUTOMATIC TAGS ::= BEGIN Y ::= BOOLEAN END");
            Assert.AreEqual("1.2.3", schema.GetModule("A")!.ObjectIdentifier);
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("Y").Kind);
            Assert.AreEqual("A", schema.GetModule("A")!.ToString());
        }

        [TestMethod]
        public void Imports_IdentifierAsAValue_AndWithSuccessors()
        {
            var schema = Asn1Schema.Parse(
                "B { 1 2 9 } DEFINITIONS ::= BEGIN Wide ::= INTEGER Text ::= UTF8String END",
                @"M DEFINITIONS ::= BEGIN
                    IMPORTS Wide FROM B id-b
                            Text FROM B { 1 2 9 } WITH SUCCESSORS;
                    id-b OBJECT IDENTIFIER ::= { 1 2 9 }
                    S ::= SEQUENCE { a Wide, b Text }
                END");
            Assert.AreEqual(0, schema.Diagnostics.Count);
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("S").Components[0].Type.Resolve()!.Kind);

            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN EXPORTS A END"), "at the end of EXPORTS");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN IMPORTS A FROM B END"), "at the end of IMPORTS");
        }

        [TestMethod]
        public void Assignments_Wrong_Throw()
        {
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN a INTEGER ::= 1 a INTEGER ::= 2 END"), "defined twice");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN OP MACRO ::= BEGIN TYPE NOTATION ::= x"), "has no END");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN x OBJECT IDENTIFIER ::= 5 END"), "Expected an OBJECT IDENTIFIER value");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN T ::= CLASS { &id INTEGER } s T ::= { &id 1 } S T ::= { s END"), "not closed");
            StringAssert.Contains(
                Fails("M DEFINITIONS ::= BEGIN T ::= CLASS { &id INTEGER } p{T:x} T ::= { x } p{T:x} T ::= { x } END"),
                "defined twice");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN A ::= SEQUENCE { COMPONENTS OF B } B ::= SET { x INTEGER } END"), "COMPONENTS OF in a Sequence");
        }

        [TestMethod]
        public void SeldomWrittenTypes()
        {
            var schema = Module(@"
                All ::= SEQUENCE {
                    a EXTERNAL,
                    b EMBEDDED PDV,
                    c CHARACTER STRING,
                    d OID-IRI,
                    e RELATIVE-OID-IRI,
                    f VideotexString,
                    g GraphicString,
                    h ObjectDescriptor,
                    i DURATION,
                    j TIME,
                    k RELATIVE-OID,
                    l IA5String,
                    m BMPString,
                    n UTCTime,
                    o TeletexString
                }
                Chosen ::= alt < Pick
                Pick ::= CHOICE { alt INTEGER, other BOOLEAN }
                Marked ::= SEQUENCE { a INTEGER, ... ! 1, b BOOLEAN OPTIONAL }
                Ranged ::= INTEGER (0..10, ... ! { 1 2 })");

            var all = schema.GetType("All");
            Assert.AreEqual(
                "EXTERNAL|EMBEDDED PDV|CHARACTER STRING|OID-IRI|RELATIVE-OID-IRI|VideotexString|GraphicString|" +
                "ObjectDescriptor|DURATION|TIME|RELATIVE-OID|IA5String|BMPString|UTCTime|TeletexString",
                string.Join("|", all.Components.Select(c => c.Type.Resolve()!.ToString())));
            Assert.AreEqual(UniversalTypes.External, all.Components[0].Type.UniversalType);

            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("Chosen").Resolve()!.Kind);
            Assert.IsTrue(schema.GetType("Marked").IsExtensible);
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();

            // Written as XML, each under the name of its type.
            var names = Module(@"
                Names ::= SEQUENCE OF CHOICE {
                    flag BOOLEAN, kind ENUMERATED { a(0) }, real REAL, rel RELATIVE-OID, set SET { x INTEGER },
                    pick CHOICE { y NULL }, text UTF8String, wide BMPString, when UTCTime, date DATE, tod TIME-OF-DAY,
                    both DATE-TIME, any ANY
                }");
            string xml = names.ToXml("Names", new object[]
            {
                new Asn1Choice("flag", true), new Asn1Choice("kind", "a"), new Asn1Choice("real", 1.5), new Asn1Choice("rel", "1.2"),
                new Asn1Choice("set", new Dictionary<string, object?> { ["x"] = 1 }), new Asn1Choice("pick", new Asn1Choice("y", Asn1Null.Value)),
                new Asn1Choice("text", "t"), new Asn1Choice("wide", "w"), new Asn1Choice("any", Node.Integer(5)),
            });
            StringAssert.Contains(xml, "<flag><true/></flag>");
            StringAssert.Contains(xml, "<any>020105</any>");
        }

        [TestMethod]
        [DataRow("X ::= INSTANCE OF INTEGER", "INTEGER is a type")]
        [DataRow("X ::= INSTANCE OF SEQUENCE { a INTEGER }", "is a type")]
        [DataRow("X ::= INSTANCE OF Point", "Point is a type")]
        [DataRow("X ::= INSTANCE OF Other.Far", "Other.Far is a type")]
        [DataRow("X ::= INSTANCE OF UTF8String", "UTF8String is a type")]
        [DataRow("X ::= SEQUENCE { a INSTANCE OF Point OPTIONAL }", "Point is a type")]
        [DataRow("X ::= INSTANCE OF THING.&id", "is a type")]
        public void InstanceOf_AType_IsAnError(string assignment, string reason)
        {
            string message = Fails(
                "Other DEFINITIONS ::= BEGIN Far ::= INTEGER END",
                @"M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type }
                    Point ::= SEQUENCE { x INTEGER }
                    " + assignment + @"
                END");
            StringAssert.Contains(message, "INSTANCE OF needs an information object class");
            StringAssert.Contains(message, reason);
        }

        [TestMethod]
        public void InstanceOf_AClass_AsBefore()
        {
            var schema = Asn1Schema.Parse(@"M DEFINITIONS ::= BEGIN
                IMPORTS FAR FROM Missing;
                THING ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type }
                TYPED{T} ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type, &value T OPTIONAL }
                Plain ::= INSTANCE OF THING
                Builtin ::= INSTANCE OF TYPE-IDENTIFIER
                Given{KIND} ::= INSTANCE OF KIND
                Point ::= SEQUENCE { x INTEGER }
                Wrong ::= Given{Point}
                Use ::= Given{THING}
                OfInstance ::= INSTANCE OF TYPED{BOOLEAN}
                NotGiven ::= INSTANCE OF FAR
            END");

            foreach (string name in Arr.Of("Plain", "Builtin", "Use", "OfInstance"))
            {
                var type = schema.GetType(name).Resolve()!;
                Assert.AreEqual(Asn1TypeKind.Sequence, type.Kind, name);
                Assert.AreEqual(Asn1TypeKind.ObjectIdentifier, type.Components[0].Type.Resolve()!.Kind, name);
            }
            // A class of a module that is not given: reported, and kept as nodes.
            var messages = schema.Diagnostics.Select(d => d.Message).Where(m => m.StartsWith("INSTANCE OF")).ToList();
            CollectionAssert.AreEqual(Arr.Of("INSTANCE OF FAR is not supported: its values are kept as plain nodes."), messages);

            // A type given for the parameter: as for anything wrong in a parameterized type, the use is
            // reported and kept as a node.
            Assert.AreEqual(Asn1TypeKind.OpenType, schema.GetType("Wrong").Kind);
            Assert.IsTrue(schema.Diagnostics.Any(d => d.Message.StartsWith("Parameterized type Given{...} is not supported") && d.Message.Contains("is a type")));
        }

        [TestMethod]
        public void SelectionTypes()
        {
            var schema = Asn1Schema.Parse(
                @"M DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                    IMPORTS Far FROM Missing;
                    Pick ::= CHOICE { number INTEGER (0..9), flag BOOLEAN, inner CHOICE { text UTF8String, deep NULL } }
                    Number ::= number < Pick
                    Record ::= SEQUENCE { a flag < Pick, b text < inner < Pick OPTIONAL }
                    Holder{T} ::= SEQUENCE { value number < T }
                    Held ::= Holder{Pick}
                    Unknown ::= alt < Far
                END",
                @"E DEFINITIONS EXPLICIT TAGS ::= BEGIN
                    Tagged ::= CHOICE { one [5] INTEGER, two [6] BOOLEAN }
                    One ::= one < Tagged
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count(d => !d.Message.Contains("Missing")), string.Join("\n", schema.Diagnostics));
            Assert.AreEqual("number < Pick", schema.GetType("Number").ReferenceName);
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("Number").Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("Record").Components[0].Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.CharacterString, schema.GetType("Record").Components[1].Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("Held").Resolve()!.Components[0].Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.OpenType, schema.GetType("Unknown").Resolve()!.Kind); // of a module that is not given

            // The type of the alternative, with its tag and its constraint.
            CollectionAssert.AreEqual(schema.Encode("Pick", new Asn1Choice("number", 7)), schema.Encode("Number", 7));
            Assert.AreEqual(7, schema.Decode(schema.Encode("Number", 7), "Number", DecodeOptions.CheckConstraints).Int32);
            byte[] ten = schema.Encode("Number", 10);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(ten, "Number", DecodeOptions.CheckConstraints));
            CollectionAssert.AreEqual(Hex("A5 03 02 01 07"), schema.Encode("One", 7));

            var record = new Dictionary<string, object?> { ["a"] = true, ["b"] = "t" };
            var decoded = schema.Decode(schema.Encode("Record", record), "Record");
            Assert.IsTrue(decoded["a"]!.Boolean);
            Assert.AreEqual("t", decoded["b"]!.Text);
            Assert.AreEqual("<Number>7</Number>", schema.ToXml("Number", 7));
            Assert.AreEqual("7", schema.ToJson(schema.Decode(schema.Encode("Number", 7), "Number")));

            StringAssert.Contains(
                Fails("M DEFINITIONS ::= BEGIN Pick ::= CHOICE { a INTEGER } X ::= b < Pick END"), "b is not an alternative of Pick");
            StringAssert.Contains(
                Fails("M DEFINITIONS ::= BEGIN Rec ::= SEQUENCE { a INTEGER } X ::= a < Rec END"), "Rec is not a CHOICE");
        }

        [TestMethod]
        public void SkippedAssignments_AndWhatFollowsThem()
        {
            // What is kept without being read, or skipped, never hides what follows.
            var schema = Module(@"
                BROKEN{T} ::= CLASS { &id }
                After1 ::= BOOLEAN
                value{X} CLASS ::= x
                After3 ::= BOOLEAN
                Skipped{A, B} OTHER ::= 5 Next{T} ::= SEQUENCE { a T }
                Use ::= Next{INTEGER}");
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After1").Kind);
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After3").Kind);
            Assert.AreEqual(Asn1TypeKind.Sequence, schema.GetType("Use").Resolve()!.Kind);

            // A skipped assignment at the end of the text.
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN X ::= INTEGER Odd{A B} ::= INTEGER"), "has no END");
        }

        [TestMethod]
        public void ObjectSyntax_NestedOptionalGroups_AndWrongReferences()
        {
            var schema = Module(@"
                INNER ::= CLASS { &id INTEGER UNIQUE }
                OUTER ::= CLASS { &id INTEGER UNIQUE, &x INTEGER OPTIONAL, &y INTEGER OPTIONAL, &one INNER OPTIONAL, &Many INNER OPTIONAL }
                    WITH SYNTAX { ID &id [[X &x] Y &y] [ONE &one] [MANY &Many] }
                i INNER ::= { &id 1 }
                both OUTER ::= { ID 1 X 2 Y 3 }
                onlyY OUTER ::= { ID 2 Y 3 }
                none OUTER ::= { ID 3 }
                upper OUTER ::= { ID 4 ONE Inners }
                lower OUTER ::= { ID 5 MANY i }
                field OUTER ::= { ID 6 ONE i.&id }");

            Assert.AreEqual(2, schema.GetObject("both")["x"]!.Value!.Number);
            Assert.IsNull(schema.GetObject("onlyY")["x"]);
            Assert.AreEqual(3, schema.GetObject("onlyY")["y"]!.Value!.Number);
            Assert.AreEqual(1, schema.GetObject("none").Settings.Count);
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.IsTrue(messages.Any(m => m.Contains("upper") && m.Contains("Expected an object, found")));
            Assert.IsTrue(messages.Any(m => m.Contains("lower") && m.Contains("Expected an object set, found")));
            Assert.IsTrue(messages.Any(m => m.Contains("field") && m.Contains("A field of i")));
        }

        // ---------------------------------------------------------------
        // References and values.
        // ---------------------------------------------------------------

        [TestMethod]
        public void References_ToWhatIsNotThere()
        {
            var schema = Module(@"
                IMPORTS far, Far FROM Missing;
                Qualified ::= SEQUENCE { a Missing.Type OPTIONAL }
                AsType ::= SEQUENCE { a TYPE-IDENTIFIER OPTIONAL }
                Included ::= SEQUENCE { COMPONENTS OF Far, x INTEGER }
                Numbered ::= INTEGER { one(far), two(2) }
                Defaulted ::= SEQUENCE { id OBJECT IDENTIFIER DEFAULT { far 1 }, n INTEGER DEFAULT 1 }
                dotted INTEGER ::= Missing.v
                arc OBJECT IDENTIFIER ::= { 1 2 far }
                five INTEGER ::= 5
                named OBJECT IDENTIFIER ::= { 1 2 name(five) }
                bare OBJECT IDENTIFIER ::= { 1 2 five }");

            Assert.IsNull(schema.GetType("Qualified").Components[0].Type.Target);
            Assert.AreEqual(Asn1TypeKind.OpenType, schema.GetType("AsType").Components[0].Type.Resolve()!.Kind);
            Assert.AreEqual(1, schema.GetType("Included").Components.Count);
            Assert.AreEqual(0, schema.GetType("Numbered").NamedNumbers[0].Number);
            Assert.IsNull(schema.GetType("Defaulted").Components[0].DefaultValue!.ObjectIdentifier);
            Assert.IsNull(schema.GetValue("dotted").Value.Number);
            Assert.IsNull(schema.GetValue("arc").Value.ObjectIdentifier);
            Assert.AreEqual("1.2.5", schema.GetValue("named").Value.ObjectIdentifier);
            Assert.AreEqual("1.2.5", schema.GetValue("bare").Value.ObjectIdentifier);
            Assert.AreEqual("five INTEGER ::= 5", schema.GetValue("five").ToString());

            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.IsTrue(messages.Any(m => m.Contains("Missing.Type can't be resolved")));
            Assert.IsTrue(messages.Any(m => m.Contains("COMPONENTS OF a type that can't be resolved")));
            Assert.IsTrue(messages.Any(m => m.Contains("comes from a module that is not given: numbered 0")));

            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN t UTF8String ::= \"x\" bad OBJECT IDENTIFIER ::= { 1 2 name(t) } END"), "is not an INTEGER value");
            Assert.ThrowsException<ArgumentNullException>(() => schema.GetType(null!));
        }

        [TestMethod]
        public void Values_AsText()
        {
            var schema = Module(@"
                Pick ::= CHOICE { a INTEGER, b BOOLEAN }
                text UTF8String ::= ""hello""
                bits BIT STRING ::= '101'B
                octets OCTET STRING ::= 'AB'H
                picked Pick ::= a : 5
                braces OBJECT IDENTIFIER ::= { iso member-body(2) 3 }
                quoted UTF8String ::= ""say """"hi""""""");
            Assert.AreEqual("\"hello\"", schema.GetValue("text").Value.ToString());
            Assert.AreEqual("'101'B", schema.GetValue("bits").Value.ToString());
            Assert.AreEqual("'AB'H", schema.GetValue("octets").Value.ToString());
            Assert.AreEqual("a : 5", schema.GetValue("picked").Value.ToString());
            Assert.AreEqual("{ iso member-body(2) 3 }", schema.GetValue("braces").Value.ToString());
            Assert.AreEqual("say \"hi\"", schema.GetValue("quoted").Value.Text);

            // The token at fault, as the message shows it.
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN X ::= \"text\" END"), "\"text\"");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN X ::= '01'B END"), "'01'B");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN X ::= 'AB'H END"), "'AB'H");
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN X ::="), "end of text");
        }

        // ---------------------------------------------------------------
        // Decoding and encoding with a schema.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Codec = new(() => Module(@"
            Tagged ::= SEQUENCE { a [0] EXPLICIT INTEGER, b [1] IMPLICIT INTEGER OPTIONAL }
            Pick ::= CHOICE { a INTEGER, b BOOLEAN }
            Bag ::= SET { a INTEGER, b BOOLEAN OPTIONAL }
            OpenBag ::= SET { a INTEGER, ... }
            Any ::= SEQUENCE { code INTEGER, value ANY DEFINED BY code OPTIONAL }
            When ::= SEQUENCE { t UTCTime }
            List ::= SEQUENCE OF INTEGER
            Bits ::= BIT STRING { one(0), two(1) }
            Level ::= INTEGER { low(0), high(9) }
            Far ::= SEQUENCE { x Missing.Type }
            Loop ::= INTEGER (Loop2)
            Loop2 ::= INTEGER (Loop)
            Wrap ::= OCTET STRING (CONTAINING INTEGER)"));

        [TestMethod]
        public void Decode_WrongData_SaysWhere()
        {
            var schema = Codec.Value;
            StringAssert.Contains(
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("30 05 A1 03 02 01 05"), "Tagged")).Message, "expected");
            StringAssert.Contains(
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("30 08 A0 06 02 01 05 02 01 06"), "Tagged")).Message,
                "must hold exactly one value");
            StringAssert.Contains(
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("04 01 00"), "Pick")).Message, "is not an alternative");
            StringAssert.Contains(
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("31 06 02 01 05 04 01 00"), "Bag")).Message, "is not a component");

            // An extensible SET keeps what it doesn't know; a type of a module not given is kept as a node.
            Assert.AreEqual(1, schema.Decode(Hex("31 06 02 01 05 04 01 00"), "OpenBag").UnknownExtensions.Count);
            Assert.IsInstanceOfType<Node>(schema.Decode(Hex("30 03 02 01 05"), "Far")["x"]!.Value);

            // ANY DEFINED BY a number.
            var table = new Dictionary<string, Asn1Type> { ["7"] = schema.GetType("Level") };
            Assert.AreEqual("high", schema.Decode(Hex("30 06 02 01 07 02 01 09"), "Any", DecodeOptions.None, table)["value"]!.DefinedValue!.NamedValue);

            // Types that contain each other: not decided, not rejected.
            Assert.AreEqual(5, schema.Decode(Hex("02 01 05"), "Loop", DecodeOptions.CheckConstraints).Int32);

            // The contents of an OCTET STRING are asked to be CER too.
            Assert.AreEqual(5, schema.Decode(Hex("04 03 02 01 05"), "Wrap", DecodeOptions.RequireCer).DefinedValue!.Int32);

            Assert.ThrowsException<ArgumentNullException>(() => schema.Decode(Hex("02 01 05"), (Asn1Type)null!));
            Assert.ThrowsException<ArgumentNullException>(() => schema.Decode((Node)null!, schema.GetType("Level"), DecodeOptions.None));
            Assert.ThrowsException<ArgumentNullException>(() => schema.ToNode(null!, 5));
            Assert.ThrowsException<ArgumentNullException>(() => schema.Decode(Hex("02 01 05"), "Level").Get(null!));
        }

        [TestMethod]
        public void Encode_ValuesOfEveryNumberType_AndWrongValues()
        {
            var schema = Codec.Value;
            foreach (object five in new object[] { (short)5, (byte)5, 5u, 5ul, 5L, new BigInteger(5) })
            {
                CollectionAssert.AreEqual(Hex("02 01 05"), schema.Encode("Level", five), five.GetType().Name);
            }
            CollectionAssert.AreEqual(Hex("02 01 09"), schema.Encode("Level", "high"));

            // A CHOICE given as a pair.
            CollectionAssert.AreEqual(Hex("02 01 05"), schema.Encode("Pick", new KeyValuePair<string, object?>("a", 5)));

            foreach (var wrong in new (string Type, object? Value, string Expected)[]
            {
                ("When", new Dictionary<string, object?> { ["t"] = 5 }, "DateTimeOffset"),
                ("List", 5, "an enumerable of values"),
                ("List", "text", "an enumerable of values"),
                ("Pick", 5, "Asn1Choice"),
                ("Bag", 5, "a dictionary of field names and values"),
                ("Level", 1.5, "an integer or a named number"),
                ("Bits", 5, "BitString, byte[] or names of bits"),
                ("Pick", new Asn1Choice("c", 1), "is not an alternative"),
                ("Bag", new Dictionary<string, object?> { ["a"] = 1, ["z"] = 2 }, "is not a component"),
                ("Bag", new Dictionary<string, object?> { ["b"] = true }, "is missing"),
            })
            {
                var ex = Assert.ThrowsException<ArgumentException>(() => schema.Encode(wrong.Type, wrong.Value), wrong.Expected);
                StringAssert.Contains(ex.Message, wrong.Expected);
            }
        }

        [TestMethod]
        public void Element_AsText()
        {
            var schema = Codec.Value;
            Assert.AreEqual("NULL", Module("N ::= NULL").Decode(Hex("05 00"), "N").ToString().Trim());
            Assert.AreEqual("NULL", Asn1Null.Value.ToString());
            Assert.IsTrue(Asn1Null.Value.Equals(default(Asn1Null)));
            Asn1Null one = Asn1Null.Value, other = default;
            Assert.IsTrue(one == other);
            Assert.IsFalse(one != other);
            Assert.IsFalse(Asn1Null.Value.Equals(5));
            Assert.AreEqual(0, Asn1Null.Value.GetHashCode());
            StringAssert.Contains(schema.Decode(Hex("31 03 02 01 05"), "Bag").ToString(), "a 5");
            StringAssert.Contains(Module("R ::= REAL").Decode(Hex("09 03 80 00 03"), "R").ToString(), "bytes");
        }

        // ---------------------------------------------------------------
        // JSON and XML.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Json_Escapes_AndWrongText()
        {
            var schema = Module("T ::= UTF8String B ::= BOOLEAN E ::= ENUMERATED { a(0) } W ::= OCTET STRING (CONTAINING INTEGER) S ::= SEQUENCE { t T }");
            string text = "a\\b\rc\td\"e\bf\fg";
            var decoded = schema.Decode(schema.Encode("T", text), "T");
            string json = schema.ToJson(decoded);
            Assert.AreEqual("\"a\\\\b\\rc\\td\\\"e\\u0008f\\u000Cg\"", json);
            Assert.AreEqual(text, schema.FromJson(json, "T").Text);

            foreach (var wrong in new (string Json, string Type, string Expected)[]
            {
                ("\"abc", "T", "string not closed"),
                ("\"a\\", "T", "string not closed"),
                ("\"a\nb\"", "T", "control character"),
                ("\"x\"", "B", "true or false"),
                ("null", "B", "true or false expected, found null"),
                ("true", "E", "the name of an item expected, found a boolean"),
                ("tru", "B", ""),
                ("\"x\"", "W", ""),
                ("{\"t\":5}", "S", "a string"),
            })
            {
                var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson(wrong.Json, wrong.Type), wrong.Json);
                StringAssert.Contains(ex.Message, wrong.Expected);
            }
            StringAssert.Contains(
                Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("true", "W")).Message, "an integer expected");
        }

        [TestMethod]
        public void Xml_WrongText()
        {
            var schema = Module("N ::= NULL L ::= SEQUENCE OF BOOLEAN S ::= SEQUENCE { a INTEGER } E ::= SEQUENCE OF ENUMERATED { x(0) } I ::= INTEGER { one(1) }");
            foreach (var wrong in new (string Xml, string Type, string Expected)[]
            {
                ("<N>text</N>", "N", "an empty element expected"),
                ("<L><maybe/></L>", "L", "<true/> or <false/> expected"),
            })
            {
                var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml(wrong.Xml, wrong.Type), wrong.Xml);
                StringAssert.Contains(ex.Message, wrong.Expected);
            }
            Assert.AreEqual("<I>5</I>", schema.ToXml(schema.Decode(Hex("02 01 05"), "I"))); // not a named number: the number
            Assert.AreEqual("<I><one/></I>", schema.ToXml(schema.Decode(Hex("02 01 01"), "I")));
            Assert.AreEqual("<I><one/></I>", schema.ToXml("I", "one"));
            Assert.AreEqual("one", schema.FromXml("<I><one/></I>", "I").NamedValue);
            Assert.AreEqual("one", schema.FromXml("<I>1</I>", "I").NamedValue);
        }

        [TestMethod]
        public void Xml_ItemsWithoutAName_TakeTheNameOfTheirType()
        {
            var schema = Module(@"
                Reals ::= SEQUENCE OF REAL
                Rels ::= SEQUENCE OF RELATIVE-OID
                Sets ::= SEQUENCE OF SET { x INTEGER }
                Picks ::= SEQUENCE OF CHOICE { y INTEGER }
                Texts ::= SEQUENCE OF UTF8String
                Wides ::= SEQUENCE OF BMPString
                Times ::= SEQUENCE OF UTCTime
                Anys ::= SEQUENCE OF ANY
                Lists ::= SEQUENCE OF SEQUENCE OF INTEGER");
            foreach (var one in new (string Type, object Item, string Name)[]
            {
                ("Reals", 1.5, "<REAL>"),
                ("Rels", "1.2", "<RELATIVE_OID>"),
                ("Sets", new Dictionary<string, object?> { ["x"] = 1 }, "<SET>"),
                ("Picks", new Asn1Choice("y", 1), "<y>"), // a CHOICE: the name of the alternative
                ("Texts", "t", "<UTF8String>"),
                ("Wides", "w", "<BMPString>"),
                ("Times", new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), "<UTCTime>"),
                ("Anys", Node.Integer(5), "<ANY>"),
                ("Lists", new object[] { 1 }, "<SEQUENCE_OF>"),
            })
            {
                string xml = schema.ToXml(one.Type, new object[] { one.Item });
                StringAssert.Contains(xml, one.Name, one.Type);
                CollectionAssert.AreEqual(
                    schema.Encode(one.Type, new object[] { one.Item }), schema.Encode(schema.FromXml(xml, one.Type)), one.Type);
            }
            StringAssert.Contains(new Asn1ParseException().Message, nameof(Asn1ParseException));
        }

        // ---------------------------------------------------------------
        // Nodes.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Nodes_WrongArguments()
        {
            Assert.ThrowsException<ArgumentNullException>(() => Node.Create(Tag.Integer, (byte[])null!));
            Assert.ThrowsException<ArgumentNullException>(() => Node.Create(Tag.Sequence, (IEnumerable<Node>)null!));
            Assert.ThrowsException<ArgumentException>(() => Node.Create(Tag.Sequence, new Node[] { null! }));
            Assert.ThrowsException<ArgumentNullException>(() => Node.OctetString(null!));
            Assert.ThrowsException<ArgumentNullException>(() => Node.BitString((BitString)null!));
            Assert.ThrowsException<ArgumentNullException>(() => Node.ObjectIdentifier(null!));
            Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier("1.2." + new string('9', 200)));
            Assert.ThrowsException<ArgumentNullException>(() => Encoder.Encode((Node)null!));
            Assert.ThrowsException<ArgumentNullException>(() => Encoder.Encode((IEnumerable<Node>)null!));
            Assert.ThrowsException<ArgumentException>(() => Encoder.Encode(new Node[] { null! }));

            Assert.ThrowsException<ArgumentNullException>(() => new BitString(null!, 0));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new BitString([0xFF], 8));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new BitString([0xFF], 0)[8]);

            // T61String: one octet for each character, up to U+00FF.
            Assert.AreEqual("café", Node.String(UniversalTypes.T61String, "café").ReadString(UniversalTypes.T61String));
            Assert.ThrowsException<ArgumentException>(() => Node.String(UniversalTypes.T61String, "Ā"));
        }

        // ---------------------------------------------------------------
        // What never ends, and what is not closed.
        // ---------------------------------------------------------------

        private static string Chain(int count, string type, string value, string last) =>
            string.Concat(Enumerable.Range(0, count).Select(i => $"v{i} {type} ::= {string.Format(value, i + 1)}\n")) + $"v{count} {type} ::= {last}";

        [TestMethod]
        [DataRow(150)]
        [DataRow(20000)]
        public void Values_ReferringToValues_TooDeep_Throw(int count)
        {
            // Refused, as types nested too much are: following them could overflow the stack.
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN " + Chain(count, "INTEGER", "v{0}", "5") + " END"), "more than 100 levels: v100 never ends");
            StringAssert.Contains(
                Fails("M DEFINITIONS ::= BEGIN " + Chain(count, "OBJECT IDENTIFIER", "{{ v{0} 1 }}", "{ 1 2 }") + " END"), "more than 100 levels: v100 never ends");
        }

        [TestMethod]
        public void Values_ReferringToValues_AsFarAsAllowed()
        {
            var schema = Module(Chain(99, "INTEGER", "v{0}", "5") + "\n" + Chain(99, "OBJECT IDENTIFIER", "{{ v{0} 1 }}", "{ 1 2 }").Replace("v", "id"));
            Assert.AreEqual(5, schema.GetValue("v0").Value.Number);
            Assert.AreEqual("1.2" + string.Concat(Enumerable.Repeat(".1", 99)), schema.GetValue("id0").Value.ObjectIdentifier);
        }

        [TestMethod]
        public void ParameterizedValue_ReferringToItself_WithOtherArguments_Throws()
        {
            // Every use has another argument, so it is never the value that is being read already.
            StringAssert.Contains(
                Fails("M DEFINITIONS ::= BEGIN v{INTEGER:n, T} INTEGER ::= v{n, SEQUENCE OF T} x INTEGER ::= v{1, INTEGER} END"),
                "more than 100 levels: v never ends");
            StringAssert.Contains(
                Fails("M DEFINITIONS ::= BEGIN v{T} OBJECT IDENTIFIER ::= { v{SEQUENCE OF T} 1 } x OBJECT IDENTIFIER ::= v{INTEGER} END"),
                "more than 100 levels: v never ends");
        }

        [TestMethod]
        public void ParameterizedObject_ReferringToItself_WithOtherArguments_Throws()
        {
            StringAssert.Contains(
                Fails(@"M DEFINITIONS ::= BEGIN
                    CLS ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Sub CLS OPTIONAL }
                    o{T} CLS ::= { &id { 1 2 }, &Sub { o{SEQUENCE OF T} } }
                    Set CLS ::= { o{INTEGER} }
                END"),
                "Parameterized objects expanded more than 10000 times: o{...} never ends");
        }

        [TestMethod]
        public void UntaggedChoices_NestedTooMuch_Throw()
        {
            static string Choices(int count) =>
                string.Concat(Enumerable.Range(0, count).Select(i => $"C{i} ::= CHOICE {{ a C{i + 1}, b [{i}] NULL }}\n")) + $"C{count} ::= CHOICE {{ z BOOLEAN }}";

            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN " + Choices(105) + " END"), "Untagged CHOICEs nested more than 100 levels");

            // As far as allowed: the innermost alternative is found.
            var schema = Module(Choices(90));
            var decoded = schema.Decode(Hex("01 01 FF"), "C0");
            for (int i = 0; i < 90; i++)
            {
                Assert.AreEqual("a", decoded.Chosen!.Name);
                decoded = decoded.Chosen;
            }
            Assert.AreEqual("z", decoded.Chosen!.Name);
        }

        [TestMethod]
        [DataRow("THING ::= CLASS { &id OBJECT IDENTIFIER UNIQUE } Set THING ::= { ", "\"{\" not closed")]
        [DataRow("X ::= INTEGER Odd{A, ", "is not closed")]
        [DataRow("OneOf ::= BOOLEAN OneOf{INTEGER:n} INTEGER ::= { n } END", "OneOf is defined twice")]
        [DataRow("OneOf{INTEGER:n} INTEGER ::= { n } OneOf{INTEGER:m} INTEGER ::= { m } END", "OneOf is defined twice")]
        [DataRow("X ::= INTEGER (5 END", "Constraint not closed")]
        public void NotClosed_OrDefinedTwice_Throws(string body, string expected)
        {
            StringAssert.Contains(Fails("M DEFINITIONS ::= BEGIN " + body), expected);
        }

        [TestMethod]
        [DataRow("Odd{A, B} OTHER ::= 5")]
        [DataRow("Odd{INTEGER:} ::= INTEGER")]
        [DataRow("Odd{INTEGER:a b} ::= INTEGER")]
        [DataRow("Odd{:a} ::= INTEGER")]
        public void ParameterizedAssignment_NotUnderstood_IsSkippedAndReported(string assignment)
        {
            var schema = Module("Before ::= BOOLEAN " + assignment);
            CollectionAssert.Contains(
                schema.Diagnostics.Select(d => d.Message).ToList(), "Parameterized assignment Odd is not supported: skipped.");
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("Before").Kind);
        }

        // ---------------------------------------------------------------
        // Constraints.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("BOOLEAN (SIZE (1))", "01 01 FF")]
        [DataRow("BOOLEAN (5)", "01 01 FF")]
        [DataRow("BOOLEAN (1..5)", "01 01 FF")]
        [DataRow("INTEGER (FROM (\"a\"))", "02 01 05")]
        [DataRow("INTEGER (WITH COMPONENT (5))", "02 01 05")]
        [DataRow("INTEGER (WITH COMPONENTS { a (5) })", "02 01 05")]
        [DataRow("IA5String (\"ab\"..\"z\")", "16 01 61")]
        public void Constraint_ThatIsNotOfTheType_IsNotChecked(string type, string data)
        {
            // Nothing can be said of the value, so it is not refused.
            var schema = Module("X ::= " + type);
            Assert.IsNotNull(schema.Decode(Hex(data), "X", DecodeOptions.CheckConstraints));
        }

        [TestMethod]
        [DataRow("INTEGER (-5..-1)", "02 01 FD", "02 01 00")]
        [DataRow("INTEGER (- 5)", "02 01 FB", "02 01 05")]
        [DataRow("OCTET STRING (CONTAINING M.Inner)", "04 03 02 01 05", "04 03 01 01 FF")]
        [DataRow("TIME (\"2026\")", "0E 04 32 30 32 36", "0E 04 32 30 32 37")]
        [DataRow("SEQUENCE { t TIME } (WITH COMPONENTS { t (\"2026\") })", "30 06 0E 04 32 30 32 36", "30 06 0E 04 32 30 32 37")]
        public void Constraint_SeldomWritten_IsChecked(string type, string good, string bad)
        {
            var schema = Module("Inner ::= INTEGER X ::= " + type);
            Assert.IsNotNull(schema.Decode(Hex(good), "X", DecodeOptions.CheckConstraints));
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex(bad), "X", DecodeOptions.CheckConstraints));
        }

        // ---------------------------------------------------------------
        // JSON, XML and nodes: the last corners.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Json_BackspaceAndFormFeed_AsEscapes()
        {
            Assert.AreEqual("a\bb\fc", Module("T ::= UTF8String").FromJson("\"a\\bb\\fc\"", "T").Text);
        }

        [TestMethod]
        public void Xml_ItemOfALaterVersion_AndTextAmongElements()
        {
            var schema = Module("E ::= SEQUENCE OF ENUMERATED { x(0), ... } S ::= SEQUENCE { a INTEGER }");

            // An item of a later version has no name: its number.
            Assert.AreEqual("<E><x/>7</E>", schema.ToXml(schema.Decode(Hex("30 06 0A 01 00 0A 01 07"), "E")));

            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<S><a>text<x/></a></S>", "S"));
            StringAssert.Contains(ex.Message, "an element or text expected, found both");
        }

        [TestMethod]
        public void Nodes_OnlyTagAndLength_OfIndefiniteLength_AreWrittenAsTheyWere()
        {
            var node = Decoder.Decode(Hex("24 80"), DecodeOptions.NoData)[0];
            CollectionAssert.AreEqual(Hex("24 80"), Encoder.Encode(node, EncodingRules.Ber));
        }

        [TestMethod]
        public void Nodes_Internals_WrongValues()
        {
            var node = Node.Integer(5);
            node.TagNumber = -1;
            StringAssert.Contains(Assert.ThrowsException<InvalidOperationException>(() => Encoder.Encode(node)).Message, "negative tag number");

            Assert.ThrowsException<ArgumentOutOfRangeException>(() => TlvWriter.Length(-1));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => TlvReader.Read(Hex("05 00"), 0, 2, 0, DecodeOptions.None, maxDepth: 0));

            // Definite lengths: what is not one.
            Assert.AreEqual(-1, TlvWriter.DefiniteLengthValue(null));
            Assert.AreEqual(-1, TlvWriter.DefiniteLengthValue([]));
            Assert.AreEqual(-1, TlvWriter.DefiniteLengthValue([0x05, 0x00]));
            Assert.AreEqual(-1, TlvWriter.DefiniteLengthValue([0x80]));
            Assert.AreEqual(-1, TlvWriter.DefiniteLengthValue([0xFF]));
            Assert.AreEqual(-1, TlvWriter.DefiniteLengthValue([0x82, 0x01]));
            Assert.AreEqual(-1, TlvWriter.DefiniteLengthValue([0x85, 0x01, 0x00, 0x00, 0x00, 0x00]));
            Assert.AreEqual(5, TlvWriter.DefiniteLengthValue([0x05]));
            Assert.AreEqual(256, TlvWriter.DefiniteLengthValue([0x82, 0x01, 0x00]));

            // Identifier octets: what is not the tag.
            Assert.IsFalse(TlvWriter.IdentifierMatches(null, Classes.Universal, 2, false));
            Assert.IsFalse(TlvWriter.IdentifierMatches([], Classes.Universal, 2, false));
            Assert.IsFalse(TlvWriter.IdentifierMatches([0x02], Classes.ContextSpecific, 2, false));
            Assert.IsFalse(TlvWriter.IdentifierMatches([0x02], Classes.Universal, 2, true));
            Assert.IsFalse(TlvWriter.IdentifierMatches([0x02], Classes.Universal, 3, false));
            Assert.IsTrue(TlvWriter.IdentifierMatches([0x02], Classes.Universal, 2, false));

            // X.690 11.6: the shorter encoding counts as padded with zeros at the end.
            Assert.AreEqual(0, Encoder.CompareEncodings([1, 2], [1, 2, 0, 0]));
            Assert.AreEqual(-1, Encoder.CompareEncodings([1, 2], [1, 2, 0, 3]));
            Assert.AreEqual(1, Encoder.CompareEncodings([1, 2, 0, 3], [1, 2]));
            Assert.IsTrue(Encoder.CompareEncodings([1, 2], [1, 3]) < 0);
        }
    }
}
