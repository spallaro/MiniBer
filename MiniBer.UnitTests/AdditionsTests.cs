using System.Dynamic;
using MiniBer.Schema;
using MiniBer.UnitTests.Generated.MiniBerChecks;

// AsDynamic() is used here on purpose: it is not AOT or trimming safe, by design.
#pragma warning disable IL2026, IL3050

namespace MiniBer.UnitTests
{
    /// <summary>
    /// REAL values, DecodeOptions.CheckConstraints, encoding from dynamic values, generated classes
    /// decoded with limits.
    /// </summary>
    [TestClass]
    public sealed class AdditionsTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        // ---------------------------------------------------------------
        // REAL (X.690 8.5, 11.3).
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow(0.0, "09 00")]
        [DataRow(1.0, "09 03 80 00 01")]
        [DataRow(0.5, "09 03 80 FF 01")]
        [DataRow(10.0, "09 03 80 01 05")]            // 5 × 2^1: the mantissa is odd
        [DataRow(-0.15625, "09 03 C0 FB 05")]        // -5 × 2^-5
        [DataRow(4.94065645841247E-324, "09 04 81 FB CE 01")] // the smallest double: 2^-1074
        [DataRow(double.PositiveInfinity, "09 01 40")]
        [DataRow(double.NegativeInfinity, "09 01 41")]
        [DataRow(double.NaN, "09 01 42")]
        public void Real_EncodesInTheCanonicalForm_AndReadsBack(double value, string expected)
        {
            var encoded = Encoder.Encode(Node.Real(value));

            Assert.AreEqual(expected, Hex(encoded));
            Assert.AreEqual(value, Decoder.Decode(encoded, DecodeOptions.RequireDer)[0].ReadReal());
        }

        [TestMethod]
        public void Real_MinusZero()
        {
            var encoded = Encoder.Encode(Node.Real(-0.0));

            Assert.AreEqual("09 01 43", Hex(encoded));
            double back = Decoder.Decode(encoded)[0].ReadReal();
            Assert.AreEqual(0.0, back);
            Assert.IsTrue(BitConverter.DoubleToInt64Bits(back) < 0); // the sign is kept
        }

        [TestMethod]
        [DataRow("09 03 90 01 03", 24.0)]                // base 8: 3 × 8^1
        [DataRow("09 03 A0 01 03", 48.0)]                // base 16: 3 × 16^1
        [DataRow("09 03 88 00 01", 4.0)]                 // scaling factor 2: 1 × 2^2
        [DataRow("09 04 83 01 02 01", 4.0)]              // the exponent length in its own octet
        [DataRow("09 04 81 00 02 01", 4.0)]              // two exponent octets
        [DataRow("09 04 80 00 00 02", 2.0)]              // an even mantissa, a leading zero octet: BER
        [DataRow("09 0C 80 00 01 00 00 00 00 00 00 00 00 00", 4722366482869645213696.0)] // 2^72: more than 64 bits
        [DataRow("09 03 01 34 32", 42.0)]                // decimal, NR1: "42"
        [DataRow("09 05 02 20 33 2C 35", 3.5)]           // NR2, a leading space and a comma: " 3,5"
        [DataRow("09 07 03 31 35 2E 45 2D 31", 1.5)]     // NR3: "15.E-1"
        public void Real_OtherEncodings_AreRead(string data, double expected)
        {
            Assert.AreEqual(expected, Decoder.Decode(Hex(data))[0].ReadReal());
        }

        [TestMethod]
        [DataRow("09 02 40 00")]          // a special value with more octets
        [DataRow("09 01 44")]             // an unknown special value
        [DataRow("09 01 80")]             // nothing after the first octet
        [DataRow("09 03 B0 00 01")]       // the reserved base
        [DataRow("09 02 83 00")]          // an exponent of no octets
        [DataRow("09 03 04 34 32")]       // an unknown decimal form
        [DataRow("09 03 01 61 62")]       // not a number
        [DataRow("29 02 05 00")]          // constructed
        public void Real_InvalidContents_Throw(string data)
        {
            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex(data))[0].ReadReal());
        }

        [TestMethod]
        public void Real_ExtremeExponents_GiveZeroOrInfinity_Quickly()
        {
            // 1 × 2^(2^31): the exponent is far beyond a double.
            Assert.AreEqual(double.PositiveInfinity, Decoder.Decode(Hex("09 08 83 05 00 80 00 00 00 01"))[0].ReadReal());
            Assert.AreEqual(0.0, Decoder.Decode(Hex("09 08 83 05 FF 80 00 00 00 01"))[0].ReadReal());
        }

        [TestMethod]
        public void Real_RandomDoubles_RoundTrip()
        {
            var random = new Random(20261129);
            var buffer = new byte[8];
            for (int i = 0; i < 2000; i++)
            {
                random.NextBytes(buffer);
                double value = BitConverter.ToDouble(buffer, 0);
                double back = Decoder.Decode(Encoder.Encode(Node.Real(value)))[0].ReadReal();

                Assert.IsTrue(value.Equals(back), $"{value:R} read back as {back:R}");
            }
        }

        [TestMethod]
        public void Real_WithASchema()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { weight REAL, note UTF8String OPTIONAL } END");

            var data = schema.Encode("T", new Dictionary<string, object?> { ["weight"] = 1.5 });
            Assert.AreEqual("30 05 09 03 80 FF 03", Hex(data));

            var element = schema.Decode(data, "T");
            Assert.AreEqual(1.5, element["weight"]!.Real);
            Assert.IsInstanceOfType<Node>(element["weight"]!.Value); // as before: the node
            Assert.ThrowsException<InvalidOperationException>(() => element.Real);

            // An integer is a number too; a node is still accepted.
            Assert.AreEqual("30 05 09 03 80 01 03", Hex(schema.Encode("T", new Dictionary<string, object?> { ["weight"] = 6 })));
            Assert.AreEqual(data.Length, schema.Encode("T", new Dictionary<string, object?> { ["weight"] = Node.Real(1.5) }).Length);
        }

        // ---------------------------------------------------------------
        // DecodeOptions.CheckConstraints.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Constrained = new(() => Asn1Schema.Parse(@"
            C DEFINITIONS ::= BEGIN
                Small ::= INTEGER (1..10)
                Odd ::= INTEGER (1 | 3 | 5..7 | 20..MAX)
                Words ::= INTEGER (1..10 UNION 20)
                Narrow ::= Small (2..5)
                Fixed ::= INTEGER (top)
                Key ::= OCTET STRING (SIZE (16))
                Name ::= UTF8String (SIZE (1..ub-name))
                Flags ::= BIT STRING (SIZE (4 | 8))
                List ::= SEQUENCE (SIZE (1..3)) OF INTEGER
                OldList ::= SEQUENCE SIZE (2..MAX) OF INTEGER
                Bag ::= SET (SIZE (0..1)) OF Small
                Open ::= INTEGER (1..10, ...)
                OpenSize ::= OCTET STRING (SIZE (1..2, ...))
                Letters ::= PrintableString (FROM (""A"" .. ""Z""))
                Both ::= PrintableString (SIZE (2)) (FROM (""A"" .. ""Z""))
                top INTEGER ::= 7
                ub-name INTEGER ::= 3
                S ::= SEQUENCE { n [0] IMPLICIT Small, key Key OPTIONAL }
            END"));

        [TestMethod]
        [DataRow("02 01 0B", "Small")]              // 11
        [DataRow("02 01 02", "Odd")]                // between the values
        [DataRow("02 01 13", "Odd")]                // 19: before 20..MAX
        [DataRow("02 01 0F", "Words")]              // UNION written as a word
        [DataRow("02 01 06", "Narrow")]             // within Small, out of Narrow
        [DataRow("02 01 0B", "Narrow")]             // out of the type it refers to
        [DataRow("02 01 08", "Fixed")]              // a single value, by reference
        [DataRow("04 02 AB CD", "Key")]             // 2 octets, 16 wanted
        [DataRow("0C 00", "Name")]                  // empty
        [DataRow("0C 04 61 62 63 64", "Name")]      // 4 characters, at most 3
        [DataRow("03 02 05 A0", "Flags")]           // 3 bits
        [DataRow("30 00", "List")]                  // no elements
        [DataRow("30 0C 02 01 01 02 01 01 02 01 01 02 01 01", "List")]
        [DataRow("30 03 02 01 01", "OldList")]      // SIZE before OF, the 1988 way
        [DataRow("31 06 02 01 01 02 01 02", "Bag")] // 2 elements
        [DataRow("31 03 02 01 0B", "Bag")]          // the element is out of its own range
        [DataRow("13 01 41", "Both")]               // the size
        public void CheckConstraints_ValuesOutOfTheirConstraints_Throw(string data, string type)
        {
            Constrained.Value.Decode(Hex(data), type); // not checked without the option
            if (type != "Small" && type != "Narrow" && type != "Bag")
            {
                // Strict decoding alone checks single INTEGER ranges only (since 2.1.0), nothing more.
                Constrained.Value.Decode(Hex(data), type, DecodeOptions.RequireDer);
            }

            var ex = Assert.ThrowsException<Asn1ParseException>(() =>
                Constrained.Value.Decode(Hex(data), type, DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "is not allowed by the constraint");
            Assert.ThrowsException<Asn1ParseException>(() =>
                Constrained.Value.Decode(Hex(data), type, DecodeOptions.CheckConstraints | DecodeOptions.RequireDer));
        }

        [TestMethod]
        [DataRow("02 01 0A", "Small")]
        [DataRow("02 01 03", "Odd")]
        [DataRow("02 01 06", "Odd")]
        [DataRow("02 02 03 E8", "Odd")]             // 1000: 20..MAX
        [DataRow("02 01 14", "Words")]
        [DataRow("02 01 05", "Narrow")]
        [DataRow("02 01 07", "Fixed")]
        [DataRow("0C 03 61 62 63", "Name")]
        [DataRow("0C 0C F0 9F 98 80 F0 9F 98 80 F0 9F 98 80", "Name")] // 3 characters, 6 UTF-16 units
        [DataRow("03 02 04 A0", "Flags")]
        [DataRow("30 03 02 01 01", "List")]
        [DataRow("30 06 02 01 01 02 01 01", "OldList")]
        [DataRow("31 00", "Bag")]
        [DataRow("02 01 63", "Open")]               // extensible: not checked
        [DataRow("04 03 01 02 03", "OpenSize")]
        [DataRow("13 03 41 42 43", "Letters")]      // "ABC"
        [DataRow("13 02 41 42", "Both")]
        public void CheckConstraints_ValuesWithinTheirConstraints_Pass(string data, string type)
        {
            var element = Constrained.Value.Decode(Hex(data), type, DecodeOptions.CheckConstraints);

            Assert.AreEqual(type, element.Name);
        }

        [TestMethod]
        public void CheckConstraints_InsideASequence_NamesThePath()
        {
            var key16 = "04 10 " + string.Join(" ", Enumerable.Repeat("00", 16));
            Constrained.Value.Decode(Hex("30 15 80 01 05 " + key16), "S", DecodeOptions.CheckConstraints);

            var value = Assert.ThrowsException<Asn1ParseException>(() =>
                Constrained.Value.Decode(Hex("30 03 80 01 0B"), "S", DecodeOptions.CheckConstraints));
            StringAssert.Contains(value.Message, "S.n: the INTEGER is not allowed by the constraint (1..10)");

            var size = Assert.ThrowsException<Asn1ParseException>(() =>
                Constrained.Value.Decode(Hex("30 06 80 01 05 04 01 AA"), "S", DecodeOptions.CheckConstraints));
            StringAssert.Contains(size.Message, "S.key: the size 1 is not allowed by the constraint (SIZE (16))");
        }

        [TestMethod]
        public void CheckConstraints_WithoutASchema_HasNoEffect()
        {
            Assert.AreEqual(1, Decoder.Decode(Hex("02 01 0B"), DecodeOptions.CheckConstraints).Count);
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(Hex("01 01 01"), DecodeOptions.CheckConstraints | DecodeOptions.RequireDer));
        }

        [TestMethod]
        public void CheckConstraints_GeneratedClasses()
        {
            // Small ::= SEQUENCE { n INTEGER (1..1000), level Level, wide INTEGER (0..maxWide) }
            var data = Hex("30 0A 80 02 13 88 81 01 00 82 01 00"); // n = 5000

            Assert.AreEqual(5000, Small.Decode(data).N);
            Assert.ThrowsException<Asn1ParseException>(() => Small.Decode(data, DecodeOptions.CheckConstraints));
        }

        // ---------------------------------------------------------------
        // Generated classes: Decode with limits.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Generated_DecodeWithLimits()
        {
            // Basket ::= SEQUENCE { items SEQUENCE OF INTEGER, notes SEQUENCE OF UTF8String OPTIONAL }
            var data = new Basket { Items = { 1, 2, 3 } }.Encode(); // 5 nodes, 3 levels

            Assert.AreEqual(3, Basket.Decode(data, DecodeOptions.RequireDer, maxDepth: 3, maxNodes: 5).Items.Count);
            Assert.ThrowsException<Asn1ParseException>(() => Basket.Decode(data, DecodeOptions.None, maxDepth: 3, maxNodes: 4));
            Assert.ThrowsException<Asn1ParseException>(() => Basket.Decode(data, DecodeOptions.None, maxDepth: 2, maxNodes: 5));

            // The same on the module class, for types without a class of their own.
            Assert.AreEqual(Level.High, MiniBerChecksModule.DecodeLevel(Hex("0A 01 01"), DecodeOptions.None, 1, 1));
        }

        // ---------------------------------------------------------------
        // Encoding from dynamic values.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Shop = new(() => Asn1Schema.Parse(@"
            Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                Order ::= SEQUENCE {
                    id        INTEGER,
                    customer  UTF8String,
                    ship-to   UTF8String OPTIONAL,
                    items     SEQUENCE OF Item,
                    payment   Payment OPTIONAL
                }
                Item ::= SEQUENCE { code PrintableString, quantity INTEGER }
                Payment ::= CHOICE { card OCTET STRING, cash NULL }
            END"));

        [TestMethod]
        public void Encode_FromExpandoObjects()
        {
            dynamic item = new ExpandoObject();
            item.code = "A-100";
            item.quantity = 2;

            dynamic payment = new ExpandoObject();
            payment.cash = Asn1Null.Value; // a CHOICE: the one member is the alternative

            dynamic order = new ExpandoObject();
            order.id = 42;
            order.customer = "Mario Rossi";
            order.ship_to = "Via Roma 1"; // ship-to
            order.items = new List<object> { item };
            order.payment = payment;

            byte[] fromExpando = Shop.Value.Encode("Order", (object)order);

            byte[] fromDictionaries = Shop.Value.Encode("Order", new Dictionary<string, object?>
            {
                ["id"] = 42,
                ["customer"] = "Mario Rossi",
                ["ship-to"] = "Via Roma 1",
                ["items"] = new[] { new Dictionary<string, object?> { ["code"] = "A-100", ["quantity"] = 2 } },
                ["payment"] = new Asn1Choice("cash", Asn1Null.Value),
            });
            CollectionAssert.AreEqual(fromDictionaries, fromExpando);
        }

        [TestMethod]
        public void Encode_FromDecodedDynamicValues()
        {
            byte[] data = Shop.Value.Encode("Order", new Dictionary<string, object?>
            {
                ["id"] = 42,
                ["customer"] = "Mario Rossi",
                ["items"] = new[] { new Dictionary<string, object?> { ["code"] = "A-100", ["quantity"] = 2 } },
            });
            dynamic order = Shop.Value.Decode(data, "Order").AsDynamic()!;

            // The whole value, given back.
            CollectionAssert.AreEqual(data, Shop.Value.Encode("Order", (object)order));

            // Parts of it, in a new value: an inner SEQUENCE and plain values.
            dynamic changed = new ExpandoObject();
            changed.id = order.id + 1;
            changed.customer = order.customer;
            changed.items = new List<object> { order.items[0], order.items[0] };

            dynamic back = Shop.Value.Decode(Shop.Value.Encode("Order", (object)changed), "Order").AsDynamic()!;
            Assert.AreEqual(43, (int)back.id);
            Assert.AreEqual(2, back.items.Count);
            Assert.AreEqual("A-100", (string)back.items[1].code);
        }

        [TestMethod]
        public void Encode_MemberNames_UnknownOrAmbiguous_Throw()
        {
            dynamic order = new ExpandoObject();
            order.id = 1;
            order.customer = "x";
            order.items = new List<object>();
            order.price = 10;

            var ex = Assert.ThrowsException<ArgumentException>(() => Shop.Value.Encode("Order", (object)order));
            StringAssert.Contains(ex.Message, "price is not a component");

            // Two components spelled alike: only the exact names are taken.
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { ship-to INTEGER OPTIONAL, shipTo INTEGER OPTIONAL } END");
            Assert.AreEqual("30 03 02 01 01", Hex(schema.Encode("T", new Dictionary<string, object?> { ["ship-to"] = 1 })));
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("T", new Dictionary<string, object?> { ["ship_to"] = 1 }));
        }

        // ---------------------------------------------------------------
        // Decoding a node with options.
        // ---------------------------------------------------------------

        [TestMethod]
        public void DecodeNode_WithOptions()
        {
            // An extension-like value: an OCTET STRING holding the encoding of S.
            var schema = Asn1Schema.Parse(@"M DEFINITIONS IMPLICIT TAGS ::= BEGIN
                S ::= SEQUENCE { n [0] INTEGER (1..10), flag [1] BOOLEAN DEFAULT FALSE }
            END");
            var type = schema.GetType("S");
            Node Inner(string hex)
            {
                var outer = Decoder.Decode(Hex(hex))[0];
                Assert.IsTrue(outer.TryParseSubNodes(out var inner));
                return inner![0];
            }

            var valid = Inner("04 05 30 03 80 01 05");
            Assert.AreEqual(5, schema.Decode(valid, type, DecodeOptions.RequireDer | DecodeOptions.CheckConstraints)["n"]!.Int32);

            // flag written as FALSE, its DEFAULT: not DER, found with the schema.
            var withDefault = Inner("04 08 30 06 80 01 05 81 01 00");
            Assert.IsFalse(schema.Decode(withDefault, type)["flag"]!.Boolean);
            Assert.IsFalse(schema.Decode(withDefault, type, DecodeOptions.None)["flag"]!.Boolean);
            StringAssert.Contains(
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(withDefault, type, DecodeOptions.RequireDer)).Message,
                "equal to the DEFAULT");

            // n = 11: out of its constraint.
            var outOfRange = Inner("04 05 30 03 80 01 0B");
            Assert.AreEqual(11, schema.Decode(outOfRange, type, DecodeOptions.None)["n"]!.Int32);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(outOfRange, type, DecodeOptions.CheckConstraints));

            Assert.ThrowsException<ArgumentException>(() =>
                schema.Decode(valid, type, DecodeOptions.RequireDer | DecodeOptions.RequireCer));
            Assert.ThrowsException<ArgumentNullException>(() => schema.Decode(valid, null!, DecodeOptions.None));
        }

        // ---------------------------------------------------------------
        // DATE, TIME-OF-DAY and DATE-TIME.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Dates = new(() => Asn1Schema.Parse(@"
            M DEFINITIONS ::= BEGIN
                D ::= DATE
                T ::= TIME-OF-DAY
                DT ::= DATE-TIME
                G ::= GeneralizedTime
            END"));

        private static byte[] Tagged(int universal, string text) =>
            Encoder.Encode(Node.Create(Tag.Universal((UniversalTypes)universal), System.Text.Encoding.ASCII.GetBytes(text)));

        [TestMethod]
        [DataRow("19851106")]   // without the separators of the value notation
        [DataRow("1985-11-06")] // with them
        public void Date_IsReadAsATime(string text)
        {
            var element = Dates.Value.Decode(Tagged(31, text), "D");

            Assert.AreEqual(text, element.Text); // the text is still the value
            Assert.AreEqual(new DateTimeOffset(1985, 11, 6, 0, 0, 0, TimeSpan.Zero), element.Time);
        }

        [TestMethod]
        [DataRow("183023")]
        [DataRow("18:30:23")]
        public void TimeOfDay_IsReadAsATimeSpan(string text)
        {
            var element = Dates.Value.Decode(Tagged(32, text), "T");

            Assert.AreEqual(new TimeSpan(18, 30, 23), element.TimeOfDay);
            Assert.ThrowsException<InvalidOperationException>(() => element.Time); // not a date
        }

        [TestMethod]
        [DataRow("19851106183023")]
        [DataRow("1985-11-06T18:30:23")]
        public void DateTime_IsReadAsATime(string text)
        {
            var element = Dates.Value.Decode(Tagged(33, text), "DT");

            Assert.AreEqual(new DateTimeOffset(1985, 11, 6, 18, 30, 23, TimeSpan.Zero), element.Time);
            Assert.ThrowsException<InvalidOperationException>(() => element.TimeOfDay);
        }

        [TestMethod]
        public void Dates_InvalidText_ThrowsAsn1ParseException()
        {
            Assert.ThrowsException<Asn1ParseException>(() => Dates.Value.Decode(Tagged(31, "19851306"), "D").Time);   // month 13
            Assert.ThrowsException<Asn1ParseException>(() => Dates.Value.Decode(Tagged(31, "1985"), "D").Time);
            Assert.ThrowsException<Asn1ParseException>(() => Dates.Value.Decode(Tagged(32, "256000"), "T").TimeOfDay);
            Assert.ThrowsException<Asn1ParseException>(() => Dates.Value.Decode(Tagged(33, "not a date"), "DT").Time);

            // The other time types are as before.
            var generalized = Dates.Value.Decode(Encoder.Encode(Node.GeneralizedTime(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero))), "G");
            Assert.AreEqual(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), generalized.Time);
            Assert.ThrowsException<InvalidOperationException>(() => generalized.TimeOfDay);
        }

        // ---------------------------------------------------------------
        // REAL: the canonical form in strict decoding, a double in dynamic values and generated classes.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("09 03 90 01 03", "base 2")]                    // base 8
        [DataRow("09 03 88 00 01", "scaling factor")]
        [DataRow("09 04 81 00 02 01", "exponent")]               // two octets for an exponent of one
        [DataRow("09 04 83 01 02 01", "exponent")]               // the length octet for a short exponent
        [DataRow("09 03 80 00 02", "mantissa")]                  // even
        [DataRow("09 04 80 00 00 01", "mantissa")]               // a leading zero octet
        [DataRow("09 03 01 34 32", "NR3")]                       // decimal, NR1
        public void Real_NotInTheCanonicalForm_IsRejectedInStrictDecoding(string data, string expected)
        {
            Decoder.Decode(Hex(data))[0].ReadReal(); // valid BER

            var der = Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex(data), DecodeOptions.RequireDer));
            StringAssert.Contains(der.Message, expected);
            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(Hex(data), DecodeOptions.RequireCer));
        }

        [TestMethod]
        [DataRow("09 00")]
        [DataRow("09 03 80 FF 03")]          // 1.5
        [DataRow("09 04 81 FB CE 01")]       // two exponent octets, needed
        [DataRow("09 01 40")]                // infinity
        [DataRow("09 07 03 31 35 2E 45 2D 31")] // decimal, NR3
        public void Real_InTheCanonicalForm_PassesStrictDecoding(string data)
        {
            Assert.AreEqual(1, Decoder.Decode(Hex(data), DecodeOptions.RequireDer).Count);
        }

        [TestMethod]
        public void Real_StrictUnderAnImplicitTag_WithTheSchema()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS IMPLICIT TAGS ::= BEGIN T ::= SEQUENCE { r [0] REAL } END");
            var base8 = Hex("30 05 80 03 90 01 03");

            Assert.AreEqual(24.0, schema.Decode(base8, "T")["r"]!.Real);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(base8, "T", DecodeOptions.RequireDer));
        }

        [TestMethod]
        public void Real_IsADouble_InDynamicValuesAndGeneratedClasses()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { weight REAL } END");
            dynamic t = schema.Decode(schema.Encode("T", new Dictionary<string, object?> { ["weight"] = 1.5 }), "T").AsDynamic()!;
            double weight = t.weight;
            Assert.AreEqual(1.5, weight);

            // Measure ::= SEQUENCE { weight REAL, tolerance REAL OPTIONAL }
            var measure = new Measure { Weight = 2.25 };
            Assert.AreEqual("30 05 80 03 80 FE 09", Hex(measure.Encode()));
            var back = Measure.Decode(measure.Encode(), DecodeOptions.RequireDer);
            Assert.AreEqual(2.25, back.Weight);
            Assert.IsNull(back.Tolerance);
            Assert.AreEqual("{\"weight\":2.25,\"tolerance\":0.5}", new Measure { Weight = 2.25, Tolerance = 0.5 }.ToJson());
        }
    }
}
