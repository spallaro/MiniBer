/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;
using MiniBer.Schema;

namespace MiniBer.Explorer
{
    /// <summary>
    /// The data and the ASN.1 modules that are open, and what the library reads in them.
    /// </summary>
    public sealed class ExplorerDocument
    {
        // Longer values are shortened in a row; the details show more of them.
        private const int RowLength = 60;
        private const int DetailLength = 2000;

        private readonly List<KeyValuePair<string, string>> modules = [];

        // The offsets of the values whose contents were asked to be read as nodes.
        private readonly HashSet<int> contentsRead = [];

        /// <summary>The encoded bytes.</summary>
        public byte[] Data { get; private set; } = [];

        /// <summary>How the bytes were written where they were read: binary, hexadecimal, Base64, PEM.</summary>
        public string Format { get; private set; } = "";

        /// <summary>The modules read; null if there are none, or if they can't be read.</summary>
        public Asn1Schema? Schema { get; private set; }

        /// <summary>Why the modules can't be read.</summary>
        public string? SchemaError { get; private set; }

        /// <summary>Names of the modules, as they were opened.</summary>
        public IReadOnlyList<string> ModuleNames => modules.Select(m => m.Key).ToList();

        /// <summary>Module.Type for every type that has a name, in the order of the modules.</summary>
        public IReadOnlyList<string> TypeNames =>
            Schema?.Modules.SelectMany(m => m.Types.Keys.OrderBy(n => n, StringComparer.Ordinal).Select(n => $"{m.Name}.{n}")).ToList() ?? [];

        public void SetData(byte[] data, string format)
        {
            ArgumentNullException.ThrowIfNull(data);
            Data = data;
            Format = format;
            contentsRead.Clear();
        }

        public void AddModule(string name, string text)
        {
            modules.RemoveAll(m => m.Key == name);
            modules.Add(new KeyValuePair<string, string>(name, text));
            ReadModules();
        }

        public void ClearModules()
        {
            modules.Clear();
            ReadModules();
        }

        private void ReadModules()
        {
            Schema = null;
            SchemaError = null;
            if (modules.Count == 0)
            {
                return;
            }
            try
            {
                Schema = Asn1Schema.Parse(modules.Select(m => m.Value));
            }
            catch (Asn1SchemaException ex)
            {
                SchemaError = ex.Message;
            }
        }

        /// <summary>
        /// The C# classes that MiniBer.Generator writes for the modules, when their files are among
        /// the AdditionalFiles of a project: those of the module of a type, or of all the modules.
        /// </summary>
        /// <param name="typeName">Module.Type, or null for all the modules.</param>
        /// <returns>The sources; null if there are no modules, or if they can't be read.</returns>
        public string? CSharp(string? typeName)
        {
            if (Schema == null)
            {
                return null;
            }
            const string rootNamespace = "MiniBer.Generated";
            var text = new System.Text.StringBuilder();
            try
            {
                var emitter = new MiniBer.Generator.Emitter(Schema, rootNamespace);
                var files = emitter.Emit(modules.Select(m => m.Value).ToList());
                string? module = typeName?.Split('.')[0];
                string? only = module == null ? null : MiniBer.Generator.Names.Pascal(module) + ".g.cs";
                foreach (string warning in emitter.Warnings)
                {
                    text.Append("// Warning: ").AppendLine(OneLine(warning));
                }
                // The first file holds the texts of the modules, for the classes to read: not shown.
                foreach (var (name, source) in files.Skip(1))
                {
                    if (only != null && name != only) continue;
                    if (text.Length > 0) text.AppendLine();
                    text.Append("// ").Append(name).AppendLine(": written by MiniBer.Generator at compile time.");
                    text.AppendLine().Append(source);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException or KeyNotFoundException)
            {
                text.Append("// The classes can't be written: ").AppendLine(OneLine(ex.Message));
            }
            return text.ToString();
        }

        /// <summary>
        /// A C# program that reads the data as a type with the classes of <see cref="CSharp"/>.
        /// </summary>
        /// <param name="typeName">Module.Type.</param>
        /// <param name="dataFile">The name of the file of the data; null if the data is not from a file.</param>
        /// <param name="rules">The encoding rules chosen for the data.</param>
        /// <param name="libraryVersion">The version of MiniBer the program refers to.</param>
        /// <returns>The program; null without modules, or if there are no classes to read that type with.</returns>
        public string? Example(string typeName, string? dataFile, EncodingRules rules, string libraryVersion)
        {
            ArgumentNullException.ThrowIfNull(typeName);
            string? generated = CSharp(typeName);
            return generated == null ? null : ExampleCode.Write(generated, typeName, dataFile, Data, Format, ModuleNames, rules, libraryVersion);
        }

        /// <summary>
        /// The values the data can hold, inner ones included: each is a row of the tree, and takes
        /// many times the memory of its octets (two million empty values are 4 MB of data).
        /// </summary>
        public const int MaxNodes = 200000;

        /// <summary>
        /// Decodes the data: as nodes, and with the type if one is given.
        /// </summary>
        /// <param name="typeName">Module.Type, or null to see the nodes alone.</param>
        /// <param name="rules">The encoding rules the data is checked against.</param>
        public DecodeResult Decode(string? typeName, EncodingRules rules)
        {
            var result = new DecodeResult();
            if (SchemaError != null)
            {
                result.Checks.Add(new Check(false, "Modules: " + SchemaError));
            }
            else if (Schema != null)
            {
                foreach (var diagnostic in Schema.Diagnostics.Take(20))
                {
                    result.Checks.Add(new Check(false, "Modules: " + diagnostic));
                }
            }
            if (Data.Length == 0)
            {
                return result;
            }

            Nodes nodes;
            try
            {
                nodes = Decoder.Decode(Data, DecodeOptions.None, Decoder.DefaultMaxDepth, MaxNodes);
            }
            catch (Exception ex) when (ex is Asn1ParseException or UnexpectedEndOfStreamException)
            {
                // The limit is the error only if the data has no other within its first values.
                result.Checks.Add(new Check(false, ex.Message.StartsWith("Maximum number of nodes", StringComparison.Ordinal)
                    ? $"The data holds more than {MaxNodes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} values: too many to show."
                    : "Not BER data: " + ex.Message));
                return result;
            }
            CheckRules(rules, result);

            Asn1Element? element = null;
            if (typeName != null && Schema != null)
            {
                element = DecodeWithType(typeName, result);
            }
            if (element != null)
            {
                result.Roots.Add(ItemOf(element));
                try
                {
                    string json = Schema!.ToJson(element, indented: true);
                    result.Xml = Schema.ToXml(element, indented: true);
                    result.Json = json;
                }
                catch (Asn1ParseException ex)
                {
                    // A value that is read as its type but can't be written: a REAL that is not a number.
                    result.Xml = null;
                    result.Checks.Add(new Check(false, "JSON and XML can't be written: " + ex.Message));
                }
            }
            else
            {
                result.Roots.AddRange(nodes.Select(n => ItemOf(n)));
            }
            ReadAskedContents(result.Roots);
            return result;
        }

        // ---------------------------------------------------------------
        // Contents read as nodes, when asked.
        // ---------------------------------------------------------------

        /// <summary>
        /// Reads the contents of a primitive value as nodes, and shows them inside its row: some
        /// values carry a whole encoding, as the OCTET STRING of an X.509 extension does. Nothing
        /// is read this way unless asked. What was asked is kept until other data is set: the
        /// rows that <see cref="Decode"/> gives afterwards have these nodes too.
        /// </summary>
        /// <param name="item">A row whose <see cref="TreeItem.CanReadContents"/> is true.</param>
        /// <returns>False if the contents are not nodes: the row is left as it is.</returns>
        public bool ReadContents(TreeItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (!item.CanReadContents || !AddContents(item)) return false;
            contentsRead.Add(item.Offset);
            return true;
        }

        /// <summary>
        /// Takes back <see cref="ReadContents"/>: the rows that <see cref="Decode"/> gives
        /// afterwards show the value with its bytes alone.
        /// </summary>
        public void CloseContents(TreeItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            contentsRead.Remove(item.Offset);
        }

        // The nodes of the values that were asked for, also inside other nodes read this way.
        private void ReadAskedContents(List<TreeItem> items)
        {
            foreach (var item in items)
            {
                if (item.CanReadContents && contentsRead.Contains(item.Offset)) AddContents(item);
                ReadAskedContents(item.Children);
            }
        }

        private bool AddContents(TreeItem item)
        {
            int start = item.Offset + item.HeaderLength;
            // A BIT STRING holds an encoding after the octet of the unused bits, which is zero.
            // Without a type, a BIT STRING under another tag is not known to be one: it is tried
            // both ways.
            var nodes = item.IsBitString ? null : ContentsNodes(start, item.Length);
            int skipped = 0;
            if (nodes == null && item.Length > 1 && Data[start] == 0)
            {
                nodes = ContentsNodes(start + 1, item.Length - 1);
                skipped = 1;
            }
            if (nodes == null) return false;

            foreach (var node in nodes) item.Children.Add(ItemOf(node, start + skipped));
            item.ContentsRead = true;
            item.TypeText = item.TypeText.Length > 0 ? item.TypeText + ", contents as nodes" : "contents as nodes";
            item.Details.Add(new("Contents", skipped == 0
                ? "Read as nodes, as asked"
                : "Read as nodes, as asked, after the octet of the unused bits"));
            return true;
        }

        // The nodes that some bytes of the data are, all of them; null if they are not nodes.
        private Nodes? ContentsNodes(int start, int length)
        {
            try
            {
                var nodes = Decoder.Decode(Data.AsSpan(start, length).ToArray(), DecodeOptions.None, Decoder.DefaultMaxDepth, MaxNodes);
                return nodes.Count > 0 ? nodes : null;
            }
            catch (Exception ex) when (ex is Asn1ParseException or UnexpectedEndOfStreamException)
            {
                return null;
            }
        }

        /// <summary>
        /// The type of the modules that the data is a value of; null if there is none, or no data,
        /// or no modules. Data can be a value of more than one type: a loose type, like a sequence
        /// of an identifier and anything, takes what was written as another. So a type that no
        /// other type of the modules uses comes before one that is a part of other types: a file
        /// holds a whole value more often than a part of one. Among equals, the order of
        /// <see cref="TypeNames"/>.
        /// </summary>
        public string? MatchingType()
        {
            if (Schema == null || Data.Length == 0)
            {
                return null;
            }
            string? part = null;
            HashSet<string>? used = null;
            foreach (string name in TypeNames)
            {
                try
                {
                    Schema.Decode(Data, name, DecodeOptions.None, Decoder.DefaultMaxDepth, MaxNodes);
                }
                catch (Exception ex) when (ex is Asn1ParseException or UnexpectedEndOfStreamException or KeyNotFoundException)
                {
                    continue;    // not a value of this type: the next one
                }
                used ??= UsedTypes();
                if (!used.Contains(name.Substring(name.IndexOf('.') + 1)))
                {
                    return name;
                }
                part ??= name;
            }
            return part;
        }

        // The names of the types that the modules use somewhere besides where they are defined:
        // the words that are written more than once, comments apart.
        private HashSet<string> UsedTypes()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (string line in modules.SelectMany(m => m.Value.Split('\n')))
            {
                int comment = line.IndexOf("--", StringComparison.Ordinal);
                string text = comment < 0 ? line : line.Substring(0, comment);
                int start = -1;
                for (int i = 0; i <= text.Length; i++)
                {
                    bool inWord = i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '-');
                    if (inWord && start < 0)
                    {
                        start = i;
                    }
                    else if (!inWord && start >= 0)
                    {
                        string word = text.Substring(start, i - start);
                        if (!seen.Add(word)) used.Add(word);
                        start = -1;
                    }
                }
            }
            return used;
        }

        private void CheckRules(EncodingRules rules, DecodeResult result)
        {
            if (rules == EncodingRules.Ber)
            {
                result.Checks.Add(new Check(true, "Valid BER"));
                return;
            }
            string name = rules == EncodingRules.Der ? "DER" : "CER";
            try
            {
                Decoder.Decode(Data, rules == EncodingRules.Der ? DecodeOptions.RequireDer : DecodeOptions.RequireCer, Decoder.DefaultMaxDepth, MaxNodes);
                result.Checks.Add(new Check(true, $"Valid {name}"));
            }
            catch (Asn1ParseException ex)
            {
                result.Checks.Add(new Check(false, ex.Message));
            }
        }

        private Asn1Element? DecodeWithType(string typeName, DecodeResult result)
        {
            try
            {
                var element = Schema!.Decode(Data, typeName, DecodeOptions.CheckConstraints, Decoder.DefaultMaxDepth, MaxNodes);
                result.Checks.Add(new Check(true, $"A value of {typeName}, all constraints met"));
                return element;
            }
            catch (Exception first) when (first is Asn1ParseException or UnexpectedEndOfStreamException)
            {
                try
                {
                    // Without the constraints: a value of the type that breaks one of them is still shown.
                    var element = Schema!.Decode(Data, typeName, DecodeOptions.None, Decoder.DefaultMaxDepth, MaxNodes);
                    result.Checks.Add(new Check(false, "Constraint not met: " + first.Message));
                    return element;
                }
                catch (Exception second) when (second is Asn1ParseException or UnexpectedEndOfStreamException)
                {
                    result.Checks.Add(new Check(false, $"Not a value of {typeName}: {second.Message}"));
                    return null;
                }
            }
            catch (KeyNotFoundException)
            {
                result.Checks.Add(new Check(false, $"{typeName} is not a type of the modules."));
                return null;
            }
        }

        // ---------------------------------------------------------------
        // Rows from the values decoded with a type.
        // ---------------------------------------------------------------

        private static TreeItem ItemOf(Asn1Element element)
        {
            var node = element.Node;
            string value = ValueOf(element, DetailLength);
            string type = TypeOf(element);
            var item = new TreeItem
            {
                Name = element.Name.Length > 0 ? element.Name : type,
                TypeText = type == element.Name ? "" : type,
                ValueText = OneLine(ValueOf(element, RowLength)),
                Offset = node?.Offset ?? -1,
                HeaderLength = node != null ? HeaderLength(node) : 0,
                Length = node?.Length ?? 0,
                IsPrimitive = node != null && !node.IsConstructed,
                IsBitString = element.Kind == Asn1TypeKind.BitString,
            };
            item.Details.Add(new("Name", item.Name));
            item.Details.Add(new("Type", Shorten(element.Type.ToString(), 200)));
            if (value.Length > 0) item.Details.Add(new("Value", value));
            if (node != null)
            {
                AddNodeDetails(item, node, 0);
            }
            else
            {
                item.Details.Add(new("In the data", element.IsDefault ? "No: the default value" : "No"));
            }

            foreach (var field in element.Fields) item.Children.Add(ItemOf(field));
            foreach (var one in element.Items) item.Children.Add(ItemOf(one));
            if (element.Chosen != null) item.Children.Add(ItemOf(element.Chosen));
            if (element.DefinedValue != null) item.Children.Add(ItemOf(element.DefinedValue));
            foreach (var unknown in element.UnknownExtensions) item.Children.Add(ItemOf(unknown));
            return item;
        }

        private static string TypeOf(Asn1Element element)
        {
            var type = element.Type;
            if (type.Name != null) return type.Name;
            if (type.ReferenceName != null) return type.ReferenceName;
            return element.Kind switch
            {
                Asn1TypeKind.Sequence => "SEQUENCE",
                Asn1TypeKind.Set => "SET",
                Asn1TypeKind.SequenceOf => "SEQUENCE OF",
                Asn1TypeKind.SetOf => "SET OF",
                Asn1TypeKind.Choice => "CHOICE",
                _ => Keyword(type.ToString()),
            };
        }

        // INTEGER { v1(0), v3(2) } (0..2): the type alone, without its names and constraints.
        private static string Keyword(string type)
        {
            int end = type.IndexOfAny(['{', '(']);
            return Shorten(end > 0 ? type.Substring(0, end).TrimEnd() : type, 40);
        }

        private static string ValueOf(Asn1Element element, int length)
        {
            switch (element.Kind)
            {
                case Asn1TypeKind.Sequence or Asn1TypeKind.Set:
                    return "";
                case Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf:
                    return element.Items.Count == 1 ? "1 item" : $"{element.Items.Count} items";
                case Asn1TypeKind.Choice:
                    return element.Choice ?? "";
            }
            if (element.DefinedValue != null)
            {
                return ""; // an open type whose type was found: the value is the row below
            }
            return element.Value switch
            {
                null => element.Kind == Asn1TypeKind.Null ? "NULL" : "",
                bool flag => flag ? "TRUE" : "FALSE",
                BigInteger number => element.NamedValue != null ? $"{element.NamedValue} ({Number(number)})" : Number(number),
                string text when element.Kind is Asn1TypeKind.ObjectIdentifier or Asn1TypeKind.RelativeOid => text,
                string text => "\"" + Shorten(text, length) + "\"",
                byte[] bytes => Hex(bytes, 0, bytes.Length, length / 3),
                BitString bits when element.NamedBits.Count > 0 => string.Join(", ", element.NamedBits),
                BitString bits => $"{bits.Length} bits: {Hex(bits.Bytes, 0, bits.Bytes.Length, length / 3)}",
                DateTimeOffset time => time.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
                Node node => $"{node.Length} bytes, not decoded",
                var other => Shorten(Convert.ToString(other, CultureInfo.InvariantCulture) ?? "", length),
            };
        }

        // ---------------------------------------------------------------
        // Rows from the nodes alone, without a type.
        // ---------------------------------------------------------------

        // Nodes read in the contents of a value say where they are in those contents: shift is
        // where the contents are in the data.
        private static TreeItem ItemOf(Node node, int shift = 0)
        {
            string type = node.Class == Classes.Universal ? Keyword((UniversalTypes)node.TagNumber) : node.Tag.ToString();
            string value = ValueOf(node, DetailLength);
            var item = new TreeItem
            {
                Name = type,
                TypeText = node.Class == Classes.Universal ? "" : (node.IsConstructed ? "constructed" : "primitive"),
                ValueText = OneLine(ValueOf(node, RowLength)),
                Offset = node.Offset + shift,
                HeaderLength = HeaderLength(node),
                Length = node.Length,
                IsPrimitive = !node.IsConstructed,
                IsBitString = node.Class == Classes.Universal && node.TagNumber == (int)UniversalTypes.BitString,
            };
            item.Details.Add(new("Type", type));
            if (value.Length > 0) item.Details.Add(new("Value", value));
            AddNodeDetails(item, node, shift);
            if (node.Nodes != null)
            {
                foreach (var inner in node.Nodes) item.Children.Add(ItemOf(inner, shift));
            }
            return item;
        }

        private static string ValueOf(Node node, int length)
        {
            if (node.IsConstructed)
            {
                int count = node.Nodes?.Count ?? 0;
                return count == 1 ? "1 value" : $"{count} values";
            }
            byte[] contents = node.Contents ?? [];
            if (node.Class != Classes.Universal)
            {
                return Hex(contents, 0, contents.Length, length / 3);
            }
            try
            {
                switch ((UniversalTypes)node.TagNumber)
                {
                    case UniversalTypes.Boolean: return node.ReadBoolean() ? "TRUE" : "FALSE";
                    case UniversalTypes.Integer or UniversalTypes.Enumerated: return Number(node.ReadInteger());
                    case UniversalTypes.Null: return "NULL";
                    case UniversalTypes.ObjectIdentifier: return node.ReadObjectIdentifier();
                    case UniversalTypes.RelativeOid: return node.ReadRelativeObjectIdentifier();
                    case UniversalTypes.UtcTime:
                        return node.ReadUtcTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
                    case UniversalTypes.GeneralizedTime:
                        return node.ReadGeneralizedTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
                    case UniversalTypes.BitString:
                        var bits = node.ReadBitString();
                        return $"{bits.Length} bits: {Hex(bits.Bytes, 0, bits.Bytes.Length, length / 3)}";
                    case UniversalTypes.Utf8String or UniversalTypes.PrintableString or UniversalTypes.IA5String or
                         UniversalTypes.BmpString or UniversalTypes.NumericString or UniversalTypes.VisibleString or
                         UniversalTypes.T61String or UniversalTypes.UniversalString or UniversalTypes.GeneralString:
                        return "\"" + Shorten(node.ReadString(), length) + "\"";
                }
            }
            catch (Exception ex) when (ex is Asn1ParseException or InvalidOperationException or ArgumentException or FormatException)
            {
                // Contents that are not a value of the type the tag says: shown as bytes.
            }
            return Hex(contents, 0, contents.Length, length / 3);
        }

        private static string Keyword(UniversalTypes type) => type switch
        {
            UniversalTypes.Boolean => "BOOLEAN",
            UniversalTypes.Integer => "INTEGER",
            UniversalTypes.BitString => "BIT STRING",
            UniversalTypes.OctetString => "OCTET STRING",
            UniversalTypes.Null => "NULL",
            UniversalTypes.ObjectIdentifier => "OBJECT IDENTIFIER",
            UniversalTypes.Enumerated => "ENUMERATED",
            UniversalTypes.Sequence => "SEQUENCE",
            UniversalTypes.Set => "SET",
            UniversalTypes.RelativeOid => "RELATIVE-OID",
            UniversalTypes.UtcTime => "UTCTime",
            UniversalTypes.Utf8String => "UTF8String",
            UniversalTypes.BmpString => "BMPString",
            _ => Enum.IsDefined(type) ? type.ToString() : $"[UNIVERSAL {(int)type}]",
        };

        // ---------------------------------------------------------------
        // What is shown of any node.
        // ---------------------------------------------------------------

        private static int HeaderLength(Node node) => (node.IdentifierOctets?.Count ?? 0) + (node.LengthOctets?.Count ?? 0);

        private static void AddNodeDetails(TreeItem item, Node node, int shift)
        {
            item.Details.Add(new("Tag", $"{node.Tag}, {(node.IsConstructed ? "constructed" : "primitive")}"));
            item.Details.Add(new("Offset", (node.Offset + shift).ToString(CultureInfo.InvariantCulture)));
            byte[] header = [.. node.IdentifierOctets ?? [], .. node.LengthOctets ?? []];
            item.Details.Add(new("Header", Hex(header, 0, header.Length, 16)));
            item.Details.Add(new("Length", node.IndefiniteLength
                ? $"{node.Length} bytes, indefinite form"
                : node.Length == 1 ? "1 byte" : $"{node.Length} bytes"));
        }

        // Writing a number in decimal takes time quadratic in its size: beyond 64 bytes, only the size.
        private static string Number(BigInteger number) =>
            number.GetByteCount() > 64 ? $"{number.GetByteCount()} bytes" : number.ToString(CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------
        // Looking for rows.
        // ---------------------------------------------------------------

        /// <summary>The rows and the rows inside them, in the order they are shown.</summary>
        public static IEnumerable<TreeItem> All(IEnumerable<TreeItem> items)
        {
            ArgumentNullException.ThrowIfNull(items);
            foreach (var item in items)
            {
                yield return item;
                foreach (var inner in All(item.Children)) yield return inner;
            }
        }

        /// <summary>The innermost value that starts at an offset of the data; null if none does.</summary>
        public static TreeItem? Find(IEnumerable<TreeItem> items, int offset)
        {
            ArgumentNullException.ThrowIfNull(items);
            foreach (var item in items)
            {
                if (Find(item.Children, offset) is TreeItem inner) return inner;
                if (item.Offset == offset) return item;
            }
            return null;
        }

        /// <summary>The innermost value a byte of the data belongs to; null if none.</summary>
        public static TreeItem? FindAt(IEnumerable<TreeItem> items, int index)
        {
            ArgumentNullException.ThrowIfNull(items);
            foreach (var item in items)
            {
                if (FindAt(item.Children, index) is TreeItem inner) return inner;
                if (item.Offset >= 0 && index >= item.Offset && index < item.Offset + item.HeaderLength + item.Length) return item;
            }
            return null;
        }

        /// <summary>The rows a row is inside of, from the outermost; empty if it is not among the rows.</summary>
        public static IReadOnlyList<TreeItem> PathTo(IEnumerable<TreeItem> items, TreeItem target)
        {
            ArgumentNullException.ThrowIfNull(items);
            var path = new List<TreeItem>();
            return Walk(items, target, path) ? path : [];
        }

        private static bool Walk(IEnumerable<TreeItem> items, TreeItem target, List<TreeItem> path)
        {
            foreach (var item in items)
            {
                if (ReferenceEquals(item, target)) return true;
                path.Add(item);
                if (Walk(item.Children, target, path)) return true;
                path.RemoveAt(path.Count - 1);
            }
            return false;
        }

        internal static string Hex(byte[] bytes, int start, int count, int most)
        {
            int shown = Math.Min(count, Math.Max(most, 1));
            string text = shown == 0 ? "" : BitConverter.ToString(bytes, start, shown).Replace('-', ' ');
            return shown < count ? $"{text} ... ({count} bytes)" : text;
        }

        private static string OneLine(string text) => text.Replace("\r", " ").Replace("\n", " ");

        private static string Shorten(string text, int length)
        {
            text = OneLine(text);
            return text.Length <= length ? text : string.Concat(text.AsSpan(0, length), "...");
        }
    }
}
