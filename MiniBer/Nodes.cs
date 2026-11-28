/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    public class Nodes : List<Node>
    {
        public Nodes() { }

        internal Nodes(
            IEnumerable<Node> nodes) : base(nodes) { }

        /// <summary>
        /// The node at the given index.
        /// </summary>
        /// <remarks>
        /// Must be redeclared here: otherwise nodes[0] would bind to this[params byte[]] (a search
        /// for identifier 0x00), because C# prefers members declared on the most derived type.
        /// </remarks>
        public new Node this[int index]
        {
            get => base[index];
            set => base[index] = value;
        }

        // Count and GetEnumerator only forward to List<Node>: they are kept so that code compiled
        // against version 1.0.x, which declared them here, still finds them.

        /// <summary>
        /// Number of nodes.
        /// </summary>
        public new int Count => base.Count;

        /// <summary>
        /// Returns an enumerator of the nodes.
        /// </summary>
        public new Enumerator GetEnumerator() => base.GetEnumerator();

        /// <summary>
        /// Same as Search(byte[] identifierOctects).
        /// </summary>
        public Nodes this[params byte[] identifierOctects]
        {
            get => Search(identifierOctects: identifierOctects);
        }

        /// <summary>
        /// Search all nodes based on TagNumber property, on this level only.
        /// </summary>
        /// <param name="tagNumber">The TagNumber to search for.</param>
        /// <returns>Found nodes. An empty collection if no nodes are found.</returns>
        /// <remarks>The class is ignored: use Search(Tag) to match class and number.</remarks>
        public Nodes Search(int tagNumber) =>
            Search(tagNumber: tagNumber, recursive: false);

        /// <summary>
        /// Search all nodes based on TagNumber property.
        /// </summary>
        /// <param name="tagNumber">The TagNumber to search for.</param>
        /// <param name="recursive">True to search inner nodes too.</param>
        /// <returns>Found nodes, in document order. An empty collection if no nodes are found.</returns>
        /// <remarks>The class is ignored: use Search(Tag, bool) to match class and number.</remarks>
        public Nodes Search(int tagNumber, bool recursive) =>
            new(Scope(recursive).Where(n => n.TagNumber == tagNumber));

        /// <summary>
        /// Search all nodes, based on IdentifierOctects property, on this level only.
        /// </summary>
        /// <param name="identifierOctects">The IdentifierOctects to search for.</param>
        /// <returns>Found nodes. An empty collection if no nodes are found.</returns>
        public Nodes Search(byte[] identifierOctects) =>
            Search(identifierOctects: identifierOctects, recursive: false);

        /// <summary>
        /// Search all nodes, based on IdentifierOctects property.
        /// </summary>
        /// <param name="identifierOctects">The IdentifierOctects to search for.</param>
        /// <param name="recursive">True to search inner nodes too.</param>
        /// <returns>Found nodes, in document order. An empty collection if no nodes are found.</returns>
        public Nodes Search(byte[] identifierOctects, bool recursive) =>
            new(Scope(recursive).Where(n =>
                n.IdentifierOctets != null &&
                n.IdentifierOctets.SequenceEqual(identifierOctects)));

        /// <summary>
        /// Search all nodes with the given tag (class and number).
        /// </summary>
        /// <param name="tag">The tag to search for.</param>
        /// <param name="recursive">True to search inner nodes too.</param>
        /// <returns>Found nodes, in document order. An empty collection if no nodes are found.</returns>
        public Nodes Search(Tag tag, bool recursive = false) =>
            new(Scope(recursive).Where(n => n.Tag == tag));

        /// <summary>
        /// Search all nodes with the given class and tag number.
        /// </summary>
        /// <param name="tagClass">The class to search for.</param>
        /// <param name="tagNumber">The tag number to search for.</param>
        /// <param name="recursive">True to search inner nodes too.</param>
        /// <returns>Found nodes, in document order. An empty collection if no nodes are found.</returns>
        public Nodes Search(Classes tagClass, int tagNumber, bool recursive = false) =>
            Search(new Tag(tagClass, tagNumber), recursive);

        /// <summary>
        /// Returns the first node with the given tag, or null.
        /// </summary>
        /// <param name="tag">The tag to search for.</param>
        /// <param name="recursive">True to search inner nodes too (depth-first, document order).</param>
        public Node? First(Tag tag, bool recursive = false) =>
            Scope(recursive).FirstOrDefault(n => n.Tag == tag);

        /// <summary>
        /// All the nodes of this collection and their inner nodes, depth-first in document order.
        /// </summary>
        public IEnumerable<Node> Descendants()
        {
            // Explicit stack: no recursion, whatever the depth.
            var stack = new Stack<IEnumerator<Node>>();
            stack.Push(GetEnumerator());
            try
            {
                while (stack.Count > 0)
                {
                    var current = stack.Peek();
                    if (!current.MoveNext())
                    {
                        stack.Pop().Dispose();
                        continue;
                    }
                    yield return current.Current;
                    if (current.Current.Nodes is { Count: > 0 } inner)
                    {
                        stack.Push(inner.GetEnumerator());
                    }
                }
            }
            finally
            {
                while (stack.Count > 0) stack.Pop().Dispose();
            }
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

        private IEnumerable<Node> Scope(bool recursive) =>
            recursive ? Descendants() : this;
    }
}
