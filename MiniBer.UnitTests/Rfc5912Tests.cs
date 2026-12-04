using System.Numerics;
using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// The ASN.1 modules of RFC 5912 (PKIX with information objects, parameterized types and table
    /// constraints), as they are published: read together, used to decode a certificate, and given
    /// to the generator.
    /// </summary>
    [TestClass]
    public sealed class Rfc5912Tests
    {
        private static string[] Files() => Directory
            .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules", "Rfc5912"), "*.asn")
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        private static readonly Lazy<Asn1Schema> Schema = new(() => Asn1Schema.Parse(Files().Select(File.ReadAllText)));

        [TestMethod]
        public void Modules_AreReadTogether_AndEachAlone()
        {
            var schema = Schema.Value;
            Assert.AreEqual(15, schema.Modules.Count);
            Assert.AreEqual(299, schema.Modules.Sum(m => m.Types.Count));
            Assert.AreEqual(28, schema.Modules.Sum(m => m.Classes.Count));
            Assert.AreEqual(175, schema.Modules.Sum(m => m.Objects.Count));
            Assert.AreEqual(61, schema.Modules.Sum(m => m.ObjectSets.Count));

            // What is reported: the modules of RFC 5911 that are not given, and the objects and the
            // object sets of their classes. Nothing else.
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.AreEqual(6, messages.Count(m => m.StartsWith("Module CryptographicMessageSyntax", StringComparison.Ordinal)), string.Join("\n", messages));
            Assert.AreEqual(3, messages.Count(m => m.Contains(" is not available: left out of the object set ")), string.Join("\n", messages));
            Assert.AreEqual(2, messages.Count(m => m.StartsWith("Information object (set) ", StringComparison.Ordinal)), string.Join("\n", messages));
            Assert.AreEqual(11, messages.Count, string.Join("\n", messages));

            // The sets of values of SCVP are types: OBJECT IDENTIFIER with the set as a constraint.
            var checks = schema.GetType("SCVP-2009.CertCheckSet");
            Assert.AreEqual(Asn1TypeKind.ObjectIdentifier, checks.Kind);
            StringAssert.StartsWith(checks.Constraint, "(id-stc-build-pkc-path |");

            foreach (var file in Files())
            {
                Assert.AreEqual(1, Asn1Schema.Parse(File.ReadAllText(file)).Modules.Count, file);
            }
        }

        [TestMethod]
        public void WhatTheModulesUse_IsUnderstood()
        {
            var schema = Schema.Value;

            // A name imported through a module that imports it in turn.
            Assert.AreEqual("PKIX-X400Address-2009", schema.GetModule("PKIX1Implicit-2009")!.Imports["ORAddress"]);

            // AlgorithmIdentifier{SIGNATURE-ALGORITHM, {SignatureAlgorithms}}: a class as a parameter.
            var signature = schema.GetType("PKIX1Explicit-2009.TBSCertificate").Components.Single(c => c.Name == "signature").Type.Resolve()!;
            Assert.AreEqual(Asn1TypeKind.Sequence, signature.Kind);
            Assert.AreEqual("SIGNATURE-ALGORITHM.&id", signature.Components[0].Type.ToString());
            Assert.AreSame(schema.GetObjectSet("PKIX1Explicit-2009.SignatureAlgorithms"), signature.Components[1].Type.ObjectSet);

            // Sets made of other sets, of other modules, and of what objects give for a field.
            var algorithms = schema.GetObjectSet("PKIX1Explicit-2009.SignatureAlgorithms");
            Assert.AreEqual(12, algorithms.Objects.Count);
            Assert.IsTrue(algorithms.IsExtensible);
            Assert.AreEqual("sa-rsaWithSHA1", algorithms.Find("id", "1.2.840.113549.1.1.5")!.Name);
            Assert.AreEqual(18, schema.GetObjectSet("PKIX1Implicit-2009.CertExtensions").Objects.Count);
            Assert.AreEqual(11, schema.GetObjectSet("PKIXAlgs-2009.SMimeCaps").Objects.Count);

            // OTHER-NAME ::= TYPE-IDENTIFIER, and INSTANCE OF it.
            Assert.AreSame(schema.GetClass("TYPE-IDENTIFIER"), schema.GetClass("PKIX1Implicit-2009.OTHER-NAME"));
            var otherName = schema.GetType("PKIX1Implicit-2009.GeneralName").Components.Single(c => c.Name == "otherName").Type.Resolve()!;
            Assert.AreEqual(Asn1TypeKind.Sequence, otherName.Kind);
            Assert.AreEqual("type-id", otherName.Components[0].Name);
        }

        [TestMethod]
        public void Certificate_IsDecodedWithTheTypesTheModulesGive()
        {
            var schema = Schema.Value;
            byte[] der = TestCertificates.SelfSignedDer();
            var certificate = schema.Decode(der, "PKIX1Explicit-2009.Certificate", DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            var tbs = certificate["toBeSigned"]!;
            Assert.AreEqual(BigInteger.Parse("4779522375407184334"), tbs["serialNumber"]!.Integer);

            // The names: each attribute with the type of its object.
            var issuer = tbs["issuer"]!.Chosen!.Items;
            CollectionAssert.AreEqual(
                Arr.Of("2.5.4.6", "2.5.4.10", "2.5.4.3"),
                issuer.Select(rdn => rdn.Items[0]["type"]!.ObjectIdentifier).ToArray());
            CollectionAssert.AreEqual(
                Arr.Of("IT", "MiniBer", "MiniBer Test"),
                issuer.Select(rdn => rdn.Items[0]["value"]!.DefinedValue!.Text).ToArray());

            // The parameters of the public key algorithm; those of the signature stay a node, because
            // the modules don't list sha256WithRSAEncryption in SignatureAlgorithms, which is extensible.
            Assert.AreEqual(Asn1TypeKind.Null, tbs["subjectPublicKeyInfo"]!["algorithm"]!["parameters"]!.DefinedValue!.Kind);
            Assert.IsNull(tbs["signature"]!["parameters"]!.DefinedValue);
            Assert.IsNotNull(schema.GetObject("sa-sha256WithRSAEncryption"));

            // The extensions: the value in each OCTET STRING.
            var extensions = tbs["extensions"]!.Items;
            Assert.AreEqual("2.5.29.19", extensions[0]["extnID"]!.ObjectIdentifier);
            Assert.IsTrue(extensions[0]["extnValue"]!.DefinedValue!["cA"]!.Boolean);
            CollectionAssert.AreEqual(Arr.Of("digitalSignature", "keyCertSign"), extensions[1]["extnValue"]!.DefinedValue!.NamedBits.ToArray());

            // Encoded again, also through JSON and XML: the certificate, byte for byte.
            CollectionAssert.AreEqual(der, schema.Encode(certificate));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromJson(schema.ToJson(certificate), "PKIX1Explicit-2009.Certificate")));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(schema.ToXml(certificate), "PKIX1Explicit-2009.Certificate")));
        }

        [TestMethod]
        public void GeneratedClasses_DecodeAndEncodeTheCertificate()
        {
            // The modules are given to the generator too: the classes compile, and read the certificate.
            byte[] der = TestCertificates.SelfSignedDer();
            var certificate = Generated.PKIX1Explicit2009.PKIX1Explicit2009Module.DecodeCertificate(der, DecodeOptions.RequireDer);
            Assert.AreEqual(BigInteger.Parse("4779522375407184334"), certificate.ToBeSigned.SerialNumber);
            Assert.AreEqual(2, certificate.ToBeSigned.Extensions!.Count);
            Assert.AreEqual("2.5.29.19", certificate.ToBeSigned.Extensions[0].ExtnID);
            CollectionAssert.AreEqual(der, Generated.PKIX1Explicit2009.PKIX1Explicit2009Module.EncodeCertificate(certificate));

            // The values found with the object sets, as the classes of their types.
            var basicConstraints = (Generated.PKIX1Implicit2009.BasicConstraints)certificate.ToBeSigned.Extensions[0].ExtnValueDecoded!;
            Assert.IsTrue(basicConstraints.CA);
            var keyUsage = (Generated.PKIX1Implicit2009.KeyUsage)certificate.ToBeSigned.Extensions[1].ExtnValueDecoded!;
            Assert.AreEqual(Generated.PKIX1Implicit2009.KeyUsage.DigitalSignature | Generated.PKIX1Implicit2009.KeyUsage.KeyCertSign, keyUsage);
            Assert.IsInstanceOfType<Schema.Asn1Null>(certificate.ToBeSigned.SubjectPublicKeyInfo.Algorithm.ParametersDecoded);
            Assert.IsNull(certificate.AlgorithmIdentifier.ParametersDecoded); // not in the object set: see above
        }
    }
}
