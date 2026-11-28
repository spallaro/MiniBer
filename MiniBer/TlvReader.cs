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
    internal static class TlvReader
    {
        /// <summary>
        /// Reads all the nodes in data[start..end).
        /// </summary>
        /// <param name="data">The source buffer.</param>
        /// <param name="start">First byte to read.</param>
        /// <param name="end">One past the last byte to read.</param>
        /// <param name="baseOffset">Absolute offset of data[0] on the original data.</param>
        /// <param name="decodeOptions">Options for the decode process.</param>
        /// <param name="nodes">The list that receives the read nodes.</param>
        internal static void ReadAll(
            byte[] data,
            int start,
            int end,
            int baseOffset,
            DecodeOptions decodeOptions,
            List<Node> nodes)
        {
            int pos = start;
            while (pos < end)
            {
                nodes.Add(ReadNode(
                    data: data,
                    pos: ref pos,
                    end: end,
                    baseOffset: baseOffset,
                    decodeOptions: decodeOptions));
            }
        }

        /// <summary>
        /// Reads one node starting at data[pos], advancing pos past it.
        /// </summary>
        private static Node ReadNode(
            byte[] data,
            ref int pos,
            int end,
            int baseOffset,
            DecodeOptions decodeOptions)
        {
            var node = new Node
            {
                Offset = baseOffset + pos
            };

            ReadIdentifier(data, ref pos, end, node);
            ReadLength(data, ref pos, end, node);

            int contentsStart = pos;

            if (decodeOptions.HasFlag(DecodeOptions.NoData))
            {
                // Source data contains only Tags and Lengths: nothing to skip.
                node.Contents = [];
                return node;
            }

            if (node.IndefinitiveLength)
            {
                // 8.1.3.2 a): indefinite form only for constructed encodings.
                if (node.ContentType == ContentTypes.Primitive)
                {
                    throw new Asn1ParseException(
                        $"Indefinite length is not allowed for a primitive encoding (offset {node.Offset}).");
                }

                // 8.1.5: contents are a sequence of TLVs, terminated by the end-of-contents octets (00 00).
                var children = new List<Node>();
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

                    children.Add(ReadNode(
                        data: data,
                        pos: ref pos,
                        end: end,
                        baseOffset: baseOffset,
                        decodeOptions: decodeOptions));
                }

                node.Length = pos - contentsStart;
                node.Contents = Slice(data, contentsStart, node.Length);
                if (children.Count > 0)
                {
                    node.Nodes = new Nodes(nodes: children);
                }

                // Skip end-of-contents octets.
                pos += 2;
                return node;
            }

            if (node.Length > end - pos)
            {
                throw new UnexpectedEndOfStreamException();
            }

            node.Contents = Slice(data, pos, node.Length);
            pos += node.Length;

            if (node.ContentType == ContentTypes.Constructed &&
                node.Length > 0)
            {
                node.Nodes = new Nodes(
                    data: node.Contents,
                    offset: baseOffset + contentsStart,
                    decodeOptions: decodeOptions);
            }

            return node;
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
            node.IdentifierOctets = [first];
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
                node.IdentifierOctets.Add(b);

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
            node.LengthOctects = [first];

            if (first < 0b10000000)
            {
                // 8.1.3.4: short form.
                node.Length = first;
                return;
            }

            if (first == 0b10000000)
            {
                // 8.1.3.6: indefinite form. Length is computed once the end-of-contents octets are found.
                node.IndefinitiveLength = true;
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
                node.LengthOctects.Add(b);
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

        private static byte[] Slice(
            byte[] data,
            int start,
            int length)
        {
            var ret = new byte[length];
            Array.Copy(data, start, ret, 0, length);
            return ret;
        }
    }
}
