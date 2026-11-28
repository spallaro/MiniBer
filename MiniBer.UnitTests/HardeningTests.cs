using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Text and data that must be rejected with an exception, not crash the process or pass unnoticed:
    /// nesting limits of the ASN.1 parser, CHOICEs that contain themselves, constructed types in
    /// primitive form, segments of constructed strings, characters of the restricted string types.
    /// </summary>
    [TestClass]
    public sealed class HardeningTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

        // ---------------------------------------------------------------
        // Parser: nesting limit instead of a stack overflow.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow(101)]
        [DataRow(5000)]
        [DataRow(200000)]
        public void Parse_TypesNestedTooDeep_Throw(int levels)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN T ::= {Repeat("SEQUENCE OF ", levels)}INTEGER END"));
            StringAssert.Contains(ex.Message, "nested more than 100 levels");

            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN T ::= {Repeat("SEQUENCE { a ", levels)}INTEGER{Repeat(" }", levels)} END"));

            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN T ::= {Repeat("[1] ", levels)}INTEGER END"));
        }

        [TestMethod]
        public void Parse_ValuesNestedTooDeep_Throw()
        {
            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN T ::= SEQUENCE {{ a INTEGER }} x T ::= {Repeat("{ a ", 5000)}1{Repeat(" }", 5000)} END"));

            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN T ::= CHOICE {{ a INTEGER }} x T ::= {Repeat("a : ", 5000)}1 END"));
        }

        [TestMethod]
        public void Parse_TypesNestedWithinTheLimit_AreParsed()
        {
            var schema = Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN T ::= {Repeat("SEQUENCE OF ", 90)}INTEGER END");

            var type = schema.GetType("T");
            int depth = 0;
            for (var t = type; t.ElementType != null; t = t.ElementType) depth++;
            Assert.AreEqual(90, depth);
            Assert.IsTrue(type.ToString().Length > 0);
        }

        // ---------------------------------------------------------------
        // A CHOICE can't be its own alternative without a tag.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("A ::= CHOICE { x A, y INTEGER }")]
        [DataRow("A ::= CHOICE { x B, y INTEGER } B ::= A")]
        [DataRow("A ::= CHOICE { x B, y INTEGER } B ::= CHOICE { z C } C ::= A")]
        [DataRow("T ::= SEQUENCE { f CHOICE { x T2, y INTEGER } } T2 ::= CHOICE { w T2 }")]
        public void Parse_ChoiceInsideItselfWithoutATag_Throws(string assignments)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN {assignments} END"));
            StringAssert.Contains(ex.Message, "alternative of itself");
        }

        [TestMethod]
        public void Parse_ChoiceInsideItselfWithATag_IsDecoded()
        {
            // The tag tells the levels apart: [0] { [0] { 5 } }.
            var tagged = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN A ::= CHOICE { x [0] A, y INTEGER } END");
            var a = tagged.Decode(Hex("A0 05 A0 03 02 01 05"), "A");
            Assert.AreEqual(5, a.Get("x.x.y")!.Int32);

            // AUTOMATIC TAGS gives the alternatives their tags.
            var automatic = Asn1Schema.Parse("M DEFINITIONS AUTOMATIC TAGS ::= BEGIN A ::= CHOICE { x A, y INTEGER } END");
            Assert.AreEqual(5, automatic.Decode(Hex("A0 03 81 01 05"), "A").Get("x.y")!.Int32);

            // Through a SEQUENCE, a value is consumed at every level.
            var list = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN L ::= CHOICE { end NULL, more SEQUENCE { v INTEGER, next L } } END");
            Assert.AreEqual("end", list.Decode(Hex("30 05 02 01 01 05 00"), "L").Get("more.next")!.Choice);
        }

        // ---------------------------------------------------------------
        // SEQUENCE, SET, SEQUENCE OF and SET OF are always constructed.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Constructed = new(() => Asn1Schema.Parse(@"
            M DEFINITIONS IMPLICIT TAGS ::= BEGIN
                T ::= SEQUENCE { a [0] SEQUENCE { x INTEGER OPTIONAL }, b INTEGER OPTIONAL }
                U ::= SEQUENCE { x INTEGER OPTIONAL }
                V ::= SEQUENCE { a [0] SEQUENCE OF INTEGER }
                W ::= SEQUENCE { a [0] SET { x INTEGER OPTIONAL }, b [1] SET OF INTEGER }
            END"));

        [TestMethod]
        [DataRow("30 05 80 03 DE AD BE", "T")] // [0] IMPLICIT SEQUENCE, primitive, with contents
        [DataRow("30 02 80 00", "T")]          // primitive and empty
        [DataRow("10 03 DE AD BE", "U")]       // universal SEQUENCE tag, primitive
        [DataRow("30 04 80 02 01 02", "V")]    // SEQUENCE OF
        [DataRow("30 04 80 00 A1 00", "W")]    // SET
        [DataRow("30 04 A0 00 81 00", "W")]    // SET OF
        public void Decode_ConstructedTypeInPrimitiveForm_Throws(string data, string type)
        {
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Constructed.Value.Decode(Hex(data), type));
            StringAssert.Contains(ex.Message, "must use the constructed form");

            Assert.ThrowsException<Asn1ParseException>(() => Constructed.Value.Decode(Hex(data), type, DecodeOptions.RequireDer));
        }

        [TestMethod]
        public void Decode_EmptyConstructedTypes_AreStillAccepted()
        {
            Assert.AreEqual(0, Constructed.Value.Decode(Hex("30 02 A0 00"), "T", DecodeOptions.RequireDer)["a"]!.Fields.Count);
            Assert.AreEqual(0, Constructed.Value.Decode(Hex("30 04 A0 00 A1 00"), "W", DecodeOptions.RequireDer)["b"]!.Items.Count);
        }

        // ---------------------------------------------------------------
        // Segments of constructed strings.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("24 07 02 01 AA 05 00 04 00")]       // an INTEGER and a NULL among the segments
        [DataRow("24 05 24 03 02 01 AA")]             // nested
        [DataRow("24 03 84 01 AA")]                   // a context tag
        [DataRow("24 04 03 02 00 AA")]                // a BIT STRING segment
        public void ReadOctetString_ForeignSegments_Throw(string data)
        {
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex(data))[0].ReadOctetString());
            StringAssert.Contains(ex.Message, "can't be a segment");
        }

        [TestMethod]
        public void ReadBitString_ForeignSegments_Throw()
        {
            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex("23 03 04 01 AA"))[0].ReadBitString());
            Assert.AreEqual("1010", Decoder.Decode(Hex("23 04 03 02 04 A0"))[0].ReadBitString().ToString());
        }

        [TestMethod]
        public void ReadString_Segments_OctetStringOrTheStringTypeItself()
        {
            // X.690 8.23.6: a character string is encoded as an OCTET STRING, so are its segments.
            Assert.AreEqual("ab", Decoder.Decode(Hex("2C 06 04 01 61 04 01 62"))[0].ReadString());
            // Segments with the tag of the string type: written by some encoders, accepted.
            Assert.AreEqual("ab", Decoder.Decode(Hex("2C 06 0C 01 61 0C 01 62"))[0].ReadString());
            // Nested, mixed.
            Assert.AreEqual("abc", Decoder.Decode(Hex("2C 80 04 01 61 24 06 04 01 62 0C 01 63 00 00"))[0].ReadString());
            // Another string type is not a segment.
            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex("2C 03 16 01 61"))[0].ReadString());
            // Implicitly tagged: the type is given by the caller.
            Assert.AreEqual("ab", Decoder.Decode(Hex("A0 06 16 01 61 04 01 62"))[0].ReadString(UniversalTypes.IA5String));
        }

        [TestMethod]
        public void Encode_DecodedConstructedStrings_StillNormalized()
        {
            // BER constructed UTF8String with its own tag on the segments, to DER.
            Assert.AreEqual("0C 02 61 62", Hex(Encoder.Encode(Decoder.Decode(Hex("2C 06 0C 01 61 0C 01 62")))));
            // A long string written with CER is read back.
            var text = new string('x', 2500);
            var cer = Encoder.Encode(Node.Utf8String(text), EncodingRules.Cer);
            Assert.AreEqual(text, Decoder.Decode(cer, DecodeOptions.RequireCer)[0].ReadString());
        }

        // ---------------------------------------------------------------
        // Strict decoding: characters of the restricted string types.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("13 02 FF 00", "PrintableString")]
        [DataRow("13 03 61 40 62", "PrintableString")] // '@'
        [DataRow("12 02 31 61", "NumericString")]
        [DataRow("16 02 61 80", "IA5String")]
        [DataRow("1A 02 61 1F", "VisibleString")]
        [DataRow("0C 02 C3 28", "Utf8String")]         // invalid UTF-8
        [DataRow("1E 03 00 61 00", "BmpString")]       // odd length
        [DataRow("1E 04 D8 00 DC 00", "BmpString")]    // surrogates: not in the Basic Multilingual Plane
        [DataRow("1C 03 00 00 00", "UniversalString")] // length not a multiple of 4
        public void Decode_Strict_InvalidCharacters_Throw(string data, string type)
        {
            Assert.AreEqual(1, Decoder.Decode(Hex(data)).Count); // BER: found only when the value is read

            var der = Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex(data), DecodeOptions.RequireDer));
            StringAssert.Contains(der.Message, "Not valid DER");
            StringAssert.Contains(der.Message, type);

            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex(data), DecodeOptions.RequireCer));
        }

        [TestMethod]
        [DataRow("13 0C 41 7A 30 39 20 27 28 29 2B 2C 2D 2E")] // PrintableString "Az09 '()+,-."
        [DataRow("13 05 2F 3A 3D 3F 61")]                      // "/:=?a"
        [DataRow("12 03 31 20 32")]                            // NumericString "1 2"
        [DataRow("16 03 00 7F 40")]                            // IA5String: all of ASCII
        [DataRow("1A 02 20 7E")]                               // VisibleString
        [DataRow("0C 03 E2 82 AC")]                            // UTF8String "€"
        [DataRow("1E 02 20 AC")]                               // BMPString "€"
        [DataRow("1C 04 00 01 F6 00")]                         // UniversalString, U+1F600
        [DataRow("14 02 FF 80")]                               // T61String: not checked
        public void Decode_Strict_ValidCharacters_Pass(string data)
        {
            Assert.AreEqual(1, Decoder.Decode(Hex(data), DecodeOptions.RequireDer).Count);
        }

        [TestMethod]
        public void Decode_Strict_InvalidCharactersUnderAnImplicitTag_ThrowWithTheSchema()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS IMPLICIT TAGS ::= BEGIN T ::= SEQUENCE { name [0] PrintableString } END");
            var data = Hex("30 05 80 03 61 40 62"); // "a@b"

            Assert.AreEqual("a@b", schema.Decode(data, "T")["name"]!.Text);
            Decoder.Decode(data, DecodeOptions.RequireDer); // without the schema the type is unknown

            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "T", DecodeOptions.RequireDer));
            StringAssert.Contains(ex.Message, "T.name");
            StringAssert.Contains(ex.Message, "0x40");
        }
    }
}
