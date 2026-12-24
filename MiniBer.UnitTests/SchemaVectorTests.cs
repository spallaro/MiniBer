/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Text;
using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// TestData/SchemaVectors.txt holds ASN.1 modules to read and data to decode with them, each
    /// followed by what the library makes of it: types, values, classes, objects, decoded values,
    /// encodings, errors. The JavaScript library (MiniBer.Js) is tested on the same file, so the two
    /// are proven to behave the same.
    /// </summary>
    /// <remarks>
    /// A line that begins with "> " is a case, one with "| " a line of the module of the case before
    /// it, one with "#" a comment; the others are the results. To write the results again after adding
    /// cases or changing the library, run the tests with the environment variable
    /// MINIBER_WRITE_SCHEMA_VECTORS set to the path of the file in the sources.
    /// </remarks>
    [TestClass]
    public sealed class SchemaVectorTests
    {
        private static readonly char[] Space = [' '];

        [TestMethod]
        public void Vectors_AreWhatTheLibraryGives()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", "SchemaVectors.txt");
            string[] expected = File.ReadAllText(path).Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            var actual = Run(expected);

            string? write = Environment.GetEnvironmentVariable("MINIBER_WRITE_SCHEMA_VECTORS");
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

        private static List<string> Run(string[] lines)
        {
            var output = new List<string>();
            Asn1Schema? schema = null;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length > 0 && line[0] == '#')
                {
                    output.Add(line);
                }
                else if (line.StartsWith("> schema ", StringComparison.Ordinal))
                {
                    output.Add(line);
                    schema = SchemaCase(() => Sources(line.Substring(9)), output);
                }
                else if (line == "> text")
                {
                    output.Add(line);
                    var text = new StringBuilder();
                    for (; i + 1 < lines.Length && lines[i + 1].Length > 0 && lines[i + 1][0] == '|'; i++)
                    {
                        output.Add(lines[i + 1]);
                        text.Append(lines[i + 1].Length > 2 ? lines[i + 1].Substring(2) : "").Append('\n');
                    }
                    schema = SchemaCase(() => [text.ToString()], output);
                }
                else if (line.StartsWith("> decode ", StringComparison.Ordinal) || line.StartsWith("> file ", StringComparison.Ordinal))
                {
                    output.Add(line);
                    string[] parts = line.Split(' ');
                    byte[] data = parts[1] == "file"
                        ? File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", parts[4]))
                        : Hex(parts.Skip(4));
                    DecodeCase(schema, Options(parts[2]), Limit(parts[2], "depth=", Decoder.DefaultMaxDepth),
                        Limit(parts[2], "nodes=", Decoder.NoNodeLimit), parts[3], data, parts[1] != "file", output);
                }
                else if (line.StartsWith("> json ", StringComparison.Ordinal) || line.StartsWith("> xml ", StringComparison.Ordinal))
                {
                    output.Add(line);
                    string[] parts = line.Split(Space, 5);
                    TextCase(schema, parts[1] == "json", Options(parts[2]), parts[3], parts.Length > 4 ? parts[4] : "", output);
                }
            }
            return output;
        }

        // ---------------------------------------------------------------
        // Cases.
        // ---------------------------------------------------------------

        /// <summary>Files and folders of modules, relative to the folder of the tests; a folder stands for its .asn files.</summary>
        private static List<string> Sources(string names)
        {
            var texts = new List<string>();
            foreach (string name in names.Split(' '))
            {
                string path = Path.Combine(AppContext.BaseDirectory, name.Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(path))
                {
                    var files = Directory.GetFiles(path, "*.asn").Select(f => Path.GetFileName(f)!).ToList();
                    files.Sort(StringComparer.Ordinal);
                    texts.AddRange(files.Select(f => File.ReadAllText(Path.Combine(path, f))));
                }
                else
                {
                    texts.Add(File.ReadAllText(path));
                }
            }
            return texts;
        }

        private static Asn1Schema? SchemaCase(Func<List<string>> texts, List<string> output)
        {
            Asn1Schema schema;
            try
            {
                schema = Asn1Schema.Parse(texts());
            }
            catch (Asn1SchemaException ex)
            {
                output.Add("error: " + ex.Message);
                return null;
            }
            output.Add("diagnostics: " + Number(schema.Diagnostics.Count));
            foreach (var d in schema.Diagnostics)
            {
                output.Add("  " + d);
            }
            foreach (var module in schema.Modules)
            {
                DumpModule(module, output);
            }
            return schema;
        }

        private static void DecodeCase(Asn1Schema? schema, DecodeOptions options, int maxDepth, int maxNodes, string typeName,
            byte[] data, bool indented, List<string> output)
        {
            if (schema == null)
            {
                output.Add("error: no schema");
                return;
            }
            Asn1Element element;
            try
            {
                element = schema.Decode(data, typeName, options, maxDepth, maxNodes);
            }
            catch (Asn1ParseException ex)
            {
                output.Add("error: " + ex.Message);
                return;
            }
            catch (KeyNotFoundException)
            {
                output.Add("error: no such type");
                return;
            }
            Written(schema, element, output);
            TextForms(schema, element, indented, output);
        }

        /// <summary>
        /// JSON or XML read as a value of a type: the value, and its encodings. In an "xml" case, "\n"
        /// stands for a line break.
        /// </summary>
        private static void TextCase(Asn1Schema? schema, bool json, DecodeOptions options, string typeName, string text, List<string> output)
        {
            if (schema == null)
            {
                output.Add("error: no schema");
                return;
            }
            Asn1Element element;
            try
            {
                element = json ? schema.FromJson(text, typeName, options) : schema.FromXml(text.Replace("\\n", "\n"), typeName, options);
            }
            catch (Asn1ParseException ex)
            {
                output.Add("error: " + TextError(ex.Message));
                return;
            }
            catch (KeyNotFoundException)
            {
                output.Add("error: no such type");
                return;
            }
            Written(schema, element, output);
            TextForms(schema, element, false, output);
        }

        /// <summary>
        /// Messages that are not the same in the two libraries: those of the XML reader (in .NET, the one
        /// of the framework) and those about a value that can't be encoded, which name types of .NET.
        /// </summary>
        private static string TextError(string message)
        {
            foreach (string prefix in new[] { "Invalid XML: ", "Invalid JSON value: ", "Invalid XML value: " })
            {
                if (message.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return prefix.Substring(0, prefix.Length - 2);
                }
            }
            return message;
        }

        /// <summary>The value as JSON and as XML, and what comes of reading each again.</summary>
        private static void TextForms(Asn1Schema schema, Asn1Element element, bool indented, List<string> output)
        {
            foreach (bool json in new[] { true, false })
            {
                string name = json ? "json" : "xml";
                string text;
                try
                {
                    text = json ? schema.ToJson(element) : schema.ToXml(element);
                    output.AddRange($"{name}: {text}".Split('\n')); // a string can hold line breaks
                    if (indented)
                    {
                        foreach (string line in (json ? schema.ToJson(element, true) : schema.ToXml(element, true)).Split('\n'))
                        {
                            output.Add("  " + line);
                        }
                    }
                }
                catch (ArgumentException)
                {
                    output.Add($"{name}: error");
                    continue;
                }
                catch (Asn1ParseException ex)
                {
                    // Data that is read and can't be written. A character that XML can't hold is found
                    // by the writer of each language, with its own words.
                    output.Add(ex.InnerException is ArgumentException ? $"{name}: error" : $"{name}: error: {ex.Message}");
                    continue;
                }
                try
                {
                    var back = json ? schema.FromJson(text, element.Type) : schema.FromXml(text, element.Type);
                    output.Add($"{name}.der: {HexOf(schema.Encode(back))}");
                }
                catch (Asn1ParseException ex)
                {
                    output.Add($"{name}.der: error: {TextError(ex.Message)}");
                }
                catch (ArgumentException)
                {
                    output.Add($"{name}.der: error");
                }
            }
        }

        /// <summary>The value in ASN.1 notation, what the notation doesn't show, and the encodings.</summary>
        private static void Written(Asn1Schema schema, Asn1Element element, List<string> output)
        {
            foreach (string line in element.ToString().Replace("\r\n", "\n").Split('\n'))
            {
                output.Add("  " + line);
            }
            Details(element, element.Name, 0, output);
            foreach (var rules in new[] { EncodingRules.Der, EncodingRules.Ber })
            {
                string name = rules.ToString().ToLowerInvariant();
                try
                {
                    output.Add($"{name}: {HexOf(schema.Encode(element, rules))}");
                }
                catch (ArgumentException)
                {
                    // The message names types of .NET.
                    output.Add($"{name}: error");
                }
            }
        }

        /// <summary>What ToString doesn't show: named bits, DEFAULT values, unknown extensions.</summary>
        private static void Details(Asn1Element element, string path, int depth, List<string> output)
        {
            if (depth > 40)
            {
                return;
            }
            if (element.NamedBits.Count > 0)
            {
                output.Add($"bits {path}: {string.Join(" ", element.NamedBits)}");
            }
            if (element.IsDefault)
            {
                output.Add($"default {path}");
            }
            if (element.UnknownExtensions.Count > 0)
            {
                output.Add($"unknown {path}: {string.Join(" ", element.UnknownExtensions.Select(n => n.Tag.ToString()))}");
            }
            foreach (var field in element.Fields)
            {
                Details(field, $"{path}.{field.Name}", depth + 1, output);
            }
            for (int i = 0; i < element.Items.Count; i++)
            {
                Details(element.Items[i], $"{path}[{Number(i)}]", depth + 1, output);
            }
            if (element.Chosen != null)
            {
                Details(element.Chosen, $"{path}.{element.Chosen.Name}", depth + 1, output);
            }
            if (element.DefinedValue != null)
            {
                Details(element.DefinedValue, path + "!", depth + 1, output);
            }
        }

        // ---------------------------------------------------------------
        // What is written of a schema.
        // ---------------------------------------------------------------

        private static void DumpModule(Asn1Module module, List<string> output)
        {
            output.Add($"module {module.Name} oid={module.ObjectIdentifier ?? "-"} tags={module.TagDefault}" +
                $" extensible={Flag(module.ExtensibilityImplied)}");
            foreach (string name in Sorted(module.Imports.Keys))
            {
                output.Add($"  import {name} from {module.Imports[name]}");
            }
            foreach (string name in Sorted(module.Types.Keys))
            {
                var type = module.Types[name];
                output.Add($"  type {name} ::= {Describe(type)}");
                Inside(type, 2, output);
            }
            foreach (string name in Sorted(module.Values.Keys))
            {
                var value = module.Values[name];
                output.Add($"  value {value} | {value.Value.Kind} number={value.Value.Number?.ToString(CultureInfo.InvariantCulture) ?? "-"}" +
                    $" oid={value.Value.ObjectIdentifier ?? "-"} elements={Number(value.Value.Elements.Count)}");
            }
            foreach (string name in Sorted(module.Classes.Keys))
            {
                var c = module.Classes[name];
                output.Add($"  class {name} ::= {c}");
                foreach (var field in c.Fields)
                {
                    output.Add($"    {field} | {field.Kind} unique={Flag(field.IsUnique)} optional={Flag(field.IsOptional)}" +
                        $" default={Flag(field.HasDefault)} type={field.Type?.ToString() ?? "-"} typeField={field.TypeField ?? "-"}" +
                        $" class={field.ClassName ?? "-"}");
                }
                if (c.Syntax != null)
                {
                    output.Add($"    syntax {string.Join(" ", c.Syntax)}");
                }
            }
            foreach (string name in Sorted(module.Objects.Keys))
            {
                var o = module.Objects[name];
                output.Add($"  object {name} {o.Class.Name} ::= {o}");
            }
            foreach (string name in Sorted(module.ObjectSets.Keys))
            {
                var set = module.ObjectSets[name];
                output.Add($"  set {name} {set.Class.Name} ::= {set} | objects={Number(set.Objects.Count)} extensible={Flag(set.IsExtensible)}");
            }
        }

        private static string Describe(Asn1Type type)
        {
            var sb = new StringBuilder(type.ToString());
            sb.Append(" | ").Append(type.Kind);
            if (type.UniversalType != null) sb.Append(" universal=").Append(type.UniversalType);
            if (type.Tag != null) sb.Append(" tag=").Append(type.Tag).Append(' ').Append(type.TagMode?.ToString() ?? "-");
            if (type.IsExtensible) sb.Append(" extensible");
            if (type.Constraint != null) sb.Append(" constraint=").Append(type.Constraint);
            if (type.DefinedBy != null) sb.Append(" definedBy=").Append(type.DefinedBy);
            if (type.ReferenceName != null) sb.Append(" reference=").Append(type.ReferenceModule ?? "-").Append('.').Append(type.ReferenceName);
            if (type.Kind == Asn1TypeKind.Reference) sb.Append(" target=").Append(type.Target == null ? "none" : type.Target.Name ?? "(unnamed)");
            if (type.ClassField != null) sb.Append(" field=").Append(type.ClassField.Name);
            if (type.ObjectSet != null) sb.Append(" set=").Append(type.ObjectSet.Name ?? type.ObjectSet.ToString());
            if (type.Contained != null) sb.Append(" contained=").Append(type.Contained);
            if (type.ElementName != null) sb.Append(" elementName=").Append(type.ElementName);
            if (type.NamedNumbers.Count > 0) sb.Append(" named=").Append(string.Join(",", type.NamedNumbers));
            return sb.ToString();
        }

        private static void Inside(Asn1Type type, int depth, List<string> output)
        {
            if (depth > 12)
            {
                return;
            }
            string indent = new(' ', depth * 2);
            foreach (var c in type.Components)
            {
                output.Add($"{indent}{c.Name}: {Describe(c.Type)}" + (c.IsOptional ? " OPTIONAL" : "") +
                    (c.DefaultValue != null ? $" DEFAULT {c.DefaultValue}" : "") + (c.IsExtensionAddition ? " addition" : ""));
                if (c.Type.Kind != Asn1TypeKind.Reference)
                {
                    Inside(c.Type, depth + 1, output);
                }
            }
            if (type.ElementType != null)
            {
                output.Add($"{indent}of: {Describe(type.ElementType)}");
                if (type.ElementType.Kind != Asn1TypeKind.Reference)
                {
                    Inside(type.ElementType, depth + 1, output);
                }
            }
        }

        // ---------------------------------------------------------------
        // Helpers.
        // ---------------------------------------------------------------

        private static List<string> Sorted(IEnumerable<string> names)
        {
            var list = names.ToList();
            list.Sort(StringComparer.Ordinal);
            return list;
        }

        private static string Flag(bool value) => value ? "yes" : "no";

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static DecodeOptions Options(string text)
        {
            var options = DecodeOptions.None;
            foreach (string part in text.Split('+'))
            {
                options |= part switch
                {
                    "der" => DecodeOptions.RequireDer,
                    "cer" => DecodeOptions.RequireCer,
                    "check" => DecodeOptions.CheckConstraints,
                    _ => DecodeOptions.None,
                };
            }
            return options;
        }

        // "depth=3", "nodes=100" among the options: the limits of the call.
        private static int Limit(string options, string name, int without)
        {
            foreach (string part in options.Split('+'))
            {
                if (part.StartsWith(name, StringComparison.Ordinal))
                {
                    return int.Parse(part.Remove(0, name.Length), CultureInfo.InvariantCulture);
                }
            }
            return without;
        }

        private static string HexOf(byte[] data)
        {
            var sb = new StringBuilder(data.Length * 2);
            foreach (byte b in data)
            {
                sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static byte[] Hex(IEnumerable<string> parts) =>
            parts.Where(p => p.Length > 0).Select(p => byte.Parse(p, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
    }
}
