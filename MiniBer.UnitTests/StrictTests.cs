using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Tests for DecodeOptions.RequireDer and DecodeOptions.RequireCer (version 2.0.0).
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
            using var cert = TestCertificates.SelfSigned();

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

            Assert.IsTrue(node.TryParseSubNodes(out _));
            Assert.IsFalse(node.TryParseSubNodes(DecodeOptions.RequireDer, out _));
        }

        [TestMethod]
        public void EmptyInput_IsValid()
        {
            Assert.AreEqual(0, Der([]).Count);
            Assert.AreEqual(0, Cer([]).Count);
        }

        // ---------------------------------------------------------------
        // REAL in decimal form (X.690 8.5.8 and 11.3.2).
        // ---------------------------------------------------------------

        private static byte[] DecimalReal(int form, string text) =>
            [0x09, (byte)(text.Length + 1), (byte)form, .. System.Text.Encoding.ASCII.GetBytes(text)];

        [TestMethod]
        [DataRow("15.E-1", 1.5)]
        [DataRow("1.E+0", 1.0)]
        [DataRow("-1.E2", -100.0)]
        [DataRow("123.E-10", 123e-10)]
        [DataRow("-9.E-300", -9e-300)]
        public void Real_Decimal_TheOneFormOfDerAndCer(string text, double value)
        {
            Assert.AreEqual(value, Der(DecimalReal(3, text))[0].ReadReal());
            Assert.AreEqual(value, Cer(DecimalReal(3, text))[0].ReadReal());
        }

        [TestMethod]
        [DataRow("1.5")]        // no exponent
        [DataRow("10.E0")]      // the mantissa ends with 0
        [DataRow("1.E0")]       // a zero exponent is +0
        [DataRow("1.E+1")]      // a sign that can be left out
        [DataRow("1.E-0")]
        [DataRow("1.E00")]
        [DataRow("01.E1")]      // a digit that can be left out
        [DataRow("1.E01")]
        [DataRow("0.E+0")]      // zero is a REAL without contents
        [DataRow(" 1.E1")]
        [DataRow("1.E1 ")]
        [DataRow("+1.E1")]
        [DataRow("1.e1")]
        [DataRow("1,E1")]
        [DataRow("1E1")]
        [DataRow("1.E")]
        [DataRow(".E1")]
        [DataRow("-.E1")]
        [DataRow("1.E-")]
        [DataRow("1.5E1")]
        public void Real_Decimal_OtherFormsAreNotDerNorCer(string text)
        {
            Rejected(() => Der(DecimalReal(3, text)), "a decimal REAL must be written as mantissa");
            Rejected(() => Cer(DecimalReal(3, text)), "a decimal REAL must be written as mantissa");
        }

        [TestMethod]
        public void Real_Decimal_Nr1AndNr2AreNotDer()
        {
            Rejected(() => Der(DecimalReal(1, "15.E-1")), "a decimal REAL must use the NR3 form");
            Rejected(() => Der(DecimalReal(2, "15.E-1")), "a decimal REAL must use the NR3 form");
        }

        [TestMethod]
        [DataRow("42", 42.0)]
        [DataRow("   42", 42.0)]
        [DataRow("-0042", -42.0)]
        [DataRow("+3.5", 3.5)]
        [DataRow("3,5", 3.5)]
        [DataRow(".5", 0.5)]
        [DataRow("5.", 5.0)]
        [DataRow("15.E-1", 1.5)]
        [DataRow("1.5e+3", 1500.0)]
        [DataRow("1E0", 1.0)]
        public void Real_Decimal_NumbersOfIso6093_AreRead(string text, double value)
        {
            foreach (int form in new[] { 1, 2, 3 })
            {
                Assert.AreEqual(value, Decoder.Decode(DecimalReal(form, text))[0].ReadReal());
            }
        }

        [TestMethod]
        [DataRow("NaN")]
        [DataRow("nan")]
        [DataRow("Infinity")]
        [DataRow("-Infinity")]
        [DataRow("+Infinity")]
        [DataRow("inf")]
        [DataRow("")]
        [DataRow(" ")]
        [DataRow("1 ")]         // spaces come before the number only
        [DataRow("\t1")]
        [DataRow("1e")]
        [DataRow("e1")]
        [DataRow(".")]
        [DataRow("-")]
        [DataRow("--1")]
        [DataRow("1.2.3")]
        [DataRow("1,000.5")]
        [DataRow("0x10")]
        [DataRow("1_0")]
        [DataRow("(1)")]
        [DataRow("1e1.5")]
        [DataRow("\u0663")]
        public void Real_Decimal_WhatIsNotANumber_Throws(string text)
        {
            byte[] chars = System.Text.Encoding.UTF8.GetBytes(text);
            byte[] data = [0x09, (byte)(chars.Length + 1), 0x03, .. chars];

            var ex = Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(data)[0].ReadReal());
            StringAssert.Contains(ex.Message, "nvalid decimal REAL value");
            Rejected(() => Der(data));
        }

        // ---------------------------------------------------------------
        // The universal types that have no reader of their own.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("08 00", "External must use the constructed form (8.18.1)")]
        [DataRow("0B 00", "EmbeddedPdv must use the constructed form (8.17.1)")]
        [DataRow("1D 00", "CharacterString must use the constructed form (8.24.1)")]
        [DataRow("2E 03 0E 01 31", "Time must use the primitive form (8.26)")]
        [DataRow("3F 1F 04 1F 1F 01 31", "Date must use the primitive form (8.26)")]
        [DataRow("3F 20 04 1F 20 01 31", "TimeOfDay must use the primitive form (8.26)")]
        [DataRow("3F 21 04 1F 21 01 31", "DateTime must use the primitive form (8.26)")]
        [DataRow("3F 22 04 1F 22 01 31", "Duration must use the primitive form (8.26)")]
        [DataRow("3F 23 04 1F 23 01 31", "OidIri must use the primitive form (8.21.1)")]
        [DataRow("3F 24 04 1F 24 01 31", "RelativeOidIri must use the primitive form (8.22.1)")]
        [DataRow("0E 00", "the contents are not a valid Time (X.690 8.26)")]
        [DataRow("1F 1F 00", "the contents are not a valid Date (X.690 8.26)")]
        [DataRow("1F 20 01 20", "the contents are not a valid TimeOfDay (X.690 8.26)")]
        [DataRow("1F 21 02 31 7F", "the contents are not a valid DateTime (X.690 8.26)")]
        [DataRow("1F 22 02 50 C3", "the contents are not a valid Duration (X.690 8.26)")]
        [DataRow("1F 23 02 2F FF", "the contents are not a valid OidIri (X.690 8.21)")]
        [DataRow("1F 24 02 C3 28", "the contents are not a valid RelativeOidIri (X.690 8.22)")]
        [DataRow("0F 00", "universal tag number 15 is not assigned")]
        [DataRow("2F 00", "universal tag number 15 is not assigned")]
        [DataRow("1F 25 00", "universal tag number 37 is not assigned")]
        [DataRow("3F 25 00", "universal tag number 37 is not assigned")]
        [DataRow("1F 87 68 01 00", "universal tag number 1000 is not assigned")]
        public void UniversalTypes_WithoutAReader_AreCheckedInDer(string hex, string message)
        {
            Rejected(() => Der(Hex(hex)), message);
            Assert.AreEqual(1, Decoder.Decode(Hex(hex)).Count); // BER: as it was
            if (!hex.StartsWith("2", StringComparison.Ordinal) && !hex.StartsWith("3", StringComparison.Ordinal))
            {
                Rejected(() => Cer(Hex(hex)), message);
            }
        }

        [TestMethod]
        [DataRow("28 00")]                       // EXTERNAL
        [DataRow("2B 00")]                       // EMBEDDED PDV
        [DataRow("3D 00")]                       // CHARACTER STRING
        [DataRow("0E 01 31")]                    // TIME
        [DataRow("1F 1F 0A 32 30 32 36 2D 30 31 2D 33 31")] // DATE 2026-01-31
        [DataRow("1F 20 08 31 32 3A 30 30 3A 30 30")]       // TIME-OF-DAY 12:00:00
        [DataRow("1F 21 01 7E")]                 // DATE-TIME
        [DataRow("1F 22 03 50 31 44")]           // DURATION P1D
        [DataRow("1F 23 03 2F C3 A9")]           // OID-IRI
        [DataRow("1F 23 00")]                    // the value of an IRI is not read
        [DataRow("1F 24 01 61")]                 // RELATIVE-OID-IRI
        public void UniversalTypes_WithoutAReader_ValidInDer(string hex)
        {
            Assert.AreEqual(1, Der(Hex(hex)).Count);
        }

        // ---------------------------------------------------------------
        // CER: the last segment of a string is not empty.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Cer_EmptyLastSegment_Throws()
        {
            byte[] segment = [0x04, 0x82, 0x03, 0xE8, .. Repeat(0x41, 1000)];
            byte[] one = [0x04, 0x01, 0x41];

            // OCTET STRING of 2000 octets: two segments, and not a third without octets.
            Assert.AreEqual(1, Cer([0x24, 0x80, .. segment, .. segment, 0x00, 0x00]).Count);
            Assert.AreEqual(1, Cer([0x24, 0x80, .. segment, .. segment, .. one, 0x00, 0x00]).Count);
            Rejected(() => Cer([0x24, 0x80, .. segment, .. segment, 0x04, 0x00, 0x00, 0x00]), "the last segment must not be empty (9.2)");

            // A character string is made of OCTET STRING segments too.
            Assert.AreEqual(1, Cer([0x2C, 0x80, .. segment, .. segment, 0x00, 0x00]).Count);
            Rejected(() => Cer([0x2C, 0x80, .. segment, .. segment, 0x04, 0x00, 0x00, 0x00]), "the last segment must not be empty (9.2)");

            // BIT STRING: a last segment of the octet of the unused bits alone.
            byte[] bits = [0x03, 0x82, 0x03, 0xE8, 0x00, .. Repeat(0x41, 999)];
            Assert.AreEqual(1, Cer([0x23, 0x80, .. bits, .. bits, 0x00, 0x00]).Count);
            Assert.AreEqual(1, Cer([0x23, 0x80, .. bits, .. bits, 0x03, 0x02, 0x00, 0x41, 0x00, 0x00]).Count);
            Rejected(() => Cer([0x23, 0x80, .. bits, .. bits, 0x03, 0x01, 0x00, 0x00, 0x00]), "the last segment must not be empty (9.2)");

            // 1000 octets and a segment without octets: a string that short is not in segments at all.
            Rejected(() => Cer([0x24, 0x80, .. segment, 0x04, 0x00, 0x00, 0x00]), "strings of up to 1000 octets must be primitive");

            // BER takes them.
            Assert.AreEqual(2000, Decoder.Decode([0x24, 0x80, .. segment, .. segment, 0x04, 0x00, 0x00, 0x00])[0].ReadOctetString().Length);
        }

        // ---------------------------------------------------------------
        // NoData: what identifier and length octets say by themselves.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("01 02", "BOOLEAN must have one contents octet")]
        [DataRow("01 00", "BOOLEAN must have one contents octet")]
        [DataRow("21 01", "Boolean must use the primitive form")]
        [DataRow("02 00", "INTEGER must have at least one contents octet")]
        [DataRow("0A 00", "INTEGER must have at least one contents octet")]
        [DataRow("22 01", "Integer must use the primitive form")]
        [DataRow("05 01", "NULL must have no contents")]
        [DataRow("25 00", "Null must use the primitive form")]
        [DataRow("26 01", "ObjectIdentifier must use the primitive form")]
        [DataRow("06 00", "")]
        [DataRow("29 01", "Real must use the primitive form")]
        [DataRow("10 00", "Sequence must use the constructed form")]
        [DataRow("11 00", "Set must use the constructed form")]
        [DataRow("24 02", "strings must use the primitive form")]
        [DataRow("2C 02", "strings must use the primitive form")]
        [DataRow("03 00", "BIT STRING must have the unused bits octet")]
        [DataRow("08 00", "External must use the constructed form")]
        [DataRow("2E 01", "Time must use the primitive form")]
        [DataRow("0E 00", "the contents are not a valid Time")]
        [DataRow("0F 00", "universal tag number 15 is not assigned")]
        [DataRow("00 00", "end-of-contents octets out of an indefinite-length encoding")]
        [DataRow("30 02 00 00", "end-of-contents octets out of an indefinite-length encoding")]
        public void NoData_Der_ChecksWhatTheHeadersSay(string hex, string message)
        {
            Rejected(() => Decoder.Decode(Hex(hex), DecodeOptions.NoData | DecodeOptions.RequireDer), message);

            // Without the strict option, and for a tag the schema alone knows, as it was.
            Assert.IsTrue(Decoder.Decode(Hex(hex), DecodeOptions.NoData).Count > 0);
            byte[] tagged = Hex(hex);
            tagged[0] = (byte)(0x80 | (tagged[0] & 0x20) | 0x01);
            if (!hex.StartsWith("30", StringComparison.Ordinal))
            {
                Assert.IsTrue(Decoder.Decode(tagged, DecodeOptions.NoData | DecodeOptions.RequireDer).Count > 0);
            }
        }

        [TestMethod]
        public void NoData_Cer_ChecksWhatTheHeadersSay()
        {
            const DecodeOptions Options = DecodeOptions.NoData | DecodeOptions.RequireCer;

            // The headers of SEQUENCE { BOOLEAN, OCTET STRING of 1000, NULL } and its end.
            Assert.AreEqual(5, Decoder.Decode(Hex("30 80 01 01 04 82 03 E8 05 00 00 00"), Options).Count);
            // A string of 1001 octets is in segments.
            Rejected(() => Decoder.Decode(Hex("04 82 03 E9"), Options), "strings longer than 1000 octets must be constructed");
            Assert.AreEqual(4, Decoder.Decode(Hex("24 80 04 82 03 E8 04 01 00 00"), Options).Count);
            // One end for each indefinite length, and no other.
            Rejected(() => Decoder.Decode(Hex("30 80 00 00 00 00"), Options), "end-of-contents octets out of an indefinite-length encoding");
            Rejected(() => Decoder.Decode(Hex("30 80 01 02 00 00"), Options), "BOOLEAN must have one contents octet");
            Rejected(() => Decoder.Decode(Hex("30 80 30 80 05 01 00 00 00 00"), Options), "NULL must have no contents");
            Assert.AreEqual(4, Decoder.Decode(Hex("30 80 30 80 00 00 00 00"), Options).Count);
        }

        [TestMethod]
        public void NoData_ValidHeaders_AreStillRead()
        {
            // The headers of a certificate-like value: each type with a length it can have.
            byte[] headers = Hex("30 82 01 00 02 01 01 01 0A 01 05 00 06 03 09 08 04 00 03 01 0C 00 13 05 17 0D 18 0F 31 03");
            Assert.AreEqual(14, Decoder.Decode(headers, DecodeOptions.NoData | DecodeOptions.RequireDer).Count);
        }
    }
}
