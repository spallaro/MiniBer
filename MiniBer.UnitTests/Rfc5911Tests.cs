using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// The ASN.1 modules of RFC 5911 (CMS and S/MIME with information objects), as they are
    /// published, with those of RFC 5912 and RFC 6268: the three RFCs together are complete, and
    /// are read without a single diagnostic. And the 1988 module of RFC 5083.
    /// </summary>
    [TestClass]
    public sealed class Rfc5911Tests
    {
        private const string ContentInfo = "CryptographicMessageSyntax-2010.ContentInfo";

        private static string[] Files(string folder) => Directory
            .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules", folder), "*.asn")
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        private static readonly Lazy<Asn1Schema> Schema = new(() =>
            Asn1Schema.Parse(Files("Rfc5911").Concat(Files("Rfc5912")).Concat(Files("Rfc6268")).Select(File.ReadAllText)));

        [TestMethod]
        public void TheThreeRfcsTogether_AreReadWithoutDiagnostics()
        {
            var schema = Schema.Value;
            Assert.AreEqual(34, schema.Modules.Count);
            Assert.AreEqual(0, schema.Diagnostics.Count, string.Join("\n", schema.Diagnostics));
            Assert.AreEqual(546, schema.Modules.Sum(m => m.Types.Count));
            Assert.AreEqual(42, schema.Modules.Sum(m => m.Classes.Count));
            Assert.AreEqual(288, schema.Modules.Sum(m => m.Objects.Count));
            Assert.AreEqual(144, schema.Modules.Sum(m => m.ObjectSets.Count));

            // Every import is from a module that is there.
            foreach (var module in schema.Modules)
            {
                foreach (var import in module.Imports)
                {
                    Assert.IsNotNull(schema.GetModule(import.Value), $"{module.Name}: {import.Key} FROM {import.Value}");
                }
            }

            foreach (var file in Files("Rfc5911"))
            {
                Assert.AreEqual(1, Asn1Schema.Parse(File.ReadAllText(file)).Modules.Count, file);
            }
        }

        [TestMethod]
        public void ImportsByTheIdentifierOfTheModule()
        {
            // ERS imports from "PKIX-CommonTypes" and "CryptographicMessageSyntax2004", names no module
            // has, with the identifiers of PKIX-CommonTypes-2009 and CryptographicMessageSyntax-2009.
            var ers = Schema.Value.GetModule("ERS")!;
            Assert.AreEqual("PKIX-CommonTypes-2009", ers.Imports["ATTRIBUTE"]);
            Assert.AreEqual("CryptographicMessageSyntax-2009", ers.Imports["ContentInfo"]);
            Assert.AreEqual("EnrollmentMessageSyntax-2009", Schema.Value.GetModule("SMIMESymmetricKeyDistribution-2009")!.Imports["CMC-CONTROL"]);

            // The attribute of ERS is of the class it imports that way.
            Assert.AreSame(Schema.Value.GetClass("PKIX-CommonTypes-2009.ATTRIBUTE"), Schema.Value.GetObject("aa-er-Internal").Class);
        }

        [TestMethod]
        public void SignedMessage_WithAllTheModules()
        {
            var schema = Schema.Value;
            byte[] der = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "SignedCms.der"));
            var message = schema.Decode(der, ContentInfo, DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            var signed = message["content"]!.DefinedValue!;

            // The sets of algorithms are now those of RFC 5911. That of the digests lists none (they are
            // in a comment), and can have any: the parameters of an algorithm are not looked into.
            var digests = schema.GetObjectSet("CryptographicMessageSyntax-2010.DigestAlgorithmSet");
            Assert.AreEqual(0, digests.Objects.Count);
            Assert.IsTrue(digests.IsExtensible);
            Assert.AreEqual("2.16.840.1.101.3.4.2.1", signed["digestAlgorithms"]!.Items[0]["algorithm"]!.ObjectIdentifier);
            Assert.IsNull(signed["digestAlgorithms"]!.Items[0]["parameters"]);

            var attributes = signed["signerInfos"]!.Items[0]["signedAttrs"]!.Items
                .ToDictionary(a => a["attrType"]!.ObjectIdentifier, a => a["attrValues"]!.Items[0].DefinedValue);
            Assert.AreEqual("1.2.840.113549.1.7.1", attributes["1.2.840.113549.1.9.3"]!.ObjectIdentifier);
            Assert.AreEqual(32, attributes["1.2.840.113549.1.9.4"]!.Bytes.Length);

            CollectionAssert.AreEqual(der, schema.Encode(message));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromJson(schema.ToJson(message), ContentInfo)));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(schema.ToXml(message), ContentInfo)));
        }

        [TestMethod]
        public void Rfc5083_AuthEnvelopedData_WithThe1988Modules()
        {
            // The module of RFC 5083 is in the 1988 syntax, and imports from the CMS module of RFC 5652.
            string folder = Path.Combine(AppContext.BaseDirectory, "Asn1Modules");
            var schema = Asn1Schema.Parse(Files("Rfc5083")
                .Concat(Arr.Of("CryptographicMessageSyntax2004", "PKIX1Explicit88", "PKIX1Implicit88", "AttributeCertificateVersion1").Select(n => Path.Combine(folder, n + ".asn")))
                .Select(File.ReadAllText));

            var data = schema.GetType("CMS-AuthEnvelopedData-2007.AuthEnvelopedData");
            Assert.AreEqual(Asn1TypeKind.Sequence, data.Kind);
            CollectionAssert.AreEqual(
                Arr.Of("version", "originatorInfo", "recipientInfos", "authEncryptedContentInfo", "authAttrs", "mac", "unauthAttrs"),
                data.Components.Select(c => c.Name).ToArray());
            Assert.AreSame(
                schema.GetType("CryptographicMessageSyntax2004.EncryptedContentInfo"),
                data.Components[3].Type.Resolve());
            Assert.AreEqual("1.2.840.113549.1.9.16.1.23", schema.GetValue("id-ct-authEnvelopedData").Value.ObjectIdentifier);
            Assert.IsTrue(schema.Diagnostics.All(d => d.Message.StartsWith("Module PKIXAttributeCertificate is not given", StringComparison.Ordinal)));
        }

        [TestMethod]
        public void GeneratedClasses_OfTheModulesOfRfc5911()
        {
            // The modules are given to the generator too: an attribute of S/MIME, built and read back.
            var capability = new Generated.SecureMimeMessageV3dot12009.SMIMEEncryptionKeyPreference
            {
                SubjectAltKeyIdentifier = [1, 2, 3],
            };
            var back = Generated.SecureMimeMessageV3dot12009.SMIMEEncryptionKeyPreference.Decode(capability.Encode(), DecodeOptions.RequireDer);
            CollectionAssert.AreEqual(capability.SubjectAltKeyIdentifier, back.SubjectAltKeyIdentifier);
        }
    }
}
