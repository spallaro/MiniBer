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
        private static readonly string[] NamesXY = { "x", "y" };
        private static readonly string[] NamesZW = { "z", "w" };
        private static readonly string[] NamesMixed = { "integer2", "", "integer3", "integer4", "integer", "integer5" };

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

            CollectionAssert.AreEqual(NamesXY, schema.GetType("X")!.Components.Select(c => c.Name).ToArray());
            var inner = schema.GetType("Y")!.Components[0].Type.ElementType!;
            CollectionAssert.AreEqual(NamesZW, inner.Components.Select(c => c.Name).ToArray());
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
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("A", Array.Empty<object>()));
            CollectionAssert.AreEqual(new byte[] { 0x04, 0x01, 0x07 }, schema.Encode("A", new byte[] { 7 }));
        }

        // ---------------------------------------------------------------
        // The limits of a call hold for the nodes read from the contents of a string.
        // ---------------------------------------------------------------

        [TestMethod]
        public void TryParseSubNodes_WithLimits()
        {
            // OCTET STRING { SEQUENCE { SEQUENCE { NULL } }, NULL }: 4 nodes, 3 levels, in the contents.
            var node = Decoder.Decode(Hex("04 08 30 04 30 02 05 00 05 00"))[0];

            Assert.IsTrue(node.TryParseSubNodes(DecodeOptions.None, maxDepth: 3, maxNodes: 4, out var nodes));
            Assert.AreEqual(2, nodes!.Count);
            Assert.IsFalse(node.TryParseSubNodes(DecodeOptions.None, maxDepth: 2, maxNodes: 4, out nodes));
            Assert.IsNull(nodes);
            Assert.IsFalse(node.TryParseSubNodes(DecodeOptions.None, maxDepth: 3, maxNodes: 3, out _));
            Assert.IsTrue(node.TryParseSubNodes(DecodeOptions.None, Decoder.DefaultMaxDepth, Decoder.NoNodeLimit, out _));

            // The same for a node that was built, and for one decoded without a copy of the data.
            Assert.IsFalse(Node.OctetString(Hex("30 04 30 02 05 00 05 00")).TryParseSubNodes(DecodeOptions.None, 3, 3, out _));
            Assert.IsTrue(Node.OctetString(Hex("30 04 30 02 05 00 05 00")).TryParseSubNodes(DecodeOptions.None, 3, 4, out _));
            var shared = Decoder.Decode(Hex("04 08 30 04 30 02 05 00 05 00"), DecodeOptions.NoCopy)[0];
            Assert.IsFalse(shared.TryParseSubNodes(DecodeOptions.None, 2, 4, out _));
            Assert.IsTrue(shared.TryParseSubNodes(DecodeOptions.None, 3, 4, out _));

            // Limits that are not limits are an error of the caller.
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => node.TryParseSubNodes(DecodeOptions.None, 0, 4, out _));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => node.TryParseSubNodes(DecodeOptions.None, 3, 0, out _));

            // A million empty values in the contents: not read beyond the limit.
            var many = new byte[2000000];
            for (int i = 0; i < many.Length; i += 2) many[i] = 0x05;
            Assert.IsFalse(Node.OctetString(many).TryParseSubNodes(DecodeOptions.None, Decoder.DefaultMaxDepth, 10000, out _));
        }

        [TestMethod]
        [DataRow(DecodeOptions.None)]
        [DataRow(DecodeOptions.CheckConstraints)]
        [DataRow(DecodeOptions.RequireDer)]
        public void SchemaDecode_Limits_HoldInsideTheContentsOfAString(DecodeOptions options)
        {
            var schema = Asn1Schema.Parse(Module(
                "W ::= OCTET STRING (CONTAINING L)  L ::= SEQUENCE OF NULL  " +
                "B ::= BIT STRING (CONTAINING L)  " +
                "Deep ::= SEQUENCE { w [0] EXPLICIT W }  " +
                "Twice ::= SEQUENCE { a W, b W }"));
            // OCTET STRING { SEQUENCE { NULL, NULL, NULL } }: 1 node and 4 in the contents; 3 levels.
            var data = Hex("04 08 30 06 05 00 05 00 05 00");

            Assert.AreEqual(3, schema.Decode(data, "W", options, maxDepth: 3, maxNodes: 5).DefinedValue!.Items.Count);
            var nodes = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "W", options, maxDepth: 3, maxNodes: 4));
            StringAssert.Contains(nodes.Message, "Maximum number of nodes (4) exceeded");
            var depth = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "W", options, maxDepth: 2, maxNodes: 5));
            StringAssert.Contains(depth.Message, "Maximum nesting depth (2) exceeded");
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "W", options, maxDepth: 1, maxNodes: 5));

            // BIT STRING: the same, after the octet of the unused bits.
            var bits = Hex("03 09 00 30 06 05 00 05 00 05 00");
            Assert.AreEqual(3, schema.Decode(bits, "B", options, 3, 5).DefinedValue!.Items.Count);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(bits, "B", options, 3, 4));
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(bits, "B", options, 2, 5));

            // The level goes on from where the string is: SEQUENCE { [0] { OCTET STRING { SEQUENCE { NULL } } } }.
            var deep = Hex("30 08 A0 06 04 04 30 02 05 00");
            Assert.IsNotNull(schema.Decode(deep, "Deep", options, maxDepth: 5, maxNodes: 5)["w"]!.DefinedValue);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(deep, "Deep", options, maxDepth: 4, maxNodes: 5));
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(deep, "Deep", options, maxDepth: 5, maxNodes: 4));

            // The nodes of every string count together: 3 and 2 in each of the two.
            var twice = Hex("30 0C 04 04 30 02 05 00 04 04 30 02 05 00");
            Assert.AreEqual(2, schema.Decode(twice, "Twice", options, 4, 7).Fields.Count);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(twice, "Twice", options, 4, 6));

            // Without limits given, those of Decoder.Decode: 64 levels, nodes without a limit.
            Assert.AreEqual(3, schema.Decode(data, "W", options).DefinedValue!.Items.Count);
        }

        [TestMethod]
        public void SchemaDecode_ManyValuesInTheContentsOfAString_StopAtTheLimit()
        {
            var schema = Asn1Schema.Parse(Module("W ::= OCTET STRING (CONTAINING L)  L ::= SEQUENCE OF NULL"));
            var nulls = new byte[200000];
            for (int i = 0; i < nulls.Length; i += 2) nulls[i] = 0x05;
            byte[] data = Encoder.Encode(Node.OctetString([0x30, 0x83, 0x03, 0x0D, 0x40, .. nulls])); // 200,000 octets
            Assert.AreEqual(100000, schema.Decode(data, "W").DefinedValue!.Items.Count);

            Within(30, () =>
            {
                var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "W", DecodeOptions.None, 64, 1000));
                StringAssert.Contains(ex.Message, "Maximum number of nodes (1000) exceeded");
            });
        }

        // ---------------------------------------------------------------
        // Text given for a value: read in a time in proportion, quoted in part.
        // ---------------------------------------------------------------

        [TestMethod]
        public void ObjectIdentifier_ArcWithTooManyDigits_IsRefusedBeforeItIsRead()
        {
            // 2^448 - 1 has 135 digits, and is the largest arc: 64 octets of 7 bits.
            string largest = (BigInteger.Pow(2, 448) - 1).ToString();
            Assert.AreEqual(135, largest.Length);
            Assert.AreEqual("1.2." + largest, Node.ObjectIdentifier("1.2." + largest).ReadObjectIdentifier());
            Assert.AreEqual(largest, Node.RelativeObjectIdentifier(largest).ReadRelativeObjectIdentifier());

            string tooLarge = BigInteger.Pow(2, 448).ToString();
            StringAssert.Contains(
                Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier("1.2." + tooLarge)).Message,
                "OBJECT IDENTIFIER arc too large (maximum 64 octets).");
            StringAssert.Contains(
                Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier("1.2." + new string('9', 136))).Message,
                "OBJECT IDENTIFIER arc too large (maximum 64 octets).");

            // A megabyte of digits: minutes, when the number was read before its size was looked at.
            string huge = new string('7', 1000000);
            var schema = Asn1Schema.Parse(Module("O ::= OBJECT IDENTIFIER  R ::= RELATIVE-OID"));
            Within(30, () =>
            {
                StringAssert.Contains(
                    Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier("1.2." + huge)).Message, "arc too large (maximum 64 octets)");
                StringAssert.Contains(
                    Assert.ThrowsException<ArgumentException>(() => Node.RelativeObjectIdentifier(huge + ".1")).Message,
                    "RELATIVE-OID arc too large (maximum 64 octets).");
                Assert.ThrowsException<ArgumentException>(() => schema.Encode("O", "1.2." + huge));
                StringAssert.Contains(
                    Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson($"\"1.2.{huge}\"", "O")).Message,
                    "Invalid JSON value: O: OBJECT IDENTIFIER arc too large (maximum 64 octets).");
                StringAssert.Contains(
                    Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml($"<R>{huge}</R>", "R")).Message,
                    "Invalid XML value: R: RELATIVE-OID arc too large (maximum 64 octets).");
            });
        }

        [TestMethod]
        public void ErrorMessages_WithTextGivenForAValue_QuoteItsFirstCharacters()
        {
            var schema = Asn1Schema.Parse(Module(
                "T ::= SEQUENCE { level INTEGER { low(0) } OPTIONAL, bits BIT STRING { read(0) } OPTIONAL, pick CHOICE { a NULL } OPTIONAL, oid OBJECT IDENTIFIER OPTIONAL }"));
            string name = new string('n', 100000);
            string quoted = new string('n', 64) + "...";

            var messages = new[]
            {
                Assert.ThrowsException<ArgumentException>(() => schema.Encode("T", new Dictionary<string, object?> { ["level"] = name })).Message,
                Assert.ThrowsException<ArgumentException>(() => schema.Encode("T", new Dictionary<string, object?> { ["bits"] = new[] { name } })).Message,
                Assert.ThrowsException<ArgumentException>(() => schema.Encode("T", new Dictionary<string, object?> { ["pick"] = new Asn1Choice(name, null) })).Message,
                Assert.ThrowsException<ArgumentException>(() => schema.Encode("T", new Dictionary<string, object?> { [name] = 1 })).Message,
                Assert.ThrowsException<ArgumentException>(() => schema.Encode("T", new Dictionary<string, object?> { ["oid"] = name })).Message,
                Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier(name)).Message,
                Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson($"{{\"level\":\"{name}\"}}", "T")).Message,
                Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml($"<T><level><{name}/></level></T>", "T")).Message,
                Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml($"<T><{name}></T>", "T")).Message,
            };
            foreach (string message in messages)
            {
                Assert.IsTrue(message.Length < 400, $"{message.Length}: {message.Substring(0, Math.Min(200, message.Length))}");
            }
            StringAssert.Contains(messages[0], $"T.level: {quoted} is not a named number of");
            StringAssert.Contains(messages[1], $"T.bits: {quoted} is not a named bit of");
            StringAssert.Contains(messages[2], $"T.pick: {quoted} is not an alternative of");
            StringAssert.Contains(messages[3], $"T: {quoted} is not a component of");
            StringAssert.Contains(messages[5], $"Invalid OBJECT IDENTIFIER \"{quoted}\".");

            // 64 characters are quoted whole; a pair of surrogates is not cut in two.
            string whole = new string('n', 64);
            StringAssert.Contains(
                Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier(whole)).Message, $"\"{whole}\".");
            string pair = new string('n', 63) + "\U0001F600" + "nn";
            StringAssert.Contains(
                Assert.ThrowsException<ArgumentException>(() => Node.ObjectIdentifier(pair)).Message, $"\"{new string('n', 63)}...\".");
        }

        // ---------------------------------------------------------------
        // DER with a schema: a value equal to the DEFAULT, the order of a SET.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("n NULL DEFAULT NULL", "05 00")]
        [DataRow("t UTCTime DEFAULT \"260131120000Z\"", "17 0D 32 36 30 31 33 31 31 32 30 30 30 30 5A")]
        [DataRow("g GeneralizedTime DEFAULT \"20260131120000Z\"", "18 0F 32 30 32 36 30 31 33 31 31 32 30 30 30 30 5A")]
        [DataRow("r RELATIVE-OID DEFAULT { 8571 3 2 }", "0D 04 C2 7B 03 02")]
        [DataRow("o OBJECT IDENTIFIER DEFAULT { 1 2 840 }", "06 03 2A 86 48")]
        [DataRow("s OCTET STRING DEFAULT '0000111111110000'B", "04 02 0F F0")]
        [DataRow("s OCTET STRING DEFAULT '0FF0'H", "04 02 0F F0")]
        [DataRow("b BIT STRING DEFAULT '101'B", "03 02 05 A0")]
        [DataRow("x UTF8String DEFAULT \"a\"", "0C 01 61")]
        [DataRow("e ENUMERATED { one(1), two(2) } DEFAULT two", "0A 01 02")]
        [DataRow("f REAL DEFAULT 0", "09 00")]
        [DataRow("c CHOICE { a NULL, b INTEGER } DEFAULT a : NULL", "05 00")]
        [DataRow("l SEQUENCE OF NULL DEFAULT { }", "30 00")]
        [DataRow("q SEQUENCE { a NULL OPTIONAL } DEFAULT { }", "30 00")]
        public void Decode_Der_ValueEqualToTheDefault_Throws(string component, string value)
        {
            var schema = Asn1Schema.Parse(Module($"T ::= SEQUENCE {{ {component}, last BOOLEAN }}"));
            byte[] encoded = Hex(value);
            byte[] present = [0x30, (byte)(encoded.Length + 3), .. encoded, 0x01, 0x01, 0xFF];
            byte[] absent = Hex("30 03 01 01 FF");

            foreach (var options in new[] { DecodeOptions.RequireDer, DecodeOptions.RequireCer })
            {
                // CER writes what is constructed with the indefinite length.
                byte[] written = options == DecodeOptions.RequireDer ? present : Encoder.Encode(Decoder.Decode(present)[0], EncodingRules.Cer);
                var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(written, "T", options));
                StringAssert.Contains(ex.Message, "a value equal to the DEFAULT must not be encoded (11.5)");
            }
            Assert.AreEqual(2, schema.Decode(present, "T").Fields.Count(f => !f.IsDefault));
            Assert.IsNotNull(schema.Decode(absent, "T", DecodeOptions.RequireDer));

            // The encoder leaves it out, as it does what is read without the strict options.
            CollectionAssert.AreEqual(absent, schema.Encode(schema.Decode(present, "T")));
        }

        [TestMethod]
        public void Decode_Der_TimeEqualToTheDefaultWrittenInAnotherWay_Throws()
        {
            // The DEFAULT as a module can write it: with seconds left out, or with a difference from UTC.
            var schema = Asn1Schema.Parse(Module(
                "T ::= SEQUENCE { t UTCTime DEFAULT \"2601311200Z\", g GeneralizedTime DEFAULT \"20260131130000+0100\", last BOOLEAN }"));

            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(
                Hex("30 12 17 0D 32 36 30 31 33 31 31 32 30 30 30 30 5A 01 01 FF"), "T", DecodeOptions.RequireDer));
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(
                Hex("30 14 18 0F 32 30 32 36 30 31 33 31 31 32 30 30 30 30 5A 01 01 FF"), "T", DecodeOptions.RequireDer));
            // Another time is a value like any other.
            Assert.IsNotNull(schema.Decode(
                Hex("30 12 17 0D 32 36 30 31 33 31 31 32 30 30 30 31 5A 01 01 FF"), "T", DecodeOptions.RequireDer));
        }

        [TestMethod]
        public void Decode_Der_ComponentsOfASet_InTheOrderOfTheirTags()
        {
            var schema = Asn1Schema.Parse(Module(
                "S ::= SET { z BOOLEAN, a INTEGER, c [1] IMPLICIT NULL, p [APPLICATION 2] IMPLICIT NULL OPTIONAL }"));
            // Universal, application, context: INTEGER (2) before BOOLEAN (1) is not the order.
            var sorted = Hex("31 0A 01 01 FF 02 01 05 42 00 81 00");
            var unsorted = Hex("31 0A 02 01 05 01 01 FF 42 00 81 00");
            var contextFirst = Hex("31 08 81 00 01 01 FF 02 01 05");

            Assert.AreEqual(5, schema.Decode(sorted, "S", DecodeOptions.RequireDer)["a"]!.Int32);
            Assert.AreEqual(5, schema.Decode(unsorted, "S")["a"]!.Int32);
            Assert.AreEqual(5, schema.Decode(contextFirst, "S")["a"]!.Int32);
            foreach (var data in new[] { unsorted, contextFirst })
            {
                var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, "S", DecodeOptions.RequireDer));
                StringAssert.Contains(ex.Message, "Not valid DER");
            }
        }

        // ---------------------------------------------------------------
        // Generated classes: names of members, a type that is NULL.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Generated_TypesNamedAsMembersOfTheirClass_GetAnotherName()
        {
            // Decode ::= SEQUENCE { encode INTEGER, decode BOOLEAN OPTIONAL }: a member can't have the name of its class.
            var value = new Generated.MiniBerNames.Decode2 { Encode2 = 7, Decode3 = true };
            var back = Generated.MiniBerNames.Decode2.Decode(value.Encode(), DecodeOptions.RequireDer);
            Assert.AreEqual(7, back.Encode2);
            Assert.AreEqual(true, back.Decode3);
            Assert.AreEqual(7, Generated.MiniBerNames.MiniBerNamesModule.DecodeDecode(value.Encode()).Encode2);

            // ToJson ::= SEQUENCE { fromJson Decode OPTIONAL }
            Assert.AreEqual("{\"fromJson\":{\"encode\":7,\"decode\":true}}", new Generated.MiniBerNames.ToJson2 { FromJson2 = value }.ToJson());

            // Set ::= CHOICE { set INTEGER, none BOOLEAN }
            var choice = new Generated.MiniBerNames.Set2 { Set3 = 5 };
            Assert.AreEqual(5, Generated.MiniBerNames.Set2.Decode(choice.Encode()).Set3);

            // An ENUMERATED has no members but its items: Encode ::= ENUMERATED { decode(0), encode(1) }.
            Assert.AreEqual(Generated.MiniBerNames.Encode.Encode, Generated.MiniBerNames.MiniBerNamesModule.DecodeEncode(Hex("0A 01 01")));
        }

        [TestMethod]
        public void Generated_TypeThatIsNull_ChecksTheData()
        {
            // Nothing ::= NULL: any data was taken, when the value was written without reading it.
            Assert.AreEqual(Asn1Null.Value, Generated.MiniBerNames.MiniBerNamesModule.DecodeNothing(Hex("05 00")));
            CollectionAssert.AreEqual(Hex("05 00"), Generated.MiniBerNames.MiniBerNamesModule.EncodeNothing(Asn1Null.Value));

            foreach (string data in new[] { "02 01 05", "05 01 00", "05 00 05 00", "30 00", "25 00" })
            {
                Assert.ThrowsException<Asn1ParseException>(() => Generated.MiniBerNames.MiniBerNamesModule.DecodeNothing(Hex(data)), data);
            }
            Assert.ThrowsException<Asn1ParseException>(() =>
                Generated.MiniBerNames.MiniBerNamesModule.DecodeNothing(Hex("05 81 00"), DecodeOptions.RequireDer));
            Assert.ThrowsException<UnexpectedEndOfStreamException>(() => Generated.MiniBerNames.MiniBerNamesModule.DecodeNothing(Hex("05")));

            // Carrier ::= SEQUENCE { nothing Nothing, more NULL OPTIONAL }
            var carrier = Generated.MiniBerNames.Carrier.Decode(Hex("30 04 80 00 81 00"));
            Assert.AreEqual(Asn1Null.Value, carrier.Nothing);
            Assert.AreEqual(Asn1Null.Value, carrier.More);
            Assert.IsNull(Generated.MiniBerNames.Carrier.Decode(Hex("30 02 80 00")).More);
            Assert.ThrowsException<Asn1ParseException>(() => Generated.MiniBerNames.Carrier.Decode(Hex("30 03 80 01 00")));
        }

        // ---------------------------------------------------------------
        // Modules that take a time, or a memory, out of proportion to their text.
        // ---------------------------------------------------------------

        /// <summary>
        /// Runs something that must take a time in proportion to what it is given: the bound is many
        /// times what it takes, and far below what it took before.
        /// The bounds are many times what the cases take alone: the tests of five frameworks run together.
        /// </summary>
        private static void Within(double seconds, Action action)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            action();
            watch.Stop();
            Assert.IsTrue(watch.Elapsed.TotalSeconds < seconds, $"{watch.Elapsed.TotalSeconds:F1} s");
        }

        [TestMethod]
        public void Parse_ComponentsOfThatDouble_HaveALimit()
        {
            // Each type includes the one before twice: a million components at the twentieth.
            string Doubling(int count) => Module(
                "A0 ::= SEQUENCE { a INTEGER OPTIONAL } " +
                string.Concat(Enumerable.Range(1, count).Select(i => $"A{i} ::= SEQUENCE {{ COMPONENTS OF A{i - 1}, COMPONENTS OF A{i - 1} }} ")));

            Within(30, () =>
            {
                var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Doubling(40)));
                StringAssert.Contains(ex.Message, "can't have more than 10000 components");
            });

            // Within the limit: 8192 components.
            Assert.AreEqual(8192, Asn1Schema.Parse(Doubling(13)).GetType("A13").Components.Count);

            // 10,000 are read, one more is not; a type without COMPONENTS OF has no limit.
            string Many(int count) => Module(
                $"A ::= SEQUENCE {{ {string.Join(", ", Enumerable.Range(0, count).Select(i => $"a{i} NULL"))} }} " +
                "B ::= SEQUENCE { COMPONENTS OF A }");
            Assert.AreEqual(10000, Asn1Schema.Parse(Many(10000)).GetType("B").Components.Count);
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Many(10001)));
            Assert.AreEqual(10001, Asn1Schema.Parse(Many(10001).Replace("COMPONENTS OF A", "b NULL")).GetType("A").Components.Count);
        }

        [TestMethod]
        public void Parse_ParameterizedTypesThatNeverEnd_AreRefusedSoon()
        {
            // Each use gives a longer type for the parameter.
            Within(30, () => Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module(
                "P{X} ::= SEQUENCE { a P{SEQUENCE OF X} OPTIONAL } T ::= P{INTEGER}"))));

            // Each type gives the next one the parameter twice: 2^24 times in the last.
            Within(30, () => Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module(
                "P0{T} ::= SEQUENCE { a T } " +
                string.Concat(Enumerable.Range(1, 24).Select(i => $"P{i}{{T}} ::= P{i - 1}{{SEQUENCE {{ a T, b T }}}} ")) +
                "U ::= P24{INTEGER}"))));
        }

        [TestMethod]
        public void Parse_ManyComponentsWithoutAName_TakesATimeInProportion()
        {
            Within(30, () =>
            {
                var type = Asn1Schema.Parse(Module($"T ::= SEQUENCE {{ {Repeat("INTEGER, ", 19999)}INTEGER }}")).GetType("T");
                Assert.AreEqual(20000, type.Components.Count);
                Assert.AreEqual("", type.Components[0].Name);
                Assert.AreEqual("integer", type.Components[1].Name);
                Assert.AreEqual("integer2", type.Components[2].Name);
                Assert.AreEqual("integer19999", type.Components[19999].Name);
            });

            // A name written is not given again.
            var mixed = Asn1Schema.Parse(Module("T ::= SEQUENCE { integer2 NULL, INTEGER, INTEGER, INTEGER, integer BOOLEAN, INTEGER }")).GetType("T");
            CollectionAssert.AreEqual(
                NamesMixed, mixed.Components.Select(c => c.Name).ToArray());
        }

        [TestMethod]
        public void Parse_LongChainsOfSetsAndValues_TakeATimeInProportion()
        {
            // Each object set includes the one before, and lists all its objects: the sets of a chain
            // hold a number of objects that grows with the square of its length.
            string Sets(int count) => Module(
                "C ::= CLASS { &id INTEGER UNIQUE, &Type } WITH SYNTAX { &Type IDENTIFIED BY &id } " +
                "S0 C ::= { { NULL IDENTIFIED BY 0 } } " +
                string.Concat(Enumerable.Range(1, count).Select(i => $"S{i} C ::= {{ S{i - 1} | {{ NULL IDENTIFIED BY {i} }} }} ")));
            Within(30, () =>
            {
                // 180,000 objects in the sets: each was looked for among all those of its set.
                Assert.AreEqual(601, Asn1Schema.Parse(Sets(600)).GetObjectSet("S600").Objects.Count);
            });

            // A million objects in all, and no more: a thousand in a set, and the sets that hold them again.
            string Copies(int count) => Module(
                "C ::= CLASS { &id INTEGER UNIQUE, &Type } WITH SYNTAX { &Type IDENTIFIED BY &id } " +
                $"A C ::= {{ {string.Join(" | ", Enumerable.Range(0, 1000).Select(i => $"{{ NULL IDENTIFIED BY {i} }}"))} }} " +
                string.Concat(Enumerable.Range(0, count).Select(i => $"S{i} C ::= {{ A }} ")));
            Assert.AreEqual(1000, Asn1Schema.Parse(Copies(300)).GetObjectSet("S299").Objects.Count);
            var tooMany = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Copies(1000)));
            StringAssert.Contains(tooMany.Message, "The object sets hold more than 1000000 objects in all");

            // The same set written twice is one object in the set, however many the others are.
            var twice = Asn1Schema.Parse(Module(
                "C ::= CLASS { &id INTEGER UNIQUE, &Type } WITH SYNTAX { &Type IDENTIFIED BY &id } " +
                $"A C ::= {{ {string.Join(" | ", Enumerable.Range(0, 1500).Select(i => $"{{ NULL IDENTIFIED BY {i} }}"))} }} " +
                $"B C ::= {{ {string.Join(" | ", Enumerable.Range(500, 1500).Select(i => $"{{ NULL IDENTIFIED BY {i} }}"))} }} " +
                "U C ::= { A | B }  I C ::= { A ^ B }  E C ::= { A EXCEPT B }"));
            Assert.AreEqual(2000, twice.GetObjectSet("U").Objects.Count);
            Assert.AreEqual(1000, twice.GetObjectSet("I").Objects.Count);
            Assert.AreEqual(500, twice.GetObjectSet("E").Objects.Count);

            // Each OBJECT IDENTIFIER value starts with the one before, and is written whole.
            string Values(int count) => Module(
                "v0 OBJECT IDENTIFIER ::= { 1 2 } " +
                string.Concat(Enumerable.Range(1, count).Select(i => $"v{i} OBJECT IDENTIFIER ::= {{ v{i - 1} 1 }} ")));
            Within(30, () =>
            {
                Assert.AreEqual(256, Asn1Schema.Parse(Values(254)).GetValue("v254").Value.ObjectIdentifier!.Split('.').Length);
                var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Values(2000)));
                StringAssert.Contains(ex.Message, "An OBJECT IDENTIFIER value of more than 256 components is not supported");
            });

            // An arc that no encoding can hold, in a module too.
            string arc = BigInteger.Pow(2, 448).ToString();
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module($"v OBJECT IDENTIFIER ::= {{ 1 2 {arc} }}")));
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module($"v RELATIVE-OID ::= {{ {arc} }}")));
            Assert.IsNotNull(Asn1Schema.Parse(Module($"v OBJECT IDENTIFIER ::= {{ 1 2 {BigInteger.Pow(2, 448) - 1} }}")));
        }

        [TestMethod]
        public void Parse_SetsAndValuesWrittenBeforeWhatTheyInclude_DoNotEndTheProcess()
        {
            // The last one first: each is read inside the one that includes it.
            string sets = Module(
                "C ::= CLASS { &id INTEGER UNIQUE, &Type } WITH SYNTAX { &Type IDENTIFIED BY &id } " +
                string.Concat(Enumerable.Range(1, 2000).Reverse().Select(i => $"S{i} C ::= {{ S{i - 1} | {{ NULL IDENTIFIED BY {i} }} }} ")) +
                "S0 C ::= { { NULL IDENTIFIED BY 0 } } ");
            var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(sets));
            StringAssert.Contains(ex.Message, "Object sets that include other object sets, more than 100 levels");

            // A hundred levels are read.
            Assert.AreEqual(100, Asn1Schema.Parse(Module(
                "C ::= CLASS { &id INTEGER UNIQUE, &Type } WITH SYNTAX { &Type IDENTIFIED BY &id } " +
                string.Concat(Enumerable.Range(1, 99).Reverse().Select(i => $"S{i} C ::= {{ S{i - 1} | {{ NULL IDENTIFIED BY {i} }} }} ")) +
                "S0 C ::= { { NULL IDENTIFIED BY 0 } } ")).GetObjectSet("S99").Objects.Count);

            // Values have the same limit.
            string values = Module(
                string.Concat(Enumerable.Range(1, 2000).Reverse().Select(i => $"v{i} OBJECT IDENTIFIER ::= {{ v{i - 1} 1 }} ")) +
                "v0 OBJECT IDENTIFIER ::= { 1 2 }");
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(values));
        }

        [TestMethod]
        public void Parse_DigitsOfOtherScripts_AreNotDigits()
        {
            // An Arabic-Indic three: FormatException, when the lexer took it as a digit.
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module("a INTEGER ::= \u0663")));
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module("a INTEGER ::= 1\u0663")));
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module("T ::= [\u0663] INTEGER")));
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module("T ::= INTEGER { a(\u0663) }")));
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module("T ::= INTEGER (0..\u0663)  a T ::= 1")));
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module("a OBJECT IDENTIFIER ::= { 1 \u0663 }")));

            // In XML too: the number of an item of a later version.
            var schema = Asn1Schema.Parse(Module("E ::= ENUMERATED { a(1), ... }"));
            Assert.AreEqual(7, schema.FromXml("<E>7</E>", "E").Int32);
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<E>\u0663</E>", "E"));
        }

        [TestMethod]
        public void Parse_NumbersWithTooManyDigits_Throw()
        {
            // 4096 digits are read, in a time in proportion; a megabyte of digits took minutes.
            Assert.AreEqual(4096, Asn1Schema.Parse(Module($"a INTEGER ::= {Repeat("7", 4096)}")).GetValue("a").Value.Number!.Value.ToString().Length);
            Within(30, () =>
            {
                var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module($"a INTEGER ::= {Repeat("7", 1000000)}")));
                StringAssert.Contains(ex.Message, "more than 4096 digits");
            });
        }

        [TestMethod]
        public void Parse_NamedBitWithAHugeNumber_Throws()
        {
            // The number is the place of the bit: a value with it set was 256 MB, or an OverflowException.
            foreach (string number in new[] { "1048576", "2000000000", "99999999999", "-1" })
            {
                var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module($"T ::= BIT STRING {{ a({number}) }}")));
                StringAssert.Contains(ex.Message, "a: the number of a named bit must be from 0 to 1048575");
            }
            Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module("n INTEGER ::= 1048576 T ::= BIT STRING { a(n) }")));

            // The last bit allowed: 131,072 octets.
            var schema = Asn1Schema.Parse(Module("T ::= BIT STRING { a(1048575) }  N ::= INTEGER { big(2000000000) }"));
            Assert.AreEqual(131072, schema.FromXml("<T><a/></T>", "T").Bits.Bytes.Length);
            Assert.AreEqual(2000000000, schema.FromXml("<N><big/></N>", "N").Int32);
        }

        [TestMethod]
        public void Parse_ConstraintThatIncludesItsOwnType_Throws()
        {
            foreach (string text in new[]
            {
                "D ::= INTEGER (D)",
                "D ::= INTEGER (D) (D)",
                "D ::= INTEGER (0..5 | D)",
                "D ::= INTEGER (INCLUDES D)",
                "D ::= INTEGER (E)  E ::= D",
                "D ::= E (D)  E ::= INTEGER",
                "T ::= SEQUENCE { a INTEGER (1..3) (A) }  A ::= B  B ::= INTEGER (A)",
            })
            {
                var ex = Assert.ThrowsException<Asn1SchemaException>(() => Asn1Schema.Parse(Module(text)), text);
                StringAssert.Contains(ex.Message, "includes the type it is written for");
            }

            // Another type is included, or the type is in the constraint for something else.
            var schema = Asn1Schema.Parse(Module(
                "Small ::= INTEGER (0..9)  D ::= INTEGER (Small)  L ::= SEQUENCE (SIZE (0..2)) OF L  " +
                "S ::= SEQUENCE { a INTEGER, b S OPTIONAL } (WITH COMPONENTS { a (0..5) })"));
            Assert.AreEqual(5, schema.Decode(Hex("02 01 05"), "D", DecodeOptions.CheckConstraints).Int32);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("02 01 0A"), "D", DecodeOptions.CheckConstraints));
        }

        [TestMethod]
        public void Decode_ConstraintsThatIncludeTheSameTypeManyTimes_AreTestedOnce()
        {
            // Each type includes the next one twice: 2^60 tests, when every one was made again.
            var schema = Asn1Schema.Parse(Module(
                string.Concat(Enumerable.Range(0, 60).Select(i => $"A{i} ::= INTEGER (A{i + 1} | A{i + 1}) ")) + "A60 ::= INTEGER (0..5)  " +
                string.Concat(Enumerable.Range(0, 60).Select(i => $"B{i} ::= INTEGER (B{i + 1}) (B{i + 1}) ")) + "B60 ::= INTEGER (0..5)  " +
                "Loop ::= INTEGER (Loop2 | Loop2)  Loop2 ::= INTEGER (Loop | Loop)"));

            Within(30, () =>
            {
                // 50 levels are followed: beyond them the constraint is not decided, and the value is taken.
                Assert.AreEqual(5, schema.Decode(Hex("02 01 05"), "A20", DecodeOptions.CheckConstraints).Int32);
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("02 01 06"), "A20", DecodeOptions.CheckConstraints));
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("02 01 06"), "B20", DecodeOptions.CheckConstraints));
                Assert.AreEqual(6, schema.Decode(Hex("02 01 06"), "A0", DecodeOptions.CheckConstraints).Int32);
                Assert.AreEqual(6, schema.Decode(Hex("02 01 06"), "B0", DecodeOptions.CheckConstraints).Int32);
                Assert.AreEqual(6, schema.Decode(Hex("02 01 06"), "Loop", DecodeOptions.CheckConstraints).Int32);
            });
        }

        [TestMethod]
        public void Decode_ChoicesOfTheSameChoiceManyTimes_FindTheirTagsOnce()
        {
            // Each CHOICE has the next one twice: its first tags were found again for each.
            var schema = Asn1Schema.Parse(Module(
                string.Concat(Enumerable.Range(0, 40).Select(i => $"C{i} ::= CHOICE {{ a C{i + 1}, b C{i + 1} }} ")) +
                "C40 ::= CHOICE { a INTEGER, b BOOLEAN }  " +
                "T ::= SEQUENCE { c C0 OPTIONAL, n NULL }"));

            Within(30, () =>
            {
                Assert.IsNull(schema.Decode(Hex("30 02 05 00"), "T")["c"]);
                Assert.IsNotNull(schema.Decode(Hex("30 05 02 01 05 05 00"), "T")["c"]);
            });

            // A schema is used by many threads at once: each finds the same tags.
            var shared = Asn1Schema.Parse(Module(
                string.Concat(Enumerable.Range(0, 40).Select(i => $"C{i} ::= CHOICE {{ a C{i + 1}, b C{i + 1} }} ")) +
                "C40 ::= CHOICE { a INTEGER, b BOOLEAN }  " +
                "T ::= SEQUENCE { c C0 OPTIONAL, n NULL }"));
            Parallel.For(0, 64, i =>
            {
                if (i % 2 == 0) Assert.IsNull(shared.Decode(Hex("30 02 05 00"), "T")["c"]);
                else Assert.IsNotNull(shared.Decode(Hex("30 05 01 01 FF 05 00"), "T")["c"]);
            });
        }
    }
}
