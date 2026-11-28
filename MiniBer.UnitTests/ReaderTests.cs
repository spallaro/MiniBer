using System.Numerics;
using System.Text;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Tests for the typed readers of Node (version 2.0.0).
    /// </summary>
    [TestClass]
    public sealed class ReaderTests
    {
        private static Node One(params byte[] data) => Decoder.Decode(data)[0];

        private static Node Text(byte identifier, string ascii)
        {
            var bytes = Encoding.ASCII.GetBytes(ascii);
            return One([identifier, (byte)bytes.Length, .. bytes]);
        }

        private static void Invalid(Action action)
        {
            try
            {
                action();
            }
            catch (Asn1ParseException)
            {
                return;
            }
            Assert.Fail("Asn1ParseException (or a derived exception) expected.");
        }

        // BOOLEAN

        [TestMethod]
        public void Boolean()
        {
            Assert.IsTrue(One(0x01, 0x01, 0xFF).ReadBoolean());
            Assert.IsTrue(One(0x01, 0x01, 0x01).ReadBoolean());
            Assert.IsFalse(One(0x01, 0x01, 0x00).ReadBoolean());
            Invalid(() => One(0x01, 0x02, 0xFF, 0xFF).ReadBoolean());
            Invalid(() => One(0x01, 0x00).ReadBoolean());
        }

        // INTEGER / ENUMERATED

        [TestMethod]
        [DataRow(new byte[] { 0x00 }, 0L)]
        [DataRow(new byte[] { 0x7F }, 127L)]
        [DataRow(new byte[] { 0x00, 0x80 }, 128L)]
        [DataRow(new byte[] { 0x80 }, -128L)]
        [DataRow(new byte[] { 0xFF, 0x7F }, -129L)]
        [DataRow(new byte[] { 0x7F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, long.MaxValue)]
        [DataRow(new byte[] { 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, long.MinValue)]
        public void Integer(byte[] contents, long expected)
        {
            var node = One([0x02, (byte)contents.Length, .. contents]);

            Assert.AreEqual(new BigInteger(expected), node.ReadInteger());
            Assert.AreEqual(expected, node.ReadInt64());
        }

        [TestMethod]
        public void Integer_Big()
        {
            var node = One(0x02, 0x09, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF);

            Assert.AreEqual(BigInteger.Parse("18446744073709551615"), node.ReadInteger());
            Invalid(() => node.ReadInt64());
        }

        [TestMethod]
        public void Integer_Int32Range()
        {
            Assert.AreEqual(-1, One(0x02, 0x01, 0xFF).ReadInt32());
            Invalid(() => One(0x02, 0x05, 0x00, 0x80, 0x00, 0x00, 0x00).ReadInt32());
        }

        [TestMethod]
        public void Integer_Invalid()
        {
            Invalid(() => One(0x02, 0x00).ReadInteger());
            Invalid(() => One(0x22, 0x03, 0x02, 0x01, 0x01).ReadInteger()); // constructed
        }

        [TestMethod]
        public void Integer_ImplicitlyTagged()
        {
            // [0] IMPLICIT INTEGER: the reader ignores the tag.
            Assert.AreEqual(5, One(0x80, 0x01, 0x05).ReadInt32());
        }

        [TestMethod]
        public void Integer_RedundantSignOctets_FitInt64()
        {
            // Not minimal (invalid in DER) but valid BER: the padding doesn't count against the size.
            Assert.AreEqual(5L, One(0x02, 0x0A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x05).ReadInt64());
            Assert.AreEqual(-128, One(0x02, 0x03, 0xFF, 0xFF, 0x80).ReadInt32());
            Assert.AreEqual(255, One(0x02, 0x03, 0x00, 0x00, 0xFF).ReadInt32());
        }

        [TestMethod]
        [Timeout(5000)]
        public void Integer_Huge_FailsFast()
        {
            var contents = new byte[1_000_000];
            contents[0] = 0x7F;
            var node = One([0x02, 0x83, 0x0F, 0x42, 0x40, .. contents]);

            Invalid(() => node.ReadInt32());
            Invalid(() => node.ReadInt64());
        }

        [TestMethod]
        public void Enumerated()
        {
            Assert.AreEqual(2, One(0x0A, 0x01, 0x02).ReadEnumerated());
        }

        // NULL

        [TestMethod]
        public void Null()
        {
            One(0x05, 0x00).ReadNull();
            Invalid(() => One(0x05, 0x01, 0x00).ReadNull());
        }

        // BIT STRING

        [TestMethod]
        public void BitString_Primitive()
        {
            // X.690 8.6.4.2 example.
            var bits = One(0x03, 0x04, 0x06, 0x6E, 0x5D, 0xC0).ReadBitString();

            Assert.AreEqual(18, bits.Length);
            Assert.AreEqual(6, bits.UnusedBits);
            Assert.AreEqual("011011100101110111", bits.ToString());
            Assert.IsFalse(bits[0]);
            Assert.IsTrue(bits[1]);
        }

        [TestMethod]
        public void BitString_Empty()
        {
            var bits = One(0x03, 0x01, 0x00).ReadBitString();

            Assert.AreEqual(0, bits.Length);
        }

        [TestMethod]
        public void BitString_Constructed()
        {
            // X.690 8.6.4.2 example, constructed form.
            var bits = One(
                0x23, 0x80,
                    0x03, 0x03, 0x00, 0x0A, 0x3B,
                    0x03, 0x05, 0x04, 0x5F, 0x29, 0x1C, 0xD0,
                0x00, 0x00).ReadBitString();

            Assert.AreEqual(44, bits.Length);
            CollectionAssert.AreEqual(new byte[] { 0x0A, 0x3B, 0x5F, 0x29, 0x1C, 0xD0 }, bits.Bytes);
        }

        [TestMethod]
        public void BitString_Invalid()
        {
            Invalid(() => One(0x03, 0x00).ReadBitString());
            Invalid(() => One(0x03, 0x01, 0x01).ReadBitString()); // unused bits without bits
            Invalid(() => One(0x03, 0x02, 0x08, 0xFF).ReadBitString()); // more than 7 unused bits
            Invalid(() => One(
                0x23, 0x08,
                    0x03, 0x02, 0x04, 0xF0, // unused bits in a segment that isn't the last
                    0x03, 0x02, 0x00, 0xFF).ReadBitString());
        }

        // OCTET STRING

        [TestMethod]
        public void OctetString()
        {
            CollectionAssert.AreEqual(new byte[] { 0xAB, 0xCD }, One(0x04, 0x02, 0xAB, 0xCD).ReadOctetString());
        }

        [TestMethod]
        public void OctetString_ConstructedAndNested()
        {
            var node = One(
                0x24, 0x80,
                    0x04, 0x02, 0x61, 0x62,
                    0x24, 0x80,
                        0x04, 0x01, 0x63,
                    0x00, 0x00,
                    0x04, 0x01, 0x64,
                0x00, 0x00);

            CollectionAssert.AreEqual(Encoding.ASCII.GetBytes("abcd"), node.ReadOctetString());
        }

        // OBJECT IDENTIFIER / RELATIVE-OID

        [TestMethod]
        [DataRow(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D }, "1.2.840.113549")]
        [DataRow(new byte[] { 0x55, 0x04, 0x03 }, "2.5.4.3")]
        [DataRow(new byte[] { 0x00 }, "0.0")]
        [DataRow(new byte[] { 0x27 }, "0.39")]
        [DataRow(new byte[] { 0x28 }, "1.0")]
        [DataRow(new byte[] { 0x88, 0x37, 0x03 }, "2.999.3")]
        public void ObjectIdentifier(byte[] contents, string expected)
        {
            Assert.AreEqual(expected, One([0x06, (byte)contents.Length, .. contents]).ReadObjectIdentifier());
        }

        [TestMethod]
        public void ObjectIdentifier_HugeArc()
        {
            // 2.25.<2^64>: UUID-based OIDs have arcs larger than 64 bits.
            var node = One(0x06, 0x0B, 0x69, 0x82, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00);

            Assert.AreEqual("2.25.18446744073709551616", node.ReadObjectIdentifier());
        }

        [TestMethod]
        [Timeout(5000)]
        public void ObjectIdentifier_HugeSubidentifier_FailsFast()
        {
            var contents = new byte[1_000_000];
            for (int i = 0; i < contents.Length - 1; i++) contents[i] = 0xFF;
            contents[contents.Length - 1] = 0x7F;
            var node = One([0x06, 0x83, 0x0F, 0x42, 0x40, .. contents]);

            Invalid(() => node.ReadObjectIdentifier());
        }

        [TestMethod]
        public void ObjectIdentifier_SubidentifierLengthLimit()
        {
            byte[] Arc(int octets)
            {
                var arc = new byte[octets];
                arc[0] = 0x81;
                for (int i = 1; i < octets - 1; i++) arc[i] = 0x80;
                arc[arc.Length - 1] = 0x00;
                return arc;
            }

            byte[] atLimit = [0x2A, .. Arc(Node.MaxOidSubidentifierOctets)];
            byte[] overLimit = [0x2A, .. Arc(Node.MaxOidSubidentifierOctets + 1)];

            StringAssert.StartsWith(One([0x06, (byte)atLimit.Length, .. atLimit]).ReadObjectIdentifier(), "1.2.");
            Invalid(() => One([0x06, (byte)overLimit.Length, .. overLimit]).ReadObjectIdentifier());
        }

        [TestMethod]
        public void ObjectIdentifier_ManyArcs()
        {
            var contents = new byte[100_000];
            contents[0] = 0x2A;
            for (int i = 1; i < contents.Length; i++) contents[i] = 0x01;

            var oid = One([0x06, 0x83, 0x01, 0x86, 0xA0, .. contents]).ReadObjectIdentifier();

            Assert.AreEqual(1 + contents.Length, oid.Split('.').Length);
        }

        [TestMethod]
        public void ObjectIdentifier_Invalid()
        {
            Invalid(() => One(0x06, 0x00).ReadObjectIdentifier());
            Invalid(() => One(0x06, 0x02, 0x2A, 0x86).ReadObjectIdentifier()); // truncated subidentifier
            Invalid(() => One(0x06, 0x03, 0x2A, 0x80, 0x01).ReadObjectIdentifier()); // leading 0x80
        }

        [TestMethod]
        public void RelativeObjectIdentifier()
        {
            // X.690 8.20.5 example.
            Assert.AreEqual("8571.3.2", One(0x0D, 0x04, 0xC2, 0x7B, 0x03, 0x02).ReadRelativeObjectIdentifier());
        }

        // Character strings

        [TestMethod]
        public void Strings()
        {
            Assert.AreEqual("héllo", One(0x0C, 0x06, 0x68, 0xC3, 0xA9, 0x6C, 0x6C, 0x6F).ReadString());
            Assert.AreEqual("abc", Text(0x16, "abc").ReadString());
            Assert.AreEqual("Hi there", Text(0x13, "Hi there").ReadString());
            Assert.AreEqual("123 45", Text(0x12, "123 45").ReadString());
            Assert.AreEqual("AB", One(0x1E, 0x04, 0x00, 0x41, 0x00, 0x42).ReadString());
            Assert.AreEqual("A😀", One(0x1C, 0x08, 0x00, 0x00, 0x00, 0x41, 0x00, 0x01, 0xF6, 0x00).ReadString());
        }

        [TestMethod]
        public void Strings_Constructed()
        {
            var node = One(0x36, 0x80, 0x16, 0x02, 0x61, 0x62, 0x16, 0x01, 0x63, 0x00, 0x00);

            Assert.AreEqual("abc", node.ReadString());
        }

        [TestMethod]
        public void Strings_ImplicitlyTagged()
        {
            var node = One(0x80, 0x02, 0x68, 0x69);

            Assert.AreEqual("hi", node.ReadString(UniversalTypes.IA5String));
            Invalid(() => node.ReadString()); // not universal: the type is unknown
        }

        [TestMethod]
        public void Strings_Invalid()
        {
            Invalid(() => One(0x0C, 0x01, 0xFF).ReadString());          // invalid UTF-8
            Invalid(() => One(0x1E, 0x03, 0x00, 0x41, 0x00).ReadString()); // odd BMPString
            Invalid(() => One(0x1C, 0x02, 0x00, 0x41).ReadString());     // UniversalString not multiple of 4
            Invalid(() => One(0x02, 0x01, 0x01).ReadString());           // INTEGER is not a string
        }

        // UTCTime / GeneralizedTime

        [TestMethod]
        public void UtcTime()
        {
            Assert.AreEqual(
                new DateTimeOffset(1999, 12, 31, 23, 59, 59, TimeSpan.Zero),
                Text(0x17, "991231235959Z").ReadUtcTime());
            Assert.AreEqual(
                new DateTimeOffset(2049, 12, 31, 23, 59, 0, TimeSpan.Zero),
                Text(0x17, "4912312359Z").ReadUtcTime());
            Assert.AreEqual(
                new DateTimeOffset(1950, 1, 1, 0, 0, 0, TimeSpan.Zero),
                Text(0x17, "500101000000Z").ReadUtcTime());

            var withOffset = Text(0x17, "0001010000+0130").ReadUtcTime();
            Assert.AreEqual(new DateTimeOffset(2000, 1, 1, 0, 0, 0, new TimeSpan(1, 30, 0)), withOffset);
            Assert.AreEqual(new TimeSpan(1, 30, 0), withOffset.Offset);
        }

        [TestMethod]
        public void UtcTime_Invalid()
        {
            Invalid(() => Text(0x17, "991231235959").ReadUtcTime());  // zone required
            Invalid(() => Text(0x17, "991331235959Z").ReadUtcTime()); // month 13
            Invalid(() => Text(0x17, "9912312359Zx").ReadUtcTime());  // trailing characters
            Invalid(() => Text(0x17, "99123123").ReadUtcTime());      // too short
        }

        [TestMethod]
        public void GeneralizedTime()
        {
            Assert.AreEqual(
                new DateTimeOffset(2026, 1, 15, 10, 30, 45, 123, TimeSpan.Zero),
                Text(0x18, "20260115103045.123Z").ReadGeneralizedTime());
            Assert.AreEqual(
                new DateTimeOffset(2026, 1, 15, 10, 30, 45, 500, TimeSpan.Zero),
                Text(0x18, "20260115103045,5Z").ReadGeneralizedTime());
            Assert.AreEqual(
                new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.Zero),
                Text(0x18, "2026011510Z").ReadGeneralizedTime());
            Assert.AreEqual(
                new DateTimeOffset(2026, 1, 15, 10, 30, 0, TimeSpan.Zero),
                Text(0x18, "2026011510.5Z").ReadGeneralizedTime()); // fraction of hour
            Assert.AreEqual(
                new DateTimeOffset(2026, 1, 15, 10, 30, 45, TimeSpan.Zero),
                Text(0x18, "20260115103045").ReadGeneralizedTime()); // no zone: offset 0
            Assert.AreEqual(
                new DateTimeOffset(2026, 1, 15, 10, 30, 45, TimeSpan.FromHours(-5)),
                Text(0x18, "20260115103045-0500").ReadGeneralizedTime());
            Assert.AreEqual(
                new DateTimeOffset(2026, 1, 15, 10, 30, 45, TimeSpan.FromHours(2)),
                Text(0x18, "20260115103045+02").ReadGeneralizedTime());
        }

        [TestMethod]
        public void GeneralizedTime_Invalid()
        {
            Invalid(() => Text(0x18, "20261315103045Z").ReadGeneralizedTime()); // month 13
            Invalid(() => Text(0x18, "20260115103045.Z").ReadGeneralizedTime()); // empty fraction
            Invalid(() => Text(0x18, "202601151").ReadGeneralizedTime());
            Invalid(() => Text(0x18, "20260115103045Z0").ReadGeneralizedTime());
        }
    }
}
