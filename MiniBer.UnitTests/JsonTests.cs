using System.Numerics;
using MiniBer.Schema;
using MiniBer.UnitTests.Generated.MiniBerChecks;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// JSON Encoding Rules (X.697): Asn1Schema.ToJson and FromJson, and the generated classes.
    /// </summary>
    [TestClass]
    public sealed class JsonTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static readonly Lazy<Asn1Schema> Schema = new(() => Asn1Schema.Parse(@"
            J DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                Order ::= SEQUENCE {
                    id        INTEGER,
                    customer  UTF8String,
                    express   BOOLEAN DEFAULT FALSE,
                    status    Status,
                    items     SEQUENCE OF Item,
                    payment   Payment OPTIONAL,
                    note      NULL OPTIONAL,
                    ...
                }
                Item ::= SEQUENCE { code PrintableString, quantity INTEGER, weight REAL OPTIONAL }
                Status ::= ENUMERATED { received(0), shipped(1), ... }
                Payment ::= CHOICE { card OCTET STRING, cash NULL }
                All ::= SEQUENCE {
                    oid    OBJECT IDENTIFIER,
                    rel    RELATIVE-OID,
                    bits   BIT STRING,
                    mask   BIT STRING (SIZE (12)),
                    bytes  OCTET STRING,
                    when   GeneralizedTime,
                    utc    UTCTime,
                    any    ANY,
                    tags   SET OF IA5String,
                    big    INTEGER
                }
                R ::= REAL
            END"));

        private static Dictionary<string, object?> Order() => new()
        {
            ["id"] = 42,
            ["customer"] = "Mario \"Rossi\"\n",
            ["status"] = "shipped",
            ["items"] = new[]
            {
                new Dictionary<string, object?> { ["code"] = "A-100", ["quantity"] = 2, ["weight"] = 1.5 },
                new Dictionary<string, object?> { ["code"] = "B-200", ["quantity"] = 1 },
            },
            ["payment"] = new Asn1Choice("cash", Asn1Null.Value),
        };

        [TestMethod]
        public void ToJson_OfAnOrder()
        {
            string json = Schema.Value.ToJson("Order", Order());

            Assert.AreEqual(
                "{\"id\":42,\"customer\":\"Mario \\\"Rossi\\\"\\n\",\"status\":\"shipped\"," +
                "\"items\":[{\"code\":\"A-100\",\"quantity\":2,\"weight\":1.5},{\"code\":\"B-200\",\"quantity\":1}]," +
                "\"payment\":{\"cash\":null}}",
                json);
        }

        [TestMethod]
        public void ToJson_Indented()
        {
            string json = Schema.Value.ToJson("Item", new Dictionary<string, object?> { ["code"] = "A", ["quantity"] = 2 }, indented: true);

            Assert.AreEqual("{\n  \"code\": \"A\",\n  \"quantity\": 2\n}", json);
            Assert.AreEqual("[]", Schema.Value.ToJson(Schema.Value.GetType("Order").Components[4].Type, Array.Empty<object>(), indented: true));
        }

        [TestMethod]
        public void RoundTrip_ThroughJson_GivesTheSameEncoding()
        {
            var schema = Schema.Value;
            byte[] der = schema.Encode("Order", Order());

            string json = schema.ToJson(schema.Decode(der, "Order"));
            Asn1Element back = schema.FromJson(json, "Order");

            CollectionAssert.AreEqual(der, schema.Encode(back));
            Assert.AreEqual("Mario \"Rossi\"\n", back["customer"]!.Text);
            Assert.IsFalse(back["express"]!.Boolean); // left out of the JSON: the DEFAULT
            Assert.IsTrue(back["express"]!.IsDefault);
            Assert.IsNull(back["note"]);
        }

        [TestMethod]
        public void EveryType_HasItsJsonForm()
        {
            var schema = Schema.Value;
            var value = new Dictionary<string, object?>
            {
                ["oid"] = "1.2.840.113549",
                ["rel"] = "8571.3",
                ["bits"] = new BitString([0xA0], 5),
                ["mask"] = new BitString([0xAB, 0xC0], 4),
                ["bytes"] = new byte[] { 0x01, 0xAB },
                ["when"] = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero),
                ["utc"] = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero),
                ["any"] = Node.Integer(5),
                ["tags"] = new[] { "b", "a" },
                ["big"] = BigInteger.Pow(2, 100),
            };
            byte[] der = schema.Encode("All", value);

            string json = schema.ToJson(schema.Decode(der, "All"));
            Assert.AreEqual(
                "{\"oid\":\"1.2.840.113549\",\"rel\":\"8571.3\"," +
                "\"bits\":{\"value\":\"A0\",\"length\":3}," +   // any size: the bytes and the number of bits
                "\"mask\":\"ABC0\"," +                             // a fixed size: the bytes alone
                "\"bytes\":\"01AB\"," +
                "\"when\":\"20261130100000Z\",\"utc\":\"261130100000Z\"," +
                "\"any\":\"020105\"," +                            // no type: the BER encoding
                "\"tags\":[\"a\",\"b\"]," +
                "\"big\":1267650600228229401496703205376}",
                json);

            CollectionAssert.AreEqual(der, schema.Encode(schema.FromJson(json, "All")));
        }

        [TestMethod]
        [DataRow(1.5, "1.5")]
        [DataRow(-0.001, "-0.001")]
        [DataRow(1e300, "1E+300")]
        [DataRow(double.PositiveInfinity, "\"INF\"")]
        [DataRow(double.NegativeInfinity, "\"-INF\"")]
        [DataRow(double.NaN, "\"NaN\"")]
        public void Real_Values(double value, string expected)
        {
            var schema = Schema.Value;

            string json = schema.ToJson("R", value);
            Assert.AreEqual(expected, json);

            double back = schema.FromJson(json, "R").Real;
            Assert.IsTrue(value.Equals(back), back.ToString());
            Assert.AreEqual(BitConverter.DoubleToInt64Bits(value) < 0, BitConverter.DoubleToInt64Bits(back) < 0);
        }

        [TestMethod]
        public void Real_MinusZero()
        {
            // Not a DataRow: on .NET Framework the sign of a zero is lost in the attribute.
            var schema = Schema.Value;
            double minusZero = BitConverter.Int64BitsToDouble(long.MinValue);

            string json = schema.ToJson("R", minusZero);
            Assert.AreEqual("\"-0\"", json);
            Assert.IsTrue(BitConverter.DoubleToInt64Bits(schema.FromJson(json, "R").Real) < 0);
            Assert.AreEqual("0", schema.ToJson("R", 0.0));
        }

        [TestMethod]
        public void FromJson_AcceptsAnyValidJson()
        {
            var schema = Schema.Value;
            string json = " {\r\n\t\"quantity\" : 3 , \"code\" : \"\\u0041\\/1\" , \"weight\" : 2.5e1 } ";

            var item = schema.FromJson(json, "Item");

            Assert.AreEqual("A/1", item["code"]!.Text);   // members in any order, escapes
            Assert.AreEqual(3, item["quantity"]!.Int32);
            Assert.AreEqual(25.0, item["weight"]!.Real);
        }

        [TestMethod]
        public void Enumerated_AndComponentsOfALaterVersion()
        {
            var schema = Schema.Value;

            // An item of a later version is a number; a component of a later version is skipped.
            var order = Order();
            order["status"] = 77;
            Assert.IsTrue(schema.ToJson("Order", order).Contains("\"status\":77"));

            string json = "{\"id\":1,\"customer\":\"x\",\"status\":77,\"items\":[],\"added\":{\"later\":true}}";
            Assert.AreEqual(77, schema.FromJson(json, "Order")["status"]!.Int32);
        }

        [TestMethod]
        [DataRow("{\"code\":\"A\"}", "quantity")]                                  // a component is missing
        [DataRow("{\"code\":\"A\",\"quantity\":2,\"price\":1}", "price")]           // not a component
        [DataRow("{\"code\":\"A\",\"quantity\":\"2\"}", "an integer expected")]     // a string for a number
        [DataRow("{\"code\":\"A\",\"quantity\":2.5}", "an integer expected")]
        [DataRow("{\"code\":5,\"quantity\":2}", "a string expected")]
        [DataRow("{\"code\":\"a@b\",\"quantity\":2}", "PrintableString")]           // a character the type can't hold
        [DataRow("[1,2]", "an object expected")]
        [DataRow("{\"code\":\"A\",\"quantity\":2", "Invalid JSON")]                 // not closed
        [DataRow("{\"code\":\"A\",\"code\":\"B\",\"quantity\":2}", "repeated")]
        [DataRow("{\"code\":\"A\",\"quantity\":02}", "Invalid JSON")]               // a leading zero
        [DataRow("{\"code\":\"A\",\"quantity\":2} x", "Invalid JSON")]
        [DataRow("{\"code\":\"A\\q\",\"quantity\":2}", "Invalid JSON")]             // an unknown escape
        [DataRow("", "Invalid JSON")]
        public void FromJson_InvalidItems_ThrowAsn1ParseException(string json, string expected)
        {
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Schema.Value.FromJson(json, "Item"));

            StringAssert.Contains(ex.Message, expected);
        }

        [TestMethod]
        public void FromJson_InvalidValuesOfOtherTypes_Throw()
        {
            var schema = Schema.Value;

            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("{\"card\":\"01\",\"cash\":null}", "Payment")); // two alternatives
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("{\"cheque\":1}", "Payment"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("{\"card\":\"0\"}", "Payment"));   // odd digits
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("{\"card\":\"ZZ\"}", "Payment"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("\"lost\"", "Status"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("\"maybe\"", "R"));
            Assert.ThrowsException<ArgumentNullException>(() => schema.FromJson(null!, "R"));

            // Nesting is limited, as for binary data.
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson(new string('[', 100000), "R"));
        }

        [TestMethod]
        public void FromJson_WithCheckConstraints()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { n INTEGER (1..10), s IA5String (SIZE (1..3)) } END");

            Assert.AreEqual(50, schema.FromJson("{\"n\":50,\"s\":\"abcd\"}", "T")["n"]!.Int32);
            Assert.AreEqual(5, schema.FromJson("{\"n\":5,\"s\":\"abc\"}", "T", DecodeOptions.CheckConstraints)["n"]!.Int32);
            var ex = Assert.ThrowsException<Asn1ParseException>(() =>
                schema.FromJson("{\"n\":50,\"s\":\"abc\"}", "T", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "T.n: the INTEGER is not allowed");
        }

        [TestMethod]
        public void Certificate_ThroughJson_GivesTheSameBytes()
        {
            var rfc = Asn1Schema.Parse(Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn")
                .OrderBy(f => f)
                .Select(File.ReadAllText));
            byte[] der = TestCertificates.SelfSignedDer();

            string json = rfc.ToJson(rfc.Decode(der, "PKIX1Explicit88.Certificate"), indented: true);
            StringAssert.Contains(json, "\"tbsCertificate\": {");
            StringAssert.Contains(json, "\"utcTime\": \"");

            CollectionAssert.AreEqual(der, rfc.Encode(rfc.FromJson(json, "PKIX1Explicit88.Certificate")));
        }

        // ---------------------------------------------------------------
        // Generated classes.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Integer_OfMoreThan4096Characters_IsNotWritten()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN I ::= INTEGER  E ::= ENUMERATED { a(0), ... } END");

            // What is read is written, and no more: 4096 characters, the sign among them.
            var largest = BigInteger.Pow(10, 4096) - 1;
            var smallest = -(BigInteger.Pow(10, 4095) - 1);
            foreach (var number in new[] { largest, smallest })
            {
                string text = number.ToString();
                Assert.AreEqual(4096, text.Length);
                var element = schema.Decode(schema.Encode("I", number), "I");
                Assert.AreEqual(text, schema.ToJson(element));
                Assert.AreEqual($"<I>{text}</I>", schema.ToXml(element));
                Assert.AreEqual(number, schema.FromJson(text, "I").Integer);
                Assert.AreEqual(number, schema.FromXml($"<I>{text}</I>", "I").Integer);
            }
            foreach (var number in new[] { largest + 1, smallest - 1 })
            {
                var element = schema.Decode(schema.Encode("I", number), "I");
                var json = Assert.ThrowsException<Asn1ParseException>(() => schema.ToJson(element));
                Assert.AreEqual("I: the integer is too long to be written as text (more than 4096 characters).", json.Message);
                var xml = Assert.ThrowsException<Asn1ParseException>(() => schema.ToXml(element));
                Assert.AreEqual(json.Message, xml.Message);
                Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson(number.ToString(), "I"));
                Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml($"<I>{number}</I>", "I"));
            }

            // An INTEGER of 2 megabytes: refused by its size, in no time. An ENUMERATED is a number too.
            var contents = new byte[2 * 1024 * 1024];
            contents[0] = 0x7F;
            foreach (string type in new[] { "I", "E" })
            {
                byte tag = (byte)(type == "I" ? 0x02 : 0x0A);
                var huge = schema.Decode([tag, 0x83, 0x20, 0x00, 0x00, .. contents], type);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.ThrowsException<Asn1ParseException>(() => schema.ToJson(huge));
                Assert.ThrowsException<Asn1ParseException>(() => schema.ToXml(huge));
                Assert.ThrowsException<Asn1ParseException>(() => schema.ToJson(huge, indented: true));
                watch.Stop();
                Assert.IsTrue(watch.Elapsed.TotalSeconds < 30, $"{watch.Elapsed.TotalSeconds:F1} s");
            }

            // Given by the caller, it is an error of the data all the same: the number is a value like the others.
            Assert.ThrowsException<Asn1ParseException>(() => schema.ToJson("I", largest + 1));
        }

        [TestMethod]
        public void FromJson_MoreThanAMillionValues_Throws()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN L ::= SEQUENCE OF INTEGER  N ::= SEQUENCE OF L END");

            // The array and 999,999 arrays in it: a million values, read to the end. The text is read
            // before the type is looked at, and here it is not of the type: so nothing is made of it.
            string arrays = string.Join(",", Enumerable.Repeat("[]", 999999));
            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson($"[{arrays}]", "L"));
            Assert.IsFalse(ex.Message.Contains("more than"), ex.Message);

            // One more.
            ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson($"[{arrays},[]]", "L"));
            StringAssert.Contains(ex.Message, "Invalid JSON: more than 1000000 values (position ");

            // Fewer are read as they were.
            Assert.AreEqual(1000, schema.FromJson("[" + string.Join(",", Enumerable.Repeat("[1]", 1000)) + "]", "N").Items.Count);
        }

        [TestMethod]
        public void ToJson_OfDataThatCantBeWritten_ThrowsAsn1ParseException()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { s UTF8String, r REAL OPTIONAL } END");

            // A REAL whose contents are no number is found when it is written.
            var notANumber = schema.Decode(Hex("30 07 0C 01 61 09 02 03 78"), "T");
            Assert.ThrowsException<Asn1ParseException>(() => schema.ToJson(notANumber));
            Assert.ThrowsException<Asn1ParseException>(() => schema.ToXml(notANumber));

            // Any character can be written in JSON: U+0001 too.
            Assert.AreEqual("{\"s\":\"\\u0001\"}", schema.ToJson(schema.Decode(Hex("30 03 0C 01 01"), "T")));
        }

        [TestMethod]
        public void GeneratedClasses_ToJsonAndFromJson()
        {
            // Basket ::= SEQUENCE { items SEQUENCE OF INTEGER, notes SEQUENCE OF UTF8String OPTIONAL }
            var basket = new Basket { Items = { 1, 2, 3 }, Notes = ["fragile"] };

            string json = basket.ToJson();
            Assert.AreEqual("{\"items\":[1,2,3],\"notes\":[\"fragile\"]}", json);

            var back = Basket.FromJson(json);
            CollectionAssert.AreEqual(basket.Items, back.Items);
            CollectionAssert.AreEqual(basket.Notes, back.Notes);
            CollectionAssert.AreEqual(basket.Encode(), back.Encode());

            // Pick ::= CHOICE { none NULL, some INTEGER }
            Assert.AreEqual("{\"some\":7}", new Pick { Some = 7 }.ToJson());
            Assert.AreEqual(Pick.Alternatives.None2, Pick.FromJson("{\"none\":null}").Choice);

            // Small ::= SEQUENCE { n INTEGER (1..1000), level Level, wide INTEGER (0..maxWide) }
            Assert.ThrowsException<Asn1ParseException>(() =>
                Small.FromJson("{\"n\":5000,\"level\":\"low\",\"wide\":1}", DecodeOptions.CheckConstraints));
            Assert.AreEqual(Level.High, Small.FromJson("{\"n\":5,\"level\":\"high\",\"wide\":1}").Level);
        }
    }
}
