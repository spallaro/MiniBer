/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Collections;

namespace MiniBer
{
    /// <summary>
    /// A read-only list of nodes: what the decoder returns, and the inner nodes of a constructed node.
    /// </summary>
    /// <remarks>
    /// Nodes don't change once made: to change a tree, build a new one with the factory methods of Node,
    /// or with Node.WithNodes and Node.WithContents.
    /// </remarks>
    public sealed class Nodes : IReadOnlyList<Node>
    {
        private readonly List<Node> items;

        internal Nodes()
        {
            items = [];
        }

        internal Nodes(IEnumerable<Node> nodes)
        {
            items = [.. nodes];
        }

        /// <summary>
        /// An empty list.
        /// </summary>
        public static Nodes Empty { get; } = new();

        internal void Add(Node node) => items.Add(node);

        /// <summary>
        /// The node at the given position.
        /// </summary>
        public Node this[int index] => items[index];

        /// <summary>
        /// Number of nodes (inner nodes not counted).
        /// </summary>
        public int Count => items.Count;

        public List<Node>.Enumerator GetEnumerator() => items.GetEnumerator();

        IEnumerator<Node> IEnumerable<Node>.GetEnumerator() => items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => items.GetEnumerator();

        /// <summary>
        /// Search all nodes, based on IdentifierOctets property. Same as Search(identifierOctects).
        /// </summary>
        public Nodes this[params byte[] identifierOctects]
        {
            get => Search(identifierOctects: identifierOctects);
        }

        /// <summary>
        /// Search all nodes based on TagNumber property, whatever their class.
        /// </summary>
        public Nodes Search(int tagNumber) =>
            Search(tagNumber: tagNumber, recursive: false);

        /// <summary>
        /// Search all nodes based on TagNumber property, also on inner nodes if recursive.
        /// </summary>
        public Nodes Search(int tagNumber, bool recursive) =>
            new(Scope(recursive).Where(n => n.TagNumber == tagNumber));

        /// <summary>
        /// Search all nodes, based on IdentifierOctets property.
        /// </summary>
        public Nodes Search(byte[] identifierOctects) =>
            Search(identifierOctects: identifierOctects, recursive: false);

        /// <summary>
        /// Search all nodes, based on IdentifierOctets property, also on inner nodes if recursive.
        /// </summary>
        public Nodes Search(byte[] identifierOctects, bool recursive) =>
            new(Scope(recursive).Where(n =>
                n.IdentifierOctets != null &&
                n.IdentifierOctets.SequenceEqual(identifierOctects)));

        /// <summary>
        /// Search all nodes with the given tag (class and number), also on inner nodes if recursive.
        /// </summary>
        public Nodes Search(Tag tag, bool recursive = false) =>
            new(Scope(recursive).Where(n => n.Tag == tag));

        /// <summary>
        /// Search all nodes with the given class and tag number, also on inner nodes if recursive.
        /// </summary>
        public Nodes Search(Classes tagClass, int tagNumber, bool recursive = false) =>
            Search(new Tag(tagClass, tagNumber), recursive);

        /// <summary>
        /// The first node with the given tag, or null.
        /// </summary>
        public Node? First(Tag tag, bool recursive = false) =>
            Scope(recursive).FirstOrDefault(n => n.Tag == tag);

        /// <summary>
        /// All the nodes and their inner nodes, depth-first in document order.
        /// </summary>
        public IEnumerable<Node> Descendants()
        {
            // Explicit stack: no recursion, whatever the depth.
            var stack = new Stack<IEnumerator<Node>>();
            stack.Push(items.GetEnumerator());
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
                        stack.Push(inner.items.GetEnumerator());
                    }
                }
            }
            finally
            {
                while (stack.Count > 0) stack.Pop().Dispose();
            }
        }

        /// <summary>
        /// Searches a node on a path of indexes: SearchPath(4, 0, 0) is this[4].Nodes[0].Nodes[0].
        /// </summary>
        /// <returns>The node, or null if the path is empty or an index doesn't exist.</returns>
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
            recursive ? Descendants() : items;
    }
}
