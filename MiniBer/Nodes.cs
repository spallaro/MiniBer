/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    public class Nodes : List<Node>
    {
        private readonly byte[]? Data;

        private readonly DecodeOptions DecodeOptions;

        private bool Parsed;

        private readonly int Offset;

        public Nodes()
        {
            Parsed = false;
            Data = null;
            DecodeOptions = DecodeOptions.None;
            Offset = 0;
        }

        internal Nodes(
            byte[]? data,
            int offset,
            DecodeOptions decodeOptions)
        {
            Parsed = false;
            Data = data;
            DecodeOptions = decodeOptions;
            Offset = offset;

            Parse();
        }

        internal Nodes(
            List<Node> nodes)
        {
            Parsed = true;
            Data = null;
            DecodeOptions = DecodeOptions.None;
            Offset = 0;
            base.AddRange(nodes);
        }

        public new int Count
        {
            get
            {
                Parse();
                return base.Count;
            }
        }

        public new Node this[int index]
        {
            get
            {
                Parse();
                return base[index];
            }
            set => base[index] = value;
        }

        public Nodes this[params byte[] identifierOctects]
        {
            get => Search(identifierOctects: identifierOctects);

        }

        public new Enumerator GetEnumerator()
        {
            Parse();
            return base.GetEnumerator();
        }

        /// <summary>
        /// Search all nodes based on TagNumber property.
        /// </summary>
        /// <param name="tagNumber">The TagNumber to search for.</param>
        /// <returns>Found nodes. An empty collection if no nodes are found.</returns>
        public Nodes Search(int tagNumber)
        {
            Parse();

            var nodes = from n in this
                        where n.TagNumber == tagNumber
                        select n;

            return new Nodes(nodes: [.. nodes]);
        }

        /// <summary>
        /// Search all nodes, based on IdentifierOctects property.
        /// </summary>
        /// <param name="identifierOctects">The IdentifierOctects to search for.</param>
        /// <returns>Found nodes. An empty collection if no nodes are found.</returns>
        public Nodes Search(byte[] identifierOctects)
        {
            Parse();

            var nodes = from n in this
                        where
                            n.IdentifierOctets != null &&
                            n.IdentifierOctets.SequenceEqual(
                                identifierOctects)
                        select n;

            return new Nodes(nodes: [.. nodes]);
        }

        /// <summary>
        /// Searches a node on a path of indexes.
        /// </summary>
        /// <param name="path">The indexes path.</param>
        /// <returns>The found node, or null if the path is empty or any index doesn't exist.</returns>
        public Node? SearchPath(params int[] path)
        {
            if (path == null || path.Length == 0)
            {
                return null;
            }

            Node? node = null;
            Nodes? current = this;
            foreach (int index in path)
            {
                if (current == null ||
                    index < 0 ||
                    index >= current.Count)
                {
                    return null;
                }
                node = current[index];
                current = node.Nodes;
            }
            return node;
        }

        internal void Parse()
        {
            if (Parsed) return;
            Parsed = true;

            if (Data == null)
            {
                System.Diagnostics.Trace.TraceWarning("Can't Parse() as Data is NULL.");
                return;
            }
            if (Data.Length == 0)
            {
                System.Diagnostics.Trace.TraceWarning("Can't Parse() as Data is EMPTY.");
                return;
            }

            TlvReader.ReadAll(
                data: Data,
                start: 0,
                end: Data.Length,
                baseOffset: Offset,
                decodeOptions: DecodeOptions,
                nodes: this);
        }
    }
}
