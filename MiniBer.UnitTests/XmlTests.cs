using System.Numerics;
using MiniBer.Schema;
using MiniBer.UnitTests.Generated.MiniBerChecks;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// XML Encoding Rules (BASIC-XER, X.693): Asn1Schema.ToXml and FromXml, and the generated classes.
    /// </summary>
    [TestClass]
    public sealed class XmlTests
    {
        private static readonly Lazy<Asn1Schema> Schema = new(() => Asn1Schema.Parse(@"
            X DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                Order ::= SEQUENCE {
                    id        INTEGER,
                    customer  UTF8String,
                    express   BOOLEAN DEFAULT FALSE,
                    gift      BOOLEAN,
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
                    oid     OBJECT IDENTIFIER,
                    bits    BIT STRING,
                    bytes   OCTET STRING,
                    when    GeneralizedTime,
                    any     ANY,
                    numbers SEQUENCE OF INTEGER,
                    flags   SEQUENCE OF BOOLEAN,
                    states  SEQUENCE OF Status,
                    pays    SEQUENCE OF Payment,
                    nulls   SEQUENCE OF NULL,
                    named   SEQUENCE OF code PrintableString,
                    big     INTEGER
                }
                R ::= REAL
                Text ::= UTF8String
            END"));

        private static Dictionary<string, object?> Order() => new()
        {
            ["id"] = 42,
            ["customer"] = "Rossi & <Figli>",
            ["gift"] = true,
            ["status"] = "shipped",
            ["items"] = new[]
            {
                new Dictionary<string, object?> { ["code"] = "A-100", ["quantity"] = 2, ["weight"] = 1.5 },
                new Dictionary<string, object?> { ["code"] = "B-200", ["quantity"] = 1 },
            },
            ["payment"] = new Asn1Choice("cash", Asn1Null.Value),
            ["note"] = Asn1Null.Value,
        };

        [TestMethod]
        public void ToXml_OfAnOrder()
        {
            string xml = Schema.Value.ToXml("Order", Order());

            Assert.AreEqual(
                "<Order><id>42</id><customer>Rossi &amp; &lt;Figli&gt;</customer><gift><true/></gift><status><shipped/></status>" +
                "<items><Item><code>A-100</code><quantity>2</quantity><weight>1.5</weight></Item>" +
                "<Item><code>B-200</code><quantity>1</quantity></Item></items>" +
                "<payment><cash/></payment><note/></Order>",
                xml);
        }

        [TestMethod]
        public void ToXml_Indented()
        {
            string xml = Schema.Value.ToXml("Order", Order(), indented: true);

            StringAssert.Contains(xml, "<Order>\n  <id>42</id>\n  <customer>");
            StringAssert.Contains(xml, "  <items>\n    <Item>\n      <code>A-100</code>");
            StringAssert.Contains(xml, "  <payment>\n    <cash/>\n  </payment>\n  <note/>\n</Order>");
            // Read back the same, white space or not.
            CollectionAssert.AreEqual(Schema.Value.Encode("Order", Order()), Schema.Value.Encode(Schema.Value.FromXml(xml, "Order")));
        }

        [TestMethod]
        public void RoundTrip_ThroughXml_GivesTheSameEncoding()
        {
            var schema = Schema.Value;
            byte[] der = schema.Encode("Order", Order());

            string xml = schema.ToXml(schema.Decode(der, "Order"));
            Asn1Element back = schema.FromXml(xml, "Order");

            CollectionAssert.AreEqual(der, schema.Encode(back));
            Assert.AreEqual("Rossi & <Figli>", back["customer"]!.Text);
            Assert.IsTrue(back["express"]!.IsDefault);
            Assert.IsNotNull(back["note"]);
        }

        [TestMethod]
        public void EveryType_HasItsXmlForm()
        {
            var schema = Schema.Value;
            var value = new Dictionary<string, object?>
            {
                ["oid"] = "1.2.840.113549",
                ["bits"] = new BitString([0xA0], 5),
                ["bytes"] = new byte[] { 0x01, 0xAB },
                ["when"] = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero),
                ["any"] = Node.Integer(5),
                ["numbers"] = new[] { 1, -2 },
                ["flags"] = new[] { true, false },
                ["states"] = new[] { "received", "shipped" },
                ["pays"] = new[] { new Asn1Choice("cash", Asn1Null.Value), new Asn1Choice("card", new byte[] { 0x0A }) },
                ["nulls"] = new object[] { Asn1Null.Value, Asn1Null.Value },
                ["named"] = new[] { "A", "B" },
                ["big"] = BigInteger.Pow(2, 100),
            };
            byte[] der = schema.Encode("All", value);

            string xml = schema.ToXml(schema.Decode(der, "All"));
            Assert.AreEqual(
                "<All><oid>1.2.840.113549</oid><bits>101</bits><bytes>01AB</bytes><when>20261130100000Z</when>" +
                "<any>020105</any>" +                                               // no type: the BER encoding
                "<numbers><INTEGER>1</INTEGER><INTEGER>-2</INTEGER></numbers>" +     // named after the type
                "<flags><true/><false/></flags>" +                                   // their value is an element already
                "<states><received/><shipped/></states>" +
                "<pays><cash/><card>0A</card></pays>" +
                "<nulls><NULL/><NULL/></nulls>" +
                "<named><code>A</code><code>B</code></named>" +                      // named after the identifier
                "<big>1267650600228229401496703205376</big></All>",
                xml);

            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(xml, "All")));
            CollectionAssert.AreEqual(der, schema.Encode(schema.FromXml(schema.ToXml(schema.Decode(der, "All"), indented: true), "All")));
        }

        [TestMethod]
        [DataRow(1.5, "<R>1.5</R>")]
        [DataRow(0.0, "<R>0</R>")]
        [DataRow(double.PositiveInfinity, "<R><PLUS-INFINITY/></R>")]
        [DataRow(double.NegativeInfinity, "<R><MINUS-INFINITY/></R>")]
        [DataRow(double.NaN, "<R><NOT-A-NUMBER/></R>")]
        public void Real_Values(double value, string expected)
        {
            string xml = Schema.Value.ToXml("R", value);

            Assert.AreEqual(expected, xml);
            Assert.IsTrue(value.Equals(Schema.Value.FromXml(xml, "R").Real));
        }

        [TestMethod]
        public void Real_MinusZero()
        {
            double minusZero = BitConverter.Int64BitsToDouble(long.MinValue);

            string xml = Schema.Value.ToXml("R", minusZero);

            Assert.AreEqual("<R>-0</R>", xml);
            Assert.IsTrue(BitConverter.DoubleToInt64Bits(Schema.Value.FromXml(xml, "R").Real) < 0);
        }

        [TestMethod]
        public void Strings_KeepTheirWhiteSpace_AndTheirSpecialCharacters()
        {
            var schema = Schema.Value;
            foreach (string text in new[] { "", " ", "  a  b  ", "line\nbreak", "tab\there", "cr\rhere", "a < b && c > d", "è € 😀", "]]>" })
            {
                string xml = schema.ToXml("Text", text);
                Assert.AreEqual(text, schema.FromXml(xml, "Text").Text, xml);
            }

            // A character XML can't hold.
            Assert.ThrowsException<ArgumentException>(() => schema.ToXml("Text", "a\u0001b"));
        }

        [TestMethod]
        public void FromXml_OtherAcceptedForms()
        {
            var schema = Schema.Value;
            string xml = @"<?xml version=""1.0""?>
                <!-- a comment -->
                <Order>
                    <customer>x</customer>
                    <id> 7 </id>
                    <gift>false</gift>
                    <status>received</status>
                    <items/>
                    <later><unknown>1</unknown></later>
                </Order>";

            var order = schema.FromXml(xml, "Order");

            Assert.AreEqual(7, order["id"]!.Int32);          // components in any order, white space around numbers
            Assert.IsFalse(order["gift"]!.Boolean);          // true and false as text
            Assert.AreEqual("received", order["status"]!.NamedValue); // an item as text
            Assert.AreEqual(0, order["items"]!.Items.Count);
        }

        [TestMethod]
        [DataRow("<Item><code>A</code></Item>", "quantity")]                                  // a component is missing
        [DataRow("<Item><code>A</code><quantity>2</quantity><price>1</price></Item>", "price")] // not a component
        [DataRow("<Item><code>A</code><quantity>two</quantity></Item>", "an integer expected")]
        [DataRow("<Item><code>A</code><code>B</code><quantity>2</quantity></Item>", "repeated")]
        [DataRow("<Item><code>a@b</code><quantity>2</quantity></Item>", "PrintableString")]     // a character the type can't hold
        [DataRow("<Item><code><x/></code><quantity>2</quantity></Item>", "text expected")]
        [DataRow("<Order><id>1</id></Order>", "<Item> expected")]                               // another type
        [DataRow("<Item><code>A</code><quantity>2</quantity>", "Invalid XML")]                 // not closed
        [DataRow("", "Invalid XML")]
        [DataRow("<!DOCTYPE Item [<!ENTITY e \"x\">]><Item><code>&e;</code><quantity>2</quantity></Item>", "Invalid XML")] // no DTD
        public void FromXml_InvalidItems_ThrowAsn1ParseException(string xml, string expected)
        {
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Schema.Value.FromXml(xml, "Item"));

            StringAssert.Contains(ex.Message, expected);
        }

        [TestMethod]
        public void FromXml_InvalidValuesOfOtherTypes_Throw()
        {
            var schema = Schema.Value;

            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<Payment><card>01</card><cash/></Payment>", "Payment"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<Payment><cheque/></Payment>", "Payment"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<Payment><card>0</card></Payment>", "Payment"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<Payment/>", "Payment"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<Status><lost/></Status>", "Status"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml("<R>maybe</R>", "R"));
            Assert.ThrowsException<ArgumentNullException>(() => schema.FromXml(null!, "R"));

            // Nesting is limited, as for binary data.
            var deep = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN L ::= SEQUENCE OF L END");
            string nested = string.Concat(Enumerable.Repeat("<L>", 500)) + string.Concat(Enumerable.Repeat("</L>", 500));
            Assert.ThrowsException<Asn1ParseException>(() => deep.FromXml(nested, "L"));
        }

        [TestMethod]
        public void FromXml_WithCheckConstraints()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { n INTEGER (1..10), s IA5String (SIZE (1..3)) } END");

            Assert.AreEqual(50, schema.FromXml("<T><n>50</n><s>abcd</s></T>", "T")["n"]!.Int32);
            var ex = Assert.ThrowsException<Asn1ParseException>(() =>
                schema.FromXml("<T><n>50</n><s>abc</s></T>", "T", DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "T.n: the INTEGER is not allowed");
        }

        [TestMethod]
        public void Certificate_ThroughXml_GivesTheSameBytes()
        {
            var rfc = Asn1Schema.Parse(Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn")
                .OrderBy(f => f)
                .Select(File.ReadAllText));
            byte[] der = TestCertificates.SelfSignedDer();

            string xml = rfc.ToXml(rfc.Decode(der, "PKIX1Explicit88.Certificate"), indented: true);
            StringAssert.Contains(xml, "<Certificate>\n  <tbsCertificate>");
            StringAssert.Contains(xml, "<utcTime>");

            CollectionAssert.AreEqual(der, rfc.Encode(rfc.FromXml(xml, "PKIX1Explicit88.Certificate")));
        }

        // ---------------------------------------------------------------
        // Generated classes.
        // ---------------------------------------------------------------

        [TestMethod]
        public void ToXml_OfDataWithACharacterXmlCantHold_ThrowsAsn1ParseException()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN S ::= UTF8String  T ::= SEQUENCE { s S, n INTEGER }  A ::= SEQUENCE { v ANY } END");

            // U+0001 is a character of a UTF8String, and of no XML document.
            var decoded = schema.Decode([0x0C, 0x01, 0x01], "S");
            Assert.AreEqual("\u0001", decoded.Text);
            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.ToXml(decoded));
            Assert.IsInstanceOfType<ArgumentException>(ex.InnerException);
            Assert.ThrowsException<Asn1ParseException>(() => schema.ToXml(decoded, indented: true));
            Assert.ThrowsException<Asn1ParseException>(() => schema.ToXml(schema.Decode([0x30, 0x06, 0x0C, 0x01, 0x00, 0x02, 0x01, 0x05], "T")));

            // Given by the caller, the same character is a wrong argument.
            Assert.ThrowsException<ArgumentException>(() => schema.ToXml("S", "\u0001"));
            Assert.ThrowsException<ArgumentException>(() =>
                schema.ToXml("T", new Dictionary<string, object?> { ["s"] = "a\uFFFEb", ["n"] = 5 }));

            // An element that was changed after it was decoded is written again as data: the error is the same.
            Assert.AreEqual("<S>a</S>", schema.ToXml(schema.Decode([0x0C, 0x01, 0x61], "S")));
        }

        [TestMethod]
        public void FromXml_DeepOrLargeText_IsRefusedWhileItIsRead()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE OF T  O ::= OCTET STRING  B ::= BIT STRING  L ::= SEQUENCE OF NULL END");

            // 64 levels of the type, and the level of an element that stands for a value, are read.
            string Nested(int levels) => string.Concat(Enumerable.Repeat("<T>", levels)) + string.Concat(Enumerable.Repeat("</T>", levels));
            Assert.AreEqual(1, schema.FromXml(Nested(64), "T").Items.Count);
            var deep = Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml(Nested(66), "T"));
            StringAssert.Contains(deep.Message, "Invalid XML: more than 64 levels of nesting (line 1, position ");
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml(Nested(65), "T"));

            var watch = System.Diagnostics.Stopwatch.StartNew();
            // 700 KB of elements one in the other: nothing is built for them.
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml(string.Concat(Enumerable.Repeat("<T>", 233000)), "T"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml(Nested(100000), "T"));
            Assert.IsTrue(watch.Elapsed.TotalSeconds < 30, $"{watch.Elapsed.TotalSeconds:F1} s");

            // 16 megabytes of hexadecimal digits; a megabyte of binary ones, and of digits with what is not one.
            string hex = "<O>" + new string('A', 16 * 1024 * 1024) + "</O>";
            string spaced = "<O>" + string.Concat(Enumerable.Repeat("0aF1 \n", 100000)) + "</O>";
            string binary = "<B>" + new string('1', 1024 * 1024) + "</B>";
            string wrong = "<O>" + new string('A', 1024 * 1024) + "G</O>";
            watch.Restart();
            var octets = schema.FromXml(hex, "O");
            Assert.IsTrue(watch.Elapsed.TotalSeconds < 30, $"{watch.Elapsed.TotalSeconds:F1} s");
            Assert.AreEqual(8 * 1024 * 1024, octets.Bytes.Length);
            Assert.AreEqual(0xAA, octets.Bytes[octets.Bytes.Length - 1]);
            var pairs = schema.FromXml(spaced, "O").Bytes;
            Assert.AreEqual(200000, pairs.Length);
            Assert.AreEqual(0x0A, pairs[0]);
            Assert.AreEqual(0xF1, pairs[pairs.Length - 1]);
            Assert.AreEqual(128 * 1024, schema.FromXml(binary, "B").Bits.Bytes.Length);
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml(wrong, "O"));
            Assert.IsTrue(watch.Elapsed.TotalSeconds < 60, $"{watch.Elapsed.TotalSeconds:F1} s");
        }

        [TestMethod]
        public void FromXml_MoreThanAMillionElements_Throws()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN L ::= SEQUENCE OF NULL END");

            // The element of the type and 999,999 inside: a million, read to the end. The text has no
            // end of its own, so nothing is made of it: the error is that one.
            string nulls = string.Concat(Enumerable.Repeat("<NULL/>", 999999));
            var ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml($"<L>{nulls}", "L"));
            StringAssert.Contains(ex.Message, "Invalid XML: ");
            Assert.IsFalse(ex.Message.Contains("more than"), ex.Message);

            // One more.
            ex = Assert.ThrowsException<Asn1ParseException>(() => schema.FromXml($"<L>{nulls}<NULL/></L>", "L"));
            StringAssert.Contains(ex.Message, "Invalid XML: more than 1000000 elements (line 1, position ");

            // Fewer are read as they were.
            Assert.AreEqual(1000, schema.FromXml($"<L>{nulls.Substring(0, 7000)}</L>", "L").Items.Count);
        }

        [TestMethod]
        public void GeneratedClasses_ToXmlAndFromXml()
        {
            // Basket ::= SEQUENCE { items SEQUENCE OF INTEGER, notes SEQUENCE OF UTF8String OPTIONAL }
            var basket = new Basket { Items = { 1, 2 }, Notes = ["fragile"] };

            string xml = basket.ToXml();
            Assert.AreEqual("<Basket><items><INTEGER>1</INTEGER><INTEGER>2</INTEGER></items><notes><UTF8String>fragile</UTF8String></notes></Basket>", xml);

            var back = Basket.FromXml(xml);
            CollectionAssert.AreEqual(basket.Encode(), back.Encode());

            // Pick ::= CHOICE { none NULL, some INTEGER }
            Assert.AreEqual("<Pick><some>7</some></Pick>", new Pick { Some = 7 }.ToXml());
            Assert.AreEqual(Pick.Alternatives.None2, Pick.FromXml("<Pick><none/></Pick>").Choice);

            // Small ::= SEQUENCE { n INTEGER (1..1000), level Level, wide INTEGER (0..maxWide) }
            Assert.AreEqual(Level.High, Small.FromXml("<Small><n>5</n><level><high/></level><wide>1</wide></Small>").Level);
            Assert.ThrowsException<Asn1ParseException>(() =>
                Small.FromXml("<Small><n>5000</n><level><low/></level><wide>1</wide></Small>", DecodeOptions.CheckConstraints));
        }
    }
}
