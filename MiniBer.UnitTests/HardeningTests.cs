using System.Numerics;
using MiniBer.Schema;
using MiniBer.UnitTests.Generated.MiniBerChecks;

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

        // ---------------------------------------------------------------
        // ENUMERATED items, INTEGER ranges, integers that don't fit.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Checks = new(() => Asn1Schema.Parse(@"
            C DEFINITIONS ::= BEGIN
                Level ::= ENUMERATED { low(0), high(1) }
                Grade ::= ENUMERATED { a(0), b(1), ... }
                Small ::= INTEGER (1..1000)
                Smaller ::= Small (1..10)
                Signed ::= INTEGER (-5..MAX)
                UpTo ::= INTEGER (MIN..top)
                Open ::= INTEGER (1..10, ...)
                Either ::= INTEGER (1..10 | 20..30)
                top INTEGER ::= 7
                S ::= SEQUENCE { n [0] IMPLICIT INTEGER (1..3) }
            END"));

        [TestMethod]
        public void Decode_EnumeratedValueThatIsNotAnItem_Throws()
        {
            Assert.AreEqual("high", Checks.Value.Decode(Hex("0A 01 01"), "Level").NamedValue);

            var ex = Assert.ThrowsException<Asn1ParseException>(() => Checks.Value.Decode(Hex("0A 01 4D"), "Level"));
            StringAssert.Contains(ex.Message, "is not an item of");

            // Extensible: an item of a later version.
            var later = Checks.Value.Decode(Hex("0A 01 4D"), "Grade", DecodeOptions.RequireDer);
            Assert.AreEqual(77, later.Int32);
            Assert.IsNull(later.NamedValue);
        }

        [TestMethod]
        [DataRow("02 01 00", "Small")]      // below
        [DataRow("02 02 13 88", "Small")]   // 5000
        [DataRow("02 01 0B", "Smaller")]    // 11: within Small, out of its own range
        [DataRow("02 02 03 E9", "Smaller")] // 1001: out of the range of the type it refers to
        [DataRow("02 01 FA", "Signed")]     // -6
        [DataRow("02 01 08", "UpTo")]       // above the value reference
        public void Decode_Strict_IntegerOutOfItsRange_Throws(string data, string type)
        {
            Checks.Value.Decode(Hex(data), type); // not checked without a strict option

            var ex = Assert.ThrowsException<Asn1ParseException>(() => Checks.Value.Decode(Hex(data), type, DecodeOptions.RequireDer));
            StringAssert.Contains(ex.Message, "out of the range");
            Assert.ThrowsException<Asn1ParseException>(() => Checks.Value.Decode(Hex(data), type, DecodeOptions.RequireCer));
        }

        [TestMethod]
        [DataRow("02 01 01", "Small")]
        [DataRow("02 02 03 E8", "Small")]
        [DataRow("02 01 0A", "Smaller")]
        [DataRow("02 01 FB", "Signed")]
        [DataRow("02 09 01 00 00 00 00 00 00 00 00", "Signed")] // MAX: no upper bound
        [DataRow("02 01 07", "UpTo")]
        [DataRow("02 09 FF 00 00 00 00 00 00 00 00", "UpTo")]   // MIN: no lower bound
        [DataRow("02 01 63", "Open")]                           // extensible: not checked
        [DataRow("02 01 0F", "Either")]                         // unions are not interpreted
        public void Decode_Strict_IntegerWithinItsRange_Passes(string data, string type)
        {
            var strict = Checks.Value.Decode(Hex(data), type, DecodeOptions.RequireDer);

            Assert.AreEqual(Checks.Value.Decode(Hex(data), type).Integer, strict.Integer);
        }

        [TestMethod]
        public void Decode_Strict_IntegerRangeUnderAnImplicitTag()
        {
            Assert.AreEqual(3, Checks.Value.Decode(Hex("30 03 80 01 03"), "S", DecodeOptions.RequireDer)["n"]!.Int32);
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Checks.Value.Decode(Hex("30 03 80 01 04"), "S", DecodeOptions.RequireDer));
            StringAssert.Contains(ex.Message, "S.n");
        }

        [TestMethod]
        public void Element_IntegerThatDoesNotFit_ThrowsAsn1ParseException()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= INTEGER END");
            var big = schema.Decode(Hex("02 09 01 00 00 00 00 00 00 00 00"), "T"); // 2^64

            Assert.AreEqual(BigInteger.Pow(2, 64), big.Integer);
            StringAssert.Contains(Assert.ThrowsException<Asn1ParseException>(() => big.Int32).Message, "doesn't fit an Int32");
            StringAssert.Contains(Assert.ThrowsException<Asn1ParseException>(() => big.Int64).Message, "doesn't fit an Int64");

            var five = schema.Decode(Hex("02 05 01 00 00 00 00"), "T"); // 2^32
            Assert.AreEqual(4294967296L, five.Int64);
            Assert.ThrowsException<Asn1ParseException>(() => five.Int32);
            Assert.AreEqual(int.MinValue, schema.Decode(Hex("02 04 80 00 00 00"), "T").Int32);
        }

        [TestMethod]
        public void Generated_ValuesOutOfTheirTypes_ThrowAsn1ParseException()
        {
            // Small ::= SEQUENCE { n INTEGER (1..1000), level Level, wide INTEGER (0..maxWide) }
            var valid = new Small { N = 5, Level = Level.High, Wide = 5000000000 };
            var back = Small.Decode(valid.Encode(), DecodeOptions.RequireDer);
            Assert.AreEqual(5, back.N);
            Assert.AreEqual(Level.High, back.Level);
            Assert.AreEqual(5000000000, back.Wide);

            // n = 2^64: doesn't fit the int of the property.
            Assert.ThrowsException<Asn1ParseException>(() =>
                Small.Decode(Hex("30 11 80 09 01 00 00 00 00 00 00 00 00 81 01 00 82 01 00")));
            // wide = 2^64: doesn't fit the long of the property.
            Assert.ThrowsException<Asn1ParseException>(() =>
                Small.Decode(Hex("30 11 80 01 05 81 01 00 82 09 01 00 00 00 00 00 00 00 00")));
            // level = 77: not an item.
            Assert.ThrowsException<Asn1ParseException>(() => Small.Decode(Hex("30 09 80 01 05 81 01 4D 82 01 00")));
            // n = 5000: fits the int, out of the range; found by strict decoding.
            Assert.AreEqual(5000, Small.Decode(Hex("30 0A 80 02 13 88 81 01 00 82 01 00")).N);
            Assert.ThrowsException<Asn1ParseException>(() =>
                Small.Decode(Hex("30 0A 80 02 13 88 81 01 00 82 01 00"), DecodeOptions.RequireDer));

            // An extensible ENUMERATED keeps the items of later versions.
            Assert.AreEqual((Grade)77, MiniBerChecksModule.DecodeGrade(Hex("0A 01 4D")));
        }

        [TestMethod]
        public void Generated_ChoiceAlternativeNamedNone_DoesNotClashWithTheEnum()
        {
            // Pick ::= CHOICE { none NULL, some INTEGER }
            var pick = new Pick();
            Assert.AreEqual(Pick.Alternatives.None, pick.Choice);

            pick.None2 = Asn1Null.Value;
            Assert.AreEqual(Pick.Alternatives.None2, pick.Choice);
            Assert.AreEqual("80 00", Hex(pick.Encode()));
            Assert.AreEqual(Pick.Alternatives.None2, Pick.Decode(Hex("80 00")).Choice);
        }

        // ---------------------------------------------------------------
        // DEFAULT of a BIT STRING without named bits: trailing zero bits count.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Default_BitStringWithoutNamedBits_TrailingZeroBitsCount()
        {
            var schema = Asn1Schema.Parse(@"M DEFINITIONS ::= BEGIN
                T ::= SEQUENCE { b BIT STRING DEFAULT '101'B, i INTEGER }
                N ::= SEQUENCE { b BIT STRING { x(0), y(1), z(2) } DEFAULT '101'B, i INTEGER }
            END");
            Dictionary<string, object?> With(BitString bits) => new() { ["b"] = bits, ["i"] = 1 };

            // '101'B is the DEFAULT: left out.
            Assert.AreEqual("30 03 02 01 01", Hex(schema.Encode("T", With(new BitString([0xA0], 5)))));
            // '1010'B is another value: written, and read back as it is.
            var encoded = schema.Encode("T", With(new BitString([0xA0], 4)));
            Assert.AreEqual("30 07 03 02 04 A0 02 01 01", Hex(encoded));
            Assert.AreEqual("1010", schema.Decode(encoded, "T", DecodeOptions.RequireDer)["b"]!.Bits.ToString());

            // With named bits, '1010'B is the same value as the DEFAULT.
            Assert.AreEqual("30 03 02 01 01", Hex(schema.Encode("N", With(new BitString([0xA0], 4)))));
        }

        // ---------------------------------------------------------------
        // Nodes.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Utf8String_UnpairedSurrogate_Throws()
        {
            Assert.ThrowsException<ArgumentException>(() => Node.Utf8String("a\uD800b"));
            Assert.ThrowsException<ArgumentException>(() => Node.Utf8String("a\uDC00"));
            Assert.AreEqual("0C 04 F0 9F 98 80", Hex(Encoder.Encode(Node.Utf8String("😀")))); // a pair is fine

            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { s UTF8String } END");
            var ex = Assert.ThrowsException<ArgumentException>(() =>
                schema.Encode("T", new Dictionary<string, object?> { ["s"] = "\uD800" }));
            StringAssert.Contains(ex.Message, "T.s");
        }

        [TestMethod]
        public void Create_CopiesTheContents()
        {
            var contents = new byte[] { 1, 2 };
            var node = Node.Create(Tag.Context(0), contents);
            var octets = Node.OctetString(contents);
            contents[0] = 9;

            Assert.AreEqual("80 02 01 02", Hex(Encoder.Encode(node)));
            Assert.AreEqual("04 02 01 02", Hex(Encoder.Encode(octets)));
        }

        // ---------------------------------------------------------------
        // CER: segments of long strings (X.690 8.23.6, 9.2).
        // ---------------------------------------------------------------

        [TestMethod]
        public void Cer_LongCharacterString_SegmentsAreOctetStrings()
        {
            var text = new string('x', 1001);
            var cer = Encoder.Encode(Node.Utf8String(text), EncodingRules.Cer);

            // 2C 80, then OCTET STRING segments: 04 82 03 E8 (1000 octets), 04 01 (1 octet), 00 00.
            Assert.AreEqual("2C 80 04 82 03 E8", Hex(cer.Take(6).ToArray()));
            Assert.AreEqual("04 01 78 00 00", Hex(cer.Skip(cer.Length - 5).ToArray()));
            Assert.AreEqual(text, Decoder.Decode(cer, DecodeOptions.RequireCer)[0].ReadString());

            // Under an implicit tag too.
            var tagged = Encoder.Encode(Node.IA5String(text).Implicit(Tag.Context(0)), EncodingRules.Cer);
            Assert.AreEqual("A0 80 04 82 03 E8", Hex(tagged.Take(6).ToArray()));

            // The same segments with the tag of the string type are not CER (they are still read as BER).
            var own = (byte[])cer.Clone();
            own[2] = 0x0C;
            own[2 + 4 + 1000] = 0x0C;
            Assert.AreEqual(text, Decoder.Decode(own)[0].ReadString());
            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(own, DecodeOptions.RequireCer));
        }

        [TestMethod]
        public void Cer_LongBitAndOctetStrings_KeepTheirSegments()
        {
            var octets = Encoder.Encode(Node.OctetString(new byte[1001]), EncodingRules.Cer);
            Assert.AreEqual("24 80 04 82 03 E8", Hex(octets.Take(6).ToArray()));
            Decoder.Decode(octets, DecodeOptions.RequireCer);

            var bits = Encoder.Encode(Node.BitString(new byte[1001], 3), EncodingRules.Cer);
            Assert.AreEqual("23 80 03 82 03 E8 00", Hex(bits.Take(7).ToArray()));
            Assert.AreEqual(1001 * 8 - 3, Decoder.Decode(bits, DecodeOptions.RequireCer)[0].ReadBitString().Length);
        }

        // ---------------------------------------------------------------
        // Encoder: the same output for built and decoded trees, whatever their shape.
        // ---------------------------------------------------------------

        private static Node RandomNode(Random random, int depth)
        {
            int kind = random.Next(depth >= 6 ? 6 : 10);
            switch (kind)
            {
                case 0: return Node.Integer(random.Next(-70000, 70000));
                case 1: return Node.Boolean(random.Next(2) == 0);
                case 2: return Node.Null();
                case 3: return Node.OctetString(new byte[random.Next(0, 300)]);
                case 4: return Node.Utf8String(new string((char)('a' + random.Next(26)), random.Next(0, 200)));
                case 5: return Node.Integer(random.Next(100)).Implicit(Tag.Context(random.Next(0, 40)));
                default:
                {
                    var children = Enumerable.Range(0, random.Next(0, 6)).Select(_ => RandomNode(random, depth + 1)).ToList();
                    return kind switch
                    {
                        6 => Node.Sequence(children),
                        7 => Node.SetOf(children),
                        8 => Node.Set(children),
                        _ => Node.Create(Tag.Context(random.Next(0, 5)), children),
                    };
                }
            }
        }

        [TestMethod]
        public void Encode_RandomTrees_AreConsistentAcrossRules()
        {
            var random = new Random(20261129);
            for (int i = 0; i < 300; i++)
            {
                var node = RandomNode(random, 0);

                var der = Encoder.Encode(node);
                var decoded = Decoder.Decode(der, DecodeOptions.RequireDer);
                Assert.AreEqual(1, decoded.Count);
                // Decoded DER, written back with every rule that keeps it.
                CollectionAssert.AreEqual(der, Encoder.Encode(decoded, EncodingRules.Ber), $"tree {i}, BER");
                CollectionAssert.AreEqual(der, Encoder.Encode(decoded, EncodingRules.Der), $"tree {i}, DER");
                // The length of a built node is the length of its encoded contents.
                Assert.AreEqual(der.Length, decoded[0].HeaderLength + decoded[0].Length, $"tree {i}");

                var cer = Encoder.Encode(node, EncodingRules.Cer);
                var fromCer = Decoder.Decode(cer, DecodeOptions.RequireCer);
                CollectionAssert.AreEqual(cer, Encoder.Encode(fromCer, EncodingRules.Ber), $"tree {i}, CER as BER");
                CollectionAssert.AreEqual(cer, Encoder.Encode(fromCer, EncodingRules.Cer), $"tree {i}, CER");
                CollectionAssert.AreEqual(der, Encoder.Encode(fromCer, EncodingRules.Der), $"tree {i}, CER to DER");
            }
        }

        [TestMethod]
        public void Encode_DecodedSetInEncodingOrder_IsNotSortedByTag()
        {
            // The two orders differ here: by tag [5] comes before [31], by encoding 9F 1F .. comes
            // before A5 ... This is a valid SET OF (e.g. of a CHOICE), and it is left as it is.
            var setOf = Hex("31 09 9F 1F 01 01 A5 03 02 01 05");
            Decoder.Decode(setOf, DecodeOptions.RequireDer);
            CollectionAssert.AreEqual(setOf, Encoder.Encode(Decoder.Decode(setOf)));

            // In neither order: sorted by tag.
            Assert.AreEqual("31 06 01 01 FF 02 01 05", Hex(Encoder.Encode(Decoder.Decode(Hex("31 06 02 01 05 01 01 FF")))));

            // A built SET is always put in tag order, a built SET OF in encoding order.
            var first = Node.Create(Tag.Context(31), [0x01]);
            var second = Node.Create(Tag.Context(5), Node.Integer(5));
            Assert.AreEqual("31 09 A5 03 02 01 05 9F 1F 01 01", Hex(Encoder.Encode(Node.Set(first, second))));
            Assert.AreEqual("31 09 9F 1F 01 01 A5 03 02 01 05", Hex(Encoder.Encode(Node.SetOf(second, first))));
        }

        // ---------------------------------------------------------------
        // Decoded nodes: identifier and length octets, read from the data on request.
        // ---------------------------------------------------------------

        [TestMethod]
        public void DecodedNode_IdentifierAndLengthOctets()
        {
            var nodes = Decoder.Decode(Hex("DF 82 03 81 02 AB CD 30 80 05 00 00 00"));

            Assert.AreEqual("DF 82 03", Hex(nodes[0].IdentifierOctets!.ToArray()));
            Assert.AreEqual("81 02", Hex(nodes[0].LengthOctets!.ToArray()));
            Assert.AreSame(nodes[0].IdentifierOctets, nodes[0].IdentifierOctets);
            Assert.AreEqual("30", Hex(nodes[1].IdentifierOctets!.ToArray()));
            Assert.AreEqual("80", Hex(nodes[1].LengthOctets!.ToArray()));
            Assert.AreEqual("05", Hex(nodes[1].Nodes![0].IdentifierOctets!.ToArray()));
            Assert.AreEqual(7, nodes[1].Offset);

            // Encoded back byte for byte without the lists ever being asked for.
            var data = Hex("DF 82 03 81 02 AB CD 30 80 05 00 00 00");
            CollectionAssert.AreEqual(data, Encoder.Encode(Decoder.Decode(data), EncodingRules.Ber));

            // Data without contents.
            var dol = Decoder.Decode(Hex("9F 02 06 95 05"), DecodeOptions.NoData);
            Assert.AreEqual("9F 02", Hex(dol[0].IdentifierOctets!.ToArray()));
            Assert.AreEqual("05", Hex(dol[1].LengthOctets!.ToArray()));
        }

        [TestMethod]
        public void TryParseSubNodes_OnlyDataErrorsMeanFalse()
        {
            Assert.IsFalse(Decoder.Decode(Hex("04 02 30 05"))[0].TryParseSubNodes(out var none));
            Assert.IsNull(none);

            var node = Decoder.Decode(Hex("04 02 05 00"))[0];
            Assert.IsTrue(node.TryParseSubNodes(out var inner));
            Assert.AreEqual(Tag.Null, inner![0].Tag);
            Assert.IsNull(node.Nodes); // the node itself is as it was

            // Invalid options are an error of the caller.
            Assert.ThrowsException<ArgumentException>(() =>
                Decoder.Decode(Hex("04 02 05 00"))[0].TryParseSubNodes(DecodeOptions.RequireDer | DecodeOptions.RequireCer, out _));
        }

        // ---------------------------------------------------------------
        // Text made from untrusted data stays small.
        // ---------------------------------------------------------------

        [TestMethod]
        public void ErrorMessages_WithTextFromTheData_AreBoundedAndPrintable()
        {
            var text = "2026\r\nFAKE LOG LINE \"quoted\" " + new string('X', 100000);
            var data = Encoder.Encode(Node.Create(Tag.GeneralizedTime, System.Text.Encoding.ASCII.GetBytes(text)));

            var read = Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(data)[0].ReadGeneralizedTime());
            var strict = Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(data, DecodeOptions.RequireDer));
            var utc = Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(Encoder.Encode(Node.Create(Tag.UtcTime, System.Text.Encoding.ASCII.GetBytes(text))), DecodeOptions.RequireDer));

            foreach (var message in new[] { read.Message, strict.Message, utc.Message })
            {
                Assert.IsTrue(message.Length < 250, message.Length.ToString());
                Assert.IsFalse(message.Contains('\r') || message.Contains('\n'));
                StringAssert.Contains(message, "\"2026??FAKE LOG LINE ?quoted? XXXXXXXXXXX\"... (100029 characters)");
            }

            // Short text is quoted whole.
            var shortTime = Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(Hex("18 03 61 62 63"))[0].ReadGeneralizedTime());
            StringAssert.Contains(shortTime.Message, "\"abc\"");
        }

        [TestMethod]
        public void ElementToString_HugeInteger_WritesItsSize()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { big INTEGER, small INTEGER { one(1) } } END");
            var contents = new byte[300000];
            contents[0] = 0x7F;
            var data = Encoder.Encode(Node.Sequence(Node.Create(Tag.Integer, contents), Node.Integer(1)));

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var text = schema.Decode(data, "T").ToString();
            watch.Stop();

            StringAssert.Contains(text, "big <INTEGER, 300000 bytes>");
            StringAssert.Contains(text, "small one(1)");
            Assert.IsTrue(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds} ms");

            // Up to 64 octets, the number is written.
            var sixtyFour = schema.Decode(Encoder.Encode(Node.Sequence(Node.Integer(BigInteger.Pow(2, 500)), Node.Integer(2))), "T");
            StringAssert.Contains(sixtyFour.ToString(), BigInteger.Pow(2, 500).ToString());
        }

        // ---------------------------------------------------------------
        // Nodes don't change: copies with something changed.
        // ---------------------------------------------------------------

        [TestMethod]
        public void WithContents_AndWithNodes_GiveNewNodes()
        {
            var tree = Decoder.Decode(Hex("30 0A A0 03 02 01 05 31 03 02 01 07"))[0];
            var tagged = tree.Nodes![0];

            // A primitive node with other contents.
            var seven = tree.Nodes[1].Nodes![0];
            var nine = seven.WithContents([0x09]);
            Assert.AreEqual(7, seven.ReadInt32());
            Assert.AreEqual(9, nine.ReadInt32());
            Assert.AreEqual(Tag.Integer, nine.Tag);

            // A constructed node with other inner nodes: length and contents follow.
            var changed = tree.WithNodes(tagged, tree.Nodes[1].WithNodes(nine, Node.Integer(300)));
            Assert.AreEqual("30 0E A0 03 02 01 05 31 07 02 01 09 02 02 01 2C", Hex(Encoder.Encode(changed)));
            Assert.AreEqual(14, changed.Length);
            Assert.AreEqual("A0 03 02 01 05 31 07 02 01 09 02 02 01 2C", Hex(changed.Contents!));
            Assert.AreEqual(2, changed.Nodes!.Count);

            // The original is as it was.
            Assert.AreEqual("30 0A A0 03 02 01 05 31 03 02 01 07", Hex(Encoder.Encode(tree)));
            Assert.AreEqual(10, tree.Length);

            // The tag is kept, also a context one; a SET OF stays one, and is sorted.
            Assert.AreEqual(Tag.Context(0), tagged.WithNodes(Node.Null()).Tag);
            var setOf = Node.SetOf(Node.Integer(1)).WithNodes(Node.Integer(300), Node.Integer(2));
            Assert.AreEqual("31 07 02 01 02 02 02 01 2C", Hex(Encoder.Encode(setOf)));
            Assert.AreEqual(0, Nodes.Empty.Count);
        }

        // ---------------------------------------------------------------
        // Limit on the number of nodes.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Decode_MaxNodes_CountsInnerNodes()
        {
            // SEQUENCE { NULL, SEQUENCE { NULL, NULL } }, NULL: 6 nodes.
            var data = Hex("30 08 05 00 30 04 05 00 05 00 05 00");

            Assert.AreEqual(2, Decoder.Decode(data, DecodeOptions.None, Decoder.DefaultMaxDepth, maxNodes: 6).Count);
            Assert.AreEqual(2, Decoder.Decode(data, DecodeOptions.None, Decoder.DefaultMaxDepth, Decoder.NoNodeLimit).Count);

            var ex = Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(data, DecodeOptions.None, Decoder.DefaultMaxDepth, maxNodes: 5));
            StringAssert.Contains(ex.Message, "Maximum number of nodes (5) exceeded (offset 10)");

            Assert.ThrowsException<ArgumentOutOfRangeException>(() =>
                Decoder.Decode(data, DecodeOptions.None, Decoder.DefaultMaxDepth, maxNodes: 0));
        }

        [TestMethod]
        public void Decode_MaxNodes_BoundsDataMadeOfEmptyValues()
        {
            var data = new byte[2000000]; // one million NULLs
            for (int i = 0; i < data.Length; i += 2) data[i] = 0x05;

            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(data, DecodeOptions.None, Decoder.DefaultMaxDepth, maxNodes: 10000));
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(data, DecodeOptions.RequireDer, Decoder.DefaultMaxDepth, maxNodes: 10000));
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(data, DecodeOptions.NoData, Decoder.DefaultMaxDepth, maxNodes: 10000));
        }

        [TestMethod]
        public void SchemaDecode_WithLimits()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE OF SEQUENCE OF INTEGER END");
            var data = Hex("30 0A 30 03 02 01 01 30 03 02 01 02"); // 5 nodes, 3 levels

            Assert.AreEqual(2, schema.Decode(data, "T", DecodeOptions.RequireDer, maxDepth: 3, maxNodes: 5).Items.Count);
            Assert.AreEqual(2, schema.Decode(data, schema.GetType("T"), DecodeOptions.None, 3, 5).Items.Count);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "T", DecodeOptions.None, maxDepth: 3, maxNodes: 4));
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "T", DecodeOptions.None, maxDepth: 2, maxNodes: 5));
        }

        // ---------------------------------------------------------------
        // Generated classes: required lists.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Generated_RequiredList_StartsEmpty()
        {
            // Basket ::= SEQUENCE { items SEQUENCE OF INTEGER, notes SEQUENCE OF UTF8String OPTIONAL }
            var basket = new Basket();
            Assert.AreEqual(0, basket.Items.Count);
            Assert.IsNull(basket.Notes); // an optional list stays absent

            Assert.AreEqual("30 02 A0 00", Hex(basket.Encode()));

            var filled = new Basket { Items = { 1, 2 } };
            filled.Items.Add(3);
            var back = Basket.Decode(filled.Encode(), DecodeOptions.RequireDer);
            CollectionAssert.AreEqual(new List<BigInteger> { 1, 2, 3 }, back.Items);
            Assert.IsNull(back.Notes);
        }

        // ---------------------------------------------------------------
        // Modules whose types or values have no end.
        // ---------------------------------------------------------------

        private static string Module(string body) => "M DEFINITIONS ::= BEGIN " + body + " END";

        [TestMethod]
        [DataRow("B ::= SEQUENCE { b SEQUENCE { COMPONENTS OF B } }", "COMPONENTS OF refers back to the type itself")]
        [DataRow("B ::= SEQUENCE { b SEQUENCE OF SEQUENCE { COMPONENTS OF C } } C ::= SEQUENCE { COMPONENTS OF B }", "COMPONENTS OF refers back to the type itself")]
        [DataRow("A ::= SEQUENCE { a A DEFAULT {} }", "The DEFAULT of component a holds the component itself")]
        [DataRow("A ::= SEQUENCE { a A DEFAULT {}, b A DEFAULT {} }", "The DEFAULT of component a holds the component itself")]
        [DataRow("A ::= SEQUENCE { a B DEFAULT {} } B ::= SEQUENCE { b A DEFAULT {} }", "holds the component itself")]
        public void Parse_TypeOrValueWithoutEnd_ThrowsAsn1SchemaException(string body, string message)
        {
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module(body)));

            StringAssert.Contains(ex.Message, message);
            Assert.AreEqual("M", ex.ModuleName);
        }

        [TestMethod]
        public void Parse_InstanceOfWrittenManyTimes_ThrowsAsn1SchemaException()
        {
            // 200,000 levels: the stack of the process, before the levels were counted.
            string text = Module("T ::= " + string.Concat(Enumerable.Repeat("INSTANCE OF ", 200000)) + "X");

            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(text));

            StringAssert.Contains(ex.Message, "nested more than 100 levels");
        }

        [TestMethod]
        public void Parse_ComponentsOfInAChain_HasALimit()
        {
            string Chain(int count) => Module(
                string.Concat(Enumerable.Range(0, count).Select(i => $"T{i} ::= SEQUENCE {{ COMPONENTS OF T{i + 1} }} ")) +
                $"T{count} ::= SEQUENCE {{ a NULL }}");

            Assert.AreEqual("a", Asn1Schema.Parse(Chain(100)).GetType("T0")!.Components.Single().Name);
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Chain(5000)));
            StringAssert.Contains(ex.Message, "COMPONENTS OF nested more than 100 levels");
        }

        [TestMethod]
        public void Parse_ComponentsOfInsideAnotherType_IsStillRead()
        {
            // The types written inside a type are expanded with it: these have an end.
            var schema = Asn1Schema.Parse(Module(
                "B ::= SEQUENCE { b P{B} OPTIONAL } P{T} ::= SEQUENCE { COMPONENTS OF T } " +
                "X ::= SEQUENCE { x B OPTIONAL, COMPONENTS OF Y } " +
                "Y ::= SEQUENCE { y SEQUENCE OF SEQUENCE { COMPONENTS OF Z } } " +
                "Z ::= SEQUENCE { z INTEGER DEFAULT 3, w Y OPTIONAL }"));

            CollectionAssert.AreEqual(new[] { "x", "y" }, schema.GetType("X")!.Components.Select(c => c.Name).ToArray());
            var inner = schema.GetType("Y")!.Components[0].Type.ElementType!;
            CollectionAssert.AreEqual(new[] { "z", "w" }, inner.Components.Select(c => c.Name).ToArray());
        }

        [TestMethod]
        public void TypeThatIsItsOwnContents_IsReadForSixteenLevels()
        {
            var schema = Asn1Schema.Parse(Module("A ::= OCTET STRING (CONTAINING A)"));

            // From JSON: the value in the value, for the levels decoding reads; then the octets.
            byte[] encoded = schema.Encode(schema.FromJson("\"00\"", "A"));
            byte[] expected = [0x00];
            for (int i = 0; i <= 16; i++)
            {
                expected = Encoder.Encode(Node.OctetString(expected), EncodingRules.Der);
            }
            CollectionAssert.AreEqual(expected, encoded);

            // From plain values: the octets must be given at some level.
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("A", new object[0]));
            CollectionAssert.AreEqual(new byte[] { 0x04, 0x01, 0x07 }, schema.Encode("A", new byte[] { 7 }));
        }
    }
}
