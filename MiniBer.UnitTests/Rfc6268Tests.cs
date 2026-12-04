using System.Text;
using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// The ASN.1 modules of RFC 6268 (CMS with information objects), as they are published, with
    /// those of RFC 5912 they import from: read together, used to decode a signed message made by
    /// OpenSSL (TestData/SignedCms.der), and given to the generator.
    /// </summary>
    [TestClass]
    public sealed class Rfc6268Tests
    {
        private const string ContentInfo = "CryptographicMessageSyntax-2010.ContentInfo";

        private static string[] Files(string folder) => Directory
            .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules", folder), "*.asn")
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        private static readonly Lazy<Asn1Schema> Schema = new(() =>
            Asn1Schema.Parse(Files("Rfc5912").Concat(Files("Rfc6268")).Select(File.ReadAllText)));

        private static byte[] SignedCms() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "SignedCms.der"));

        [TestMethod]
        public void Modules_AreReadTogether_AndEachAlone()
        {
            var schema = Schema.Value;
            Assert.AreEqual(24, schema.Modules.Count);
            Assert.AreEqual(9, Files("Rfc6268").Length);
            foreach (var file in Files("Rfc6268"))
            {
                Assert.AreEqual(1, Asn1Schema.Parse(File.ReadAllText(file)).Modules.Count, file);
            }

            // What is reported: the modules of RFC 5911 and 5083 that are not given, what comes from
            // them, and the sets of values of a type. Nothing else.
            foreach (string message in schema.Diagnostics.Select(d => d.Message))
            {
                Assert.IsTrue(
                    (message.StartsWith("Module ", StringComparison.Ordinal) && message.Contains(" is not given")) ||
                    message.Contains(" is not available: left out of the object set") ||
                    message.StartsWith("Information object (set) ", StringComparison.Ordinal),
                    message);
            }
        }

        [TestMethod]
        public void SignedMessage_IsDecodedWithTheTypesTheModulesGive()
        {
            var schema = Schema.Value;
            byte[] der = SignedCms();
            var message = schema.Decode(der, ContentInfo, DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);

            // The content: found to be a SignedData by its content type.
            Assert.AreEqual("1.2.840.113549.1.7.2", message["contentType"]!.ObjectIdentifier);
            var signed = message["content"]!.DefinedValue!;
            Assert.AreEqual(Asn1TypeKind.Sequence, signed.Kind);
            Assert.AreEqual("v1", signed["version"]!.NamedValue);
            Assert.AreEqual("Hello, CMS", Encoding.ASCII.GetString(signed["encapContentInfo"]!["eContent"]!.Bytes));

            // The certificate inside, with the modules of RFC 5912: names and extensions by their identifiers.
            var certificate = signed["certificates"]!.Items[0].Chosen!["toBeSigned"]!;
            var name = certificate["subject"]!.Chosen!.Items.Select(rdn => rdn.Items[0]["value"]!.DefinedValue!).ToList();
            Assert.AreEqual("IT", name[0].Text);
            Assert.AreEqual("MiniBer CMS Test", name[2].Text);
            var basicConstraints = certificate["extensions"]!.Items.Single(e => e["extnID"]!.ObjectIdentifier == "2.5.29.19");
            Assert.IsTrue(basicConstraints["extnValue"]!.DefinedValue!["cA"]!.Boolean);

            // The signed attributes: content type, signing time, message digest.
            var attributes = signed["signerInfos"]!.Items[0]["signedAttrs"]!.Items
                .ToDictionary(a => a["attrType"]!.ObjectIdentifier, a => a["attrValues"]!.Items[0].DefinedValue);
            Assert.AreEqual("1.2.840.113549.1.7.1", attributes["1.2.840.113549.1.9.3"]!.ObjectIdentifier);
            Assert.AreEqual(2026, attributes["1.2.840.113549.1.9.5"]!.Time.Year);
            Assert.AreEqual(32, attributes["1.2.840.113549.1.9.4"]!.Bytes.Length);
            Assert.IsNull(attributes["1.2.840.113549.1.9.15"]); // S/MIME capabilities: of a module that is not given

            // Encoded again, also through JSON and XML: the message, byte for byte.
            CollectionAssert.AreEqual(der, schema.Encode(message));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromJson(schema.ToJson(message), ContentInfo)));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(schema.ToXml(message), ContentInfo)));
        }

        [TestMethod]
        public void GeneratedClasses_DecodeAndEncodeTheMessage()
        {
            byte[] der = SignedCms();
            var message = Generated.CryptographicMessageSyntax2010.ContentInfo.Decode(der, DecodeOptions.RequireDer);
            Assert.AreEqual("1.2.840.113549.1.7.2", message.ContentType);
            CollectionAssert.AreEqual(der, message.Encode());

            // The content is a node, and one more property has it decoded: found to be a SignedData.
            var signed = (Generated.CryptographicMessageSyntax2010.SignedData)message.ContentDecoded!;
            Assert.AreEqual(1, signed.SignerInfos.Count);
            Assert.AreEqual("Hello, CMS", Encoding.ASCII.GetString(signed.EncapContentInfo.EContent!));

            // The values of the signed attributes: the content type is an OBJECT IDENTIFIER.
            var contentType = signed.SignerInfos[0].SignedAttrs!.Single(a => a.AttrType == "1.2.840.113549.1.9.3");
            Assert.AreEqual("1.2.840.113549.1.7.1", contentType.AttrValuesDecoded![0]);

            // The class of the type reads the node too, as before.
            var again = Generated.CryptographicMessageSyntax2010.SignedData.Decode(Encoder.Encode(message.Content, EncodingRules.Der));
            Assert.AreEqual(1, again.SignerInfos.Count);
        }
    }
}
