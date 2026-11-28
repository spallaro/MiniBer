using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Tests for decoding and encoding with a schema (version 1.5.0).
    /// </summary>
    [TestClass]
    public sealed class SchemaCodecTests
    {
        private static readonly Lazy<Asn1Schema> Rfc = new(() =>
            Asn1Schema.Parse(Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn")
                .OrderBy(f => f)
                .Select(File.ReadAllText)));

        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        private static Dictionary<string, object?> Fields(params (string Name, object? Value)[] fields) =>
            fields.ToDictionary(f => f.Name, f => f.Value);

        private static X509Certificate2 NewCertificate()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=MiniBer Test, O=MiniBer, C=IT", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyCertSign, true));
            return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        }

        private static void Rejected(Action action, string messagePart)
        {
            try
            {
                action();
            }
            catch (Asn1ParseException ex)
            {
                StringAssert.Contains(ex.Message, messagePart);
                return;
            }
            Assert.Fail("Asn1ParseException expected.");
        }

        // ---------------------------------------------------------------
        // X.509 certificates (RFC 5280).
        // ---------------------------------------------------------------

        [TestMethod]
        public void Certificate_Decode()
        {
            using var cert = NewCertificate();

            var c = Rfc.Value.Decode(cert.RawData, "Certificate", DecodeOptions.RequireDer);

            Assert.AreEqual("v3", c.Get("tbsCertificate.version")!.NamedValue);
            Assert.AreEqual(2, c.Get("tbsCertificate.version")!.Int32);
            Assert.AreEqual(BigInteger.Parse("0" + cert.SerialNumber, System.Globalization.NumberStyles.HexNumber), c.Get("tbsCertificate.serialNumber")!.Integer);
            Assert.AreEqual("1.2.840.113549.1.1.11", c.Get("signatureAlgorithm.algorithm")!.ObjectIdentifier);
            Assert.AreEqual(cert.NotAfter.ToUniversalTime(), c.Get("tbsCertificate.validity.notAfter")!.Time.UtcDateTime);
            Assert.AreEqual("utcTime", c.Get("tbsCertificate.validity.notAfter")!.Choice);
            Assert.AreEqual(Asn1TypeKind.Any, c.Get("signatureAlgorithm.parameters")!.Kind);

            // The subject's common name: Name is a CHOICE, crossed without naming rdnSequence.
            var rdns = c.Get("tbsCertificate.subject")!.Chosen!.Items;
            var commonName = rdns.SelectMany(rdn => rdn.Items).Single(a => a["type"]!.ObjectIdentifier == "2.5.4.3");
            Assert.AreEqual("MiniBer Test", ((Node)commonName["value"]!.Value!).ReadString());

            // Extensions: OCTET STRINGs holding DER, decoded with their own types.
            var extensions = c.Get("tbsCertificate.extensions")!.Items;
            var keyUsage = extensions.Single(e => e["extnID"]!.ObjectIdentifier == "2.5.29.15");
            Assert.IsTrue(keyUsage["critical"]!.Boolean);
            var bits = Rfc.Value.Decode(keyUsage["extnValue"]!.Bytes, "KeyUsage", DecodeOptions.RequireDer);
            CollectionAssert.AreEqual(new[] { "digitalSignature", "keyCertSign" }, bits.NamedBits.ToArray());

            var basicConstraints = extensions.Single(e => e["extnID"]!.ObjectIdentifier == "2.5.29.19");
            var bc = Rfc.Value.Decode(basicConstraints["extnValue"]!.Bytes, "BasicConstraints");
            Assert.IsTrue(bc["cA"]!.Boolean);
            Assert.IsNull(bc["pathLenConstraint"]);
        }

        [TestMethod]
        public void Certificate_ReEncodedFromTypedValues_IsIdentical()
        {
            using var cert = NewCertificate();
            var schema = Rfc.Value;

            var c = schema.Decode(cert.RawData, "Certificate");

            CollectionAssert.AreEqual(cert.RawData, schema.Encode(c));
            var cer = schema.Encode(c, EncodingRules.Cer);
            CollectionAssert.AreEqual(cert.RawData, schema.Encode(schema.Decode(cer, "Certificate", DecodeOptions.RequireCer)));
        }

        [TestMethod]
        public void KeyUsage_EncodeNamedBits_SameAsDotNet()
        {
            using var cert = NewCertificate();
            var expected = cert.Extensions.OfType<X509KeyUsageExtension>().Single().RawData;

            var encoded = Rfc.Value.Encode("KeyUsage", new[] { "digitalSignature", "keyCertSign" });

            Assert.AreEqual(Hex(expected), Hex(encoded));
            Assert.AreEqual("03 02 02 84", Hex(encoded)); // 6 bits, no trailing zero bits (X.690 11.2.2)
        }

        [TestMethod]
        public void Extension_DefaultFalse_OmittedOnEncode_RejectedInStrictDer()
        {
            var schema = Rfc.Value;

            var encoded = schema.Encode("Extension", Fields(
                ("extnID", "2.5.29.15"),
                ("critical", false),
                ("extnValue", Hex("03 02 07 80"))));
            Assert.AreEqual("30 0B 06 03 55 1D 0F 04 04 03 02 07 80", Hex(encoded));

            // critical FALSE written anyway: fine in BER, not in DER (X.690 11.5).
            var withDefault = Hex("30 0E 06 03 55 1D 0F 01 01 00 04 04 03 02 07 80");
            var lenient = schema.Decode(withDefault, "Extension");
            Assert.IsFalse(lenient["critical"]!.Boolean);
            Assert.IsFalse(lenient["critical"]!.IsDefault);
            Rejected(() => schema.Decode(withDefault, "Extension", DecodeOptions.RequireDer), "DEFAULT must not be encoded (11.5)");

            var absent = schema.Decode(encoded, "Extension", DecodeOptions.RequireDer);
            Assert.IsTrue(absent["critical"]!.IsDefault);
            Assert.IsFalse(absent["critical"]!.Boolean);
        }

        [TestMethod]
        public void Validity_FromChoices()
        {
            var schema = Rfc.Value;
            var notBefore = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var notAfter = new DateTimeOffset(2060, 1, 1, 0, 0, 0, TimeSpan.Zero);

            var encoded = schema.Encode("Validity", Fields(
                ("notBefore", new Asn1Choice("utcTime", notBefore)),
                ("notAfter", new Asn1Choice("generalTime", notAfter))));

            var validity = schema.Decode(encoded, "Validity", DecodeOptions.RequireDer);
            Assert.AreEqual(notBefore, validity["notBefore"]!.Time);
            Assert.AreEqual("generalTime", validity["notAfter"]!.Choice);
            Assert.AreEqual("20600101000000Z", validity["notAfter"]!.Text);
        }

        [TestMethod]
        public void AnyDefinedBy_WithRegisteredTypes()
        {
            var schema = Rfc.Value;
            var ecdsa = new Dictionary<string, Asn1Type>
            {
                ["1.2.840.10045.2.1"] = Asn1Schema.Parse("EC DEFINITIONS ::= BEGIN Curve ::= OBJECT IDENTIFIER END").GetType("Curve"),
            };

            var encoded = schema.Encode("AlgorithmIdentifier", Fields(
                ("algorithm", "1.2.840.10045.2.1"),
                ("parameters", Node.ObjectIdentifier("1.2.840.10045.3.1.7"))));

            var algorithm = schema.Decode(encoded, "AlgorithmIdentifier", definedBy: ecdsa);
            Assert.AreEqual("1.2.840.10045.3.1.7", algorithm["parameters"]!.DefinedValue!.ObjectIdentifier);

            // Without the table, the value stays a node.
            var plain = schema.Decode(encoded, "AlgorithmIdentifier");
            Assert.IsNull(plain["parameters"]!.DefinedValue);
            Assert.AreEqual("1.2.840.10045.3.1.7", ((Node)plain["parameters"]!.Value!).ReadObjectIdentifier());
        }

        // ---------------------------------------------------------------
        // LDAP (RFC 4511), Kerberos (RFC 4120), SNMP (RFC 3416).
        // ---------------------------------------------------------------

        [TestMethod]
        public void Ldap_AnonymousBind()
        {
            var schema = Rfc.Value;
            // messageID 1, bindRequest { version 3, name "", authentication simple "" }
            const string bind = "30 0C 02 01 01 60 07 02 01 03 04 00 80 00";

            var message = schema.Decode(Hex(bind), "LDAPMessage", DecodeOptions.RequireDer);
            Assert.AreEqual(1, message["messageID"]!.Int32);
            Assert.AreEqual("bindRequest", message["protocolOp"]!.Choice);
            var request = message["protocolOp"]!.Chosen!;
            Assert.AreEqual(3, request["version"]!.Int32);
            Assert.AreEqual("simple", request["authentication"]!.Choice);

            var encoded = schema.Encode("LDAPMessage", Fields(
                ("messageID", 1),
                ("protocolOp", new Asn1Choice("bindRequest", Fields(
                    ("version", 3),
                    ("name", Array.Empty<byte>()),
                    ("authentication", new Asn1Choice("simple", Array.Empty<byte>())))))));
            Assert.AreEqual(bind, Hex(encoded));
        }

        [TestMethod]
        public void Ldap_ComponentsOf_AndEnumerated()
        {
            var schema = Rfc.Value;

            // BindResponse ::= [APPLICATION 1] SEQUENCE { COMPONENTS OF LDAPResult, ... }
            var encoded = schema.Encode("BindResponse", Fields(
                ("resultCode", "invalidCredentials"),
                ("matchedDN", Array.Empty<byte>()),
                ("diagnosticMessage", "bad"u8.ToArray())));
            Assert.AreEqual("61 0A 0A 01 31 04 00 04 03 62 61 64", Hex(encoded));

            var response = schema.Decode(encoded, "BindResponse");
            Assert.AreEqual("invalidCredentials", response["resultCode"]!.NamedValue);
            Assert.AreEqual(49, response["resultCode"]!.Int32);
        }

        [TestMethod]
        public void Kerberos_ExplicitTags()
        {
            var schema = Rfc.Value;

            var encoded = schema.Encode("KerberosV5Spec2.EncryptedData", Fields(
                ("etype", 18),
                ("cipher", Hex("AB CD"))));

            Assert.AreEqual("30 0B A0 03 02 01 12 A2 04 04 02 AB CD", Hex(encoded));
            var data = schema.Decode(encoded, "KerberosV5Spec2.EncryptedData", DecodeOptions.RequireDer);
            Assert.AreEqual(18, data["etype"]!.Int32);
            Assert.IsNull(data["kvno"]);
        }

        [TestMethod]
        public void Snmp_ImplicitApplicationTags()
        {
            var schema = Rfc.Value;

            Assert.AreEqual("46 01 05", Hex(schema.Encode("Counter64", 5)));
            Assert.AreEqual("40 04 C0 A8 00 01", Hex(schema.Encode("IpAddress", new byte[] { 192, 168, 0, 1 })));

            var value = schema.Decode(Hex("41 05 00 FF FF FF FF"), "ApplicationSyntax");
            Assert.AreEqual("counter-value", value.Choice);
            Assert.AreEqual(4294967295L, value.Int64);
        }

        // ---------------------------------------------------------------
        // Small modules.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Small = new(() => Asn1Schema.Parse(@"
            T DEFINITIONS IMPLICIT TAGS ::= BEGIN
                S ::= SEQUENCE { v [0] EXPLICIT INTEGER { v1(0), v2(1) } DEFAULT v1, n INTEGER, b [1] BOOLEAN OPTIONAL }
                X ::= SEQUENCE { a INTEGER, ..., z BOOLEAN OPTIONAL }
                C ::= CHOICE { a [0] INTEGER, b [1] BOOLEAN, ... }
                SetOfChoice ::= SET OF CHOICE { s [0] SEQUENCE { }, i [1] INTEGER }
                Set ::= SET { i [1] INTEGER, s [0] SEQUENCE { } }
                Strings ::= SEQUENCE { p PrintableString, u UTF8String, o OCTET STRING OPTIONAL }
                Ints ::= SEQUENCE OF INTEGER
                A ::= SEQUENCE { attrs [0] SET OF INTEGER }
                Flags ::= BIT STRING { a(0), b(1), c(2) }
                SizedFlags ::= BIT STRING { a(0), b(1), c(2) } (SIZE (8))
                When ::= SEQUENCE { t GeneralizedTime }
            END"));

        [TestMethod]
        public void Default_NamedNumber_OmittedOnEncode()
        {
            var schema = Small.Value;

            Assert.AreEqual("30 03 02 01 05", Hex(schema.Encode("S", Fields(("v", "v1"), ("n", 5)))));
            Assert.AreEqual("30 03 02 01 05", Hex(schema.Encode("S", Fields(("v", 0), ("n", 5)))));
            Assert.AreEqual("30 08 A0 03 02 01 01 02 01 05", Hex(schema.Encode("S", Fields(("v", "v2"), ("n", 5)))));

            var decoded = schema.Decode(Hex("30 03 02 01 05"), "S");
            Assert.IsTrue(decoded["v"]!.IsDefault);
            Assert.AreEqual("v1", decoded["v"]!.NamedValue);
            Assert.IsNull(decoded["b"]);
        }

        [TestMethod]
        public void Strict_ImplicitlyTaggedContents_AreChecked()
        {
            var schema = Small.Value;
            // b [1] IMPLICIT BOOLEAN written 0x01: the decoder alone can't know it is a BOOLEAN.
            var data = Hex("30 06 02 01 05 81 01 01");

            Assert.IsTrue(schema.Decode(data, "S")["b"]!.Boolean);
            Decoder.Decode(data, DecodeOptions.RequireDer);
            Rejected(() => schema.Decode(data, "S", DecodeOptions.RequireDer), "S.b: Not valid DER: BOOLEAN TRUE must be 0xFF");
        }

        [TestMethod]
        public void Strict_SetOfAndSet_Order()
        {
            var schema = Small.Value;
            var tagOrder = Hex("31 05 A0 00 81 01 01");
            var encodingOrder = Hex("31 05 81 01 01 A0 00");

            // Without the schema both are accepted.
            Decoder.Decode(tagOrder, DecodeOptions.RequireDer);
            Decoder.Decode(encodingOrder, DecodeOptions.RequireDer);

            // SET OF: encoding order; SET: tag order.
            schema.Decode(encodingOrder, "SetOfChoice", DecodeOptions.RequireDer);
            Rejected(() => schema.Decode(tagOrder, "SetOfChoice", DecodeOptions.RequireDer), "order of their encodings (11.6)");
            schema.Decode(tagOrder, "Set", DecodeOptions.RequireDer);
            Rejected(() => schema.Decode(encodingOrder, "Set", DecodeOptions.RequireDer), "tag order (10.3)");

            // The encoder writes them in the right order.
            Assert.AreEqual(Hex(encodingOrder), Hex(schema.Encode("SetOfChoice", new object[] { new Asn1Choice("s", Fields()), new Asn1Choice("i", 1) })));
            Assert.AreEqual(Hex(tagOrder), Hex(schema.Encode("Set", Fields(("i", 1), ("s", Fields())))));
        }

        [TestMethod]
        public void Strict_ImplicitSetOf_IsSorted()
        {
            // As CMS signedAttrs [0] IMPLICIT SET OF: only the schema knows it is a SET OF.
            var schema = Small.Value;
            var unsorted = Hex("30 08 A0 06 02 01 02 02 01 01");

            Decoder.Decode(unsorted, DecodeOptions.RequireDer);
            Rejected(() => schema.Decode(unsorted, "A", DecodeOptions.RequireDer), "A.attrs[1]: Not valid DER: SET OF components must be in the order of their encodings");

            var encoded = schema.Encode("A", Fields(("attrs", new[] { 2, 1 })));
            Assert.AreEqual("30 08 A0 06 02 01 01 02 01 02", Hex(encoded));
            schema.Decode(encoded, "A", DecodeOptions.RequireDer);
        }

        [TestMethod]
        public void Strict_NamedBits_NoTrailingZeros()
        {
            var schema = Small.Value;

            // KeyUsage-like: bits a and b, written with 7 bits instead of 2 (X.690 11.2.2).
            Rejected(() => schema.Decode(Hex("03 02 01 C0"), "Flags", DecodeOptions.RequireDer), "must not end with zero bits (11.2.2)");
            Assert.AreEqual("11", schema.Decode(Hex("03 02 01 C0"), "Flags").Bits.ToString().Substring(0, 2));
            CollectionAssert.AreEqual(new[] { "a", "b" }, schema.Decode(Hex("03 02 06 C0"), "Flags", DecodeOptions.RequireDer).NamedBits.ToArray());
            schema.Decode(Hex("03 01 00"), "Flags", DecodeOptions.RequireDer);

            // With a SIZE constraint, trailing zero bits can be needed: not checked.
            schema.Decode(Hex("03 02 00 C0"), "SizedFlags", DecodeOptions.RequireDer);

            Rejected(() => Rfc.Value.Decode(Hex("03 02 01 84"), "KeyUsage", DecodeOptions.RequireDer), "11.2.2");
            Rfc.Value.Decode(Hex("03 02 02 84"), "KeyUsage", DecodeOptions.RequireDer);
        }

        [TestMethod]
        public void Encode_DateTimeWithoutKind_IsUtc()
        {
            var encoded = Small.Value.Encode("When", Fields(("t", new DateTime(2026, 1, 1, 12, 0, 0))));

            Assert.AreEqual("20260101120000Z", Small.Value.Decode(encoded, "When")["t"]!.Text);
        }

        [TestMethod]
        public void Extensible_UnknownComponentsAndAlternatives_AreKept()
        {
            var schema = Small.Value;

            // X with a component from a later version (an OCTET STRING after z).
            var later = Hex("30 09 02 01 01 01 01 FF 04 01 AA");
            var x = schema.Decode(later, "X");
            Assert.IsTrue(x["z"]!.Boolean);
            Assert.AreEqual(1, x.UnknownExtensions.Count);
            CollectionAssert.AreEqual(later, schema.Encode(x));

            // C with an alternative from a later version.
            var c = schema.Decode(Hex("82 01 07"), "C");
            Assert.IsNull(c.Choice);
            Assert.AreEqual("82 01 07", Hex(schema.Encode(c)));
        }

        [TestMethod]
        public void Errors_NameThePath()
        {
            var schema = Small.Value;

            Rejected(() => schema.Decode(Hex("30 03 01 01 FF"), "S"), "S: component n (INTEGER) expected, found [UNIVERSAL 1]");
            Rejected(() => schema.Decode(Hex("30 00"), "S"), "S: component n (INTEGER) is missing");
            Rejected(() => schema.Decode(Hex("30 06 02 01 05 02 01 06"), "S"), "S: unexpected [UNIVERSAL 2] after the last component");
            Rejected(() => schema.Decode(Hex("02 01 05"), "S"), "S: expected [UNIVERSAL 16]");
            Rejected(() => schema.Decode(Hex("30 06 13 01 61 0C 01 FF"), "Strings"), "Strings.u: Invalid Utf8String");
            Rejected(() => schema.Decode(Hex("83 01 07"), "SetOfChoice"), "expected [UNIVERSAL 17]");
            Rejected(() => schema.Decode(Hex("30 03 02 01 05 05 00"), "S"), "2 values");
        }

        [TestMethod]
        public void Encode_InvalidValues()
        {
            var schema = Small.Value;

            Assert.ThrowsException<ArgumentException>(() => schema.Encode("S", Fields(("v", "v9"), ("n", 1))));
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("S", Fields(("v", 1))));            // n missing
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("S", Fields(("n", 1), ("zz", 1)))); // unknown field
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("S", Fields(("n", "five"))));
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("C", new Asn1Choice("nope", 1)));
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("Strings", Fields(("p", "a@b"), ("u", "x"))));
            var ex = Assert.ThrowsException<ArgumentException>(() => schema.Encode("Ints", new object[] { 1, "two" }));
            StringAssert.Contains(ex.Message, "Ints[1]");
        }

        [TestMethod]
        public void Encode_SequenceOf_AndStrings()
        {
            var schema = Small.Value;

            Assert.AreEqual("30 06 02 01 01 02 01 02", Hex(schema.Encode("Ints", new[] { 1, 2 })));
            var strings = schema.Decode(schema.Encode("Strings", Fields(("p", "Hi"), ("u", "città"))), "Strings");
            Assert.AreEqual("Hi", strings["p"]!.Text);
            Assert.AreEqual("città", strings["u"]!.Text);
            Assert.IsNull(strings["o"]);
            Assert.ThrowsException<InvalidOperationException>(() => strings["p"]!.Integer);
        }
    }
}
