using System.Numerics;
using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Tests for the ASN.1 module parser (version 2.0.0), on real RFC modules and on small modules.
    /// </summary>
    [TestClass]
    public sealed class SchemaTests
    {
        private static readonly Lazy<Asn1Schema> Rfc = new(() =>
            Asn1Schema.Parse(Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn")
                .OrderBy(f => f)
                .Select(File.ReadAllText)));

        private static Asn1Component Component(Asn1Type type, string name) =>
            type.Components.Single(c => c.Name == name);

        private static void Throws(string text, string messagePart, int line, int column)
        {
            try
            {
                Asn1Schema.Parse(text);
            }
            catch (Asn1SchemaException ex)
            {
                StringAssert.Contains(ex.Message, messagePart);
                Assert.AreEqual(line, ex.Line, ex.Message);
                Assert.AreEqual(column, ex.Column, ex.Message);
                return;
            }
            Assert.Fail("Asn1SchemaException expected.");
        }

        // ---------------------------------------------------------------
        // Real modules (RFC 5280, 5652, 4511, 4120, 3416).
        // ---------------------------------------------------------------

        [TestMethod]
        public void Rfc_AllModulesParse()
        {
            var schema = Rfc.Value;

            CollectionAssert.AreEquivalent(
                new List<string>
                {
                    "PKIX1Explicit88", "PKIX1Implicit88", "CryptographicMessageSyntax2004", "AttributeCertificateVersion1",
                    "Lightweight-Directory-Access-Protocol-V3", "KerberosV5Spec2", "SNMPv2-PDU"
                },
                schema.Modules.Select(m => m.Name).ToArray());

            // Only warning: the attribute certificate module of RFC 3281 was not given.
            Assert.AreEqual(2, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.IsTrue(schema.Diagnostics.All(d => d.Message.Contains("PKIXAttributeCertificate")));
        }

        [TestMethod]
        public void Rfc_EachModuleAlone_Parses()
        {
            foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn"))
            {
                Asn1Schema.Parse(File.ReadAllText(file));
            }

            // Values imported from a module that is not given stay unresolved.
            var implicitAlone = Asn1Schema.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Asn1Modules", "PKIX1Implicit88.asn")));
            Assert.AreEqual("2.5.29", implicitAlone.GetValue("id-ce").Value.ObjectIdentifier);
            Assert.IsNull(implicitAlone.GetValue("id-pe-authorityInfoAccess").Value.ObjectIdentifier); // { id-pe 1 }, id-pe from PKIX1Explicit88
            Assert.AreEqual(1, implicitAlone.Diagnostics.Count);
        }

        [TestMethod]
        public void Rfc_ModuleHeaders()
        {
            var schema = Rfc.Value;

            Assert.AreEqual("1.3.6.1.5.5.7.0.18", schema.GetModule("PKIX1Explicit88")!.ObjectIdentifier);
            Assert.AreEqual(Asn1TagDefault.Explicit, schema.GetModule("PKIX1Explicit88")!.TagDefault);
            Assert.AreEqual(Asn1TagDefault.Implicit, schema.GetModule("PKIX1Implicit88")!.TagDefault);
            Assert.AreEqual("1.2.840.113549.1.9.16.0.24", schema.GetModule("CryptographicMessageSyntax2004")!.ObjectIdentifier);
            Assert.AreEqual("1.3.6.1.1.18", schema.GetModule("Lightweight-Directory-Access-Protocol-V3")!.ObjectIdentifier);
            Assert.AreEqual("1.3.6.1.5.2.4.2", schema.GetModule("KerberosV5Spec2")!.ObjectIdentifier);
            Assert.IsNull(schema.GetModule("SNMPv2-PDU")!.ObjectIdentifier);
        }

        [TestMethod]
        public void Rfc_Certificate()
        {
            var schema = Rfc.Value;
            var certificate = schema.GetType("Certificate");

            Assert.AreEqual(Asn1TypeKind.Sequence, certificate.Kind);
            CollectionAssert.AreEqual(
                new List<string> { "tbsCertificate", "signatureAlgorithm", "signature" },
                certificate.Components.Select(c => c.Name).ToArray());

            var tbs = Component(certificate, "tbsCertificate").Type.Resolve()!;
            Assert.AreSame(schema.GetType("TBSCertificate"), tbs);

            var version = Component(tbs, "version");
            Assert.AreEqual(Tag.Context(0), version.Type.Tag);
            Assert.AreEqual(Asn1TagMode.Explicit, version.Type.TagMode);
            Assert.AreEqual("v1", version.DefaultValue!.Text);
            Assert.AreEqual(BigInteger.Zero, version.DefaultValue!.Number);
            CollectionAssert.AreEqual(new List<string> { "v1", "v2", "v3" }, version.Type.Resolve()!.NamedNumbers.Select(n => n.Name).ToArray());

            var issuerUniqueId = Component(tbs, "issuerUniqueID");
            Assert.AreEqual(Asn1TagMode.Implicit, issuerUniqueId.Type.TagMode); // written IMPLICIT in an EXPLICIT module
            Assert.IsTrue(issuerUniqueId.IsOptional);
            Assert.AreEqual(Asn1TypeKind.BitString, issuerUniqueId.Type.Resolve()!.Kind);

            var extensions = Component(tbs, "extensions");
            Assert.AreEqual(Tag.Context(3), extensions.Type.Tag);
            Assert.AreEqual(Asn1TagMode.Explicit, extensions.Type.TagMode);
            var extension = extensions.Type.Resolve()!.ElementType!.Resolve()!;
            Assert.AreEqual("FALSE", Component(extension, "critical").DefaultValue!.Text);
        }

        [TestMethod]
        public void Rfc_AnyDefinedBy()
        {
            var algorithm = Rfc.Value.GetType("AlgorithmIdentifier");

            var parameters = Component(algorithm, "parameters");
            Assert.AreEqual(Asn1TypeKind.Any, parameters.Type.Kind);
            Assert.AreEqual("algorithm", parameters.Type.DefinedBy);
            Assert.IsTrue(parameters.IsOptional);
        }

        [TestMethod]
        public void Rfc_ImplicitModule_ChoiceStaysExplicit()
        {
            var generalName = Rfc.Value.GetType("GeneralName");

            Assert.AreEqual(Asn1TypeKind.Choice, generalName.Kind);
            Assert.AreEqual(Asn1TagMode.Implicit, Component(generalName, "dNSName").Type.TagMode);
            Assert.AreEqual(Tag.Context(2), Component(generalName, "dNSName").Type.Tag);
            // Name is an untagged CHOICE: the tag can't be implicit (X.680 31.2.7).
            Assert.AreEqual(Asn1TagMode.Explicit, Component(generalName, "directoryName").Type.TagMode);
            // Name comes from the other module.
            Assert.AreSame(Rfc.Value.GetType("Name"), Component(generalName, "directoryName").Type.Resolve());
        }

        [TestMethod]
        public void Rfc_LocalDefinitionsWinOverBuiltinNames()
        {
            // PKIX1Explicit88 defines UTF8String ::= [UNIVERSAL 12] IMPLICIT OCTET STRING.
            var schema = Rfc.Value;
            var local = schema.GetType("PKIX1Explicit88.UTF8String");
            Assert.AreEqual(Tag.Universal(UniversalTypes.Utf8String), local.Tag);
            Assert.AreEqual(Asn1TagMode.Implicit, local.TagMode);
            Assert.AreEqual(Asn1TypeKind.OctetString, local.Kind);

            var directoryString = schema.GetType("DirectoryString");
            Assert.AreSame(local, Component(directoryString, "utf8String").Type.Target);

            // In LDAP, OCTET STRING-based types; in Kerberos, GeneralString is the built-in type.
            var kerberosString = schema.GetType("KerberosString").Resolve()!;
            Assert.AreEqual(Asn1TypeKind.CharacterString, kerberosString.Kind);
            Assert.AreEqual(UniversalTypes.GeneralString, kerberosString.UniversalType);
        }

        [TestMethod]
        public void Rfc_Cms_ImportsAcrossModules()
        {
            var schema = Rfc.Value;

            var signerInfo = schema.GetType("SignerInfo");
            var signedAttrs = Component(signerInfo, "signedAttrs");
            Assert.AreEqual(Tag.Context(0), signedAttrs.Type.Tag);
            Assert.AreEqual(Asn1TagMode.Implicit, signedAttrs.Type.TagMode);
            Assert.AreEqual(Asn1TypeKind.SetOf, signedAttrs.Type.Resolve()!.Kind);
            Assert.AreEqual("SIZE (1..MAX)", signedAttrs.Type.Resolve()!.Constraint);

            // CertificateChoices: certificate Certificate, imported from PKIX1Explicit88.
            var choices = schema.GetType("CertificateChoices");
            Assert.AreSame(schema.GetType("Certificate"), Component(choices, "certificate").Type.Resolve());

            // AttributeCertificate comes from a module that was not given.
            var v2AttrCert = Component(choices, "v2AttrCert").Type;
            Assert.AreEqual(Asn1TypeKind.Reference, v2AttrCert.Kind);
            Assert.IsNull(v2AttrCert.Resolve());
        }

        [TestMethod]
        public void Rfc_Ldap()
        {
            var schema = Rfc.Value;

            // BindResponse ::= [APPLICATION 1] SEQUENCE { COMPONENTS OF LDAPResult, serverSaslCreds [7] ... }
            var bindResponse = schema.GetType("BindResponse");
            Assert.AreEqual(Tag.Application(1), bindResponse.Tag);
            Assert.AreEqual(Asn1TagMode.Implicit, bindResponse.TagMode);
            Assert.IsTrue(bindResponse.IsExtensible);
            CollectionAssert.AreEqual(
                new List<string> { "resultCode", "matchedDN", "diagnosticMessage", "referral", "serverSaslCreds" },
                bindResponse.Components.Select(c => c.Name).ToArray());

            var resultCode = Component(bindResponse, "resultCode").Type;
            Assert.AreEqual(Asn1TypeKind.Enumerated, resultCode.Kind);
            Assert.AreEqual(new BigInteger(80), resultCode.NamedNumbers.Single(n => n.Name == "other").Number);
            Assert.IsTrue(resultCode.IsExtensible);

            var message = schema.GetType("LDAPMessage");
            var protocolOp = Component(message, "protocolOp").Type;
            Assert.AreEqual(Asn1TypeKind.Choice, protocolOp.Kind);
            Assert.IsTrue(protocolOp.IsExtensible);
            Assert.AreEqual(21, protocolOp.Components.Count);

            Assert.AreEqual(new BigInteger(2147483647), schema.GetValue("maxInt").Value.Number);
            Assert.AreEqual("(0..maxInt)", schema.GetType("MessageID").Constraint);
        }

        [TestMethod]
        public void Rfc_Kerberos_ConstraintsWithComments()
        {
            var kdcRep = Rfc.Value.GetType("KDC-REP");

            // msg-type [1] INTEGER (11 -- AS -- | 13 -- TGS --): comments removed.
            var msgType = Component(kdcRep, "msg-type").Type;
            Assert.AreEqual("(11 | 13)", msgType.Constraint);
            Assert.AreEqual(Asn1TagMode.Explicit, msgType.TagMode);
        }

        [TestMethod]
        public void Rfc_Snmp()
        {
            var counter64 = Rfc.Value.GetType("Counter64");

            Assert.AreEqual(Tag.Application(6), counter64.Tag);
            Assert.AreEqual(Asn1TagMode.Implicit, counter64.TagMode);
            Assert.AreEqual("(0..18446744073709551615)", counter64.Constraint);
        }

        [TestMethod]
        [DataRow("id-pkix", "1.3.6.1.5.5.7")]
        [DataRow("id-ce-subjectKeyIdentifier", "2.5.29.14")]
        [DataRow("id-at-commonName", "2.5.4.3")]
        [DataRow("id-signedData", "1.2.840.113549.1.7.2")]
        [DataRow("id-krb5", "1.3.6.1.5.2")]
        public void Rfc_ObjectIdentifierValues(string name, string oid)
        {
            Assert.AreEqual(oid, Rfc.Value.GetValue(name).Value.ObjectIdentifier);
        }

        // ---------------------------------------------------------------
        // Small modules.
        // ---------------------------------------------------------------

        [TestMethod]
        public void AutomaticTags()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                    S ::= SEQUENCE { a INTEGER, b CHOICE { x INTEGER, y BOOLEAN }, c Ch, ..., d BOOLEAN }
                    Ch ::= CHOICE { p NULL, q NULL }
                    T ::= SEQUENCE { a [5] INTEGER, b BOOLEAN }
                END");

            var s = schema.GetType("S");
            CollectionAssert.AreEqual(new List<int> { 0, 1, 2, 3 }, s.Components.Select(c => c.Type.Tag!.Value.Number).ToArray());
            Assert.AreEqual(Asn1TagMode.Implicit, Component(s, "a").Type.TagMode);
            Assert.AreEqual(Asn1TagMode.Explicit, Component(s, "b").Type.TagMode); // untagged CHOICE
            Assert.AreEqual(Asn1TagMode.Explicit, Component(s, "c").Type.TagMode); // reference to an untagged CHOICE
            Assert.IsTrue(Component(s, "d").IsExtensionAddition);

            // The CHOICE inside is tagged too.
            var b = Component(s, "b").Type;
            CollectionAssert.AreEqual(new List<int> { 0, 1 }, b.Components.Select(c => c.Type.Tag!.Value.Number).ToArray());

            // A tag written on a root component disables automatic tagging.
            var t = schema.GetType("T");
            Assert.AreEqual(Tag.Context(5), Component(t, "a").Type.Tag);
            Assert.IsNull(Component(t, "b").Type.Tag);
        }

        [TestMethod]
        public void ComponentsOf_WithAutomaticTags_CopiesAreRetagged()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                    Base ::= SEQUENCE { a INTEGER, b BOOLEAN, ..., ext NULL }
                    Derived ::= SEQUENCE { first OCTET STRING, COMPONENTS OF Base, last NULL }
                END");

            var derived = schema.GetType("Derived");
            CollectionAssert.AreEqual(new List<string> { "first", "a", "b", "last" }, derived.Components.Select(c => c.Name).ToArray());
            CollectionAssert.AreEqual(new List<int> { 0, 1, 2, 3 }, derived.Components.Select(c => c.Type.Tag!.Value.Number).ToArray());

            // Base keeps its own tags.
            var b = schema.GetType("Base");
            CollectionAssert.AreEqual(new List<int> { 0, 1, 2 }, b.Components.Select(c => c.Type.Tag!.Value.Number).ToArray());
        }

        [TestMethod]
        public void Enumerated_AutomaticNumbers()
        {
            var e = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    E ::= ENUMERATED { a, b(5), c, ..., d }
                END").GetType("E");

            CollectionAssert.AreEqual(
                new List<string> { "a(0)", "b(5)", "c(1)", "d(6)" },
                e.NamedNumbers.Select(n => n.ToString()).ToArray());
            Assert.IsTrue(e.NamedNumbers.Single(n => n.Name == "d").IsExtensionAddition);
        }

        [TestMethod]
        public void ExtensibilityImplied()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS IMPLICIT TAGS EXTENSIBILITY IMPLIED ::= BEGIN
                    S ::= SEQUENCE { a INTEGER }
                END");

            Assert.IsTrue(schema.GetModule("M")!.ExtensibilityImplied);
            Assert.IsTrue(schema.GetType("S").IsExtensible);
        }

        [TestMethod]
        public void ManyModules_ImportsAndExternalReferences()
        {
            var schema = Asn1Schema.Parse(@"
                A { 1 2 3 } DEFINITIONS IMPLICIT TAGS ::= BEGIN
                    EXPORTS ALL;
                    IMPORTS Shared, base-oid FROM B { 1 2 4 };
                    S ::= SEQUENCE { s [0] Shared, t B.Other, u [1] B.Other }
                    my-oid OBJECT IDENTIFIER ::= { base-oid 7 }
                    other-oid OBJECT IDENTIFIER ::= { B.base-oid 8 }
                END
                B DEFINITIONS ::= BEGIN
                    Shared ::= INTEGER
                    Other ::= BOOLEAN
                    base-oid OBJECT IDENTIFIER ::= { iso(1) member-body(2) 99 }
                END");

            var s = schema.GetType("S");
            Assert.AreSame(schema.GetType("Shared"), Component(s, "s").Type.Resolve());
            Assert.AreSame(schema.GetType("Other"), Component(s, "t").Type.Resolve());
            Assert.AreEqual("B", Component(s, "t").Type.ReferenceModule);
            Assert.AreEqual(Asn1TagMode.Implicit, Component(s, "u").Type.TagMode); // the mode of module A
            Assert.AreEqual("1.2.99.7", schema.GetValue("my-oid").Value.ObjectIdentifier);
            Assert.AreEqual("1.2.99.8", schema.GetValue("other-oid").Value.ObjectIdentifier);
            Assert.AreEqual("1.2.3", schema.GetModule("A")!.ObjectIdentifier);
            Assert.AreEqual(0, schema.Diagnostics.Count);
        }

        [TestMethod]
        public void Comments()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN -- comment -- S ::= SEQUENCE { -- comment
                    a INTEGER, /* block /* nested */ comment */ b -- inline -- BOOLEAN
                }
                END");

            CollectionAssert.AreEqual(new List<string> { "a", "b" }, schema.GetType("S").Components.Select(c => c.Name).ToArray());
        }

        [TestMethod]
        public void Types_VariousForms()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS EXPLICIT TAGS ::= BEGIN
                    tag-number INTEGER ::= 9
                    L ::= SEQUENCE SIZE (1..MAX) OF item Item
                    Item ::= [tag-number] IMPLICIT INTEGER { low(-1), high(100) } (-1..100)
                    Double ::= [1] [2] INTEGER
                    Bits ::= BIT STRING { a(0), b(3) }
                    D ::= SEQUENCE { f BIT STRING DEFAULT '0101'B, g OCTET STRING DEFAULT 'FF'H, h Item DEFAULT high, i INTEGER DEFAULT -5 }
                    Old ::= SEQUENCE { INTEGER, BOOLEAN }
                END");

            var l = schema.GetType("L");
            Assert.AreEqual(Asn1TypeKind.SequenceOf, l.Kind);
            Assert.AreEqual("item", l.ElementName);
            Assert.AreEqual("SIZE (1..MAX)", l.Constraint);

            var item = schema.GetType("Item");
            Assert.AreEqual(Tag.Context(9), item.Tag);
            Assert.AreEqual(Asn1TagMode.Implicit, item.TagMode);
            Assert.AreEqual(new BigInteger(-1), item.NamedNumbers[0].Number);
            Assert.AreEqual("(-1..100)", item.Constraint);

            var d = schema.GetType("Double");
            Assert.AreEqual(Tag.Context(1), d.Tag);
            Assert.AreEqual(Tag.Context(2), d.Target!.Tag);
            Assert.AreEqual(Asn1TypeKind.Integer, d.Resolve()!.Kind);

            var defaults = schema.GetType("D");
            Assert.AreEqual(Asn1ValueKind.BinaryString, Component(defaults, "f").DefaultValue!.Kind);
            Assert.AreEqual("0101", Component(defaults, "f").DefaultValue!.Text);
            Assert.AreEqual("FF", Component(defaults, "g").DefaultValue!.Text);
            Assert.AreEqual(new BigInteger(100), Component(defaults, "h").DefaultValue!.Number);
            Assert.AreEqual(new BigInteger(-5), Component(defaults, "i").DefaultValue!.Number);

            // 1988 components without names.
            Assert.AreEqual(2, schema.GetType("Old").Components.Count);
        }

        [TestMethod]
        public void Unsupported_SkippedWithDiagnostics()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL }
                        WITH SYNTAX { IDENTIFIER &id [PARAMS &Params] }
                    SupportedAlgorithms ALGORITHM ::= { rsa | dsa, ... }
                    rsa ALGORITHM ::= { IDENTIFIER { 1 2 840 113549 1 1 1 } }
                    instance TYPE-IDENTIFIER ::= { INTEGER IDENTIFIER { 1 2 3 } }
                    Param {Type} ::= SEQUENCE { value Type }
                    OPERATION MACRO ::= BEGIN TYPE NOTATION ::= ""ARGUMENT"" VALUE NOTATION ::= value(VALUE INTEGER) END
                    S ::= SEQUENCE {
                        algorithm ALGORITHM.&id({SupportedAlgorithms}),
                        parameters ALGORITHM.&Params({SupportedAlgorithms}{@algorithm}) OPTIONAL,
                        p Param {INTEGER},
                        i INSTANCE OF TYPE-IDENTIFIER
                    }
                    After ::= BOOLEAN
                END");

            var s = schema.GetType("S");
            Assert.AreEqual(4, s.Components.Count);
            // Fields of a class: the type of the field, or an open type whose type the object set gives.
            Assert.AreEqual(Asn1TypeKind.ObjectIdentifier, Component(s, "algorithm").Type.Resolve()!.Kind);
            Assert.AreEqual(Asn1TypeKind.OpenType, Component(s, "parameters").Type.Kind);
            Assert.AreSame(schema.GetObjectSet("SupportedAlgorithms"), Component(s, "parameters").Type.ObjectSet);
            Assert.AreEqual("algorithm", Component(s, "parameters").Type.DefinedBy);
            Assert.AreEqual(Asn1TypeKind.Sequence, Component(s, "i").Type.Kind); // INSTANCE OF: see TableTests
            Assert.AreEqual(Asn1TypeKind.Sequence, Component(s, "p").Type.Resolve()!.Kind); // a parameterized type is read
            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("After").Kind);
            Assert.IsFalse(schema.TryGetType("Param", out _));

            var messages = string.Join("\n", schema.Diagnostics.Select(d => d.Message));
            Assert.IsFalse(messages.Contains("Information object class ALGORITHM is not supported")); // classes are read
            StringAssert.Contains(messages, "dsa is not available: left out of the object set SupportedAlgorithms");
            Assert.IsFalse(messages.Contains("Parameterized"));
            Assert.IsFalse(messages.Contains("class field"));
            StringAssert.Contains(messages, "MACRO OPERATION");
            StringAssert.Contains(messages, "Information object instance");
            Assert.IsFalse(schema.TryGetValue("rsa", out _)); // an object, not a value
            Assert.AreEqual("1.2.840.113549.1.1.1", schema.GetObject("rsa")["id"]!.Value!.ObjectIdentifier);
            Assert.AreEqual(1, schema.GetObjectSet("SupportedAlgorithms").Objects.Count);
            Assert.AreEqual(3, schema.GetClass("ALGORITHM").Line);
            Assert.AreEqual(5, schema.Diagnostics.Single(d => d.Message.Contains("dsa is not available")).Line);
        }

        [TestMethod]
        public void Unsupported_ImportedClass_AndSameLineAssignments()
        {
            var schema = Asn1Schema.Parse(
                "C DEFINITIONS ::= BEGIN ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER } X ::= INTEGER END",
                @"M DEFINITIONS ::= BEGIN
                    IMPORTS ALGORITHM FROM C;
                    sha ALGORITHM ::= { &id { 2 16 840 1 101 3 4 2 1 } }
                    S ::= SEQUENCE { algorithm ALGORITHM }
                END");

            Assert.AreEqual(Asn1TypeKind.Integer, schema.GetType("X").Kind); // after a CLASS on the same line
            Assert.AreEqual(Asn1TypeKind.OpenType, Component(schema.GetType("S"), "algorithm").Type.Resolve()!.Kind);
            Assert.IsFalse(schema.TryGetValue("sha", out _));
        }

        [TestMethod]
        public void ImplicitOnUntaggedChoice_TakenAsExplicit()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS ::= BEGIN
                    S ::= SEQUENCE { c [0] IMPLICIT CHOICE { a INTEGER, b BOOLEAN } }
                END");

            Assert.AreEqual(Asn1TagMode.Explicit, Component(schema.GetType("S"), "c").Type.TagMode);
            Assert.AreEqual(1, schema.Diagnostics.Count);
        }

        [TestMethod]
        public void TypeToString()
        {
            var schema = Asn1Schema.Parse(@"
                M DEFINITIONS IMPLICIT TAGS ::= BEGIN
                    S ::= [APPLICATION 3] SEQUENCE { a [0] INTEGER OPTIONAL, b SET OF UTF8String, ... }
                END");

            Assert.AreEqual(
                "[APPLICATION 3] IMPLICIT SEQUENCE { a [0] IMPLICIT INTEGER OPTIONAL, b SET OF UTF8String, ... }",
                schema.GetType("S").ToString());
        }

        [TestMethod]
        public void Lookup()
        {
            var schema = Asn1Schema.Parse(
                "A DEFINITIONS ::= BEGIN T ::= INTEGER only-a INTEGER ::= 1 END",
                "B DEFINITIONS ::= BEGIN T ::= BOOLEAN END");

            Assert.AreEqual(Asn1TypeKind.Boolean, schema.GetType("B.T").Kind);
            Assert.ThrowsException<KeyNotFoundException>(() => schema.GetType("T"));
            Assert.ThrowsException<KeyNotFoundException>(() => schema.GetType("Missing"));
            Assert.IsFalse(schema.TryGetType("C.T", out _));
            Assert.AreEqual(BigInteger.One, schema.GetValue("only-a").Value.Number);
        }

        // ---------------------------------------------------------------
        // Errors.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Errors_HaveLineAndColumn()
        {
            Throws("M DEFINITIONS ::= BEGIN\n  S ::= SEQUENCE { a INTEGER b BOOLEAN }\nEND", "Expected \"}\", found \"b\"", 2, 30);
            Throws("M DEFINITIONS ::= BEGIN\n  S ::= SEQUENCE { a Missing }\nEND", "Type Missing is not defined", 2, 22);
            Throws("M DEFINITIONS ::= BEGIN\n  S ::= INTEGER\n  S ::= BOOLEAN\nEND", "defined twice", 3, 3);
            Throws("M DEFINITIONS ::= BEGIN\n  S ::= INTEGER\n", "has no END", 3, 1);
            Throws("M DEFINITIONS ::= BEGIN\n  S ::= INTEGER #\nEND", "Unexpected character '#'", 2, 17);
            Throws("M DEFINITIONS ::= BEGIN\n  S ::= SEQUENCE { COMPONENTS OF S }\nEND", "refers back", 2, 9);
            Throws("M DEFINITIONS ::= BEGIN\n  x OBJECT IDENTIFIER ::= { 1 unknown 3 }\nEND", "Unknown OBJECT IDENTIFIER component unknown", 2, 31);
            Throws("M DEFINITIONS ::= BEGIN END\nM DEFINITIONS ::= BEGIN END", "given twice", 2, 1);
            Throws("M DEFINITIONS ::= BEGIN\n  S ::= \"open string\nEND", "String not closed", 2, 9);
            Throws("", "No ASN.1 module found", 1, 1);
        }
    }
}
