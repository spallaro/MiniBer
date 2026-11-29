using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Information object classes (X.681 9 and 10): the definitions are read and kept in the schema.
    /// For their objects and object sets see ObjectTests.
    /// </summary>
    [TestClass]
    public sealed class ClassTests
    {
        // The EXTENSION class of RFC 5912, written by hand.
        private const string Extension = @"
            EXTENSION ::= CLASS {
                &id        OBJECT IDENTIFIER UNIQUE,
                &ExtnType,
                &Critical  BOOLEAN DEFAULT {TRUE | FALSE}
            } WITH SYNTAX {
                SYNTAX &ExtnType IDENTIFIED BY &id
                [CRITICALITY &Critical]
            }";

        [TestMethod]
        public void Class_FieldsAndSyntax()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN" + Extension + " After ::= BOOLEAN END");

            Assert.AreEqual(0, schema.Diagnostics.Count);
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);

            var c = schema.GetClass("EXTENSION");
            Assert.AreEqual("EXTENSION", c.Name);
            Assert.AreEqual("M", c.Module.Name);
            Assert.AreSame(c, schema.GetClass("M.EXTENSION"));
            Assert.AreSame(c, schema.Modules[0].Classes["EXTENSION"]);
            Assert.AreEqual(2, c.Line);
            CollectionAssert.AreEqual(new[] { "id", "ExtnType", "Critical" }, c.Fields.Select(f => f.Name).ToArray());

            var id = c.GetField("&id")!;
            Assert.AreSame(id, c.GetField("id"));
            Assert.AreEqual(Asn1FieldKind.FixedTypeValue, id.Kind);
            Assert.AreEqual(Asn1TypeKind.ObjectIdentifier, id.Type!.Kind);
            Assert.IsTrue(id.IsUnique);
            Assert.IsFalse(id.CanBeAbsent);
            Assert.AreEqual(3, id.Line);

            var type = c.GetField("ExtnType")!;
            Assert.AreEqual(Asn1FieldKind.Type, type.Kind);
            Assert.IsNull(type.Type);
            Assert.IsFalse(type.CanBeAbsent);

            var critical = c.GetField("Critical")!;
            Assert.AreEqual(Asn1FieldKind.ValueSet, critical.Kind);
            Assert.AreEqual(Asn1TypeKind.Boolean, critical.Type!.Kind);
            Assert.IsTrue(critical.HasDefault);
            Assert.IsTrue(critical.CanBeAbsent);
            Assert.IsFalse(critical.IsOptional);

            Assert.IsNull(c.GetField("missing"));
            Assert.ThrowsException<ArgumentNullException>(() => c.GetField(null!));

            var syntax = c.Syntax!;
            Assert.AreEqual(6, syntax.Count);
            Assert.AreEqual("SYNTAX", syntax[0].Literal);
            Assert.AreEqual("ExtnType", syntax[1].Field);
            Assert.AreEqual("IDENTIFIED", syntax[2].Literal);
            Assert.AreEqual("BY", syntax[3].Literal);
            Assert.AreEqual("id", syntax[4].Field);
            var group = syntax[5].Group!;
            Assert.IsNull(syntax[5].Literal);
            Assert.IsNull(syntax[5].Field);
            Assert.AreEqual("CRITICALITY", group[0].Literal);
            Assert.AreEqual("Critical", group[1].Field);

            Assert.AreEqual(
                "CLASS { &id OBJECT IDENTIFIER UNIQUE, &ExtnType, &Critical BOOLEAN DEFAULT ... } " +
                "WITH SYNTAX { SYNTAX &ExtnType IDENTIFIED BY &id [CRITICALITY &Critical] }",
                c.ToString());
        }

        [TestMethod]
        public void Class_EveryKindOfField()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    OTHER ::= CLASS { &id INTEGER }
                    ALL ::= CLASS {
                        &Type,
                        &Opt     OPTIONAL,
                        &Def     DEFAULT MyInt,
                        &num     INTEGER (0..10) DEFAULT 3,
                        &ref     MyInt OPTIONAL,
                        &value   &Type OPTIONAL,
                        &Values  &Type,
                        &Set     INTEGER OPTIONAL,
                        &obj     OTHER,
                        &Objs    OTHER DEFAULT { a | b },
                        &ti      TYPE-IDENTIFIER OPTIONAL,
                        &deep    &obj.&id
                    }
                    MyInt ::= INTEGER
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count);
            var c = schema.GetClass("ALL");
            Assert.IsNull(c.Syntax);
            Asn1ClassField F(string name) => c.GetField(name)!;

            Assert.AreEqual(Asn1FieldKind.Type, F("Type").Kind);
            Assert.IsTrue(F("Opt").IsOptional);
            Assert.AreEqual(Asn1FieldKind.Type, F("Def").Kind);
            Assert.IsTrue(F("Def").HasDefault);
            Assert.AreEqual(Asn1TypeKind.Integer, F("Def").DefaultType!.Resolve()!.Kind); // the reference is linked

            Assert.AreEqual(Asn1FieldKind.FixedTypeValue, F("num").Kind);
            Assert.AreEqual(3, F("num").DefaultValue!.Number);
            Assert.IsFalse(F("num").IsUnique);

            Assert.AreEqual(Asn1FieldKind.FixedTypeValue, F("ref").Kind);
            Assert.AreSame(schema.GetType("MyInt"), F("ref").Type!.Target);

            Assert.AreEqual(Asn1FieldKind.VariableTypeValue, F("value").Kind);
            Assert.AreEqual("&Type", F("value").TypeField);
            Assert.IsNull(F("value").Type);
            Assert.AreEqual(Asn1FieldKind.VariableTypeValueSet, F("Values").Kind);
            Assert.AreEqual("&Type", F("Values").TypeField);
            Assert.AreEqual(Asn1FieldKind.ValueSet, F("Set").Kind);

            Assert.AreEqual(Asn1FieldKind.Object, F("obj").Kind);
            Assert.AreEqual("OTHER", F("obj").ClassName);
            Assert.AreSame(schema.GetClass("OTHER"), F("obj").Class);
            Assert.IsNull(F("obj").Type);
            Assert.AreEqual(Asn1FieldKind.ObjectSet, F("Objs").Kind);
            Assert.AreSame(schema.GetClass("OTHER"), F("Objs").Class);
            Assert.IsTrue(F("Objs").HasDefault);

            // A class every module has: no definition to point to.
            Assert.AreEqual(Asn1FieldKind.Object, F("ti").Kind);
            Assert.AreEqual("TYPE-IDENTIFIER", F("ti").ClassName);
            Assert.IsNull(F("ti").Class);

            Assert.AreEqual("&obj.&id", F("deep").TypeField);

            Assert.AreEqual("&Opt OPTIONAL", F("Opt").ToString());
            Assert.AreEqual("&Def DEFAULT MyInt", F("Def").ToString());
            Assert.AreEqual("&value &Type OPTIONAL", F("value").ToString());
            Assert.AreEqual("&obj OTHER", F("obj").ToString());
            StringAssert.EndsWith(F("num").ToString(), "DEFAULT 3");
        }

        [TestMethod]
        public void Class_SyntaxWithNestedGroups()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    A ::= CLASS { &id INTEGER, &x INTEGER OPTIONAL, &y INTEGER OPTIONAL, &Z OPTIONAL }
                        WITH SYNTAX { ID &id [[X &x] Y &y] [ARGS &Z, &x [LAST &y]] }
                END");

            Assert.AreEqual(0, schema.Diagnostics.Count);
            var syntax = schema.GetClass("A").Syntax!;
            Assert.AreEqual(4, syntax.Count);
            Assert.AreEqual("[[X &x] Y &y]", syntax[2].ToString());
            Assert.AreEqual("X", syntax[2].Group![0].Group![0].Literal);
            Assert.AreEqual("[ARGS &Z , &x [LAST &y]]", syntax[3].ToString());
            Assert.AreEqual(",", syntax[3].Group![2].Literal);
        }

        [TestMethod]
        public void Class_ImportedAndQualified()
        {
            var schema = Asn1Schema.Parse(
                "C DEFINITIONS ::= BEGIN ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL } END",
                @"M DEFINITIONS ::= BEGIN
                    IMPORTS ALGORITHM FROM C;
                    KEY ::= CLASS { &alg ALGORITHM, &Algs C.ALGORITHM, &size INTEGER }
                    ALGORITHM2 ::= CLASS { &id INTEGER }
                END",
                "D DEFINITIONS ::= BEGIN ALGORITHM2 ::= CLASS { &name UTF8String } END");

            var algorithm = schema.GetClass("ALGORITHM");
            var key = schema.GetClass("M.KEY");
            Assert.AreEqual(Asn1FieldKind.Object, key.GetField("alg")!.Kind);
            Assert.AreSame(algorithm, key.GetField("alg")!.Class);
            Assert.AreEqual(Asn1FieldKind.ObjectSet, key.GetField("Algs")!.Kind);
            Assert.AreSame(algorithm, key.GetField("Algs")!.Class);
            Assert.AreEqual(Asn1FieldKind.FixedTypeValue, key.GetField("size")!.Kind);

            Assert.IsTrue(schema.TryGetClass("C.ALGORITHM", out var found));
            Assert.AreSame(algorithm, found);
            Assert.IsFalse(schema.TryGetClass("MISSING", out _));
            Assert.ThrowsException<KeyNotFoundException>(() => schema.GetClass("MISSING"));
            // In two modules: the module must be said.
            Assert.ThrowsException<KeyNotFoundException>(() => schema.GetClass("ALGORITHM2"));
            Assert.AreEqual("name", schema.GetClass("D.ALGORITHM2").Fields[0].Name);
        }

        [TestMethod]
        [DataRow("&id INTEGER, &id BOOLEAN }", "defined twice")]
        [DataRow("&id INTEGER } WITH SYNTAX { ID &other }", "not a field of the class")]
        [DataRow("&id INTEGER } WITH SYNTAX { Id &id }", "capital letters")]
        [DataRow("&id INTEGER } WITH SYNTAX { }", "empty")]
        [DataRow("&id INTEGER } WITH SYNTAX { ID &id [ ] }", "empty")]
        [DataRow("&id INTEGER } WITH SYNTAX { ID ( 1 ) &id }", "Unexpected")]
        [DataRow("id INTEGER }", "Expected")]
        public void Class_NotUnderstood_SkippedWithDiagnostic(string body, string reason)
        {
            var schema = Asn1Schema.Parse(
                "M DEFINITIONS ::= BEGIN BAD ::= CLASS { " + body + " After ::= BOOLEAN S ::= SEQUENCE { a BAD.&id } END");

            Assert.IsFalse(schema.TryGetClass("BAD", out _));
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);
            Assert.AreEqual(Asn1TypeKind.OpenType, schema.GetType("S").Components[0].Type.Kind);
            var message = schema.Diagnostics[0].Message;
            StringAssert.StartsWith(message, "Information object class BAD is not supported (");
            StringAssert.Contains(message, reason);
            StringAssert.EndsWith(message, "): skipped.");
        }

        [TestMethod]
        [DataRow("BAD ::= CLASS { &id INTEGER } WITH SYNTAX { ID &id")]
        [DataRow("BAD ::= CLASS { &id INTEGER } WITH SYNTAX { ID ( &id }")]
        [DataRow("BAD ::= CLASS { &id INTEGER")]
        public void Class_BracketsNotClosed_Throws(string body)
        {
            // Nowhere to start again from: the module is refused, as for any other assignment.
            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse("M DEFINITIONS ::= BEGIN X ::= INTEGER " + body + " END"));
        }

        [TestMethod]
        [DataRow("A ::= CLASS { &id INTEGER } A ::= CLASS { &id BOOLEAN }")]
        [DataRow("A ::= CLASS { &id INTEGER } A ::= INTEGER")]
        [DataRow("A ::= INTEGER A ::= CLASS { &id INTEGER }")]
        public void Class_DefinedTwice_Throws(string body)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse("M DEFINITIONS ::= BEGIN " + body + " END"));
            StringAssert.Contains(ex.Message, "defined twice");
        }

        [TestMethod]
        public void Class_UnknownTypeInField_Throws()
        {
            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse("M DEFINITIONS ::= BEGIN A ::= CLASS { &id Missing } END"));
        }

        [TestMethod]
        public void Class_DeeplyNestedSyntax_Throws()
        {
            string text = "M DEFINITIONS ::= BEGIN A ::= CLASS { &id INTEGER } WITH SYNTAX { " +
                string.Concat(Enumerable.Repeat("[ X ", 300)) + "ID &id" + string.Concat(Enumerable.Repeat("]", 300)) + " } END";

            // Never a stack overflow: the class is skipped, or the module refused.
            try
            {
                var schema = Asn1Schema.Parse(text);
                Assert.IsFalse(schema.TryGetClass("A", out _));
            }
            catch (Asn1SchemaException)
            {
                // Refused: fine too.
            }
        }

        [TestMethod]
        public void Class_FieldsAsTypes_StillOpenTypes()
        {
            // Table constraints are not used yet: a field of a class as a type is an open type.
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN" + Extension + @"
                ext-a EXTENSION ::= { SYNTAX INTEGER IDENTIFIED BY { 1 2 3 } }
                Exts EXTENSION ::= { ext-a, ... }
                S ::= SEQUENCE { id EXTENSION.&id({Exts}), value EXTENSION.&ExtnType({Exts}{@id}) }
            END");

            Assert.AreEqual(3, schema.GetClass("EXTENSION").Fields.Count);
            Assert.IsTrue(schema.GetType("S").Components.All(x => x.Type.Kind == Asn1TypeKind.OpenType));
            var messages = string.Join("\n", schema.Diagnostics.Select(d => d.Message));
            StringAssert.Contains(messages, "Information object class field EXTENSION.&id is not supported");
            StringAssert.Contains(messages, "Information object class field EXTENSION.&ExtnType is not supported");
            Assert.AreEqual(2, schema.Diagnostics.Count);
            Assert.AreEqual("1.2.3", schema.GetObjectSet("Exts").Objects.Single()["id"]!.Value!.ObjectIdentifier);
        }
    }
}
