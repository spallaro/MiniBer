/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;
using System.Text;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// TestData/NodeVectors.txt holds data to decode and nodes to build, each followed by what the
    /// library makes of it: nodes, values, encodings, errors. The JavaScript library (MiniBer.Js) is
    /// tested on the same file, so the two are proven to behave the same.
    /// </summary>
    /// <remarks>
    /// A line that begins with "> " is a case, one with "#" a comment; the others are the results.
    /// "> decode" is data to decode, "> build" a node to build; "> headers" is data decoded without the
    /// contents and with the strict rules; "> contents depth nodes" is a value whose contents are read
    /// as nodes, with the limits given.
    /// To write the results again after adding cases or changing the library, run the tests with the
    /// environment variable MINIBER_WRITE_VECTORS set to the path of the file in the sources.
    /// </remarks>
    [TestClass]
    public sealed class NodeVectorTests
    {
        private const long UnixEpochTicks = 621355968000000000L;

        [TestMethod]
        public void Vectors_AreWhatTheLibraryGives()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", "NodeVectors.txt");
            string[] expected = File.ReadAllText(path).Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            var actual = Run(expected);

            string? write = Environment.GetEnvironmentVariable("MINIBER_WRITE_VECTORS");
            if (!string.IsNullOrEmpty(write))
            {
                File.WriteAllText(write, string.Join("\r\n", actual) + "\r\n");
                return;
            }

            string lastCase = "";
            for (int i = 0; i < Math.Min(expected.Length, actual.Count); i++)
            {
                if (expected[i].StartsWith("> ", StringComparison.Ordinal)) lastCase = expected[i];
                Assert.AreEqual(expected[i], actual[i], $"Line {i + 1}, case \"{lastCase}\".");
            }
            Assert.AreEqual(expected.Length, actual.Count);
        }

        /// <summary>
        /// With DecodeOptions.Lazy the nodes are read when they are asked for: once they are all read,
        /// they are the nodes of decoding without the option, and data that is not valid is refused
        /// with the same exceptions.
        /// </summary>
        [TestMethod]
        public void Vectors_DecodedLazily_AreTheSame()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", "NodeVectors.txt");
            int cases = 0, otherError = 0;
            foreach (string line in File.ReadAllLines(path).Where(l => l.StartsWith("> decode ", StringComparison.Ordinal)))
            {
                byte[] data = Hex(line.Substring(9).Split(' '));
                var whole = new List<string>();
                var lazy = new List<string>();
                DecodeCase(data, whole);
                DecodeCase(data, lazy, DecodeOptions.Lazy);
                cases++;
                Assert.AreEqual(whole.Count(l => l.Contains("error")), lazy.Count(l => l.Contains("error")), line);
                if (whole.SequenceEqual(lazy))
                {
                    continue;
                }
                // Data with more than one thing wrong: which one is found first depends on the order the
                // nodes are read in, and reading lazily reads a level before the levels inside it.
                otherError++;
                var different = whole.Zip(lazy, (w, l) => (w, l)).Where(p => p.w != p.l).ToList();
                Assert.IsTrue(different.All(p => p.w.Contains(": error") && p.l.Contains(": error")), line + "\n" + string.Join("\n", different));
            }
            Assert.IsTrue(cases > 500, "the cases are read");
            Assert.IsTrue(otherError * 20 < cases, $"{otherError} cases of {cases} with another error");
        }

        private static List<string> Run(string[] lines)
        {
            var output = new List<string>();
            foreach (string line in lines)
            {
                if (line.Length > 0 && line[0] == '#')
                {
                    output.Add(line);
                }
                else if (line.StartsWith("> decode ", StringComparison.Ordinal))
                {
                    output.Add(line);
                    DecodeCase(Hex(line.Substring(9).Split(' ')), output);
                }
                else if (line.StartsWith("> build ", StringComparison.Ordinal))
                {
                    output.Add(line);
                    BuildCase(line.Substring(8), output);
                }
                else if (line.StartsWith("> headers ", StringComparison.Ordinal))
                {
                    output.Add(line);
                    byte[] data = Hex(line.Substring(10).Split(' '));
                    output.Add("noData.der: " + Strict(data, DecodeOptions.NoData | DecodeOptions.RequireDer));
                    output.Add("noData.cer: " + Strict(data, DecodeOptions.NoData | DecodeOptions.RequireCer));
                }
                else if (line.StartsWith("> contents ", StringComparison.Ordinal))
                {
                    output.Add(line);
                    string[] parts = line.Split(' ');
                    var node = Decoder.Decode(Hex(parts.Skip(4)))[0];
                    bool read = node.TryParseSubNodes(DecodeOptions.None, int.Parse(parts[2], CultureInfo.InvariantCulture),
                        int.Parse(parts[3], CultureInfo.InvariantCulture), out var inner);
                    output.Add("contents: " + (read ? inner!.Count.ToString(CultureInfo.InvariantCulture) : "no"));
                }
            }
            return output;
        }

        // ---------------------------------------------------------------
        // Cases.
        // ---------------------------------------------------------------

        private static void DecodeCase(byte[] data, List<string> output, DecodeOptions with = DecodeOptions.None)
        {
            Nodes? nodes = null;
            try
            {
                var decoded = Decoder.Decode(data, with);
                // Every node is read, also those DecodeOptions.Lazy leaves for later.
                _ = decoded.Descendants().Count();
                nodes = decoded;
                output.Add("none: " + nodes.Count.ToString(CultureInfo.InvariantCulture));
                Dump(nodes, 1, values: true, output);
            }
            catch (Exception ex)
            {
                output.Add("none: " + Error(ex));
            }
            if (nodes != null)
            {
                Encodings(nodes, output);
            }
            output.Add("requireDer: " + Strict(data, DecodeOptions.RequireDer | with));
            output.Add("requireCer: " + Strict(data, DecodeOptions.RequireCer | with));
            try
            {
                var headers = Decoder.Decode(data, DecodeOptions.NoData | with);
                output.Add("noData: " + headers.Count.ToString(CultureInfo.InvariantCulture));
                Dump(headers, 1, values: false, output);
                output.Add("noData.ber: " + Encoded(headers, EncodingRules.Ber));
            }
            catch (Exception ex)
            {
                output.Add("noData: " + Error(ex));
            }
        }

        private static void BuildCase(string text, List<string> output)
        {
            Node node;
            try
            {
                int pos = 0;
                node = Build(Parse(text, ref pos));
            }
            catch (Exception)
            {
                // Values the factory methods refuse: which exception says so is not the same in every language.
                output.Add("build: error");
                return;
            }
            var nodes = new[] { node };
            output.Add("node: 1");
            Dump(nodes, 1, values: true, output);
            Encodings(nodes, output);
        }

        private static void Encodings(IEnumerable<Node> nodes, List<string> output)
        {
            output.Add("ber: " + Encoded(nodes, EncodingRules.Ber));
            output.Add("der: " + Encoded(nodes, EncodingRules.Der));
            output.Add("cer: " + Encoded(nodes, EncodingRules.Cer));
        }

        private static string Encoded(IEnumerable<Node> nodes, EncodingRules rules)
        {
            try
            {
                return Short(Encoder.Encode(nodes, rules));
            }
            catch (Exception ex)
            {
                return Error(ex);
            }
        }

        private static string Strict(byte[] data, DecodeOptions options)
        {
            try
            {
                var nodes = Decoder.Decode(data, options);
                // Every node is read, also those DecodeOptions.Lazy leaves for later.
                _ = nodes.Descendants().Count();
                return "ok " + nodes.Count.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
                return Error(ex);
            }
        }

        private static string Error(Exception ex)
        {
            if (ex is UnexpectedEndOfStreamException) return "error end";
            if (ex is Asn1ParseException) return "error parse: " + ex.Message;
            return "error other";
        }

        // ---------------------------------------------------------------
        // Nodes, as text.
        // ---------------------------------------------------------------

        private static void Dump(IEnumerable<Node> nodes, int level, bool values, List<string> output)
        {
            foreach (var node in nodes)
            {
                var sb = new StringBuilder();
                sb.Append(' ', level * 2);
                sb.Append('@').Append(node.Offset.ToString(CultureInfo.InvariantCulture));
                sb.Append(' ').Append(node.Tag.ToString());
                sb.Append(node.IsConstructed ? " C " : " P ");
                sb.Append(node.Length.ToString(CultureInfo.InvariantCulture));
                if (node.IndefiniteLength) sb.Append(" indefinite");
                sb.Append(' ').Append(Plain(node.IdentifierOctets)).Append('/').Append(Plain(node.LengthOctets));
                sb.Append(" [").Append(node.ToString()).Append(']');
                if (values)
                {
                    sb.Append(Value(node));
                    if (!node.IsConstructed && node.Length > 0)
                    {
                        if (node.TryParseSubNodes(out var inner) && inner != null) sb.Append(" sub=").Append(inner.Count.ToString(CultureInfo.InvariantCulture));
                    }
                }
                output.Add(sb.ToString());
                if (node.Nodes != null)
                {
                    Dump(node.Nodes, level + 1, values, output);
                }
            }
        }

        private static string Value(Node node)
        {
            if (node.Class != Classes.Universal)
            {
                return "";
            }
            var type = (UniversalTypes)node.TagNumber;
            try
            {
                switch (type)
                {
                    case UniversalTypes.Boolean:
                        return " = " + (node.ReadBoolean() ? "true" : "false");
                    case UniversalTypes.Integer:
                        return " = " + node.ReadInteger().ToString(CultureInfo.InvariantCulture) + " / " + Int32(node);
                    case UniversalTypes.Enumerated:
                        return " = " + node.ReadEnumerated().ToString(CultureInfo.InvariantCulture);
                    case UniversalTypes.Null:
                        node.ReadNull();
                        return " = null";
                    case UniversalTypes.BitString:
                        var bits = node.ReadBitString();
                        return " = " + bits.UnusedBits.ToString(CultureInfo.InvariantCulture) + ":" + Short(bits.Bytes);
                    case UniversalTypes.OctetString:
                        return " = " + Short(node.ReadOctetString());
                    case UniversalTypes.ObjectIdentifier:
                        return " = " + node.ReadObjectIdentifier();
                    case UniversalTypes.RelativeOid:
                        return " = " + node.ReadRelativeObjectIdentifier();
                    case UniversalTypes.Real:
                        double real = node.ReadReal();
                        return " = " + (double.IsNaN(real) ? "NaN" : BitConverter.DoubleToInt64Bits(real).ToString("X16", CultureInfo.InvariantCulture));
                    case UniversalTypes.UtcTime:
                        return " = " + Time(node.ReadUtcTime());
                    case UniversalTypes.GeneralizedTime:
                        return " = " + Time(node.ReadGeneralizedTime());
                    case UniversalTypes.ObjectDescriptor:
                    case UniversalTypes.Utf8String:
                    case UniversalTypes.NumericString:
                    case UniversalTypes.PrintableString:
                    case UniversalTypes.T61String:
                    case UniversalTypes.VideotexString:
                    case UniversalTypes.IA5String:
                    case UniversalTypes.GraphicString:
                    case UniversalTypes.VisibleString:
                    case UniversalTypes.GeneralString:
                    case UniversalTypes.UniversalString:
                    case UniversalTypes.BmpString:
                        return " = " + Quote(node.ReadString());
                    default:
                        return "";
                }
            }
            catch (Asn1ParseException ex)
            {
                return " = ! " + ex.Message;
            }
        }

        private static string Int32(Node node)
        {
            try
            {
                return node.ReadInt32().ToString(CultureInfo.InvariantCulture);
            }
            catch (Asn1ParseException ex)
            {
                return "! " + ex.Message;
            }
        }

        private static string Time(DateTimeOffset time) =>
            (time.UtcTicks - UnixEpochTicks).ToString(CultureInfo.InvariantCulture) + "/" +
            ((int)time.Offset.TotalMinutes).ToString(CultureInfo.InvariantCulture);

        /// <summary>Text between quotes, with all but the printable ASCII characters as \uXXXX.</summary>
        private static string Quote(string text)
        {
            var sb = new StringBuilder("\"");
            int shown = Math.Min(text.Length, 64);
            for (int i = 0; i < shown; i++)
            {
                char ch = text[i];
                if (ch >= 0x20 && ch <= 0x7E && ch != '"' && ch != '\\')
                {
                    sb.Append(ch);
                }
                else
                {
                    sb.Append("\\u").Append(((int)ch).ToString("X4", CultureInfo.InvariantCulture));
                }
            }
            sb.Append('"');
            if (text.Length > shown)
            {
                var units = new byte[text.Length * 2];
                for (int i = 0; i < text.Length; i++)
                {
                    units[i * 2] = (byte)(text[i] >> 8);
                    units[i * 2 + 1] = (byte)text[i];
                }
                sb.Append("... ").Append(text.Length.ToString(CultureInfo.InvariantCulture)).Append('#').Append(Hash(units));
            }
            return sb.ToString();
        }

        private static string Plain(IReadOnlyList<byte>? bytes) =>
            bytes == null ? "null" : bytes.Count == 0 ? "-" : string.Concat(bytes.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

        /// <summary>Bytes in hexadecimal; long ones as their beginning, their number and a hash of them all.</summary>
        private static string Short(byte[] bytes)
        {
            if (bytes.Length <= 48)
            {
                return Plain(bytes);
            }
            return Plain(bytes.Take(16).ToArray()) + "... " + bytes.Length.ToString(CultureInfo.InvariantCulture) + "#" + Hash(bytes);
        }

        /// <summary>FNV-1a, 32 bits.</summary>
        private static string Hash(byte[] bytes)
        {
            uint hash = 2166136261;
            foreach (byte b in bytes)
            {
                hash = unchecked((hash ^ b) * 16777619);
            }
            return hash.ToString("X8", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------
        // Cases, read.
        // ---------------------------------------------------------------

        /// <summary>Bytes written as "0A", as "0A0B0C", as "0A*1000" (the same byte many times) or as "-" (none).</summary>
        private static byte[] Hex(IEnumerable<string> tokens)
        {
            var bytes = new List<byte>();
            foreach (string token in tokens)
            {
                if (token.Length == 0 || token == "-")
                {
                    continue;
                }
                int star = token.IndexOf('*');
                if (star >= 0)
                {
                    byte value = (byte)Number(token, 0, star, 16);
                    int count = Number(token, star + 1, token.Length - star - 1, 10);
                    for (int i = 0; i < count; i++) bytes.Add(value);
                    continue;
                }
                for (int i = 0; i < token.Length; i += 2)
                {
                    bytes.Add((byte)Number(token, i, 2, 16));
                }
            }
            return [.. bytes];
        }

        /// <summary>The number written in a part of a text, in base 10 or 16.</summary>
        private static int Number(string text, int start, int length, int radix)
        {
            if (length <= 0 || start + length > text.Length)
            {
                throw new FormatException("A number was expected.");
            }
            int value = 0;
            for (int i = start; i < start + length; i++)
            {
                char ch = text[i];
                int digit = ch >= '0' && ch <= '9' ? ch - '0' : ch >= 'A' && ch <= 'F' ? ch - 'A' + 10 : radix;
                if (digit >= radix)
                {
                    throw new FormatException("A number was expected.");
                }
                value = checked(value * radix + digit);
            }
            return value;
        }

        private static byte[] Hex(object item) => Hex(((string)item).Split('.'));

        private sealed class Text(string value)
        {
            public string Value { get; } = value;
        }

        /// <summary>An expression: a word, a text between quotes, or a list between parentheses.</summary>
        private static object Parse(string text, ref int pos)
        {
            while (text[pos] == ' ') pos++;
            if (text[pos] == '(')
            {
                pos++;
                var list = new List<object>();
                while (true)
                {
                    while (text[pos] == ' ') pos++;
                    if (text[pos] == ')')
                    {
                        pos++;
                        return list;
                    }
                    list.Add(Parse(text, ref pos));
                }
            }
            if (text[pos] == '"')
            {
                pos++;
                var sb = new StringBuilder();
                while (text[pos] != '"')
                {
                    if (text[pos] == '\\')
                    {
                        sb.Append((char)Number(text, pos + 2, 4, 16));
                        pos += 6;
                    }
                    else
                    {
                        sb.Append(text[pos++]);
                    }
                }
                pos++;
                return new Text(sb.ToString());
            }
            int start = pos;
            while (pos < text.Length && text[pos] != ' ' && text[pos] != ')') pos++;
            return text.Substring(start, pos - start);
        }

        private static Tag TagOf(object item)
        {
            string text = (string)item;
            int number = Number(text, 1, text.Length - 1, 10);
            switch (text[0])
            {
                case 'U': return new Tag(Classes.Universal, number);
                case 'A': return Tag.Application(number);
                case 'C': return Tag.Context(number);
                default: return Tag.Private(number);
            }
        }

        private static DateTimeOffset TimeOf(object item) =>
            new(long.Parse((string)item, CultureInfo.InvariantCulture) + UnixEpochTicks, TimeSpan.Zero);

        private static Node Build(object expression)
        {
            var list = (List<object>)expression;
            string op = (string)list[0];
            Node[] Rest(int from) => list.Skip(from).Select(Build).ToArray();
            switch (op)
            {
                case "bool": return Node.Boolean((string)list[1] == "true");
                case "int": return Node.Integer(BigInteger.Parse((string)list[1], CultureInfo.InvariantCulture));
                case "enum": return Node.Enumerated(int.Parse((string)list[1], CultureInfo.InvariantCulture));
                case "null": return Node.Null();
                case "bits": return Node.BitString(Hex(list[1]), int.Parse((string)list[2], CultureInfo.InvariantCulture));
                case "octets": return Node.OctetString(Hex(list[1]));
                case "oid": return Node.ObjectIdentifier(((Text)list[1]).Value);
                case "reloid": return Node.RelativeObjectIdentifier(((Text)list[1]).Value);
                case "str":
                    return Node.String(
                        (UniversalTypes)Enum.Parse(typeof(UniversalTypes), (string)list[1]),
                        ((Text)list[2]).Value);
                case "utc": return Node.UtcTime(TimeOf(list[1]));
                case "gentime": return Node.GeneralizedTime(TimeOf(list[1]));
                case "real":
                    return Node.Real(BitConverter.Int64BitsToDouble(
                        long.Parse((string)list[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                case "prim": return Node.Create(TagOf(list[1]), Hex(list[2]));
                case "cons": return Node.Create(TagOf(list[1]), Rest(2));
                case "seq": return Node.Sequence(Rest(1));
                case "set": return Node.Set(Rest(1));
                case "setof": return Node.SetOf(Rest(1));
                case "implicit": return Build(list[2]).Implicit(TagOf(list[1]));
                case "explicit": return Build(list[2]).Explicit(TagOf(list[1]));
                case "withcontents": return Build(list[1]).WithContents(Hex(list[2]));
                case "withnodes": return Build(list[1]).WithNodes(Rest(2));
                case "decode": return Decoder.Decode(Hex(list[1]))[0];
                default: throw new InvalidOperationException("Unknown operation " + op + ".");
            }
        }
    }
}
