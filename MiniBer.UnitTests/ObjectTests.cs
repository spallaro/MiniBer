using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Information objects and object sets (X.681 11 and 12): read with the syntax of their class and
    /// kept in the schema. Table constraints and parameterized types do not use them yet.
    /// </summary>
    [TestClass]
    public sealed class ObjectTests
    {
        // In the style of RFC 5912, written by hand.
        private const string Extensions = @"
            M DEFINITIONS IMPLICIT TAGS ::= BEGIN
                EXTENSION ::= CLASS {
                    &id        OBJECT IDENTIFIER UNIQUE,
                    &ExtnType,
                    &Critical  BOOLEAN DEFAULT {TRUE | FALSE}
                } WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id [CRITICALITY &Critical] }

                ext-KeyUsage EXTENSION ::= { SYNTAX KeyUsage IDENTIFIED BY id-ce-keyUsage CRITICALITY {TRUE} }
                ext-BasicConstraints EXTENSION ::= { SYNTAX BasicConstraints IDENTIFIED BY id-ce-basicConstraints }
                CertExtensions EXTENSION ::= { ext-KeyUsage | ext-BasicConstraints, ... }

                KeyUsage ::= BIT STRING { digitalSignature(0), keyCertSign(5) }
                BasicConstraints ::= SEQUENCE { cA BOOLEAN DEFAULT FALSE, pathLen INTEGER (0..MAX) OPTIONAL }
                id-ce OBJECT IDENTIFIER ::= { 2 5 29 }
                id-ce-keyUsage OBJECT IDENTIFIER ::= { id-ce 15 }
                id-ce-basicConstraints OBJECT IDENTIFIER ::= { id-ce 19 }
            END";

        [TestMethod]
        public void Object_WrittenWithTheSyntaxOfItsClass()
        {
            var schema = Asn1Schema.Parse(Extensions);
            Assert.AreEqual(0, schema.Diagnostics.Count);

            var keyUsage = schema.GetObject("ext-KeyUsage");
            Assert.AreEqual("ext-KeyUsage", keyUsage.Name);
            Assert.AreSame(schema.GetClass("EXTENSION"), keyUsage.Class);
            Assert.AreEqual("M", keyUsage.Module.Name);
            Assert.AreEqual(9, keyUsage.Line);
            Assert.AreSame(keyUsage, schema.GetObject("M.ext-KeyUsage"));
            Assert.AreSame(keyUsage, schema.Modules[0].Objects["ext-KeyUsage"]);
            Assert.IsFalse(schema.TryGetValue("ext-KeyUsage", out _)); // an object is not a value

            CollectionAssert.AreEqual(Arr.Of("ExtnType", "id", "Critical"), keyUsage.Settings.Select(s => s.Name).ToArray());
            var type = keyUsage["ExtnType"]!;
            Assert.AreSame(type, keyUsage["&ExtnType"]);
            Assert.AreSame(keyUsage.Class.GetField("ExtnType"), type.Field);
            Assert.AreSame(schema.GetType("KeyUsage"), type.Type!.Target);
            Assert.AreEqual(9, type.Line);
            Assert.AreEqual("2.5.29.15", keyUsage["id"]!.Value!.ObjectIdentifier);
            Assert.AreEqual(Asn1ValueKind.Braces, keyUsage["Critical"]!.Value!.Kind); // a value set: as written
            Assert.AreEqual("TRUE", keyUsage["Critical"]!.Value!.Elements[0].Text);
            Assert.IsNull(keyUsage["missing"]);
            Assert.ThrowsException<ArgumentNullException>(() => keyUsage[null!]);
            Assert.AreEqual("&id 2.5.29.15", keyUsage["id"]!.ToString());
            Assert.AreEqual("&ExtnType KeyUsage", type.ToString());

            var basic = schema.GetObject("ext-BasicConstraints");
            Assert.IsNull(basic["Critical"]); // left out: the DEFAULT of the class is not copied
            Assert.AreEqual(Asn1TypeKind.Sequence, basic["ExtnType"]!.Type!.Resolve()!.Kind);
            Assert.AreEqual("{ &ExtnType BasicConstraints, &id 2.5.29.19 }", basic.ToString());

            Assert.IsTrue(schema.TryGetObject("ext-BasicConstraints", out var found));
            Assert.AreSame(basic, found);
            Assert.IsFalse(schema.TryGetObject("ext-Missing", out _));
            Assert.ThrowsException<KeyNotFoundException>(() => schema.GetObject("ext-Missing"));
        }

        [TestMethod]
        public void ObjectSet_ObjectsAndFind()
        {
            var schema = Asn1Schema.Parse(Extensions);

            var set = schema.GetObjectSet("CertExtensions");
            Assert.AreEqual("CertExtensions", set.Name);
            Assert.AreSame(schema.GetClass("EXTENSION"), set.Class);
            Assert.AreEqual("M", set.Module.Name);
            Assert.AreEqual(11, set.Line);
            Assert.IsTrue(set.IsExtensible);
            Assert.AreEqual(2, set.Objects.Count);
            Assert.AreSame(schema.GetObject("ext-KeyUsage"), set.Objects[0]);
            Assert.AreSame(schema.GetObject("ext-BasicConstraints"), set.Objects[1]);
            Assert.AreEqual("{ ext-KeyUsage | ext-BasicConstraints, ... }", set.ToString());

            Assert.AreSame(set.Objects[1], set.Find("id", "2.5.29.19"));
            Assert.AreSame(set.Objects[0], set.Find("&id", "2.5.29.15"));
            Assert.IsNull(set.Find("id", "2.5.29.99"));
            Assert.IsNull(set.Find("ExtnType", "2.5.29.19"));
            Assert.ThrowsException<ArgumentNullException>(() => set.Find("id", null!));

            Assert.AreSame(set, schema.Modules[0].ObjectSets["CertExtensions"]);
            Assert.IsTrue(schema.TryGetObjectSet("M.CertExtensions", out var found));
            Assert.AreSame(set, found);
            Assert.IsFalse(schema.TryGetObjectSet("Missing", out _));
            Assert.ThrowsException<KeyNotFoundException>(() => schema.GetObjectSet("Missing"));
            Assert.IsFalse(schema.TryGetType("CertExtensions", out _)); // a set is not a type
        }

        [TestMethod]
        public void Object_WrittenAsListOfFields()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                    OPTION ::= CLASS { &code INTEGER UNIQUE, &Type OPTIONAL, &level Level DEFAULT low, &value &Type OPTIONAL }
                    ALL-OPTIONAL ::= CLASS { &Type OPTIONAL }
                    Level ::= ENUMERATED { low(0), high(1) }
                    five INTEGER ::= 5

                    opt-a OPTION ::= { &code five, &Type SEQUENCE { a INTEGER, b BOOLEAN }, &level high }
                    opt-b OPTION ::= { &Type INTEGER { one(1), two(2) }, &value two, &code 6 }
                    opt-c OPTION ::= { &code -1 }
                    empty ALL-OPTIONAL ::= { }
                    Options OPTION ::= { opt-a | opt-b | opt-c }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count);
            var a = schema.GetObject("opt-a");
            Assert.AreEqual(5, a["code"]!.Value!.Number);
            Assert.AreEqual(1, a["level"]!.Value!.Number); // a named number of the type of the field
            var sequence = a["Type"]!.Type!;
            Assert.AreEqual(2, sequence.Components.Count);
            Assert.AreEqual(new Tag(Classes.ContextSpecific, 1), sequence.Components[1].Type.Tag); // tagged like any other type of the module

            var b = schema.GetObject("opt-b");
            Assert.AreEqual(6, b["code"]!.Value!.Number);
            Assert.AreEqual(2, b["value"]!.Value!.Number); // a value of the type the object gives for &Type
            Assert.AreEqual(-1, schema.GetObject("opt-c")["code"]!.Value!.Number);

            var empty = schema.GetObject("empty");
            Assert.AreEqual(0, empty.Settings.Count);
            Assert.AreEqual("{ }", empty.ToString());
            Assert.AreEqual("{ opt-a | opt-b | opt-c }", schema.GetObjectSet("Options").ToString());
        }

        private const string Algorithms = @"
            M DEFINITIONS ::= BEGIN
                DIGEST-ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL }
                    WITH SYNTAX { IDENTIFIER &id [PARAMS TYPE &Params] }
                SIGNATURE-ALGORITHM ::= CLASS {
                    &id       OBJECT IDENTIFIER UNIQUE,
                    &Value    OPTIONAL,
                    &HashSet  DIGEST-ALGORITHM OPTIONAL,
                    &hash     DIGEST-ALGORITHM OPTIONAL,
                    &version  INTEGER DEFAULT 1,
                    &param    &Value OPTIONAL
                } WITH SYNTAX { IDENTIFIER &id [VALUE &Value] [HASHES &HashSet] [HASH &hash] [VERSION &version] [PARAM &param] }

                mda-sha1 DIGEST-ALGORITHM ::= { IDENTIFIER id-sha1 PARAMS TYPE NULL }
                mda-sha256 DIGEST-ALGORITHM ::= { IDENTIFIER { 2 16 840 1 101 3 4 2 1 } }
                Hashes DIGEST-ALGORITHM ::= { mda-sha1 | mda-sha256 }

                sa-a SIGNATURE-ALGORITHM ::= {
                    IDENTIFIER { 1 2 3 } VALUE BIT STRING
                    HASHES { mda-sha1 | { IDENTIFIER { 1 2 9 } } } HASH mda-sha256 VERSION two }
                sa-b SIGNATURE-ALGORITHM ::= {
                    IDENTIFIER { 1 2 4 } VALUE INTEGER
                    HASHES Hashes HASH { IDENTIFIER { 1 2 10 } PARAMS TYPE SEQUENCE { a Wrapped } } PARAM 7 }

                Wrapped ::= OCTET STRING
                id-sha1 OBJECT IDENTIFIER ::= { 1 3 14 3 2 26 }
                two INTEGER ::= 2
            END";

        [TestMethod]
        public void Object_WithObjectsAndObjectSetsInItsFields()
        {
            var schema = Asn1Schema.Parse(Algorithms);
            Assert.AreEqual(0, schema.Diagnostics.Count);

            var sha1 = schema.GetObject("mda-sha1");
            Assert.AreEqual("1.3.14.3.2.26", sha1["id"]!.Value!.ObjectIdentifier);
            Assert.AreEqual(Asn1TypeKind.Null, sha1["Params"]!.Type!.Kind);
            var sha256 = schema.GetObject("mda-sha256");
            Assert.IsNull(sha256["Params"]);

            var a = schema.GetObject("sa-a");
            Assert.AreEqual(Asn1TypeKind.BitString, a["Value"]!.Type!.Kind);
            Assert.AreEqual(2, a["version"]!.Value!.Number);
            Assert.AreSame(sha256, a["hash"]!.Object);
            var hashes = a["HashSet"]!.ObjectSet!;
            Assert.IsNull(hashes.Name); // written in place
            Assert.AreSame(schema.GetClass("DIGEST-ALGORITHM"), hashes.Class);
            Assert.AreEqual(2, hashes.Objects.Count);
            Assert.AreSame(sha1, hashes.Objects[0]);
            Assert.IsNull(hashes.Objects[1].Name);
            Assert.AreEqual("1.2.9", hashes.Objects[1]["id"]!.Value!.ObjectIdentifier);
            Assert.AreSame(hashes.Objects[1], hashes.Find("id", "1.2.9"));
            Assert.AreEqual("{ mda-sha1 | { &id 1.2.9 } }", hashes.ToString());
            Assert.AreEqual("&hash mda-sha256", a["hash"]!.ToString());
            Assert.AreEqual("&HashSet { mda-sha1 | { &id 1.2.9 } }", a["HashSet"]!.ToString());

            var b = schema.GetObject("sa-b");
            Assert.AreSame(schema.GetObjectSet("Hashes"), b["HashSet"]!.ObjectSet);
            Assert.AreEqual("&HashSet Hashes", b["HashSet"]!.ToString());
            var inPlace = b["hash"]!.Object!;
            Assert.IsNull(inPlace.Name);
            Assert.AreEqual("1.2.10", inPlace["id"]!.Value!.ObjectIdentifier);
            // The types of objects written in place are resolved like the others.
            Assert.AreEqual(Asn1TypeKind.OctetString, inPlace["Params"]!.Type!.Components[0].Type.Resolve()!.Kind);
            Assert.AreEqual(7, b["param"]!.Value!.Number);
            Assert.IsNull(b["version"]);
            StringAssert.StartsWith(b["hash"]!.ToString(), "&hash { &id 1.2.10, &Params SEQUENCE");
        }

        [TestMethod]
        public void ObjectSet_OfOtherSets_AcrossModules()
        {
            var schema = Asn1Schema.Parse(
                @"C DEFINITIONS ::= BEGIN
                    ATTRIBUTE ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type } WITH SYNTAX { TYPE &Type IDENTIFIED BY &id }
                    at-name ATTRIBUTE ::= { TYPE UTF8String IDENTIFIED BY { 2 5 4 41 } }
                    at-serial ATTRIBUTE ::= { TYPE PrintableString IDENTIFIED BY { 2 5 4 5 } }
                    Naming ATTRIBUTE ::= { at-name | at-serial }
                END",
                @"M DEFINITIONS ::= BEGIN
                    IMPORTS ATTRIBUTE, at-name, Naming FROM C;
                    at-mail ATTRIBUTE ::= { TYPE IA5String IDENTIFIED BY { 1 2 840 113549 1 9 1 } }
                    Mine ATTRIBUTE ::= { at-mail UNION at-name }
                    All C.ATTRIBUTE ::= { Naming | Mine | C.at-serial | C.Naming, ... }
                    Open ATTRIBUTE ::= { ... }
                    None ATTRIBUTE ::= { }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count);
            var all = schema.GetObjectSet("All");
            // Each object once, in the order written.
            CollectionAssert.AreEqual(Arr.Of("at-name", "at-serial", "at-mail"), all.Objects.Select(o => o.Name).ToArray());
            Assert.AreSame(schema.GetObject("C.at-name"), all.Objects[0]);
            Assert.IsTrue(all.IsExtensible);
            Assert.AreEqual(UniversalTypes.IA5String, all.Find("id", "1.2.840.113549.1.9.1")!["Type"]!.Type!.Resolve()!.UniversalType);

            Assert.IsFalse(schema.GetObjectSet("Mine").IsExtensible);
            Assert.AreEqual(2, schema.GetObjectSet("Mine").Objects.Count);
            Assert.AreEqual(0, schema.GetObjectSet("Open").Objects.Count);
            Assert.AreEqual("{ ... }", schema.GetObjectSet("Open").ToString());
            Assert.AreEqual("{  }", schema.GetObjectSet("None").ToString());
            Assert.AreEqual(2, schema.GetModule("M")!.Objects.Count + schema.GetModule("C")!.ObjectSets.Count);
        }

        [TestMethod]
        [DataRow("{ SYNTAX INTEGER }", "Expected IDENTIFIED")]
        [DataRow("{ IDENTIFIED BY { 1 2 } }", "Expected SYNTAX")]
        [DataRow("{ SYNTAX INTEGER IDENTIFIED BY { 1 2 } CRITICALITY TRUE }", "value set in braces")]
        [DataRow("{ SYNTAX INTEGER IDENTIFIED BY { 1 2 } EXTRA }", "Expected \"}\"")]
        [DataRow("{ &id { 1 2 } }", "&ExtnType of class EXTENSION is not given")]
        [DataRow("{ &id { 1 2 }, &ExtnType INTEGER, &id { 1 3 } }", "given twice")]
        [DataRow("{ &id { 1 2 }, &other INTEGER }", "no field &other")]
        public void Object_NotUnderstood_SkippedWithDiagnostic(string body, string reason)
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    EXTENSION ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &ExtnType, &Critical BOOLEAN DEFAULT {TRUE | FALSE} }
                        WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id [CRITICALITY &Critical] }
                    ext-bad EXTENSION ::= " + body + @"
                    ext-good EXTENSION ::= { SYNTAX BOOLEAN IDENTIFIED BY { 1 2 3 } }
                    Exts EXTENSION ::= { ext-bad | ext-good }
                    After ::= BOOLEAN
                END");

            Assert.IsFalse(schema.TryGetObject("ext-bad", out _));
            Assert.IsFalse(schema.TryGetValue("ext-bad", out _));
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);
            // The set has the objects that were read.
            Assert.AreEqual("{ ext-good }", schema.GetObjectSet("Exts").ToString());

            Assert.AreEqual(2, schema.Diagnostics.Count);
            var message = schema.Diagnostics[0].Message;
            StringAssert.StartsWith(message, "Information object ext-bad is not supported (");
            StringAssert.Contains(message, reason);
            Assert.AreEqual(5, schema.Diagnostics[0].Line);
            Assert.AreEqual("ext-bad is not available: left out of the object set Exts.", schema.Diagnostics[1].Message);
        }

        [TestMethod]
        public void ObjectSet_AllExcept()
        {
            var schema = Asn1Schema.Parse(
                @"M DEFINITIONS ::= BEGIN
                    IMPORTS d FROM Other;
                    THING ::= CLASS { &id INTEGER UNIQUE, &Type OPTIONAL }
                    OTHER ::= CLASS { &id INTEGER UNIQUE }
                    a THING ::= { &id 1, &Type BOOLEAN }
                    b THING ::= { &id 2, &Type UTF8String }
                    c THING ::= { &id 3, &Type INTEGER }
                    o OTHER ::= { &id 9 }
                    Pair THING ::= { a | b }
                    NotB THING ::= { ALL EXCEPT b }
                    NotPair THING ::= { ALL EXCEPT Pair }
                    NotBoth THING ::= { ALL EXCEPT (a | c) }
                    Mixed THING ::= { (ALL EXCEPT a) ^ Pair }
                    S ::= SEQUENCE { id THING.&id({NotB}), value THING.&Type({NotB}{@id}) }
                END",
                @"Other DEFINITIONS ::= BEGIN
                    IMPORTS THING FROM M;
                    d THING ::= { &id 4, &Type NULL }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            string Names(string set) => string.Join(" ", schema.GetObjectSet(set).Objects.Select(o => o.Name));

            // The objects of the class that have a name in the modules given, in every module.
            Assert.AreEqual("a c d", Names("NotB"));
            Assert.AreEqual("c d", Names("NotPair"));
            Assert.AreEqual("b d", Names("NotBoth"));
            Assert.AreEqual("b", Names("Mixed"));

            // Objects that are not known can be met too: the set is open.
            Assert.IsTrue(schema.GetObjectSet("NotB").IsExtensible);
            Assert.IsFalse(schema.GetObjectSet("Pair").IsExtensible);

            static byte[] Hex(string hex) => hex.Split(' ').Select(h => Convert.ToByte(h, 16)).ToArray();
            var found = schema.Decode(Hex("30 06 02 01 03 02 01 07"), "S");
            Assert.AreEqual(7, found["value"]!.DefinedValue!.Int32);
            var excluded = schema.Decode(Hex("30 06 02 01 02 0C 01 74"), "S"); // b is taken away: kept as a node
            Assert.IsNull(excluded["value"]!.DefinedValue);
        }

        [TestMethod]
        [DataRow("{ ALL }", "ALL")]
        [DataRow("{ a EXCEPT }", "\"}\"")]
        [DataRow("{ (a | b }", "Expected \")\"")]
        [DataRow("{ a ^ 5 }", "\"5\"")]
        [DataRow("{ { &other 1 } }", "no field &other")]
        public void ObjectSet_NotUnderstood_SkippedWithDiagnostic(string body, string reason)
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE }
                    a THING ::= { &id 1 }
                    b THING ::= { &id 2 }
                    Bad THING ::= " + body + @"
                    After ::= BOOLEAN
                END");

            Assert.IsFalse(schema.TryGetObjectSet("Bad", out _));
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);
            Assert.AreEqual(2, schema.Modules[0].Objects.Count);
            var message = schema.Diagnostics.Single().Message;
            StringAssert.StartsWith(message, "Information object set Bad is not supported (");
            StringAssert.Contains(message, reason);
            Assert.AreEqual(6, schema.Diagnostics[0].Line);
        }

        [TestMethod]
        public void Object_ReferenceNotAvailable_FieldLeftEmpty()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    IMPORTS far, id-far FROM Missing;
                    INNER ::= CLASS { &id INTEGER }
                    OUTER ::= CLASS { &oid OBJECT IDENTIFIER, &inner INNER OPTIONAL, &Inners INNER OPTIONAL }
                        WITH SYNTAX { ID &oid [ONE &inner] [MANY &Inners] }
                    o1 OUTER ::= { ID { 1 2 } ONE undefined MANY Undefined }
                    o2 OUTER ::= { ID id-far ONE far }
                    Set OUTER ::= { o1 | o2 | nowhere | Missing.other }
                END");

            var o1 = schema.GetObject("o1");
            Assert.IsNull(o1["inner"]!.Object);
            Assert.IsNull(o1["Inners"]!.ObjectSet);
            Assert.AreEqual("&inner undefined", o1["inner"]!.ToString());
            // A value of a module that was not given: not resolved, not an error.
            Assert.IsNull(schema.GetObject("o2")["oid"]!.Value!.ObjectIdentifier);
            Assert.AreEqual(2, schema.GetObjectSet("Set").Objects.Count);

            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            CollectionAssert.Contains(messages, "undefined, given for &inner, is not available: the field is left empty.");
            CollectionAssert.Contains(messages, "Undefined, given for &Inners, is not available: the field is left empty.");
            CollectionAssert.Contains(messages, "far, given for &inner, is not available: the field is left empty.");
            CollectionAssert.Contains(messages, "nowhere is not available: left out of the object set Set.");
            CollectionAssert.Contains(messages, "Missing.other is not available: left out of the object set Set.");
        }

        [TestMethod]
        [DataRow("A THING ::= { B } B THING ::= { a | A }", "refers back to itself")]
        [DataRow("A THING ::= { a | o }", "is of class OTHER, not THING")]
        [DataRow("A THING ::= { a } B OTHER ::= { o | A }", "is of class THING, not OTHER")]
        [DataRow("A THING ::= { a } A THING ::= { a }", "defined twice")]
        [DataRow("A ::= INTEGER A THING ::= { a }", "defined twice")]
        [DataRow("A THING ::= { a } A ::= INTEGER", "defined twice")]
        public void ObjectsAndSets_Wrong_Throw(string body, string reason)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE }
                    OTHER ::= CLASS { &name UTF8String }
                    a THING ::= { &id 1 }
                    o OTHER ::= { &name ""o"" }
                    " + body + @"
                END"));
            StringAssert.Contains(ex.Message, reason);
            Assert.AreEqual("M", ex.ModuleName);
        }

        [TestMethod]
        public void ValuesInBraces_AreNotObjects()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    Point ::= SEQUENCE { x INTEGER, y INTEGER }
                    origin Point ::= { x 0, y 0 }
                    root OBJECT IDENTIFIER ::= { 1 2 }
                    Small INTEGER ::= { 1 | 2 | 3 }
                    instance TYPE-IDENTIFIER ::= { INTEGER IDENTIFIED BY { 1 2 3 } }
                    Instances TYPE-IDENTIFIER ::= { instance }
                END");

            // A value in braces of a type is still a value.
            Assert.AreEqual(Asn1ValueKind.Braces, schema.GetValue("origin").Value.Kind);
            Assert.AreEqual("1.2", schema.GetValue("root").Value.ObjectIdentifier);
            // The objects of the classes every module has are objects.
            Assert.AreEqual("1.2.3", schema.GetObject("instance")["id"]!.Value!.ObjectIdentifier);
            Assert.AreSame(schema.GetObject("instance"), schema.GetObjectSet("Instances").Objects.Single());

            // A set of values of a type is a type: see SchemaEdgeTests.
            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("Small").Kind);
            Assert.AreEqual(0, schema.Diagnostics.Count);
        }

        [TestMethod]
        public void ObjectSet_Union_Intersection_Except()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    THING ::= CLASS { &id INTEGER UNIQUE, &Type OPTIONAL }
                    a THING ::= { &id 1 }
                    b THING ::= { &id 2 }
                    c THING ::= { &id 3 }
                    d THING ::= { &id 4 }
                    AB THING ::= { a | b }
                    BC THING ::= { b UNION c, ... }
                    Without THING ::= { AB EXCEPT b }
                    Common THING ::= { AB INTERSECTION BC }
                    Caret THING ::= { AB ^ BC | d }
                    Group THING ::= { (AB | BC) EXCEPT (a | c) }
                    First THING ::= { a | b ^ BC }
                    Twice THING ::= { { &id 1, &Type NULL } | AB }
                    Gone THING ::= { (AB EXCEPT { &id 1 }) EXCEPT c | d }
                    Nothing THING ::= { a ^ b }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            int[] Ids(string name) => schema.GetObjectSet(name).Objects.Select(o => (int)o["id"]!.Value!.Number!.Value).ToArray();
            CollectionAssert.AreEqual(Arr.Of(1), Ids("Without"));
            CollectionAssert.AreEqual(Arr.Of(2), Ids("Common"));
            CollectionAssert.AreEqual(Arr.Of(2, 4), Ids("Caret"));
            CollectionAssert.AreEqual(Arr.Of(2), Ids("Group"));
            CollectionAssert.AreEqual(Arr.Of(1, 2), Ids("First")); // the intersection first, then the union
            CollectionAssert.AreEqual(Arr.Of(1, 2), Ids("Twice")); // the same UNIQUE value: the same object, once
            Assert.IsNotNull(schema.GetObjectSet("Twice").Objects[0]["Type"]);
            CollectionAssert.AreEqual(Arr.Of(2, 4), Ids("Gone")); // an object written in place is the one with the same UNIQUE value
            Assert.AreEqual(0, schema.GetObjectSet("Nothing").Objects.Count);
            Assert.IsTrue(schema.GetObjectSet("Common").IsExtensible); // it includes a set that is
            Assert.IsFalse(schema.GetObjectSet("Without").IsExtensible);
        }

        [TestMethod]
        public void ObjectSet_FromTheFieldsOfObjects()
        {
            // SMimeCaps of RFC 5912: the objects that other objects give for a field.
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    CAPS ::= CLASS { &id INTEGER UNIQUE }
                    ALGORITHM ::= CLASS { &id INTEGER UNIQUE, &caps CAPS OPTIONAL, &More CAPS OPTIONAL }
                    cap-a CAPS ::= { &id 1 }
                    cap-b CAPS ::= { &id 2 }
                    cap-c CAPS ::= { &id 3 }
                    alg-one ALGORITHM ::= { &id 10, &caps cap-a }
                    alg-two ALGORITHM ::= { &id 20, &caps { &id 9 }, &More { cap-b | cap-c } }
                    alg-none ALGORITHM ::= { &id 30 }
                    Caps CAPS ::= { alg-one.&caps | alg-two.&caps | alg-two.&More | alg-none.&caps | alg-none.&More | cap-b, ... }
                    Deep CAPS ::= { alg-one.&caps.&id }
                    Odd CAPS ::= { cap-a | alg-one.&id | alg-one.&missing }
                END");

            var caps = schema.GetObjectSet("Caps");
            CollectionAssert.AreEqual(Arr.Of(1, 9, 2, 3), caps.Objects.Select(o => (int)o["id"]!.Value!.Number!.Value).ToArray());
            Assert.AreSame(schema.GetObject("cap-a"), caps.Objects[0]);
            Assert.IsTrue(caps.IsExtensible);

            // A field of a field, a field that holds no objects, a field the class doesn't have.
            Assert.IsFalse(schema.TryGetObjectSet("Deep", out _));
            Assert.AreSame(schema.GetObject("cap-a"), schema.GetObjectSet("Odd").Objects.Single());
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.AreEqual(3, messages.Count, string.Join("\n", messages));
            StringAssert.Contains(messages[0], "A field of a field (alg-one.&caps.&...)");
            CollectionAssert.Contains(messages, "alg-one.&id is not an object or an object set: left out of the object set Odd.");
            CollectionAssert.Contains(messages, "alg-one.&missing is not an object or an object set: left out of the object set Odd.");

            // An object of another class, through a field too.
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    CAPS ::= CLASS { &id INTEGER UNIQUE }
                    ALGORITHM ::= CLASS { &id INTEGER UNIQUE, &caps CAPS OPTIONAL }
                    alg-one ALGORITHM ::= { &id 10, &caps { &id 1 } }
                    Wrong ALGORITHM ::= { alg-one.&caps }
                END"));
            StringAssert.Contains(ex.Message, "is of class CAPS, not ALGORITHM");
        }

        [TestMethod]
        public void Object_DeeplyNested_NeverOverflowsTheStack()
        {
            static string Module(int levels) =>
                "M DEFINITIONS ::= BEGIN NODE ::= CLASS { &next NODE OPTIONAL } deep NODE ::= " +
                string.Concat(Enumerable.Repeat("{ &next ", levels)) + "{ }" + string.Concat(Enumerable.Repeat(" }", levels)) + " END";

            // Refused like any other value nested too much.
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module(300)));
            StringAssert.Contains(ex.Message, "nested more than");

            var item = Asn1Schema.Parse(Module(50)).GetObject("deep");
            int depth = 0;
            for (; item["next"] != null; depth++)
            {
                item = item["next"]!.Object!;
            }
            Assert.AreEqual(50, depth);
        }
    }
}
