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
        public void DefaultsOfRealsAndOfValuesWithValuesInside_AreGiven()
        {
            var entry = Entry.Decode(OnlyId);

            Assert.AreEqual(0d, entry.Weight);                          // 0
            Assert.AreEqual(2.5, entry.Ratio);                          // 2.5
            Assert.IsTrue(entry.Inner!.Flag);                           // { flag TRUE }
            Assert.AreEqual("1 2 3", string.Join(" ", entry.List!));       // { 1, 2, 3 }
            Assert.IsTrue(entry.Pick!.Flag);                            // flag : TRUE
            Assert.IsNull(entry.Pick.Number);
            Assert.AreEqual(0, (int)entry.Start!.X);                    // origin, a value of the module
            Assert.AreEqual(7, (int)entry.Start.Y!);                    // and the DEFAULT inside it
        }

        [TestMethod]
        public void ADefaultOfNull_IsLeftUnset()
        {
            // The property of a NULL says that the component is there: absent, it is not.
            Assert.IsNull(Entry.Decode(OnlyId).Nothing);
        }

        [TestMethod]
        public void DecodedValue_EncodesToTheSameBytes()
        {
            Assert.AreEqual(Hex(OnlyId), Hex(Entry.Decode(OnlyId).Encode()));
        }

        [TestMethod]
        public void BitsWithoutAName_AreKept()
        {
            // Bits 0 and 5: bit 5 has no name in Rights.
            var more = Rights.Read | (Rights)(1UL << 5);
            var entry = new Entry { Id = 5, Rights = more, Note = "x" };

            byte[] data = entry.Encode();
            StringAssert.Contains(Hex(data).Replace(" ", ""), "020284");    // 2 unused bits, 1000 01
            Assert.AreEqual(more, Entry.Decode(data).Rights);
            Assert.AreEqual(Hex(data), Hex(Entry.Decode(data).Encode()));

            // Named bits alone are written as before, without the zero bits at the end.
            var named = new Entry { Id = 5, Rights = Rights.Write, Note = "x" };
            StringAssert.Contains(Hex(named.Encode()).Replace(" ", ""), "020640");
            byte[] last = new Entry { Id = 5, Rights = (Rights)(1UL << 63), Note = "x" }.Encode();
            Assert.AreEqual((Rights)(1UL << 63), Entry.Decode(last).Rights);

            // Bit 70 has no place in the enum: the value is refused, not read without it.
            byte[] bit63 = [0x09, 0, 0, 0, 0, 0, 0, 0, 0, 1];
            int at = Enumerable.Range(0, last.Length - bit63.Length + 1).First(i => last.Skip(i).Take(bit63.Length).SequenceEqual(bit63));
            byte[] bit70 = [0x0A, 1, 0, 0, 0, 0, 0, 0, 0, 0, 2];
            byte[] beyond = [.. last.Take(at), .. bit70, .. last.Skip(at + bit63.Length)];
            beyond[1]++;
            var refused = Assert.ThrowsException<Asn1ParseException>(() => Entry.Decode(beyond));
            StringAssert.Contains(refused.Message, "Bit 70 is set");
        }

        [TestMethod]
        public void ValuesEqualToTheDefault_AreNotEncoded()
        {
            var entry = new Entry
            {
                Id = 5, Rights = Rights.Read, Others = Rights.Read | Rights.Run, Note = "none",
                Weight = 0, Ratio = 2.5, Inner = new Inner { Flag = true }, List = [1, 2, 3], Start = new Point { X = 0, Y = 7 },
            };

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
