using System.Globalization;
using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// A REAL as text in JSON and XML: the same digits on every framework, and always digits that give
    /// the number back.
    /// </summary>
    [TestClass]
    public sealed class RealTextTests
    {
        private static readonly Asn1Schema Schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN R ::= REAL END");

        // The bits of the double, and its text: what .NET 8 gives with ToString("R").
        [DataTestMethod]
        [DataRow(0x3FB999999999999AL, "0.1")]
        [DataRow(0x3F1A36E2EB1C432DL, "0.0001")]
        [DataRow(0x3EE4F8B588E368F1L, "1E-05")]
        [DataRow(0x3EEF75104D551D69L, "1.5E-05")]
        [DataRow(0x3FF8000000000000L, "1.5")]
        [DataRow(0x4059000000000000L, "100")]
        [DataRow(0x4011666666666666L, "4.35")]
        [DataRow(0x42DC12218377DE40L, "123456789012345")]
        [DataRow(0x43118B54F22AEB00L, "1234567890123456")]
        [DataRow(0x430C6BF526340000L, "1000000000000000")]
        [DataRow(0x4341C37937E08000L, "10000000000000000")]
        [DataRow(0x4345EE2A2EB5A5C4L, "12345678901234568")]
        [DataRow(0x4340000000000000L, "9007199254740992")]
        [DataRow(0x4376345785D8A000L, "1E+17")]
        [DataRow(0x437B69B4BA630F35L, "1.2345678901234568E+17")]
        [DataRow(0x444B1AE4D6E2EF50L, "1E+21")]
        [DataRow(0x3FEB0E7009B61CE0L, "0.8455124082255701")]
        [DataRow(0x3FE9999999999999L, "0.7999999999999999")]
        [DataRow(0x3FD5555555555555L, "0.3333333333333333")]
        [DataRow(0x3FD3333333333334L, "0.30000000000000004")]
        [DataRow(0x0000000000000001L, "5E-324")]
        [DataRow(0x000FFFFFFFFFFFFFL, "2.225073858507201E-308")]
        [DataRow(0x0010000000000000L, "2.2250738585072014E-308")]
        [DataRow(0x7FEFFFFFFFFFFFFFL, "1.7976931348623157E+308")]
        [DataRow(0x4330000000000000L, "4503599627370496")]
        [DataRow(0x3FF0000000000001L, "1.0000000000000002")]
        [DataRow(0x3FEFFFFFFFFFFFFFL, "0.9999999999999999")]
        public void Text_IsTheSameOnEveryFramework(long bits, string text)
        {
            double value = BitConverter.Int64BitsToDouble(bits);

            Assert.AreEqual(text, Asn1RealText.Of(value));
            Assert.AreEqual("-" + text, Asn1RealText.Of(-value));
            Assert.AreEqual(text, Schema.ToJson("R", value));
            Assert.AreEqual($"<R>{text}</R>", Schema.ToXml("R", value));
            Assert.AreEqual(bits, BitConverter.DoubleToInt64Bits(Schema.FromJson(text, "R").Real));
            Assert.AreEqual(bits, BitConverter.DoubleToInt64Bits(Schema.FromXml($"<R>{text}</R>", "R").Real));
        }

        [TestMethod]
        public void Zero_IsWrittenWithoutDigitsAfterIt()
        {
            Assert.AreEqual("0", Asn1RealText.Of(0.0));
        }

        /// <summary>Every double there is, by its bits: the same chance for every exponent.</summary>
        private static IEnumerable<double> RandomDoubles(int count)
        {
            var random = new Random(20261212);
            var bytes = new byte[8];
            while (count > 0)
            {
                random.NextBytes(bytes);
                double value = BitConverter.ToDouble(bytes, 0);
                if (!double.IsNaN(value) && !double.IsInfinity(value))
                {
                    count--;
                    yield return value;
                }
            }
        }

        [TestMethod]
        public void Text_GivesTheNumberBack()
        {
            foreach (double value in RandomDoubles(20000))
            {
                string text = Asn1RealText.Of(value);

                Assert.AreEqual(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(Asn1RealText.Read(text, value / 2)), text);
                Assert.AreEqual(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(Schema.FromJson(text, "R").Real), text);
            }
        }

        // The bits of the double a text is read as: the nearest one, the even one of two as near.
        [DataTestMethod]
        [DataRow("0", 0L)]
        [DataRow("-0.000", long.MinValue)]
        [DataRow("+1", 0x3FF0000000000000L)]
        [DataRow(" 1.50 ", 0x3FF8000000000000L)]
        [DataRow(".5", 0x3FE0000000000000L)]
        [DataRow("5.", 0x4014000000000000L)]
        [DataRow("1e2", 0x4059000000000000L)]
        [DataRow("1E+2", 0x4059000000000000L)]
        [DataRow("100E-2", 0x3FF0000000000000L)]
        [DataRow("9007199254740993", 0x4340000000000000L)]       // halfway: to the even mantissa, down
        [DataRow("9007199254740995", 0x4340000000000002L)]       // halfway: to the even mantissa, up
        [DataRow("9007199254740993.0000000000000000001", 0x4340000000000001L)]
        [DataRow("1.7976931348623157E+308", 0x7FEFFFFFFFFFFFFFL)]
        [DataRow("179769313486231580793728971405303415079934132710037826936173778980444968292764750946649017977587207096330286416692887910946555547851940402630657488671505820681908902000708383676273854845817711531764475730270069855571366959622842914819860834936475292719074168444365510704342711559699508093042880177904174497791", 0x7FEFFFFFFFFFFFFFL)]
        [DataRow("4.9E-324", 1L)]
        [DataRow("2.5E-324", 1L)]
        [DataRow("2.4E-324", 0L)]
        [DataRow("2.2250738585072011E-308", 0x000FFFFFFFFFFFFFL)]
        [DataRow("2.2250738585072012E-308", 0x0010000000000000L)]
        [DataRow("1E-400", 0L)]
        [DataRow("0.0000000000000000000000000000000000000000000000000000000000000001E+64", 0x3FF0000000000000L)]
        public void Read_GivesTheNearestDouble(string text, long bits)
        {
            double parsed = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

            Assert.AreEqual(bits, BitConverter.DoubleToInt64Bits(Asn1RealText.Read(text, parsed)));
            Assert.AreEqual(bits, BitConverter.DoubleToInt64Bits(Schema.FromXml($"<R>{text}</R>", "R").Real));
        }

        [TestMethod]
        public void Read_LeavesToTheFrameworkWhatIsNotANumberToReadHere()
        {
            Assert.AreEqual(7.0, Asn1RealText.Read(new string('1', 401), 7.0));
            Assert.AreEqual(7.0, Asn1RealText.Read("1E+1000000", 7.0));
            Assert.AreEqual(7.0, Asn1RealText.Read("1E-900", 7.0));
            Assert.AreEqual(7.0, Asn1RealText.Read("1E+401", 7.0));
            Assert.AreEqual(7.0, Asn1RealText.Read("1,5", 7.0));
            Assert.AreEqual(7.0, Asn1RealText.Read("1Ex", 7.0));
            Assert.IsTrue(double.IsNaN(Asn1RealText.Read("1", double.NaN)));
            Assert.IsTrue(double.IsPositiveInfinity(Asn1RealText.Read("1", double.PositiveInfinity)));
            Assert.IsTrue(double.IsPositiveInfinity(Asn1RealText.Read("1E+309", 7.0)));
        }

#if NETCOREAPP3_0_OR_GREATER
        [TestMethod]
        public void Text_IsWhatTheFrameworkWrites()
        {
            // From .NET Core 3.0, "R" gives the shortest digits: the text is that one.
            foreach (double value in RandomDoubles(20000).Concat(RandomDoubles(2000).Select(v => Math.Round(v % 1e18, 3))))
            {
                if (value == 0) continue;
                Assert.AreEqual(value.ToString("R", CultureInfo.InvariantCulture), Asn1RealText.Of(value));

                // And a text with more digits than are needed is read as the framework reads it.
                string longer = (value * 1.0000001).ToString("E24", CultureInfo.InvariantCulture);
                double parsed = double.Parse(longer, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (!double.IsInfinity(parsed))
                {
                    Assert.AreEqual(BitConverter.DoubleToInt64Bits(parsed), BitConverter.DoubleToInt64Bits(Asn1RealText.Read(longer, 0.5)), longer);
                }
            }
        }
#endif
    }
}
