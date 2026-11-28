using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Tests for Encoder and the factory methods of Node (version 1.2.0).
    /// </summary>
    [TestClass]
    public sealed class EncoderTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static void AreEqual(string expectedHex, byte[] actual) =>
            Assert.AreEqual(expectedHex, BitConverter.ToString(actual).Replace('-', ' '));

        // ---------------------------------------------------------------
        // Factories, DER.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Der_AlgorithmIdentifier()
        {
            var node = Node.Sequence(
                Node.ObjectIdentifier("1.2.840.113549.1.1.1"),
                Node.Null());

            AreEqual("30 0D 06 09 2A 86 48 86 F7 0D 01 01 01 05 00", Encoder.Encode(node));
        }

        [TestMethod]
        [DataRow(0L, "02 01 00")]
        [DataRow(127L, "02 01 7F")]
        [DataRow(128L, "02 02 00 80")]
        [DataRow(256L, "02 02 01 00")]
        [DataRow(-128L, "02 01 80")]
        [DataRow(-129L, "02 02 FF 7F")]
        [DataRow(long.MaxValue, "02 08 7F FF FF FF FF FF FF FF")]
        public void Der_Integer(long value, string expected)
        {
            AreEqual(expected, Encoder.Encode(Node.Integer(value)));
        }

        [TestMethod]
        public void Der_IntegerBig()
        {
            AreEqual("02 09 01 00 00 00 00 00 00 00 00", Encoder.Encode(Node.Integer(BigInteger.Pow(2, 64))));
        }

        [TestMethod]
        public void Der_SimpleTypes()
        {
            AreEqual("01 01 FF", Encoder.Encode(Node.Boolean(true)));
            AreEqual("01 01 00", Encoder.Encode(Node.Boolean(false)));
            AreEqual("0A 01 02", Encoder.Encode(Node.Enumerated(2)));
            AreEqual("05 00", Encoder.Encode(Node.Null()));
            AreEqual("04 02 AB CD", Encoder.Encode(Node.OctetString([0xAB, 0xCD])));
            AreEqual("0D 04 C2 7B 03 02", Encoder.Encode(Node.RelativeObjectIdentifier("8571.3.2")));
            AreEqual("06 03 88 37 03", Encoder.Encode(Node.ObjectIdentifier("2.999.3")));
        }

        [TestMethod]
        public void Der_BitString_UnusedBitsAreZeroed()
        {
            // 0x6E 0x5D 0xFF with 6 unused bits: the last byte is written as 0xC0.
            AreEqual("03 04 06 6E 5D C0", Encoder.Encode(Node.BitString([0x6E, 0x5D, 0xFF], unusedBits: 6)));
            AreEqual("03 01 00", Encoder.Encode(Node.BitString([])));
        }

        [TestMethod]
        public void Der_Strings()
        {
            AreEqual("0C 06 68 C3 A9 6C 6C 6F", Encoder.Encode(Node.Utf8String("héllo")));
            AreEqual("13 02 48 69", Encoder.Encode(Node.PrintableString("Hi")));
            AreEqual("16 03 61 40 62", Encoder.Encode(Node.IA5String("a@b")));
            AreEqual("1E 04 00 41 00 42", Encoder.Encode(Node.String(UniversalTypes.BmpString, "AB")));
            AreEqual("1C 08 00 00 00 41 00 01 F6 00", Encoder.Encode(Node.String(UniversalTypes.UniversalString, "A😀")));
        }

        [TestMethod]
        public void Der_Times()
        {
            var time = new DateTimeOffset(2026, 1, 15, 10, 30, 45, TimeSpan.FromHours(2));

            Assert.AreEqual("260115083045Z", Decode(Encoder.Encode(Node.UtcTime(time))).ReadString());
            Assert.AreEqual("20260115083045Z", Decode(Encoder.Encode(Node.GeneralizedTime(time))).ReadString());
            Assert.AreEqual("20260115083045.12Z", Decode(Encoder.Encode(Node.GeneralizedTime(time.AddMilliseconds(120)))).ReadString());
        }

        [TestMethod]
        public void Der_Tagging()
        {
            AreEqual("A0 03 02 01 05", Encoder.Encode(Node.Integer(5).Explicit(Tag.Context(0))));
            AreEqual("80 01 05", Encoder.Encode(Node.Integer(5).Implicit(Tag.Context(0))));
            AreEqual("A1 02 05 00", Encoder.Encode(Node.Sequence(Node.Null()).Implicit(Tag.Context(1))));
            AreEqual("5F 81 48 01 01", Encoder.Encode(Node.Create(Tag.Application(200), [0x01])));
            AreEqual("DF 1F 00", Encoder.Encode(Node.Create(Tag.Private(31), Array.Empty<byte>())));
        }

        [TestMethod]
        public void Der_Lengths()
        {
            var e128 = Encoder.Encode(Node.OctetString(new byte[128]));
            CollectionAssert.AreEqual(Hex("04 81 80"), e128.Take(3).ToArray());
            Assert.AreEqual(131, e128.Length);

            var e256 = Encoder.Encode(Node.OctetString(new byte[256]));
            CollectionAssert.AreEqual(Hex("04 82 01 00"), e256.Take(4).ToArray());

            var e70000 = Encoder.Encode(Node.OctetString(new byte[70_000]));
            CollectionAssert.AreEqual(Hex("04 83 01 11 70"), e70000.Take(5).ToArray());
        }

        [TestMethod]
        public void Der_Set_SortedByTag()
        {
            // Byte order would put 81 before A0; tag order puts [0] before [1].
            var set = Node.Set(
                Node.Integer(1).Implicit(Tag.Context(1)),
                Node.Integer(5),
                Node.Sequence().Implicit(Tag.Context(0)));

            AreEqual("31 08 02 01 05 A0 00 81 01 01", Encoder.Encode(set));
            AreEqual("02 01 05 A0 00 81 01 01", set.Contents!); // the snapshot is sorted too
        }

        [TestMethod]
        public void Der_SetOf_SortedByEncoding()
        {
            var setOf = Node.SetOf(Node.Integer(300), Node.Integer(1), Node.Integer(2));

            AreEqual("31 0A 02 01 01 02 01 02 02 02 01 2C", Encoder.Encode(setOf));
        }

        [TestMethod]
        public void Der_ImplicitSetOf_IsSorted()
        {
            // e.g. CMS signedAttrs [0] IMPLICIT SET OF Attribute.
            var node = Node.SetOf(Node.Integer(300), Node.Integer(1)).Implicit(Tag.Context(0));

            AreEqual("A0 07 02 01 01 02 02 01 2C", Encoder.Encode(node));
        }

        [TestMethod]
        public void Der_ImplicitSet_IsSortedByTag()
        {
            var node = Node.Set(Node.Integer(1).Implicit(Tag.Context(1)), Node.Integer(5)).Implicit(Tag.Application(3));

            AreEqual("63 06 02 01 05 81 01 01", Encoder.Encode(node));
        }

        [TestMethod]
        public void Der_ImplicitOfImplicit_KeepsBaseType()
        {
            var node = Node.SetOf(Node.Integer(2), Node.Integer(1)).Implicit(Tag.Context(0)).Implicit(Tag.Context(1));

            AreEqual("A1 06 02 01 01 02 01 02", Encoder.Encode(node));
        }

        [TestMethod]
        public void Der_Sequence_KeepsOrder()
        {
            AreEqual("30 06 02 01 02 02 01 01", Encoder.Encode(Node.Sequence(Node.Integer(2), Node.Integer(1))));
        }

        [TestMethod]
        public void BuiltNode_LooksLikeDecoded()
        {
            var node = Node.Sequence(Node.Integer(1));

            Assert.AreEqual(Tag.Sequence, node.Tag);
            Assert.IsTrue(node.IsConstructed);
            Assert.AreEqual(3, node.Length);
            CollectionAssert.AreEqual(Hex("02 01 01"), node.Contents);
            CollectionAssert.AreEqual(Hex("30"), node.IdentifierOctets);
            CollectionAssert.AreEqual(Hex("03"), node.LengthOctets);
            Assert.AreEqual(1, node.Nodes?.Count);
        }

        // ---------------------------------------------------------------
        // CER.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Cer_ConstructedUseIndefiniteLength()
        {
            var node = Node.Sequence(Node.Integer(1), Node.Sequence(Node.Null()));

            AreEqual("30 80 02 01 01 30 80 05 00 00 00 00 00", Encoder.Encode(node, EncodingRules.Cer));
        }

        [TestMethod]
        public void Cer_ShortStringIsPrimitive()
        {
            var e = Encoder.Encode(Node.OctetString(new byte[1000]), EncodingRules.Cer);

            CollectionAssert.AreEqual(Hex("04 82 03 E8"), e.Take(4).ToArray());
            Assert.AreEqual(1004, e.Length);
        }

        [TestMethod]
        public void Cer_LongOctetString_Segmented()
        {
            var data = Enumerable.Range(0, 2500).Select(i => (byte)i).ToArray();

            var e = Encoder.Encode(Node.OctetString(data), EncodingRules.Cer);

            var outer = Decode(e);
            Assert.IsTrue(outer.IsConstructed);
            Assert.IsTrue(outer.IndefiniteLength);
            Assert.AreEqual(3, outer.Nodes?.Count);
            CollectionAssert.AreEqual(new[] { 1000, 1000, 500 }, outer.Nodes!.Select(n => n.Length).ToArray());
            Assert.IsTrue(outer.Nodes!.All(n => !n.IsConstructed && n.LengthOctets!.Count == 3));
            CollectionAssert.AreEqual(data, outer.ReadOctetString());
        }

        [TestMethod]
        public void Cer_LongBitString_Segmented()
        {
            var data = Enumerable.Range(0, 2000).Select(i => (byte)(i | 1)).ToArray();

            var e = Encoder.Encode(Node.BitString(data, unusedBits: 3), EncodingRules.Cer);

            var outer = Decode(e);
            Assert.AreEqual(3, outer.Nodes?.Count);
            CollectionAssert.AreEqual(new[] { 1000, 1000, 3 }, outer.Nodes!.Select(n => n.Length).ToArray());
            Assert.AreEqual(0, outer.Nodes![0].Contents![0]);
            Assert.AreEqual(0, outer.Nodes![1].Contents![0]);
            Assert.AreEqual(3, outer.Nodes![2].Contents![0]);
            var bits = outer.ReadBitString();
            Assert.AreEqual(2000 * 8 - 3, bits.Length);
        }

        [TestMethod]
        public void Cer_ImplicitLongOctetString_SegmentsKeepUniversalTag()
        {
            var data = Enumerable.Range(0, 2500).Select(i => (byte)i).ToArray();

            var e = Encoder.Encode(Node.OctetString(data).Implicit(Tag.Context(0)), EncodingRules.Cer);

            CollectionAssert.AreEqual(Hex("A0 80 04 82 03 E8"), e.Take(6).ToArray());
            var outer = Decode(e);
            Assert.AreEqual(Tag.Context(0), outer.Tag);
            Assert.IsTrue(outer.Nodes!.All(n => n.Tag == Tag.OctetString));
            CollectionAssert.AreEqual(data, outer.ReadOctetString());
        }

        [TestMethod]
        public void Der_ImplicitString_IsPrimitive()
        {
            AreEqual("80 02 AB CD", Encoder.Encode(Node.OctetString([0xAB, 0xCD]).Implicit(Tag.Context(0))));
        }

        // ---------------------------------------------------------------
        // Re-encoding decoded data.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("04 83 00 00 02 AB CD")]                         // non-minimal length
        [DataRow("30 80 02 01 01 00 00")]                         // indefinite length
        [DataRow("24 80 04 02 61 62 04 02 63 64 00 00")]          // constructed string, indefinite
        [DataRow("24 08 04 02 61 62 04 02 63 64")]                // constructed string, definite
        [DataRow("9F 81 01 00")]                                  // multi-octet tag
        [DataRow("9F 00 00")]                                     // tag 0 in the long form (non-minimal)
        [DataRow("01 01 01")]                                     // non-canonical BOOLEAN
        [DataRow("02 03 00 00 05")]                               // non-minimal INTEGER
        [DataRow("31 06 81 01 01 02 01 05")]                      // unsorted SET
        [DataRow("30 80 30 80 24 80 04 02 61 62 04 02 63 64 00 00 00 00 02 01 01 00 00")]
        [DataRow("01 01 FF 9F 1A 02 12 34 5C 00 DF 02 81 02 AB CD E1 05 30 03 02 01 01")]
        public void Ber_ReEncodesByteForByte(string hex)
        {
            var data = Hex(hex);

            AreEqual(hex, Encoder.Encode(Decoder.Decode(data), EncodingRules.Ber));
        }

        [TestMethod]
        [DataRow("04 83 00 00 02 AB CD", "04 02 AB CD")]
        [DataRow("30 80 02 01 01 00 00", "30 03 02 01 01")]
        [DataRow("24 80 04 02 61 62 04 02 63 64 00 00", "04 04 61 62 63 64")]
        [DataRow("23 80 03 03 00 0A 3B 03 05 04 5F 29 1C D0 00 00", "03 07 04 0A 3B 5F 29 1C D0")]
        [DataRow("9F 00 00", "80 00")]
        [DataRow("31 06 81 01 01 02 01 05", "31 06 02 01 05 81 01 01")]
        public void Der_FromBer(string ber, string der)
        {
            AreEqual(der, Encoder.Encode(Decoder.Decode(Hex(ber)), EncodingRules.Der));
        }

        [TestMethod]
        public void NoData_ReEncodesTagsAndLengths()
        {
            // A data object list: tags and lengths only (same data as UnitTests.Test09).
            var data = Hex("02 03 0C 05 04 01 0A 02 16 04 03 03 12 05 06 01 09 04 1B 02");
            var nodes = Decoder.Decode(data, DecodeOptions.NoData);

            CollectionAssert.AreEqual(data, Encoder.Encode(nodes, EncodingRules.Ber));
            CollectionAssert.AreEqual(data, Encoder.Encode(nodes, EncodingRules.Der));
        }

        [TestMethod]
        public void Der_KeepsPrimitiveContentsAsTheyAre()
        {
            // The encoder doesn't rewrite contents: a non-canonical BOOLEAN stays 0x01.
            AreEqual("01 01 01", Encoder.Encode(Decoder.Decode(Hex("01 01 01")), EncodingRules.Der));
        }

        [TestMethod]
        public void Cer_FromDer()
        {
            AreEqual("30 80 02 01 01 31 80 04 01 AA 00 00 00 00",
                Encoder.Encode(Decoder.Decode(Hex("30 08 02 01 01 31 03 04 01 AA")), EncodingRules.Cer));
        }

        [TestMethod]
        public void X509Certificate_RoundTrip()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=MiniBer Test, O=MiniBer, C=IT", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
            using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
            var der = cert.RawData;

            var nodes = Decoder.Decode(der);

            CollectionAssert.AreEqual(der, Encoder.Encode(nodes, EncodingRules.Der));
            CollectionAssert.AreEqual(der, Encoder.Encode(nodes, EncodingRules.Ber));

            // CER and back to DER gives the same certificate.
            var cer = Encoder.Encode(nodes, EncodingRules.Cer);
            Assert.AreNotEqual(der.Length, cer.Length);
            CollectionAssert.AreEqual(der, Encoder.Encode(Decoder.Decode(cer), EncodingRules.Der));

            // A few fields, through the readers.
            var tbs = nodes[0].Nodes![0].Nodes!;
            Assert.AreEqual(2, tbs[0].Nodes![0].ReadInt32()); // [0] EXPLICIT Version v3
            var subjectCn = tbs.Search(Tag.Sequence)[3]
                .Nodes!.Descendants()
                .SkipWhile(n => n.Tag != Tag.ObjectIdentifier || n.ReadObjectIdentifier() != "2.5.4.3")
                .Skip(1).First();
            Assert.AreEqual("MiniBer Test", subjectCn.ReadString());
        }

        // ---------------------------------------------------------------
        // Round trips of typed values.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow(EncodingRules.Der)]
        [DataRow(EncodingRules.Cer)]
        [DataRow(EncodingRules.Ber)]
        public void TypedValues_RoundTrip(EncodingRules rules)
        {
            var time = new DateTimeOffset(2026, 11, 28, 18, 5, 9, 250, TimeSpan.Zero);
            var big = BigInteger.Parse("-123456789012345678901234567890");
            var longText = new string('x', 2500);

            var node = Node.Sequence(
                Node.Boolean(true),
                Node.Integer(big),
                Node.Enumerated(7),
                Node.Null(),
                Node.BitString([0xA0], unusedBits: 5),
                Node.OctetString([1, 2, 3]),
                Node.ObjectIdentifier("2.25.18446744073709551616"),
                Node.Utf8String("città"),
                Node.IA5String(longText),
                Node.UtcTime(time),
                Node.GeneralizedTime(time),
                Node.SetOf(Node.Integer(3), Node.Integer(1)),
                Node.Integer(42).Implicit(Tag.Context(0)),
                Node.Utf8String("tag").Explicit(Tag.Application(5)));

            var s = Decoder.Decode(Encoder.Encode(node, rules))[0].Nodes!;

            Assert.IsTrue(s[0].ReadBoolean());
            Assert.AreEqual(big, s[1].ReadInteger());
            Assert.AreEqual(7, s[2].ReadEnumerated());
            s[3].ReadNull();
            Assert.AreEqual("101", s[4].ReadBitString().ToString());
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, s[5].ReadOctetString());
            Assert.AreEqual("2.25.18446744073709551616", s[6].ReadObjectIdentifier());
            Assert.AreEqual("città", s[7].ReadString());
            Assert.AreEqual(longText, s[8].ReadString());
            Assert.AreEqual(time.AddMilliseconds(-250), s[9].ReadUtcTime());
            Assert.AreEqual(time, s[10].ReadGeneralizedTime());
            // DER and CER sort SET OF components; BER keeps the given order.
            CollectionAssert.AreEqual(
                rules == EncodingRules.Ber ? new[] { 3, 1 } : new[] { 1, 3 },
                s[11].Nodes!.Select(n => n.ReadInt32()).ToArray());
            Assert.AreEqual(Tag.Context(0), s[12].Tag);
            Assert.AreEqual(42, s[12].ReadInt32());
            Assert.AreEqual(Tag.Application(5), s[13].Tag);
            Assert.AreEqual("tag", s[13].Nodes![0].ReadString());
        }

        // ---------------------------------------------------------------
        // Invalid input.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("1")]
        [DataRow("3.1")]
        [DataRow("1.40")]
        [DataRow("1..2")]
        [DataRow("01.2")]
        [DataRow("1.2.a")]
        [DataRow("")]
        [DataRow("-1.2")]
        public void ObjectIdentifier_Invalid(string oid)
        {
            Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier(oid));
        }

        [TestMethod]
        public void Strings_InvalidCharacters()
        {
            Assert.ThrowsException<ArgumentException>(() => Node.PrintableString("a@b"));
            Assert.ThrowsException<ArgumentException>(() => Node.IA5String("è"));
            Assert.ThrowsException<ArgumentException>(() => Node.String(UniversalTypes.NumericString, "12a"));
            Assert.ThrowsException<ArgumentException>(() => Node.String(UniversalTypes.BmpString, "😀"));
            Assert.ThrowsException<ArgumentException>(() => Node.String(UniversalTypes.Integer, "1"));
        }

        [TestMethod]
        public void UtcTime_OutOfRange()
        {
            Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
                Node.UtcTime(new DateTimeOffset(2050, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        }

        [TestMethod]
        public void Encoder_Cycle_Throws()
        {
            var seq = Node.Sequence();
            seq.Nodes!.Add(seq);

            Assert.ThrowsException<InvalidOperationException>(() => Encoder.Encode(seq));
        }

        private static Node Decode(byte[] data) => Decoder.Decode(data)[0];
    }
}
