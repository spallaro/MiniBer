/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// Reads TLV nodes from a byte buffer (X.690 8.1).
    /// </summary>
    /// <remarks>
    /// The buffer is copied once: nested nodes are read on that copy, and the contents of a
    /// node are copied out of it only when Node.Contents is requested.
    /// </remarks>
    internal static class TlvReader
    {
        /// <summary>
        /// Reads all the nodes in data.
        /// </summary>
        /// <param name="data">The source buffer. Null or empty gives an empty collection.</param>
        /// <param name="baseOffset">Offset of data[0] on the original data.</param>
        /// <param name="decodeOptions">Options for the decode process.</param>
        /// <param name="maxDepth">Maximum nesting level of constructed nodes.</param>
        internal static Nodes Read(
            byte[]? data,
            int baseOffset,
            DecodeOptions decodeOptions,
            int maxDepth,
            int maxNodes = int.MaxValue) =>
            Read(data, 0, data?.Length ?? 0, baseOffset, decodeOptions, maxDepth, maxNodes);

        /// <summary>
        /// Reads all the nodes in data[start..start + count).
        /// </summary>
        /// <param name="baseOffset">Offset of data[start] on the original data.</param>
        internal static Nodes Read(
            byte[]? data,
            int start,
            int count,
            int baseOffset,
            DecodeOptions decodeOptions,
            int maxDepth,
            int maxNodes = int.MaxValue)
        {
            if (maxDepth < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDepth), "Maximum depth must be at least 1.");
            }
            if (maxNodes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxNodes), "Maximum number of nodes must be at least 1.");
            }
            StrictRules.FromOptions(decodeOptions); // conflicting options throw, also on empty data

            var nodes = new Nodes();
            if (data == null)
            {
                return nodes;
            }
            if (start < 0 || count < 0 || start > data.Length - count)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "The offset and the count are not a part of the data.");
            }

            if (count == 0)
            {
                return nodes;
            }

            if (!decodeOptions.HasFlag(DecodeOptions.NoCopy))
            {
                // One copy of the data, so nodes don't depend on the caller's array; nested nodes
                // then share it, and Node.Contents copies only its own range on request.
                var copy = new byte[count];
                Array.Copy(data, start, copy, 0, count);
                data = copy;
                start = 0;
            }

            // Positions are indexes of the array; offsets are counted from the start of the range.
            var reader = new Context(data, baseOffset - start, decodeOptions, maxDepth, maxNodes);
            int pos = start;
            ReadAll(reader, ref pos, start + count, depth: 1, nodes);
            return nodes;
        }

        private sealed class Context(
            byte[] data,
            int baseOffset,
            DecodeOptions decodeOptions,
            int maxDepth,
            int maxNodes)
        {
            public readonly int MaxNodes = maxNodes;
            public int NodeCount;
            public readonly byte[] Data = data;
            public readonly int BaseOffset = baseOffset;
            public readonly bool NoData = decodeOptions.HasFlag(DecodeOptions.NoData);
            public readonly bool Lazy = decodeOptions.HasFlag(DecodeOptions.Lazy);

            // With DecodeOptions.Lazy: what a node at each depth keeps to have its inner nodes read later.
            private readonly List<Level> levels = [];

            public Level LevelAt(int depth)
            {
                while (levels.Count < depth)
                {
                    levels.Add(new Level(this, levels.Count + 1));
                }
                return levels[depth - 1];
            }
            public readonly EncodingRules? Strict = StrictRules.FromOptions(decodeOptions);
            public readonly int MaxDepth = maxDepth;
        }

        /// <summary>
        /// Reads all the nodes in data[pos..end).
        /// </summary>
        private sealed class Level(Context reader, int depth)
        {
            public readonly Context Reader = reader;
            public readonly int Depth = depth;
        }

        private static void ReadAll(
            Context ctx,
            ref int pos,
            int end,
            int depth,
            Nodes nodes)
        {
            while (pos < end)
            {
                nodes.Add(ReadNode(ctx, ref pos, end, depth));
            }
        }

        /// <summary>
        /// Reads one node starting at data[pos], advancing pos past it.
        /// </summary>
        private static Node ReadNode(
            Context ctx,
            ref int pos,
            int end,
            int depth)
        {
            var data = ctx.Data;
            if (ctx.NodeCount >= ctx.MaxNodes)
            {
                throw new Asn1ParseException(
                    $"Maximum number of nodes ({ctx.MaxNodes}) exceeded (offset {ctx.BaseOffset + pos}).");
            }
            ctx.NodeCount++;
            var node = new Node
            {
                Offset = ctx.BaseOffset + pos
            };

            int headerStart = pos;
            ReadIdentifier(data, ref pos, end, node);
            int identifierCount = pos - headerStart;
            ReadLength(data, ref pos, end, node);
            node.SetHeader(data, headerStart, identifierCount, pos - headerStart - identifierCount);

            if (ctx.Strict is EncodingRules strictHeader)
            {
                StrictRules.CheckHeader(node, strictHeader);
            }

            int contentsStart = pos;

            if (ctx.NoData)
            {
                // Source data contains only Tags and Lengths: nothing to skip.
                node.Contents = [];
                node.NoData = true;
                return node;
            }

            if (node.IsConstructed &&
                depth >= ctx.MaxDepth &&
                (node.IndefiniteLength || node.Length > 0))
            {
                throw new Asn1ParseException(
                    $"Maximum nesting depth ({ctx.MaxDepth}) exceeded (offset {node.Offset}).");
            }

            if (node.IndefiniteLength)
            {
                // 8.1.3.2 a): indefinite form only for constructed encodings.
                if (!node.IsConstructed)
                {
                    throw new Asn1ParseException(
                        $"Indefinite length is not allowed for a primitive encoding (offset {node.Offset}).");
                }

                // 8.1.5: contents are a sequence of TLVs, terminated by the end-of-contents octets (00 00).
                var children = new Nodes();
                while (true)
                {
                    if (pos >= end)
                    {
                        throw new UnexpectedEndOfStreamException();
                    }

                    if (data[pos] == 0x00 &&
                        pos + 1 < end &&
                        data[pos + 1] == 0x00)
                    {
                        break;
                    }

                    children.Add(ReadNode(ctx, ref pos, end, depth + 1));
                }

                node.Length = pos - contentsStart;
                node.SetContents(data, contentsStart, node.Length);
                if (children.Count > 0)
                {
                    node.Nodes = children;
                }

                // Skip end-of-contents octets.
                pos += 2;
                CheckContents(ctx, node);
                return node;
            }

            if (node.Length > end - pos)
            {
                throw new UnexpectedEndOfStreamException();
            }

            node.SetContents(data, pos, node.Length);
            int contentsEnd = pos + node.Length;

            if (node.IsConstructed &&
                node.Length > 0)
            {
                if (ctx.Lazy)
                {
                    // Read when Node.Nodes is asked for: by the caller, or by a check of the strict rules
                    // that needs them (the order of a SET, the segments of a string).
                    node.SetInnerToRead(ctx.LevelAt(depth));
                }
                else
                {
                    var children = new Nodes();
                    ReadAll(ctx, ref pos, contentsEnd, depth + 1, children);
                    node.Nodes = children;
                }
            }

            pos = contentsEnd;
            CheckContents(ctx, node);
            return node;
        }

        /// <summary>
        /// Reads the inner nodes of a node decoded with DecodeOptions.Lazy, the first time they are asked for.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <param name="reader">What Node.SetInnerToRead was given.</param>
        /// <param name="start">Where the contents of the node start in the data.</param>
        /// <param name="length">The length of the contents.</param>
        internal static Nodes ReadInner(Node node, object reader, int start, int length)
        {
            var level = (Level)reader;
            var ctx = level.Reader;
            int depth = level.Depth;
            // One thread at a time: the count of the nodes is shared, and a node gives the same inner
            // nodes to everyone.
            lock (ctx)
            {
                if (node.TryGetInnerRead(out var read) && read != null)
                {
                    return read;
                }
                int count = ctx.NodeCount;
                try
                {
                    var children = new Nodes();
                    int pos = start;
                    ReadAll(ctx, ref pos, start + length, depth + 1, children);
                    node.Nodes = children;
                    return children;
                }
                catch
                {
                    // Nothing is kept of contents that are not valid: asking again throws again.
                    ctx.NodeCount = count;
                    throw;
                }
            }
        }

        private static void CheckContents(Context ctx, Node node)
        {
            if (ctx.Strict is EncodingRules rules)
            {
                StrictRules.CheckContents(node, rules, ctx.Data, ctx.BaseOffset);
            }
        }

        /// <summary>
        /// 8.1.2: identifier octets.
        /// </summary>
        private static void ReadIdentifier(
            byte[] data,
            ref int pos,
            int end,
            Node node)
        {
            // The first byte contains:
            // - Bit 1 to 5: tag number (0x1F = the tag number spans multiple bytes).
            // - Bit 6: encoding (primitive or constructed).
            // - Bit 7 to 8: class.
            byte first = ReadByte(data, ref pos, end);
            node.ContentType = first.IsBitSet(6) ? ContentTypes.Constructed : ContentTypes.Primitive;
            node.Class = (Classes)(first >> 6);
            node.TagNumber = first & 0b00011111;

            if (node.TagNumber != 0b00011111)
            {
                return;
            }

            // 8.1.2.4.2: subsequent octets, base 128, bit 8 set on all but the last one.
            int tagNumber = 0;
            while (true)
            {
                byte b = ReadByte(data, ref pos, end);

                if (tagNumber > (int.MaxValue >> 7))
                {
                    throw new Asn1ParseException(
                        $"Tag number too large (offset {node.Offset}).");
                }
                tagNumber = (tagNumber << 7) | (b & 0b01111111);

                if ((b & 0b10000000) == 0)
                {
                    break;
                }
            }
            node.TagNumber = tagNumber;
        }

        /// <summary>
        /// 8.1.3: length octets.
        /// </summary>
        private static void ReadLength(
            byte[] data,
            ref int pos,
            int end,
            Node node)
        {
            byte first = ReadByte(data, ref pos, end);

            if (first < 0b10000000)
            {
                // 8.1.3.4: short form.
                node.Length = first;
                return;
            }

            if (first == 0b10000000)
            {
                // 8.1.3.6: indefinite form. Length is computed once the end-of-contents octets are found.
                node.IndefiniteLength = true;
                node.Length = 0;
                return;
            }

            if (first == 0xFF)
            {
                // 8.1.3.5 c): reserved value.
                throw new Asn1ParseException(
                    $"Invalid length octet 0xFF (offset {node.Offset}).");
            }

            // 8.1.3.5: long form.
            int numBytes = first & 0b01111111;
            long length = 0;
            for (int i = 0; i < numBytes; i++)
            {
                byte b = ReadByte(data, ref pos, end);
                length = (length << 8) | b;

                // Leading zero octets are allowed in BER, so check the value, not the octet count.
                // Checking at every octet also keeps 'length' from overflowing.
                if (length > int.MaxValue)
                {
                    throw new Asn1ParseException(
                        $"Length too large (offset {node.Offset}).");
                }
            }
            node.Length = (int)length;
        }

        private static byte ReadByte(
            byte[] data,
            ref int pos,
            int end)
        {
            if (pos >= end)
            {
                throw new UnexpectedEndOfStreamException();
            }
            return data[pos++];
        }
    }
}
