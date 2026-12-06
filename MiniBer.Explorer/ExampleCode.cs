/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Text;

namespace MiniBer.Explorer
{
    /// <summary>
    /// A small C# program that uses the classes MiniBer.Generator writes for a module, with the
    /// data and the modules that are open: what to write to do in a program what the window shows.
    /// </summary>
    public static class ExampleCode
    {
        // No more members than these are written out one by one.
        private const int MostMembers = 12;

        // Pasted data no longer than this is written in the program; longer data is read from a file.
        private const int MostBytesInline = 48;

        // How the lines the program is written from begin, as the generator writes them.
        private const string NamespaceLine = "namespace ";
        private const string ModuleLine = "    public static partial class ";
        private const string StaticLine = "        public static ";
        private const string DecoderArguments = "(byte[] data, global::MiniBer.DecodeOptions options = ";
        private const string MemberLine = "        public ";
        private const string MemberEnd = " { get; ";

        /// <param name="generated">What the generator writes for the module of the type: the text of the C# tab.</param>
        /// <param name="typeName">Module.Type.</param>
        /// <param name="dataFile">The name of the file of the data; null if the data is not from a file.</param>
        /// <param name="data">The data.</param>
        /// <param name="format">How the data is written in its file: binary, hexadecimal, Base64, PEM.</param>
        /// <param name="moduleFiles">The names of the files of the modules.</param>
        /// <param name="rules">The encoding rules chosen for the data.</param>
        /// <param name="libraryVersion">The version of MiniBer to refer to.</param>
        /// <returns>The program; null if the generator writes nothing to decode that type with.</returns>
        public static string? Write(string generated, string typeName, string? dataFile, byte[] data, string format,
            IReadOnlyList<string> moduleFiles, EncodingRules rules, string libraryVersion)
        {
            ArgumentNullException.ThrowIfNull(generated);
            ArgumentNullException.ThrowIfNull(typeName);
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(moduleFiles);
            generated = generated.Replace("\r\n", "\n");

            string local = typeName.Substring(typeName.IndexOf('.') + 1);
            string suffix = MiniBer.Generator.Names.Pascal(local);
            string[] lines = generated.Split('\n');
            string? ns = lines.FirstOrDefault(l => l.StartsWith(NamespaceLine, StringComparison.Ordinal))?.Substring(NamespaceLine.Length).Trim();
            string? moduleClass = lines.FirstOrDefault(l => l.StartsWith(ModuleLine, StringComparison.Ordinal))?.Substring(ModuleLine.Length).Trim();
            string? decoded = lines.Select(l => Decoded(l, suffix)).FirstOrDefault(t => t != null);
            if (ns == null || !ns.Contains('.') || moduleClass == null || decoded == null)
            {
                return null;
            }
            string root = ns.Substring(0, ns.LastIndexOf('.'));
            string type = Short(decoded, ns);
            bool isClass = IsClass(generated, type);

            // A type with a class of its own is decoded by its class. One that is another type with a tag
            // or a constraint has the class of that type: only the module knows how to decode it.
            bool ownClass = isClass && type == suffix;
            string decode = ownClass ? $"{type}.Decode" : $"{moduleClass}.Decode{suffix}";

            var w = new StringBuilder();
            w.AppendLine($"// A program that reads {(dataFile ?? "this data")} as {typeName}, with the classes of the C# tab.");
            w.AppendLine("//");
            w.AppendLine("// In its project (.csproj), the library and the modules: the classes are written when it is built.");
            w.AppendLine("//");
            w.AppendLine("//   <PropertyGroup>");
            w.AppendLine($"//     <MiniBerNamespace>{root}</MiniBerNamespace>");
            w.AppendLine("//   </PropertyGroup>");
            w.AppendLine("//   <ItemGroup>");
            w.AppendLine($"//     <PackageReference Include=\"MiniBer\" Version=\"{libraryVersion}\" />");
            foreach (string file in moduleFiles)
            {
                w.AppendLine($"//     <AdditionalFiles Include=\"{file}\" />");
            }
            w.AppendLine("//   </ItemGroup>");
            w.AppendLine();
            w.AppendLine("using MiniBer;");
            w.AppendLine($"using {ns};");
            w.AppendLine();

            if (dataFile != null && format.StartsWith("PEM", StringComparison.Ordinal))
            {
                w.AppendLine("// The file is PEM text: the bytes are between its BEGIN and END lines, in Base64.");
                w.AppendLine($"string pem = File.ReadAllText({Literal(dataFile)});");
                w.AppendLine("byte[] data = Convert.FromBase64String(pem[System.Security.Cryptography.PemEncoding.Find(pem).Base64Data]);");
            }
            else if (dataFile != null && format == "Base64")
            {
                w.AppendLine("// The file is text: the bytes in Base64.");
                w.AppendLine($"byte[] data = Convert.FromBase64String(File.ReadAllText({Literal(dataFile)}));");
            }
            else if (dataFile != null && format == "hexadecimal")
            {
                w.AppendLine("// The file is text: the bytes in hexadecimal, with spaces or other signs between them.");
                w.AppendLine($"byte[] data = Convert.FromHexString(string.Concat(File.ReadAllText({Literal(dataFile)}).Where(Uri.IsHexDigit)));");
            }
            else if (dataFile != null)
            {
                w.AppendLine($"byte[] data = File.ReadAllBytes({Literal(dataFile)});");
            }
            else if (data.Length <= MostBytesInline)
            {
                w.AppendLine($"byte[] data = Convert.FromHexString(\"{Convert.ToHexString(data)}\");");
            }
            else
            {
                w.AppendLine("// The data was not read from a file: save its bytes in one.");
                w.AppendLine("byte[] data = File.ReadAllBytes(\"data.bin\");");
            }
            w.AppendLine();

            string options = rules switch
            {
                EncodingRules.Der => ", DecodeOptions.RequireDer",
                EncodingRules.Cer => ", DecodeOptions.RequireCer",
                _ => "",
            };
            string why = rules == EncodingRules.Ber ? "" : $", and refuses data that is not {(rules == EncodingRules.Der ? "DER" : "CER")}";
            w.AppendLine($"// Decode: the value of the data as {(isClass ? "an object of the class " + type : type)}{why}.");
            w.AppendLine("// Data that is not a value of the type throws Asn1ParseException.");
            w.AppendLine(isClass ? $"{type} value = {decode}(data{options});" : $"var value = {decode}(data{options});");
            w.AppendLine();

            if (isClass)
            {
                var members = Members(generated, type);
                if (members.Count > 0)
                {
                    w.AppendLine("// Its components are properties.");
                    foreach (var (memberType, name) in members.Take(MostMembers))
                    {
                        string member = Short(memberType, ns);
                        w.AppendLine(member.Contains('.') && !member.StartsWith("List<", StringComparison.Ordinal) && !member.StartsWith("MiniBer.", StringComparison.Ordinal) && !member.StartsWith("System.", StringComparison.Ordinal)
                            ? $"// value.{name} is an object with properties of its own: {member.TrimEnd('?')}."
                            : $"Console.WriteLine($\"{name}: {{{Shown("value." + name, member, generated)}}}\");");
                    }
                    if (members.Count > MostMembers) w.AppendLine($"// ... and {members.Count - MostMembers} more.");
                    w.AppendLine();
                }
                w.AppendLine("// The same value as JSON and as XML.");
                w.AppendLine("Console.WriteLine(value.ToJson(indented: true));");
                w.AppendLine("Console.WriteLine(value.ToXml(indented: true));");
                w.AppendLine();
                w.AppendLine("// Encode: change the properties, then write the value again. DER unless other rules are asked for.");
                w.AppendLine(ownClass ? "byte[] encoded = value.Encode();" : $"byte[] encoded = {moduleClass}.Encode{suffix}(value);");
            }
            else
            {
                if (type.StartsWith("List<", StringComparison.Ordinal))
                {
                    string item = type.Substring(5, type.Length - 6);
                    w.AppendLine("// Its items.");
                    w.AppendLine("Console.WriteLine($\"{value.Count} items\");");
                    w.AppendLine("foreach (var item in value)");
                    w.AppendLine("{");
                    w.AppendLine($"    Console.WriteLine({(IsClass(generated, item) ? "item.ToJson()" : Shown("item", item, generated))});");
                    w.AppendLine("}");
                }
                else
                {
                    w.AppendLine($"Console.WriteLine({Shown("value", type, generated)});");
                }
                w.AppendLine();
                w.AppendLine("// Encode: write the value again. DER unless other rules are asked for.");
                w.AppendLine($"byte[] encoded = {moduleClass}.Encode{suffix}(value);");
            }
            w.AppendLine("Console.WriteLine(encoded.AsSpan().SequenceEqual(data) ? \"Encoded again: the same bytes.\" : \"Encoded again: other bytes, the data was not DER.\");");
            return w.ToString();
        }

        // What a line of the module class decodes, if it is the line of the method that decodes a type:
        // "public static <what> Decode<type>(byte[] data, ...".
        private static string? Decoded(string line, string suffix)
        {
            if (!line.StartsWith(StaticLine, StringComparison.Ordinal)) return null;
            int arguments = line.IndexOf(DecoderArguments, StringComparison.Ordinal);
            string name = " Decode" + suffix;
            if (arguments < 0 || !line.AsSpan(0, arguments).EndsWith(name, StringComparison.Ordinal)) return null;
            return line.Substring(StaticLine.Length, arguments - name.Length - StaticLine.Length);
        }

        // A type as the generator writes it, without what the usings of the program make useless.
        private static string Short(string type, string ns) => type
            .Replace("global::", "")
            .Replace(ns + ".", "")
            .Replace("System.Collections.Generic.", "");

        // Whether a name is of a class the generator writes for a type that has a name: one that has ToJson.
        // The classes inside another class, for the types written inside another type, have none.
        private static bool IsClass(string generated, string type) =>
            type.Length > 0 && type.All(c => char.IsLetterOrDigit(c) || c == '_') &&
            generated.Contains("\n    public sealed partial class " + type + "\n", StringComparison.Ordinal);

        // The properties of a class that is not inside another one: type and name.
        private static List<(string Type, string Name)> Members(string generated, string type)
        {
            var members = new List<(string, string)>();
            int start = generated.IndexOf("\n    public sealed partial class " + type + "\n", StringComparison.Ordinal);
            if (start < 0) return members;
            foreach (string line in generated.Substring(start + 1).Split('\n').Skip(1))
            {
                if (line == "    }") break;
                // "public <type> <name> { get; set; }"
                int end = line.IndexOf(MemberEnd, StringComparison.Ordinal);
                int name = end < 0 ? -1 : line.LastIndexOf(' ', end - 1);
                if (line.StartsWith(MemberLine, StringComparison.Ordinal) && name >= MemberLine.Length)
                {
                    members.Add((line.Substring(MemberLine.Length, name - MemberLine.Length), line.Substring(name + 1, end - name - 1)));
                }
            }
            return members;
        }

        // What to write to show a value of a type.
        private static string Shown(string value, string type, string generated)
        {
            bool optional = type.EndsWith('?');
            string plain = optional ? type.Substring(0, type.Length - 1) : type;
            string dot = optional ? "?." : ".";
            if (plain == "byte[]") return optional ? $"({value} is null ? null : Convert.ToHexString({value}))" : $"Convert.ToHexString({value})";
            if (plain.StartsWith("List<", StringComparison.Ordinal)) return $"{value}{dot}Count";
            if (IsClass(generated, plain)) return $"{value}{dot}ToJson()";
            return value;
        }

        private static string Literal(string text) => "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}
