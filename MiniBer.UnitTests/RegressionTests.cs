using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Regression tests for the decoder fixes of version 2.0.0.
    /// </summary>
    [TestClass]
    public sealed class RegressionTests
    {
        // ---------------------------------------------------------------
        // Multi-octet tag numbers (X.690 8.1.2.4.2): base 128, not a sum.
        // ---------------------------------------------------------------

        [TestMethod]
        public void MultiOctetTag_TwoSubsequentOctets_Is129()
        {
            var nodes = Decoder.Decode([0x9F, 0x81, 0x01, 0x00]);

            Assert.AreEqual(1, nodes.Count);
            Assert.AreEqual(129, nodes[0].TagNumber);
            Assert.AreEqual(Classes.ContextSpecific, nodes[0].Class);
            CollectionAssert.AreEqual(new byte[] { 0x9F, 0x81, 0x01 }, nodes[0].IdentifierOctets!.ToArray());
        }

        [TestMethod]
        public void MultiOctetTag_256()
        {
            var nodes = Decoder.Decode([0x9F, 0x82, 0x00, 0x00]);

            Assert.AreEqual(256, nodes[0].TagNumber);
        }

        [TestMethod]
        public void MultiOctetTag_Universal1F_81_01_IsValid()
        {
            // DATA.md lists this as invalid, but it is a complete encoding: tag 129, length 0.
            var nodes = Decoder.Decode([0x1F, 0x81, 0x01, 0x00]);

            Assert.AreEqual(1, nodes.Count);
            Assert.AreEqual(129, nodes[0].TagNumber);
            Assert.AreEqual(Classes.Universal, nodes[0].Class);
            Assert.AreEqual(0, nodes[0].Length);
        }

        [TestMethod]
        public void MultiOctetTag_TooLarge_Throws()
        {
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode([0x9F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 0x00]));
        }

        // ---------------------------------------------------------------
        // Definite lengths (X.690 8.1.3.5).
        // ---------------------------------------------------------------

        [TestMethod]
        public void LongFormLength_128_IsDefinite()
        {
            var data = new byte[3 + 128];
            data[0] = 0x04;
            data[1] = 0x81;
            data[2] = 0x80;
            for (int i = 3; i < data.Length; i++) data[i] = 0x41;

            var nodes = Decoder.Decode(data);

            Assert.AreEqual(1, nodes.Count);
            Assert.IsFalse(nodes[0].IndefiniteLength);
            Assert.AreEqual(128, nodes[0].Length);
            Assert.AreEqual(128, nodes[0].Contents!.Length);
        }

        [TestMethod]
        public void LongFormLength_TwoOctets()
        {
            var data = new byte[4 + 300];
            data[0] = 0x04;
            data[1] = 0x82;
            data[2] = 0x01;
            data[3] = 0x2C;

            var nodes = Decoder.Decode(data);

            Assert.AreEqual(300, nodes[0].Length);
        }

        [TestMethod]
        public void LongFormLength_LeadingZeroOctets_AreAccepted()
        {
            // Not minimal (invalid in DER) but valid BER.
            var nodes = Decoder.Decode([0x04, 0x83, 0x00, 0x00, 0x02, 0xAB, 0xCD]);

            Assert.AreEqual(2, nodes[0].Length);
            CollectionAssert.AreEqual(new byte[] { 0xAB, 0xCD }, nodes[0].Contents);
        }

        [TestMethod]
        public void LongFormLength_Overflow_Throws()
        {
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode([0x04, 0x84, 0xFF, 0xFF, 0xFF, 0xFF]));
        }

        [TestMethod]
        public void LongFormLength_GreaterThanAvailableData_Throws()
        {
            Assert.ThrowsException<UnexpectedEndOfStreamException>(() =>
                Decoder.Decode([0x04, 0x84, 0x7F, 0xFF, 0xFF, 0xFF, 0x00]));
        }

        [TestMethod]
        public void LengthOctetFF_IsReserved_Throws()
        {
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode([0x04, 0xFF, 0x00]));
        }

        // ---------------------------------------------------------------
        // Indefinite length (X.690 8.1.3.6 and 8.1.5).
        // ---------------------------------------------------------------

        [TestMethod]
        public void IndefiniteLength_Sequence()
        {
            var nodes = Decoder.Decode([0x30, 0x80, 0x02, 0x01, 0x01, 0x00, 0x00]);

            Assert.AreEqual(1, nodes.Count);
            var seq = nodes[0];
            Assert.IsTrue(seq.IndefiniteLength);
            Assert.AreEqual(3, seq.Length);
            CollectionAssert.AreEqual(new byte[] { 0x02, 0x01, 0x01 }, seq.Contents);
            Assert.IsNotNull(seq.Nodes);
            Assert.AreEqual(1, seq.Nodes.Count);
            Assert.AreEqual(0x02, seq.Nodes[0].TagNumber);
            CollectionAssert.AreEqual(new byte[] { 0x01 }, seq.Nodes[0].Contents);
        }

        [TestMethod]
        public void IndefiniteLength_ContentsWithZeroBytes()
        {
            // INTEGER 256 (02 02 01 00) followed by INTEGER 0 (02 01 00): zero bytes
            // inside the contents must not be taken for end-of-contents.
            var nodes = Decoder.Decode([
                0x30, 0x80,
                    0x02, 0x02, 0x01, 0x00,
                    0x02, 0x01, 0x00,
                0x00, 0x00,
                0x01, 0x01, 0xFF]);

            Assert.AreEqual(2, nodes.Count);
            Assert.AreEqual(2, nodes[0].Nodes!.Count);
            CollectionAssert.AreEqual(new byte[] { 0x01, 0x00 }, nodes[0].Nodes![0].Contents);
            CollectionAssert.AreEqual(new byte[] { 0x00 }, nodes[0].Nodes![1].Contents);
            Assert.AreEqual(0x01, nodes[1].TagNumber);
        }

        [TestMethod]
        public void IndefiniteLength_Nested_CerExample()
        {
            // DATA.md, CER valid data #1, with the constructed OCTET STRING identifier 0x24:
            // DATA.md writes 0x04 (primitive), and a primitive encoding cannot have an indefinite length.
            var nodes = Decoder.Decode([
                0x30, 0x80,
                    0x30, 0x80,
                        0x24, 0x80,
                            0x04, 0x02, 0x61, 0x62,
                            0x04, 0x02, 0x63, 0x64,
                        0x00, 0x00,
                    0x00, 0x00,
                    0x02, 0x01, 0x01,
                0x00, 0x00]);

            Assert.AreEqual(1, nodes.Count);
            var outer = nodes[0];
            Assert.AreEqual(2, outer.Nodes!.Count);

            var octetString = outer.SearchPathFrom(0, 0);
            Assert.IsNotNull(octetString);
            Assert.IsTrue(octetString.IndefiniteLength);
            Assert.AreEqual(2, octetString.Nodes!.Count);
            CollectionAssert.AreEqual(new byte[] { 0x63, 0x64 }, octetString.Nodes![1].Contents);

            Assert.AreEqual(0x02, outer.Nodes![1].TagNumber);
        }

        [TestMethod]
        public void IndefiniteLength_Empty()
        {
            var nodes = Decoder.Decode([0x30, 0x80, 0x00, 0x00]);

            Assert.AreEqual(1, nodes.Count);
            Assert.IsTrue(nodes[0].IndefiniteLength);
            Assert.AreEqual(0, nodes[0].Length);
            Assert.AreEqual(0, nodes[0].Contents!.Length);
        }

        [TestMethod]
        public void IndefiniteLength_Primitive_Throws()
        {
            // DATA.md, BER invalid data #3.
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode([0x04, 0x80, 0x61, 0x62, 0x63]));
        }

        [TestMethod]
        public void IndefiniteLength_MissingEndOfContents_Throws()
        {
            Assert.ThrowsException<UnexpectedEndOfStreamException>(() =>
                Decoder.Decode([0x30, 0x80, 0x02, 0x01, 0x01]));
        }

        [TestMethod]
        public void IndefiniteLength_InnerMissingEndOfContents_Throws()
        {
            // Only one end-of-contents for two indefinite SEQUENCEs.
            Assert.ThrowsException<UnexpectedEndOfStreamException>(() =>
                Decoder.Decode([0x30, 0x80, 0x30, 0x80, 0x02, 0x01, 0x01, 0x00, 0x00]));
        }

        // ---------------------------------------------------------------
        // BER vectors from DATA.md.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow(new byte[] { 0x30, 0x07, 0x02, 0x01, 0xA9, 0x04, 0x02, 0x48, 0x69 }, 2)]
        // DATA.md valid #3 declares length 0x0B, but 15 bytes follow: the correct length is 0x0F.
        [DataRow(new byte[] { 0x30, 0x0F, 0x04, 0x05, 0x48, 0x65, 0x6C, 0x6C, 0x6F, 0x30, 0x06, 0x02, 0x01, 0x0A, 0x02, 0x01, 0x14 }, 2)]
        [DataRow(new byte[] { 0x30, 0x0B, 0xA0, 0x09, 0x02, 0x01, 0x05, 0x02, 0x01, 0x0A, 0x02, 0x01, 0x0F }, 1)]
        [DataRow(new byte[] { 0x30, 0x0A, 0x31, 0x08, 0x02, 0x02, 0x00, 0x64, 0x02, 0x02, 0x00, 0xC8 }, 1)]
        public void Ber_ValidVectors(byte[] data, int expectedChildren)
        {
            var nodes = Decoder.Decode(data);

            Assert.AreEqual(1, nodes.Count);
            Assert.AreEqual(expectedChildren, nodes[0].Nodes!.Count);
        }

        [TestMethod]
        [DataRow(new byte[] { 0x30, 0x09, 0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01 })]
        // Listed as valid #2 in DATA.md, but the outer length (9) leaves a lone 0x01 inside the SEQUENCE.
        [DataRow(new byte[] { 0x30, 0x09, 0x30, 0x06, 0x02, 0x01, 0x01, 0x02, 0x01, 0x02, 0x01, 0x01, 0xFF })]
        [DataRow(new byte[] { 0x30, 0x08, 0x30, 0x07, 0x02, 0x01, 0x01, 0x02, 0x01, 0x02, 0x01, 0x02 })]
        [DataRow(new byte[] { 0x04, 0x80, 0x61, 0x62, 0x63 })]
        [DataRow(new byte[] { 0x30, 0x02, 0x02, 0x81, 0x80 })]
        // DATA.md valid #3 as written: outer length 0x0B cuts the inner SEQUENCE.
        [DataRow(new byte[] { 0x30, 0x0B, 0x04, 0x05, 0x48, 0x65, 0x6C, 0x6C, 0x6F, 0x30, 0x06, 0x02, 0x01, 0x0A, 0x02, 0x01, 0x14 })]
        public void Ber_InvalidVectors_Throw(byte[] data)
        {
            try
            {
                Decoder.Decode(data);
            }
            catch (Asn1ParseException)
            {
                return;
            }
            Assert.Fail("Asn1ParseException (or a derived exception) expected.");
        }

        // ---------------------------------------------------------------
        // Offsets.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Offsets_IncludeHeaders()
        {
            var nodes = Decoder.Decode([
                0x01, 0x01, 0xFF,             // 0
                0x30, 0x06,                   // 3
                    0x02, 0x01, 0x01,         // 5
                    0x02, 0x01, 0x02,         // 8
                0x04, 0x81, 0x01, 0xAA]);     // 11

            Assert.AreEqual(0, nodes[0].Offset);
            Assert.AreEqual(3, nodes[1].Offset);
            Assert.AreEqual(5, nodes[1].Nodes![0].Offset);
            Assert.AreEqual(8, nodes[1].Nodes![1].Offset);
            Assert.AreEqual(11, nodes[2].Offset);
        }

        [TestMethod]
        public void Offsets_TryParseSubNodes_StartAtContents()
        {
            // OCTET STRING (primitive) wrapping an INTEGER.
            var nodes = Decoder.Decode([0x01, 0x01, 0xFF, 0x04, 0x03, 0x02, 0x01, 0x05]);

            Assert.IsTrue(nodes[1].TryParseSubNodes(out var inner));
            Assert.AreEqual(5, inner![0].Offset);
        }

        // ---------------------------------------------------------------
        // SearchPath.
        // ---------------------------------------------------------------

        [TestMethod]
        public void SearchPath_EmptyPath_ReturnsNull()
        {
            var nodes = Decoder.Decode([0x30, 0x03, 0x02, 0x01, 0x01]);

            Assert.IsNull(nodes.SearchPath());
        }

        [TestMethod]
        public void SearchPath_OutOfRange_ReturnsNull()
        {
            var nodes = Decoder.Decode([0x30, 0x03, 0x02, 0x01, 0x01]);

            Assert.IsNull(nodes.SearchPath(5, 0));
            Assert.IsNull(nodes.SearchPath(0, 1));
            Assert.IsNull(nodes.SearchPath(-1));
            Assert.IsNull(nodes.SearchPath(0, 0, 0));
        }

        [TestMethod]
        public void SearchPath_IntoParsedPrimitive()
        {
            var nodes = Decoder.Decode([0x04, 0x03, 0x02, 0x01, 0x05]);
            Assert.IsTrue(nodes[0].TryParseSubNodes(out var inner));

            // The parsed nodes are a list of their own: the node is not changed.
            Assert.IsNull(nodes.SearchPath(0, 0));
            var found = inner!.SearchPath(0);

            Assert.IsNotNull(found);
            Assert.AreEqual(0x02, found.TagNumber);
        }

        [TestMethod]
        public void Encode_EmptyUniversalZeroInsideIndefiniteLength_Throws()
        {
            // 00 00 inside an indefinite length would be read as its end: the node would be lost.
            var nodes = Decoder.Decode([0x30, 0x02, 0x00, 0x00]);

            CollectionAssert.AreEqual(new byte[] { 0x30, 0x02, 0x00, 0x00 }, Encoder.Encode(nodes, EncodingRules.Ber));
            CollectionAssert.AreEqual(new byte[] { 0x30, 0x02, 0x00, 0x00 }, Encoder.Encode(nodes, EncodingRules.Der));
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Encoder.Encode(nodes, EncodingRules.Cer));
            StringAssert.Contains(ex.Message, "end-of-contents");

            // With contents it is not the end-of-contents octets: it is written.
            var withContents = Decoder.Decode([0x30, 0x03, 0x00, 0x01, 0x05]);
            CollectionAssert.AreEqual(
                new byte[] { 0x30, 0x80, 0x00, 0x01, 0x05, 0x00, 0x00 }, Encoder.Encode(withContents, EncodingRules.Cer));
        }

        [TestMethod]
        [DataRow("T{X} ::= SEQUENCE { a CLASS { &id INTEGER } } U ::= T{INTEGER}")]
        [DataRow("T{X} ::= SEQUENCE { a X } U ::= T{CLASS { &id INTEGER }}")]
        public void Schema_ClassInsideParameterizedType_ThrowsAsn1SchemaException(string body)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse("M DEFINITIONS ::= BEGIN " + body + " END"));

            StringAssert.Contains(ex.Message, "Information object classes are not supported here.");
            Assert.AreEqual("M", ex.ModuleName);
            Assert.AreEqual(1, ex.Line);
            Assert.IsTrue(ex.Column > 0);
        }
    }

    internal static class TestExtensions
    {
        internal static Node? SearchPathFrom(this Node node, params int[] path) =>
            node.Nodes?.SearchPath(path);
    }
}
