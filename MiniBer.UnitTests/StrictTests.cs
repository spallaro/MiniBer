using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Tests for DecodeOptions.RequireDer and DecodeOptions.RequireCer (version 1.3.0).
    /// </summary>
    [TestClass]
    public sealed class StrictTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static Nodes Der(byte[] data) => Decoder.Decode(data, DecodeOptions.RequireDer);

        private static Nodes Cer(byte[] data) => Decoder.Decode(data, DecodeOptions.RequireCer);

        private static void Rejected(Action action, string? messagePart = null)
        {
            try
            {
                action();
            }
            catch (Asn1ParseException ex)
            {
                if (messagePart != null)
                {
                    StringAssert.Contains(ex.Message, messagePart);
                }
                return;
            }
            Assert.Fail("Asn1ParseException expected.");
        }

        private static byte[] Repeat(byte value, int count) => Enumerable.Repeat(value, count).ToArray();

        // ---------------------------------------------------------------
        // DER: invalid data.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("02 02 00 7F", "minimum number of octets (8.3.2)")]
        [DataRow("02 02 FF 80", "minimum number of octets (8.3.2)")]
        [DataRow("0A 02 00 01", "minimum number of octets (8.3.2)")]
        [DataRow("02 00", "at least one contents octet")]
        [DataRow("04 81 03 41 42 43", "minimum number of octets (10.1)")]
        [DataRow("30 80 02 01 01 00 00", "definite form (10.1)")]
        [DataRow("01 02 FF 00", "one contents octet")]
        [DataRow("01 01 01", "0xFF")]
        [DataRow("05 01 00", "NULL")]
        [DataRow("24 04 04 02 61 62", "primitive form (10.2)")]
        [DataRow("03 02 07 81", "unused bits")]
        [DataRow("03 01 01", "unused bits")]
        [DataRow("17 0B 39 39 31 32 33 31 32 33 35 39 5A", "UTCTime")]                                // 9912312359Z: no seconds
        [DataRow("18 12 32 30 32 36 30 31 31 35 31 30 33 30 34 35 2E 31 30 5A", "GeneralizedTime")] // .10Z: trailing zero
        [DataRow("18 11 32 30 32 36 30 31 31 35 31 30 33 30 34 35 2C 31 5A", "GeneralizedTime")]    // ,1Z: comma
        [DataRow("18 0E 32 30 32 36 30 31 31 35 31 30 33 30 34 35", "GeneralizedTime")]             // no Z
        [DataRow("18 0B 32 30 32 36 30 31 31 35 31 30 5A", "GeneralizedTime")]                      // no minutes and seconds
        [DataRow("18 0F 32 30 32 36 31 33 31 35 31 30 33 30 34 35 5A", "Invalid time value")]       // month 13
        [DataRow("1F 05 00", "single identifier octet")]
        [DataRow("9F 80 20 00", "leading 0x80")]
        [DataRow("22 03 02 01 01", "primitive form")]
        [DataRow("10 00", "constructed form")]
        [DataRow("31 06 02 01 05 01 01 FF", "SET components")]
        [DataRow("06 03 2A 80 01", "leading 0x80")]                 // padded subidentifier
        [DataRow("06 02 2A 86", "ends inside a subidentifier")]
        [DataRow("06 00", "at least 1 content octet")]
        [DataRow("0D 02 80 01", "leading 0x80")]                    // RELATIVE-OID
        [DataRow("30 02 00 00", "end-of-contents")]                 // stray end-of-contents
        public void Der_Invalid(string hex, string reason)
        {
            Rejected(() => Der(Hex(hex)), reason);
        }

        [TestMethod]
        [DataRow("02 02 00 7F")]
        [DataRow("04 81 03 41 42 43")]
        [DataRow("30 80 02 01 01 00 00")]
        [DataRow("01 01 01")]
        [DataRow("24 04 04 02 61 62")]
        [DataRow("1F 05 00")]
        [DataRow("31 06 02 01 05 01 01 FF")]
        public void Der_InvalidButValidBer_LenientDecoderAccepts(string hex)
        {
            Assert.AreEqual(1, Decoder.Decode(Hex(hex)).Count);
        }

        [TestMethod]
        public void Der_NonMinimalLength_WithLeadingZero()
        {
            Rejected(() => Der([0x04, 0x82, 0x00, 0x80, .. new byte[128]]), "minimum number of octets");
        }

        [TestMethod]
        public void Der_ErrorNamesRulesAndOffset()
        {
            Rejected(() => Der(Hex("30 06 01 01 FF 01 01 01")), "Not valid DER: BOOLEAN TRUE must be 0xFF, found 0x01 (11.1) (offset 5)");
        }

        // ---------------------------------------------------------------
        // DER: valid data.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("30 07 02 01 09 04 02 48 69")]
        [DataRow("02 01 00")]
        [DataRow("02 02 00 80")]
        [DataRow("02 01 80")]
        [DataRow("02 02 FF 7F")]
        [DataRow("01 01 FF 01 01 00")]
        [DataRow("05 00")]
        [DataRow("03 01 00")]
        [DataRow("03 04 06 6E 5D C0")]
        [DataRow("17 0D 39 39 31 32 33 31 32 33 35 39 35 39 5A")]                   // 991231235959Z
        [DataRow("18 0F 32 30 32 36 30 31 31 35 31 30 33 30 34 35 5A")]             // 20260115103045Z
        [DataRow("18 12 32 30 32 36 30 31 31 35 31 30 33 30 34 35 2E 31 32 5A")]    // 20260115103045.12Z
        [DataRow("9F 1F 00")]                                                       // tag 31: long form needed
        [DataRow("31 06 01 01 FF 02 01 05")]                                        // SET, tag order
        [DataRow("31 0A 02 01 01 02 01 02 02 02 01 2C")]                            // SET OF, encoding order
        [DataRow("31 05 81 01 01 A0 00")]                                           // encoding order ([1] before [0])
        [DataRow("31 05 A0 00 81 01 01")]                                           // tag order ([0] before [1])
        [DataRow("31 06 02 01 01 02 01 01")]                                        // SET OF with equal elements
        [DataRow("80 02 00 7F")]                                                    // implicit tag: contents not checked
        public void Der_Valid(string hex)
        {
            Assert.IsTrue(Der(Hex(hex)).Count > 0);
        }

        [TestMethod]
        public void Der_EncoderOutputIsValid()
        {
            var node = Node.Sequence(
                Node.Boolean(true),
                Node.Integer(-129),
                Node.Null(),
                Node.BitString([0xA0], unusedBits: 5),
                Node.OctetString(new byte[3000]),
                Node.ObjectIdentifier("1.2.840.113549.1.1.11"),
                Node.Utf8String("città"),
                Node.UtcTime(DateTimeOffset.UtcNow),
                Node.GeneralizedTime(new DateTimeOffset(2026, 11, 28, 18, 5, 9, 250, TimeSpan.Zero)),
                Node.SetOf(Node.Integer(300), Node.Integer(1)),
                Node.Set(Node.Integer(1).Implicit(Tag.Context(1)), Node.Boolean(false)));

            Der(Encoder.Encode(node, EncodingRules.Der));
            Rejected(() => Der(Encoder.Encode(node, EncodingRules.Cer)), "definite form");
        }

        [TestMethod]
        public void X509Certificate_IsDer_ItsCerIsCer()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=MiniBer Test, O=MiniBer, C=IT", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

            var nodes = Der(cert.RawData);
            var cer = Encoder.Encode(nodes, EncodingRules.Cer);

            Cer(cer);
            Rejected(() => Cer(cert.RawData), "indefinite length form (9.1)");
            Rejected(() => Der(cer), "definite form (10.1)");
        }

        // ---------------------------------------------------------------
        // CER.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("30 80 02 01 01 00 00")]   // listed as invalid in DATA.md, but valid CER
        [DataRow("30 80 00 00")]
        [DataRow("02 01 05")]
        [DataRow("04 02 61 62")]
        [DataRow("31 80 01 01 FF 02 01 05 00 00")]
        public void Cer_Valid(string hex)
        {
            Assert.IsTrue(Cer(Hex(hex)).Count > 0);
        }

        [TestMethod]
        [DataRow("30 03 02 01 01", "indefinite length form (9.1)")]
        [DataRow("24 80 04 02 61 62 00 00", "up to 1000 octets must be primitive (9.2)")]
        [DataRow("04 81 02 61 62", "minimum number of octets (9.1)")]
        [DataRow("01 01 01", "0xFF")]
        [DataRow("00 00", "end-of-contents")]
        public void Cer_Invalid(string hex, string reason)
        {
            Rejected(() => Cer(Hex(hex)), reason);
        }

        [TestMethod]
        public void Cer_LongStrings()
        {
            // Encoder output: valid.
            Cer(Encoder.Encode(Node.OctetString(new byte[2500]), EncodingRules.Cer));
            Cer(Encoder.Encode(Node.BitString(new byte[2500], unusedBits: 0), EncodingRules.Cer));
            Cer(Encoder.Encode(Node.IA5String(new string('x', 1001)), EncodingRules.Cer));

            // Primitive over 1000 octets.
            Rejected(() => Cer([0x04, 0x82, 0x03, 0xE9, .. new byte[1001]]), "must be constructed (9.2)");

            // First segment of 999 octets.
            Rejected(() => Cer([0x24, 0x80, 0x04, 0x82, 0x03, 0xE7, .. new byte[999], 0x04, 0x02, 0x00, 0x00, 0x00, 0x00]), "1000 contents octets");

            // Segment with another tag.
            Rejected(() => Cer([0x24, 0x80, 0x0C, 0x82, 0x03, 0xE8, .. Repeat(0x41, 1000), 0x04, 0x01, 0x00, 0x00, 0x00]), "must be primitive OctetString");

            // BIT STRING: unused bits in a segment that isn't the last.
            Rejected(() => Cer([0x23, 0x80, 0x03, 0x82, 0x03, 0xE8, 0x01, .. new byte[999], 0x03, 0x02, 0x00, 0x00, 0x00, 0x00]), "last BIT STRING segment");
        }

        // ---------------------------------------------------------------
        // Options.
        // ---------------------------------------------------------------

        [TestMethod]
        public void RequireDerAndCer_Together_Throws()
        {
            Assert.ThrowsException<ArgumentException>(() =>
                Decoder.Decode(Hex("05 00"), DecodeOptions.RequireDer | DecodeOptions.RequireCer));
            Assert.ThrowsException<ArgumentException>(() =>
                Decoder.Decode([], DecodeOptions.RequireDer | DecodeOptions.RequireCer));
        }

        [TestMethod]
        public void NoData_ChecksHeadersOnly()
        {
            Decoder.Decode(Hex("02 05 04 02"), DecodeOptions.NoData | DecodeOptions.RequireDer);
            Rejected(() => Decoder.Decode(Hex("02 81 05"), DecodeOptions.NoData | DecodeOptions.RequireDer), "minimum number of octets");
        }

        [TestMethod]
        public void TryParseSubNodes_RequireDer()
        {
            var node = Decoder.Decode(Hex("04 03 01 01 01"))[0];

            Assert.IsTrue(node.TryParseSubNodes());
            Assert.IsFalse(node.TryParseSubNodes(DecodeOptions.RequireDer));
        }

        [TestMethod]
        public void EmptyInput_IsValid()
        {
            Assert.AreEqual(0, Der([]).Count);
            Assert.AreEqual(0, Cer([]).Count);
        }
    }
}
