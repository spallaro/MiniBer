using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Edge cases of the schema: OBJECT IDENTIFIER names, DEFAULT values of every representable type,
    /// argument checks, SET and SET OF ties.
    /// </summary>
    [TestClass]
    public sealed class SchemaEdgeTests
    {
        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static Dictionary<string, object?> Fields(params KeyValuePair<string, object?>[] fields) =>
            fields.ToDictionary(f => f.Key, f => f.Value);

        private static KeyValuePair<string, object?> F(string name, object? value) => new(name, value);

        // ---------------------------------------------------------------
        // X.660 names of the first two arcs.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("{ itu-t recommendation 1 }", "0.0.1")]
        [DataRow("{ ccitt question 2 }", "0.1.2")]
        [DataRow("{ itu-t administration 3 }", "0.2.3")]
        [DataRow("{ itu-t network-operator 4 }", "0.3.4")]
        [DataRow("{ itu-t identified-organization 5 }", "0.4.5")]
        [DataRow("{ iso standard 8571 }", "1.0.8571")]
        [DataRow("{ iso registration-authority 6 }", "1.1.6")]
        [DataRow("{ iso member-body 7 }", "1.2.7")]
        [DataRow("{ iso identified-organization 8 }", "1.3.8")]
        [DataRow("{ joint-iso-itu-t 9 }", "2.9")]
        public void ObjectIdentifier_WellKnownNames(string value, string oid)
        {
            var schema = Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN x OBJECT IDENTIFIER ::= {value} END");

            Assert.AreEqual(oid, schema.GetValue("x").Value.ObjectIdentifier);
        }

        [TestMethod]
        [DataRow("{ joint-iso-itu-t standard 1 }")] // second-level names are only defined under itu-t and iso
        [DataRow("{ iso recommendation 1 }")]
        [DataRow("{ itu-t standard 1 }")]
        public void ObjectIdentifier_NameUnderTheWrongArc_Throws(string value)
        {
            Assert.ThrowsException<Asn1SchemaException>(() =>
                Asn1Schema.Parse($"M DEFINITIONS ::= BEGIN x OBJECT IDENTIFIER ::= {value} END"));
        }

        // ---------------------------------------------------------------
        // DEFAULT values: left out when equal, kept otherwise.
        // ---------------------------------------------------------------

        private static readonly string[] BitsAC = ["a", "c"];
        private static readonly string[] BitsB = ["b"];

        private static readonly Lazy<Asn1Schema> Defaults = new(() => Asn1Schema.Parse(@"
            D DEFINITIONS IMPLICIT TAGS ::= BEGIN
                S ::= SEQUENCE {
                    oid   [0] OBJECT IDENTIFIER DEFAULT { 1 2 3 },
                    bytes [1] OCTET STRING DEFAULT 'ABCD'H,
                    bits  [2] BIT STRING { a(0), b(1), c(2) } DEFAULT '101'B,
                    flag  [3] BOOLEAN DEFAULT TRUE,
                    seq   [4] SEQUENCE { x INTEGER } DEFAULT { x 1 },
                    last  INTEGER
                }
            END"));

        [TestMethod]
        public void Default_EqualValues_AreLeftOut()
        {
            var encoded = Defaults.Value.Encode("S", Fields(
                F("oid", "1.2.3"),
                F("bytes", new byte[] { 0xAB, 0xCD }),
                F("bits", BitsAC),
                F("flag", true),
                F("last", 7)));

            Assert.AreEqual("30 03 02 01 07", Hex(encoded));

            var decoded = Defaults.Value.Decode(encoded, "S");
            Assert.AreEqual("1.2.3", decoded["oid"]!.ObjectIdentifier);
            CollectionAssert.AreEqual(new byte[] { 0xAB, 0xCD }, decoded["bytes"]!.Bytes);
            Assert.AreEqual("101", decoded["bits"]!.Bits.ToString());
            Assert.IsTrue(decoded["flag"]!.Boolean);
            Assert.IsTrue(decoded["seq"]!.IsDefault);
            Assert.IsNull(decoded["seq"]!.Value); // a SEQUENCE default can't be represented
        }

        [TestMethod]
        public void Default_DifferentValues_AreWritten()
        {
            var encoded = Defaults.Value.Encode("S", Fields(
                F("oid", "1.2.4"),
                F("bytes", new byte[] { 0xAB }),
                F("bits", BitsB),
                F("flag", false),
                F("seq", Fields(F("x", 1))),
                F("last", 7)));

            var decoded = Defaults.Value.Decode(encoded, "S", DecodeOptions.RequireDer);
            Assert.AreEqual("1.2.4", decoded["oid"]!.ObjectIdentifier);
            Assert.IsFalse(decoded["oid"]!.IsDefault);
            CollectionAssert.AreEqual(new byte[] { 0xAB }, decoded["bytes"]!.Bytes);
            CollectionAssert.AreEqual(BitsB, decoded["bits"]!.NamedBits.ToArray());
            Assert.IsFalse(decoded["flag"]!.Boolean);
            Assert.AreEqual(1, decoded["seq"]!["x"]!.Int32); // can't compare with the default: written
        }

        [TestMethod]
        public void Default_EqualValuesWritten_RejectedInStrictDer()
        {
            // oid [0] { 1 2 3 } written although equal to the DEFAULT.
            var data = Hex("30 07 80 02 2A 03 02 01 07");
            Assert.AreEqual("1.2.3", Defaults.Value.Decode(data, "S")["oid"]!.ObjectIdentifier);
            Assert.ThrowsException<Asn1ParseException>(() => Defaults.Value.Decode(data, "S", DecodeOptions.RequireDer));

            // bytes [1] 'ABCD'H written although equal to the DEFAULT.
            var bytes = Hex("30 07 81 02 AB CD 02 01 07");
            Assert.ThrowsException<Asn1ParseException>(() => Defaults.Value.Decode(bytes, "S", DecodeOptions.RequireDer));
        }

        // ---------------------------------------------------------------
        // BIT STRING with named bits: no trailing zero bits (X.690 11.2.2), whatever the value.
        // ---------------------------------------------------------------

        private static readonly Lazy<Asn1Schema> Flags = new(() => Asn1Schema.Parse(@"
            F DEFINITIONS ::= BEGIN
                F ::= BIT STRING { read(0), write(1), exec(2) }
                Sized ::= BIT STRING { a(0), b(1) } (SIZE (8))
            END"));

        [TestMethod]
        [DataRow(new byte[] { 0xA0 }, 0, "03 02 05 A0")] // 1010 0000: "101"
        [DataRow(new byte[] { 0xA0, 0x00 }, 3, "03 02 05 A0")]
        [DataRow(new byte[] { 0xA7 }, 3, "03 02 05 A0")]  // unused bits set: ignored
        [DataRow(new byte[] { 0x00 }, 0, "03 01 00")]     // no bit set: empty
        [DataRow(new byte[] { 0xE0 }, 5, "03 02 05 E0")]  // already without trailing zeros
        public void NamedBits_GivenAsBitString_LoseTrailingZeroBits(byte[] bytes, int unusedBits, string expected)
        {
            var encoded = Flags.Value.Encode("F", new BitString(bytes, unusedBits));

            Assert.AreEqual(expected, Hex(encoded));
            Flags.Value.Decode(encoded, "F", DecodeOptions.RequireDer); // valid DER
            Assert.AreEqual(expected, Hex(Flags.Value.Encode("F", new BitString(bytes, unusedBits), EncodingRules.Cer)));
        }

        [TestMethod]
        public void NamedBits_GivenAsBytesOrDecodedElement_LoseTrailingZeroBits()
        {
            Assert.AreEqual("03 02 05 A0", Hex(Flags.Value.Encode("F", new byte[] { 0xA0 })));

            // Decoded from BER with trailing zero bits, encoded again as DER.
            var element = Flags.Value.Decode(Hex("03 02 00 A0"), "F");
            Assert.AreEqual("03 02 05 A0", Hex(Flags.Value.Encode(element)));
        }

        [TestMethod]
        public void NamedBits_WithSizeConstraint_KeepTrailingZeroBits()
        {
            Assert.AreEqual("03 02 00 80", Hex(Flags.Value.Encode("Sized", new BitString([0x80], 0))));
        }

        // ---------------------------------------------------------------
        // Diagnostics.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Diagnostics_NameTheWholeClassField()
        {
            var schema = Asn1Schema.Parse(@"M DEFINITIONS ::= BEGIN
                ALGORITHM ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Params OPTIONAL }
                Alg ::= SEQUENCE { id ALGORITHM.&id, params ALGORITHM.&Params OPTIONAL, other OTHER.&id, more OTHER.&Params.&Type OPTIONAL }
            END");

            // Of a class that is there, the fields are read; of one that is not, they are reported whole.
            var messages = schema.Diagnostics.Select(d => d.Message).ToList();
            Assert.AreEqual(2, messages.Count, string.Join(" | ", messages));
            Assert.IsTrue(messages.Any(m => m.Contains("field OTHER.&id is not supported")), string.Join(" | ", messages));
            Assert.IsTrue(messages.Any(m => m.Contains("field OTHER.&Params.&Type is not supported")), string.Join(" | ", messages));
        }

        // ---------------------------------------------------------------
        // Arguments.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Parse_NullArguments_Throw()
        {
            Assert.ThrowsException<ArgumentNullException>(() => Asn1Schema.Parse((IEnumerable<string>)null!));
            Assert.ThrowsException<ArgumentNullException>(() => Asn1Schema.Parse(new string[] { null! }));
        }

        // ---------------------------------------------------------------
        // SET and SET OF with equal elements: stable order.
        // ---------------------------------------------------------------

        [TestMethod]
        public void SetAndSetOf_EqualElements_KeepTheirOrder()
        {
            // SET OF with duplicates: ties keep the given order.
            Assert.AreEqual("31 09 02 01 01 02 01 01 02 01 02",
                Hex(Encoder.Encode(Node.SetOf(Node.Integer(2), Node.Integer(1), Node.Integer(1)))));

            // SET with two components of the same tag (invalid ASN.1, but the encoder must not fail):
            // same tag, so ordered by encoding.
            Assert.AreEqual("31 06 02 01 01 02 01 05",
                Hex(Encoder.Encode(Node.Set(Node.Integer(5), Node.Integer(1)))));
        }
    }
}
