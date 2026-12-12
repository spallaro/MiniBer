/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// DecodeOptions.Lazy: the inner nodes of a node are read when they are asked for, and data that is
    /// not valid is refused then, with the exceptions of decoding without the option.
    /// </summary>
    [TestClass]
    public sealed class LazyTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static string Hex(byte[] data) => BitConverter.ToString(data).Replace('-', ' ');

        // A SEQUENCE with an INTEGER and a SEQUENCE, whose INTEGER says it is longer than the data.
        private const string BrokenInside = "30 08 02 01 05 30 03 02 05 01";
        // A SEQUENCE in a SEQUENCE in a SEQUENCE, with an INTEGER.
        private const string Deep = "30 07 30 05 30 03 02 01 05";

        private static Exception Thrown(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                return ex;
            }
            Assert.Fail("Nothing was thrown.");
            return null!;
        }

        [TestMethod]
        public void Nodes_AreTheSameAsWithoutTheOption()
        {
            var data = TestCertificates.SelfSigned().RawData;
            var whole = Decoder.Decode(data);
            var lazy = Decoder.Decode(data, DecodeOptions.Lazy);

            var expected = whole.Descendants().Select(n => $"{n.Offset} {n.Tag} {n.Length} {n.Nodes?.Count}").ToList();
            var actual = lazy.Descendants().Select(n => $"{n.Offset} {n.Tag} {n.Length} {n.Nodes?.Count}").ToList();
            CollectionAssert.AreEqual(expected, actual);
            Assert.IsTrue(expected.Count > 50);

            // A node gives the same inner nodes every time.
            Assert.AreSame(lazy[0].Nodes, lazy[0].Nodes);
            Assert.AreSame(lazy[0].Nodes![0].Nodes![0], lazy[0].Nodes![0].Nodes![0]);
            // The nodes are encoded and searched as the others.
            Assert.AreEqual(Hex(data), Hex(Encoder.Encode(Decoder.Decode(data, DecodeOptions.Lazy))));
            Assert.AreEqual(Hex(Encoder.Encode(whole, EncodingRules.Ber)), Hex(Encoder.Encode(Decoder.Decode(data, DecodeOptions.Lazy), EncodingRules.Ber)));
            Assert.AreEqual(whole.Search(Tag.Universal(UniversalTypes.ObjectIdentifier), recursive: true).Count,
                Decoder.Decode(data, DecodeOptions.Lazy).Search(Tag.Universal(UniversalTypes.ObjectIdentifier), recursive: true).Count);
            Assert.AreEqual(whole.SearchPath(0, 0, 1)!.ReadInteger(), Decoder.Decode(data, DecodeOptions.Lazy).SearchPath(0, 0, 1)!.ReadInteger());
        }

        [TestMethod]
        public void DataThatIsNotValid_IsRefusedWhenItIsRead_WithTheSameException()
        {
            var data = Hex(BrokenInside);
            var expected = Thrown(() => Decoder.Decode(data));
            Assert.IsInstanceOfType<UnexpectedEndOfStreamException>(expected);

            // The decoder reads the first level, which is valid; so is the second.
            var nodes = Decoder.Decode(data, DecodeOptions.Lazy);
            Assert.AreEqual(1, nodes.Count);
            var inner = nodes[0].Nodes!;
            Assert.AreEqual(2, inner.Count);
            Assert.AreEqual(5, inner[0].ReadInt32());
            Assert.AreEqual(3, inner[1].Length);
            Assert.AreEqual("02 05 01", Hex(inner[1].Contents!));

            // The third is not: asking for it throws what the decoder throws, every time.
            for (int i = 0; i < 2; i++)
            {
                var actual = Thrown(() => _ = inner[1].Nodes);
                Assert.AreEqual(expected.GetType(), actual.GetType());
                Assert.AreEqual(expected.Message, actual.Message);
            }
            // So does what reads the nodes: a search, the encoder with rules that write the nodes again.
            Assert.IsInstanceOfType<UnexpectedEndOfStreamException>(Thrown(() => nodes.Search(4, recursive: true)));
            Assert.IsInstanceOfType<UnexpectedEndOfStreamException>(Thrown(() => Encoder.Encode(nodes, EncodingRules.Der)));

            // The messages have the offsets of the data, wherever the node is.
            var wrong = Hex("30 0A 04 01 00 30 05 02 01 05 02 FF");
            var parse = Thrown(() => Decoder.Decode(wrong));
            Assert.IsInstanceOfType<Asn1ParseException>(parse);
            StringAssert.Contains(parse.Message, "(offset 10)");
            var later = Thrown(() => _ = Decoder.Decode(wrong, DecodeOptions.Lazy)[0].Nodes![1].Nodes);
            Assert.AreEqual(parse.Message, later.Message);
            Assert.AreEqual(parse.GetType(), later.GetType());
            // With a part of an array, and without a copy of it.
            var padded = new byte[] { 0xFF }.Concat(wrong).Concat(new byte[] { 0xFF }).ToArray();
            var part = Thrown(() => _ = Decoder.Decode(padded, 1, wrong.Length, DecodeOptions.Lazy | DecodeOptions.NoCopy)[0].Nodes![1].Nodes);
            Assert.AreEqual(parse.Message, part.Message);
        }

        [TestMethod]
        public void TheFirstLevel_IsReadByTheDecoder()
        {
            // The second value is cut short: that is in the first level.
            var data = Hex("30 03 02 01 05 30 05 02");
            Assert.IsInstanceOfType<UnexpectedEndOfStreamException>(Thrown(() => Decoder.Decode(data, DecodeOptions.Lazy)));
            // Nothing to read: no nodes.
            Assert.AreEqual(0, Decoder.Decode(Array.Empty<byte>(), DecodeOptions.Lazy).Count);
            // Primitive nodes, and constructed nodes without contents, have no inner nodes.
            var nodes = Decoder.Decode(Hex("02 01 05 30 00"), DecodeOptions.Lazy);
            Assert.IsNull(nodes[0].Nodes);
            Assert.IsNull(nodes[1].Nodes);
            // The options that are in conflict are refused as always.
            Assert.IsInstanceOfType<ArgumentException>(Thrown(() => Decoder.Decode(data, DecodeOptions.Lazy | DecodeOptions.RequireDer | DecodeOptions.RequireCer)));
            // Headers alone have nothing to read later.
            Assert.IsNull(Decoder.Decode(Hex("30 03 02 01"), DecodeOptions.Lazy | DecodeOptions.NoData)[0].Nodes);
        }

        [TestMethod]
        public void IndefiniteLength_IsReadToFindWhereItEnds()
        {
            // The inner nodes of an indefinite-length node are read with it; those of the nodes inside are not.
            var nodes = Decoder.Decode(Hex("30 80 30 03 02 05 01 00 00"), DecodeOptions.Lazy);
            Assert.AreEqual(5, nodes[0].Length);
            Assert.AreEqual(1, nodes[0].Nodes!.Count);
            Assert.IsInstanceOfType<UnexpectedEndOfStreamException>(Thrown(() => _ = nodes[0].Nodes![0].Nodes));

            // Without its end, it is refused by the decoder.
            Assert.IsInstanceOfType<UnexpectedEndOfStreamException>(Thrown(() => Decoder.Decode(Hex("30 80 02 01 05"), DecodeOptions.Lazy)));
            // Inside a node that is read later, it is read with that node.
            var inside = Decoder.Decode(Hex("30 09 30 80 30 03 02 01 05 00 00"), DecodeOptions.Lazy);
            Assert.AreEqual(5, inside[0].Nodes![0].Nodes![0].Nodes![0].ReadInt32());
        }

        [TestMethod]
        public void Limits_CountWhatIsRead()
        {
            var data = Hex(Deep);
            // Depth: the node that is too deep is refused when its level is read.
            var expected = Thrown(() => Decoder.Decode(data, DecodeOptions.None, maxDepth: 2));
            var nodes = Decoder.Decode(data, DecodeOptions.Lazy, maxDepth: 2);
            var actual = Thrown(() => _ = nodes[0].Nodes);
            Assert.IsInstanceOfType<Asn1ParseException>(actual);
            Assert.AreEqual(expected.Message, actual.Message);
            Assert.AreEqual(5, Decoder.Decode(data, DecodeOptions.Lazy, maxDepth: 4)[0].Nodes![0].Nodes![0].Nodes![0].ReadInt32());

            // Number of nodes: those that are read. A list of four values, three nodes allowed.
            var list = Hex("30 0C 02 01 01 02 01 02 02 01 03 02 01 04");
            var whole = Thrown(() => Decoder.Decode(list, DecodeOptions.None, 64, 3));
            var lazy = Decoder.Decode(list, DecodeOptions.Lazy, 64, 3);
            for (int i = 0; i < 2; i++)
            {
                var later = Thrown(() => _ = lazy[0].Nodes);
                Assert.AreEqual(whole.Message, later.Message);
            }
            Assert.AreEqual(4, Decoder.Decode(list, DecodeOptions.Lazy, 64, 5)[0].Nodes!.Count);
            // Nodes that are not read are not counted: two lists of three, five nodes allowed.
            var two = Decoder.Decode(Hex("30 09 02 01 01 02 01 02 02 01 03 30 09 02 01 01 02 01 02 02 01 03"), DecodeOptions.Lazy, 64, 5);
            Assert.AreEqual(3, two[0].Nodes!.Count);
            StringAssert.Contains(Thrown(() => _ = two[1].Nodes).Message, "Maximum number of nodes (5) exceeded");
        }

        [TestMethod]
        public void StrictRules_AreCheckedOnWhatIsRead()
        {
            // BOOLEAN TRUE as 0x01, in a SEQUENCE in a SEQUENCE: not DER, found when that level is read.
            var data = Hex("30 05 30 03 01 01 01");
            var expected = Thrown(() => Decoder.Decode(data, DecodeOptions.RequireDer));
            var nodes = Decoder.Decode(data, DecodeOptions.RequireDer | DecodeOptions.Lazy);
            Assert.AreEqual(1, nodes[0].Nodes!.Count);
            var actual = Thrown(() => _ = nodes[0].Nodes![0].Nodes);
            Assert.AreEqual(expected.GetType(), actual.GetType());
            Assert.AreEqual(expected.Message, actual.Message);

            // What is wrong in the header of a node is found with the node: a length in the long form.
            var longForm = Hex("30 81 03 02 01 05");
            Assert.AreEqual(Thrown(() => Decoder.Decode(longForm, DecodeOptions.RequireDer)).Message,
                Thrown(() => Decoder.Decode(longForm, DecodeOptions.RequireDer | DecodeOptions.Lazy)).Message);

            // The order of a SET needs its inner nodes: they are read with it.
            var set = Hex("31 06 02 01 05 01 01 FF");
            Assert.AreEqual(Thrown(() => Decoder.Decode(set, DecodeOptions.RequireDer)).Message,
                Thrown(() => Decoder.Decode(set, DecodeOptions.RequireDer | DecodeOptions.Lazy)).Message);
            Assert.AreEqual(2, Decoder.Decode(Hex("31 06 01 01 FF 02 01 05"), DecodeOptions.RequireDer | DecodeOptions.Lazy)[0].Nodes!.Count);
        }

        [TestMethod]
        public void ManyThreads_GetTheSameNodes()
        {
            var items = Enumerable.Range(0, 2000).SelectMany(i => new byte[] { 0x30, 0x03, 0x02, 0x01, (byte)(i & 0x7F) }).ToArray();
            var data = new byte[] { 0x30, 0x82, (byte)(items.Length >> 8), (byte)items.Length }.Concat(items).ToArray();
            for (int round = 0; round < 20; round++)
            {
                var root = Decoder.Decode(data, DecodeOptions.Lazy, 64, 4001)[0];
                var seen = new Nodes?[8];
                Parallel.For(0, seen.Length, i =>
                {
                    seen[i] = root.Nodes;
                    foreach (var item in root.Nodes!)
                    {
                        Assert.AreEqual(1, item.Nodes!.Count);
                    }
                });
                Assert.IsTrue(seen.All(s => ReferenceEquals(s, seen[0])));
                // Every node was counted once: the limit is the number of the nodes.
                Assert.AreEqual(2000, root.Nodes!.Count);
            }
        }

        [TestMethod]
        public void WithASchema_TheOptionHasNoEffect()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN A ::= SEQUENCE { n INTEGER, b SEQUENCE { x INTEGER } } END");
            var element = schema.Decode(Hex("30 08 02 01 05 30 03 02 01 07"), "M.A", DecodeOptions.Lazy);
            Assert.AreEqual(7, (int)element["b"]!["x"]!.Integer);

            var data = Hex(BrokenInside);
            var expected = Thrown(() => schema.Decode(data, "M.A"));
            var actual = Thrown(() => schema.Decode(data, "M.A", DecodeOptions.Lazy));
            Assert.AreEqual(expected.GetType(), actual.GetType());
            Assert.AreEqual(expected.Message, actual.Message);
        }
    }
}
