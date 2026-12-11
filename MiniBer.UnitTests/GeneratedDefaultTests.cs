using MiniBer.Schema;
using MiniBer.UnitTests.Generated.MiniBerDefaults;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Generated classes, for components with a DEFAULT that are absent in the data: the property has
    /// the DEFAULT when the library can give it as a value, and is left unset otherwise.
    /// </summary>
    [TestClass]
    public sealed class GeneratedDefaultTests
    {
        private static readonly byte[] OnlyId = [0x30, 0x03, 0x80, 0x01, 0x05];

        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        [TestMethod]
        public void AbsentComponents_HaveTheirDefault()
        {
            var entry = Entry.Decode(OnlyId);

            Assert.AreEqual(5, entry.Id);
            Assert.AreEqual(Rights.Read, entry.Rights);                 // '1'B
            Assert.AreEqual(Rights.Read | Rights.Run, entry.Others);    // { read, run }
            Assert.AreEqual(Rights.None, entry.None);                   // { }
            Assert.AreEqual(4, entry.Mask!.Length);                     // 'A'H
            Assert.AreEqual("A0", Hex(entry.Mask.Bytes));
            Assert.AreEqual("0A F0", Hex(entry.Key!));                  // '0AF'H
            Assert.AreEqual("none", entry.Note);
        }

        [TestMethod]
        public void DefaultsWithoutAValue_AreLeftUnset()
        {
            var entry = Entry.Decode(OnlyId);

            Assert.IsNull(entry.Weight);
            Assert.IsNull(entry.Inner);
        }

        [TestMethod]
        public void DecodedValue_EncodesToTheSameBytes()
        {
            Assert.AreEqual(Hex(OnlyId), Hex(Entry.Decode(OnlyId).Encode()));
        }

        [TestMethod]
        public void ValuesEqualToTheDefault_AreNotEncoded()
        {
            var entry = new Entry { Id = 5, Rights = Rights.Read, Others = Rights.Read | Rights.Run, Note = "none" };

            Assert.AreEqual(Hex(OnlyId), Hex(entry.Encode()));
        }

        [TestMethod]
        public void OtherValues_AreEncodedAndReadBack()
        {
            var entry = new Entry { Id = 5, Rights = Rights.Write, Others = Rights.Read, Note = "x", Weight = 1.5, Inner = new Inner { Flag = false } };

            var back = Entry.Decode(entry.Encode());

            Assert.AreEqual(Rights.Write, back.Rights);
            Assert.AreEqual(Rights.Read, back.Others);
            Assert.AreEqual("x", back.Note);
            Assert.AreEqual(1.5, back.Weight);
            Assert.IsFalse(back.Inner!.Flag);
        }

        [TestMethod]
        public void RequireDer_RefusesAnEncodedDefault()
        {
            // note [6] "none", written although it is the DEFAULT.
            byte[] data = [0x30, 0x09, 0x80, 0x01, 0x05, 0x86, 0x04, 0x6E, 0x6F, 0x6E, 0x65];

            Assert.AreEqual("none", Entry.Decode(data).Note);
            Assert.ThrowsException<Asn1ParseException>(() => Entry.Decode(data, DecodeOptions.RequireDer));
        }

        [TestMethod]
        public void Element_HasTheNamesOfTheBitsOfADefault()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN A ::= SEQUENCE { bits BIT STRING { a(0), b(1) } DEFAULT { b } } END");

            var element = schema.Decode([0x30, 0x00], "A")["bits"]!;

            Assert.IsTrue(element.IsDefault);
            Assert.AreEqual("b", string.Join(" ", element.NamedBits));
            Assert.AreEqual(2, element.Bits.Length);
        }
    }
}
