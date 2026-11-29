using MiniBer.Schema;
using MiniBer.UnitTests.Generated.MiniBerChecks;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// DecodeOptions.NoCopy, parts of an array, blocks of memory: where the decoder reads the data from,
    /// and what the nodes refer to.
    /// </summary>
    [TestClass]
    public sealed class NoCopyTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        [TestMethod]
        public void WithoutNoCopy_NodesDoNotDependOnTheArray()
        {
            var data = Hex("30 06 02 01 05 04 01 AA");
            var nodes = Decoder.Decode(data);
            data[4] = 0x63;

            Assert.AreEqual(5, nodes[0].Nodes![0].ReadInt32());
        }

        [TestMethod]
        public void NoCopy_NodesReadTheArrayGiven()
        {
            var data = Hex("30 06 02 01 05 04 01 AA");
            var nodes = Decoder.Decode(data, DecodeOptions.NoCopy);
            Assert.AreEqual(5, nodes[0].Nodes![0].ReadInt32());

            // The array is the caller's: a change shows in what was not read yet.
            data[7] = 0xBB;
            Assert.AreEqual("BB", Hex(nodes[0].Nodes![1].ReadOctetString()));
            Assert.AreEqual("30 06 02 01 05 04 01 BB", Hex(Encoder.Encode(nodes, EncodingRules.Ber)));
        }

#if NET6_0_OR_GREATER
        [TestMethod]
        public void NoCopy_AllocatesLessThanTheData()
        {
            var data = new byte[4000000];
            data[0] = 0x04;
            data[1] = 0x83;
            data[2] = 0x3D;
            data[3] = 0x08;
            data[4] = 0xFB; // OCTET STRING of 3999995 octets

            long Allocated(DecodeOptions options)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                var nodes = Decoder.Decode(data, options);
                long after = GC.GetAllocatedBytesForCurrentThread();
                Assert.AreEqual(3999995, nodes[0].Length);
                return after - before;
            }

            Allocated(DecodeOptions.None); // warm up
            Assert.IsTrue(Allocated(DecodeOptions.None) >= data.Length, "a copy of the data");
            Assert.IsTrue(Allocated(DecodeOptions.NoCopy) < 10000, "no copy of the data");
        }
#endif

        [TestMethod]
        public void PartOfAnArray()
        {
            // Two bytes before and one after the value.
            var data = Hex("FF FF 30 06 02 01 05 04 01 AA FF");

            foreach (var options in new[] { DecodeOptions.None, DecodeOptions.NoCopy, DecodeOptions.RequireDer, DecodeOptions.RequireDer | DecodeOptions.NoCopy })
            {
                var nodes = Decoder.Decode(data, 2, 8, options);

                Assert.AreEqual(1, nodes.Count);
                Assert.AreEqual(0, nodes[0].Offset, "offsets are counted from the start of the part");
                Assert.AreEqual(5, nodes[0].Nodes![1].Offset);
                Assert.AreEqual(5, nodes[0].Nodes![0].ReadInt32());
                Assert.AreEqual("AA", Hex(nodes[0].Nodes![1].Contents!));
                Assert.AreEqual("30", Hex(nodes[0].IdentifierOctets!.ToArray()));
                Assert.AreEqual("30 06 02 01 05 04 01 AA", Hex(Encoder.Encode(nodes, EncodingRules.Ber)));
            }

            // The end of the part is the end of the data: a length that goes beyond it is an error.
            Assert.ThrowsException<UnexpectedEndOfStreamException>(() => Decoder.Decode(data, 2, 7, DecodeOptions.None));
            Assert.AreEqual(0, Decoder.Decode(data, 2, 0, DecodeOptions.None).Count);

            Assert.ThrowsException<ArgumentOutOfRangeException>(() => Decoder.Decode(data, 2, 100, DecodeOptions.None));
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => Decoder.Decode(data, -1, 2, DecodeOptions.None));
            Assert.ThrowsException<ArgumentNullException>(() => Decoder.Decode(null!, 0, 0, DecodeOptions.None));
        }

        [TestMethod]
        public void PartOfAnArray_StrictSetOrder_AndLimits()
        {
            // A SET in the wrong order, inside a larger array: the strict check reads the right bytes.
            var data = Hex("00 00 00 31 06 02 01 05 01 01 FF 00");

            Decoder.Decode(data, 3, 8, DecodeOptions.NoCopy);
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(data, 3, 8, DecodeOptions.RequireDer | DecodeOptions.NoCopy));
            StringAssert.Contains(ex.Message, "(offset 0)");

            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(data, 3, 8, DecodeOptions.NoCopy, Decoder.DefaultMaxDepth, 2));
        }

        [TestMethod]
        public void TryParseSubNodes_ReadsTheContentsWhereTheyAre()
        {
            var data = Hex("04 05 30 03 02 01 07");

            foreach (var options in new[] { DecodeOptions.None, DecodeOptions.NoCopy })
            {
                var node = Decoder.Decode(data, options)[0];
                Assert.IsTrue(node.TryParseSubNodes(out var parsed));

                var inner = parsed![0].Nodes![0];
                Assert.AreEqual(7, inner.ReadInt32());
                Assert.AreEqual(4, inner.Offset); // on the original data
                Assert.AreEqual("02", Hex(inner.IdentifierOctets!.ToArray()));
            }

            // Contents set by hand are parsed as before.
            var built = Node.OctetString(Hex("30 03 02 01 07"));
            Assert.IsTrue(built.TryParseSubNodes(out var fromBuilt));
            Assert.AreEqual(7, fromBuilt![0].Nodes![0].ReadInt32());
        }

        [TestMethod]
        public void SchemaAndGeneratedClasses_TakeTheOptionAndTheRange()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { n INTEGER, s UTF8String } END");
            var value = schema.Encode("T", new Dictionary<string, object?> { ["n"] = 42, ["s"] = "abc" });

            Assert.AreEqual("abc", schema.Decode(value, "T", DecodeOptions.NoCopy | DecodeOptions.RequireDer)["s"]!.Text);

            byte[] padded = [0xFF, .. value, 0xFF, 0xFF];
            Assert.AreEqual(42, schema.Decode(padded, 1, value.Length, "T")["n"]!.Int32);
            Assert.AreEqual(42, schema.Decode(padded, 1, value.Length, schema.GetType("T"), DecodeOptions.NoCopy, 8, 100)["n"]!.Int32);
            Assert.ThrowsException<UnexpectedEndOfStreamException>(() => schema.Decode(padded, 0, value.Length, "T"));

            // Basket ::= SEQUENCE { items SEQUENCE OF INTEGER, ... }
            var basket = new Basket { Items = { 1, 2, 3 } }.Encode();
            Assert.AreEqual(3, Basket.Decode(basket, DecodeOptions.NoCopy).Items.Count);
        }

#if NET6_0_OR_GREATER
        [TestMethod]
        public void BlockOfMemory()
        {
            var data = Hex("FF FF 30 06 02 01 05 04 01 AA FF");
            ReadOnlyMemory<byte> memory = data.AsMemory(2, 8);

            var copied = Decoder.Decode(memory, DecodeOptions.None);
            var shared = Decoder.Decode(memory, DecodeOptions.NoCopy, Decoder.DefaultMaxDepth, Decoder.NoNodeLimit);
            data[9] = 0xBB;

            Assert.AreEqual("AA", Hex(copied[0].Nodes![1].ReadOctetString()));
            Assert.AreEqual("BB", Hex(shared[0].Nodes![1].ReadOctetString()));
            Assert.AreEqual(0, shared[0].Offset);

            Assert.AreEqual(0, Decoder.Decode(ReadOnlyMemory<byte>.Empty, DecodeOptions.None).Count);
        }

        private sealed class NativeLikeMemory(byte[] data) : System.Buffers.MemoryManager<byte>
        {
            public override Span<byte> GetSpan() => data;

            public override System.Buffers.MemoryHandle Pin(int elementIndex = 0) => default;

            public override void Unpin()
            {
            }

            protected override void Dispose(bool disposing)
            {
            }
        }

        [TestMethod]
        public void BlockOfMemory_ThatIsNotAnArray_IsCopied()
        {
            var data = Hex("30 03 02 01 05");
            using var manager = new NativeLikeMemory(data);

            var nodes = Decoder.Decode(manager.Memory, DecodeOptions.NoCopy);
            data[4] = 0x63;

            Assert.AreEqual(5, nodes[0].Nodes![0].ReadInt32());
        }
#endif
    }
}
