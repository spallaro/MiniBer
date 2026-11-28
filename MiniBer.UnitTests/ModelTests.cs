namespace MiniBer.UnitTests
{
    /// <summary>
    /// Tests for Tag, searches, depth limit and lazy contents (version 1.1.0).
    /// </summary>
    [TestClass]
    public sealed class ModelTests
    {
        // SEQUENCE {
        //   INTEGER 1,
        //   [0] { INTEGER 2, [1] INTEGER 3 },
        //   [APPLICATION 1] INTEGER 4,
        //   [1] INTEGER 5
        // }
        private static readonly byte[] Sample = [
            0x30, 0x11,
                0x02, 0x01, 0x01,
                0xA0, 0x06,
                    0x02, 0x01, 0x02,
                    0x81, 0x01, 0x03,
                0x41, 0x01, 0x04,
                0x81, 0x01, 0x05];

        [TestMethod]
        public void Tag_EqualityAndToString()
        {
            Assert.AreEqual(Tag.Sequence, new Tag(Classes.Universal, 16));
            Assert.AreNotEqual(Tag.Context(1), Tag.Application(1));
            Assert.IsTrue(Tag.Context(3) == new Tag(Classes.ContextSpecific, 3));
            Assert.AreEqual("[UNIVERSAL 16]", Tag.Sequence.ToString());
            Assert.AreEqual("[3]", Tag.Context(3).ToString());
            Assert.AreEqual("[APPLICATION 1]", Tag.Application(1).ToString());
            Assert.AreEqual("[PRIVATE 2]", Tag.Private(2).ToString());
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new Tag(Classes.Private, -1));
        }

        [TestMethod]
        public void Node_TagAndIsConstructed()
        {
            var nodes = Decoder.Decode(Sample);

            Assert.AreEqual(Tag.Sequence, nodes[0].Tag);
            Assert.IsTrue(nodes[0].IsConstructed);
            Assert.AreEqual(Tag.Context(0), nodes[0].Nodes?[1].Tag);
            Assert.IsFalse(nodes[0].Nodes?[0].IsConstructed);
        }

        [TestMethod]
        public void Indexer_IntIsPositionNotIdentifier()
        {
            // nodes[0] must be the first node, not a search for identifier 0x00.
            var nodes = Decoder.Decode([0x00, 0x00, 0x01, 0x01, 0xFF]);

            Assert.AreEqual(0x00, nodes[0].TagNumber);
            Assert.AreEqual(0x01, nodes[1].TagNumber);
            Assert.AreEqual(1, nodes[(byte)0x01].Count); // byte indexer still searches
        }

        [TestMethod]
        public void Search_ByTag_MatchesClass()
        {
            var seq = Decoder.Decode(Sample)[0].Nodes!;

            var context1 = seq.Search(Tag.Context(1));
            Assert.AreEqual(1, context1.Count);
            CollectionAssert.AreEqual(new byte[] { 0x05 }, context1[0].Contents);

            // Search by number ignores the class: [1] and [APPLICATION 1].
            Assert.AreEqual(2, seq.Search(tagNumber: 1).Count);

            Assert.AreEqual(1, seq.Search(Classes.Application, 1).Count);
        }

        [TestMethod]
        public void Search_Recursive_DocumentOrder()
        {
            var nodes = Decoder.Decode(Sample);

            var integers = nodes.Search(Tag.Integer, recursive: true);
            Assert.AreEqual(2, integers.Count);
            CollectionAssert.AreEqual(new byte[] { 0x01 }, integers[0].Contents);
            CollectionAssert.AreEqual(new byte[] { 0x02 }, integers[1].Contents);

            var context1 = nodes.Search(Tag.Context(1), recursive: true);
            Assert.AreEqual(2, context1.Count);
            CollectionAssert.AreEqual(new byte[] { 0x03 }, context1[0].Contents);
            CollectionAssert.AreEqual(new byte[] { 0x05 }, context1[1].Contents);

            Assert.AreEqual(0, nodes.Search(Tag.Integer).Count);
            Assert.AreEqual(2, nodes.Search(new byte[] { 0x81 }, recursive: true).Count);
        }

        [TestMethod]
        public void First_ReturnsFirstOrNull()
        {
            var nodes = Decoder.Decode(Sample);

            Assert.AreEqual((byte)0x03, nodes.First(Tag.Context(1), recursive: true)?.Contents?[0]);
            Assert.IsNull(nodes.First(Tag.Context(1)));
            Assert.IsNull(nodes.First(Tag.Boolean, recursive: true));
        }

        [TestMethod]
        public void Descendants_AllNodes()
        {
            var nodes = Decoder.Decode(Sample);

            Assert.AreEqual(7, nodes.Descendants().Count());
        }

        [TestMethod]
        public void MaxDepth_Exceeded_Throws()
        {
            // 3 nested SEQUENCEs: depth 4 including the INTEGER.
            byte[] data = [0x30, 0x07, 0x30, 0x05, 0x30, 0x03, 0x02, 0x01, 0x01];

            Assert.AreEqual(1, Decoder.Decode(data, DecodeOptions.None, maxDepth: 4).Count);
            Assert.ThrowsException<Asn1ParseException>(() =>
                Decoder.Decode(data, DecodeOptions.None, maxDepth: 3));
        }

        [TestMethod]
        public void MaxDepth_DeepIndefiniteNesting_ThrowsInsteadOfStackOverflow()
        {
            // 100.000 nested indefinite-length SEQUENCEs: without a limit this overflows the stack.
            var data = new byte[400_000];
            for (int i = 0; i < 200_000; i += 2)
            {
                data[i] = 0x30;
                data[i + 1] = 0x80;
            }

            Assert.ThrowsException<Asn1ParseException>(() => Decoder.Decode(data));
        }

        [TestMethod]
        public void MaxDepth_Default_AllowsReasonableNesting()
        {
            var depth = Decoder.DefaultMaxDepth - 1;
            var data = new List<byte>();
            for (int i = 0; i < depth; i++) data.AddRange([0x30, 0x80]);
            data.AddRange([0x05, 0x00]);
            for (int i = 0; i < depth; i++) data.AddRange([0x00, 0x00]);

            var nodes = Decoder.Decode([.. data]);

            Assert.AreEqual(depth + 1, nodes.Descendants().Count());
        }

        [TestMethod]
        public void Contents_AreIndependentFromSourceBuffer()
        {
            byte[] data = [0x30, 0x03, 0x04, 0x01, 0xAA];
            var nodes = Decoder.Decode(data);

            var inner = nodes[0].Nodes![0];
            data[4] = 0xBB; // changing the caller's buffer after decoding has no effect
            Assert.AreEqual((byte)0xAA, inner.Contents?[0]);

            inner.Contents![0] = 0xCC; // and changing Contents doesn't touch the parent
            Assert.AreEqual((byte)0xCC, inner.Contents[0]);
            CollectionAssert.AreEqual(new byte[] { 0x04, 0x01, 0xAA }, nodes[0].Contents);
        }

        [TestMethod]
        public void Contents_Setter_Wins()
        {
            var node = Decoder.Decode([0x04, 0x01, 0xAA])[0];

            node.Contents = [0x01, 0x02];

            CollectionAssert.AreEqual(new byte[] { 0x01, 0x02 }, node.Contents);
        }

        [TestMethod]
        public void Offset_IsPublic()
        {
            var nodes = Decoder.Decode(Sample);

            Assert.AreEqual(16, nodes[0].Nodes?[3].Offset);
        }

#pragma warning disable CS0618 // Obsolete aliases must keep working.
        [TestMethod]
        public void ObsoleteAliases_StillWork()
        {
            var node = Decoder.Decode([0x30, 0x80, 0x00, 0x00, 0x04, 0x81, 0x01, 0xAA])[1];
            var indefinite = Decoder.Decode([0x30, 0x80, 0x00, 0x00])[0];

            Assert.IsTrue(indefinite.IndefinitiveLength);
            CollectionAssert.AreEqual(new byte[] { 0x81, 0x01 }, node.LengthOctects);
            node.LengthOctects = [0x01];
            CollectionAssert.AreEqual(new byte[] { 0x01 }, node.LengthOctets);
        }
#pragma warning restore CS0618
    }
}
