/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;
using System.Text;

namespace MiniBer.Schema
{
    /// <summary>
    /// JSON for the JSON Encoding Rules: a reader and a writer of their own, so that the library keeps
    /// no dependencies and stays AOT safe on every target.
    /// </summary>
    internal sealed class JsonValue
    {
        internal enum Kinds { Null, True, False, Number, String, Array, Object }

        internal Kinds Kind { get; private set; }

        /// <summary>The text of a string, or a number as written.</summary>
        internal string Text { get; private set; } = "";

        internal List<JsonValue> Items { get; } = [];

        internal List<KeyValuePair<string, JsonValue>> Members { get; } = [];

        /// <summary>Where the value starts in the text, for error messages.</summary>
        internal int Position { get; private set; }

        internal string Describe() => Kind switch
        {
            Kinds.Null => "null",
            Kinds.True or Kinds.False => "a boolean",
            Kinds.Number => "a number",
            Kinds.String => "a string",
            Kinds.Array => "an array",
            _ => "an object",
        };

        // ---------------------------------------------------------------
        // Reader.
        // ---------------------------------------------------------------

        internal const int MaxDepth = 64;

        /// <summary>
        /// The values a text can hold, the arrays and objects and what is in them: each one takes
        /// many times the memory of its text.
        /// </summary>
        internal const int MaxValues = 1000000;

        internal static JsonValue Parse(string json)
        {
            int pos = 0;
            int count = 0;
            var value = Read(json, ref pos, 1, ref count);
            SkipWhiteSpace(json, ref pos);
            if (pos != json.Length)
            {
                throw Error("text after the value", pos);
            }
            return value;
        }

        private static Asn1ParseException Error(string message, int position) =>
            new($"Invalid JSON: {message} (position {position}).");

        private static void SkipWhiteSpace(string json, ref int pos)
        {
            while (pos < json.Length && json[pos] is ' ' or '\t' or '\r' or '\n')
            {
                pos++;
            }
        }

        private static JsonValue Read(string json, ref int pos, int depth, ref int count)
        {
            if (depth > MaxDepth)
            {
                throw Error($"more than {MaxDepth} levels of nesting", pos);
            }
            SkipWhiteSpace(json, ref pos);
            if (++count > MaxValues)
            {
                throw Error($"more than {MaxValues} values", pos);
            }
            if (pos >= json.Length)
            {
                throw Error("the text ends before a value", pos);
            }

            var value = new JsonValue { Position = pos };
            char c = json[pos];
            switch (c)
            {
                case '{':
                    value.Kind = Kinds.Object;
                    pos++;
                    SkipWhiteSpace(json, ref pos);
                    if (pos < json.Length && json[pos] == '}')
                    {
                        pos++;
                        return value;
                    }
                    var names = new HashSet<string>(StringComparer.Ordinal);
                    while (true)
                    {
                        SkipWhiteSpace(json, ref pos);
                        if (pos >= json.Length || json[pos] != '"')
                        {
                            throw Error("a member name expected", pos);
                        }
                        int namePosition = pos;
                        string name = ReadString(json, ref pos);
                        if (!names.Add(name))
                        {
                            throw Error($"member \"{name.ForMessage().Trim('"')}\" is repeated", namePosition);
                        }
                        SkipWhiteSpace(json, ref pos);
                        if (pos >= json.Length || json[pos] != ':')
                        {
                            throw Error("\":\" expected", pos);
                        }
                        pos++;
                        value.Members.Add(new KeyValuePair<string, JsonValue>(name, Read(json, ref pos, depth + 1, ref count)));
                        SkipWhiteSpace(json, ref pos);
                        if (pos < json.Length && json[pos] == ',')
                        {
                            pos++;
                            continue;
                        }
                        if (pos < json.Length && json[pos] == '}')
                        {
                            pos++;
                            return value;
                        }
                        throw Error("\",\" or \"}\" expected", pos);
                    }

                case '[':
                    value.Kind = Kinds.Array;
                    pos++;
                    SkipWhiteSpace(json, ref pos);
                    if (pos < json.Length && json[pos] == ']')
                    {
                        pos++;
                        return value;
                    }
                    while (true)
                    {
                        value.Items.Add(Read(json, ref pos, depth + 1, ref count));
                        SkipWhiteSpace(json, ref pos);
                        if (pos < json.Length && json[pos] == ',')
                        {
                            pos++;
                            continue;
                        }
                        if (pos < json.Length && json[pos] == ']')
                        {
                            pos++;
                            return value;
                        }
                        throw Error("\",\" or \"]\" expected", pos);
                    }

                case '"':
                    value.Kind = Kinds.String;
                    value.Text = ReadString(json, ref pos);
                    return value;

                default:
                    if (Word(json, ref pos, "true")) value.Kind = Kinds.True;
                    else if (Word(json, ref pos, "false")) value.Kind = Kinds.False;
                    else if (Word(json, ref pos, "null")) value.Kind = Kinds.Null;
                    else if (c == '-' || (c >= '0' && c <= '9'))
                    {
                        value.Kind = Kinds.Number;
                        value.Text = ReadNumber(json, ref pos);
                    }
                    else
                    {
                        throw Error("a value expected", pos);
                    }
                    return value;
            }
        }

        private static bool Word(string json, ref int pos, string word)
        {
            if (string.CompareOrdinal(json, pos, word, 0, word.Length) != 0)
            {
                return false;
            }
            pos += word.Length;
            return true;
        }

        /// <summary>RFC 8259 6: [-] int [frac] [exp], without leading zeros.</summary>
        private static string ReadNumber(string json, ref int pos)
        {
            int start = pos;
            if (json[pos] == '-') pos++;
            int digits = pos;
            while (pos < json.Length && json[pos] >= '0' && json[pos] <= '9') pos++;
            if (pos == digits || (json[digits] == '0' && pos - digits > 1))
            {
                throw Error("invalid number", start);
            }
            if (pos < json.Length && json[pos] == '.')
            {
                int fraction = ++pos;
                while (pos < json.Length && json[pos] >= '0' && json[pos] <= '9') pos++;
                if (pos == fraction) throw Error("invalid number", start);
            }
            if (pos < json.Length && json[pos] is 'e' or 'E')
            {
                pos++;
                if (pos < json.Length && json[pos] is '+' or '-') pos++;
                int exponent = pos;
                while (pos < json.Length && json[pos] >= '0' && json[pos] <= '9') pos++;
                if (pos == exponent) throw Error("invalid number", start);
            }
            return json.Substring(start, pos - start);
        }

        /// <summary>
        /// The number written with digits alone (no sign, no spaces) in a part of a text, in base 10 or 16.
        /// </summary>
        internal static bool TryNumber(string text, int start, int count, int numberBase, out int value)
        {
            value = 0;
            if (count <= 0 || count > 7)
            {
                return false;
            }
            for (int i = start; i < start + count; i++)
            {
                char c = text[i];
                int digit = c >= '0' && c <= '9' ? c - '0'
                    : c >= 'a' && c <= 'f' ? c - 'a' + 10
                    : c >= 'A' && c <= 'F' ? c - 'A' + 10
                    : 16;
                if (digit >= numberBase)
                {
                    return false;
                }
                value = value * numberBase + digit;
            }
            return true;
        }

        private static string ReadString(string json, ref int pos)
        {
            int start = pos++;
            var sb = new StringBuilder();
            while (true)
            {
                if (pos >= json.Length)
                {
                    throw Error("string not closed", start);
                }
                char c = json[pos++];
                if (c == '"')
                {
                    return sb.ToString();
                }
                if (c < 0x20)
                {
                    throw Error("control character in a string", pos - 1);
                }
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (pos >= json.Length)
                {
                    throw Error("string not closed", start);
                }
                char escape = json[pos++];
                switch (escape)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (pos + 4 > json.Length || !TryNumber(json, pos, 4, 16, out int unit))
                        {
                            throw Error("invalid \\u escape", pos - 2);
                        }
                        sb.Append((char)unit);
                        pos += 4;
                        break;
                    default:
                        throw Error("invalid escape", pos - 2);
                }
            }
        }

        // ---------------------------------------------------------------
        // Writer.
        // ---------------------------------------------------------------

        internal sealed class Writer(bool indented)
        {
            private readonly StringBuilder sb = new();
            private int level;

            public override string ToString() => sb.ToString();

            public void Raw(string text) => sb.Append(text);

            public void String(string text)
            {
                sb.Append('"');
                foreach (char c in text)
                {
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
                sb.Append('"');
            }

            public void Open(char bracket)
            {
                sb.Append(bracket);
                level++;
            }

            /// <summary>Before each member or item: the separator, and the line break when indented.</summary>
            public void Next(bool first)
            {
                if (!first) sb.Append(',');
                NewLine();
            }

            public void Name(string name)
            {
                String(name);
                sb.Append(indented ? ": " : ":");
            }

            public void Close(char bracket, bool empty)
            {
                level--;
                if (!empty) NewLine();
                sb.Append(bracket);
            }

            private void NewLine()
            {
                if (!indented) return;
                sb.Append('\n').Append(' ', level * 2);
            }
        }
    }

    public sealed partial class Asn1Schema
    {
        // ---------------------------------------------------------------
        // JSON Encoding Rules (X.697).
        // ---------------------------------------------------------------

        // CA1822 asks for a static method: it is part of the public API of a schema, beside FromJson,
        // ToXml and Encode, and stays a method of the schema.
#pragma warning disable CA1822
        /// <summary>
        /// The value as JSON, with the JSON Encoding Rules (JER, X.697).
        /// </summary>
        /// <remarks>
        /// <para>
        /// SEQUENCE and SET are objects (absent components and those with their DEFAULT value are left
        /// out), SEQUENCE OF and SET OF arrays, CHOICE an object with one member, the alternative.
        /// BOOLEAN, INTEGER and REAL are JSON values (infinities, NaN and minus zero the strings "INF",
        /// "-INF", "NaN", "-0"), NULL is null, ENUMERATED the name of the item, OBJECT IDENTIFIER and the
        /// time types their text, OCTET STRING a string of hexadecimal digits, BIT STRING the same when
        /// its size is fixed by a constraint, otherwise an object with "value" and "length" (in bits).
        /// </para>
        /// <para>
        /// A value whose type the schema doesn't give (ANY, open types, alternatives and components of a
        /// later version) has no JSON form in X.697 without its type: an ANY decoded with a definedBy
        /// table is written as its value, any other as the hexadecimal digits of its BER encoding;
        /// components of a later version are left out.
        /// </para>
        /// </remarks>
        /// <param name="element">A decoded value.</param>
        /// <param name="indented">Line breaks and two spaces per level, for people; otherwise no white space.</param>
        public string ToJson(Asn1Element element, bool indented = false)
        {
            _ = element ?? throw new ArgumentNullException(nameof(element));
            try
            {
                return WriteJson(element, indented);
            }
            catch (ArgumentException ex)
            {
                // The values came from the data: one that can't be written is an error of the data.
                throw new Asn1ParseException(ex.Message, ex);
            }
        }
#pragma warning restore CA1822

        private static string WriteJson(Asn1Element element, bool indented)
        {
            var writer = new JsonValue.Writer(indented);
            WriteJson(writer, element, element.Type);
            return writer.ToString();
        }

        /// <summary>
        /// A value of the given type as JSON: the value is given as for Encode.
        /// </summary>
        public string ToJson(string typeName, object? value, bool indented = false) =>
            ToJson(GetType(typeName), value, indented);

        /// <summary>
        /// A value of the given type as JSON: the value is given as for Encode.
        /// </summary>
        public string ToJson(Asn1Type type, object? value, bool indented = false) =>
            WriteJson(Decode(ToNode(type, value), type, null, null), indented);

        /// <summary>
        /// Reads JSON written with the JSON Encoding Rules as a value of the given type.
        /// </summary>
        /// <param name="options">CheckConstraints checks the constraints of the schema.</param>
        /// <exception cref="Asn1ParseException">The text is not JSON, or not a value of the type.</exception>
        public Asn1Element FromJson(string json, string typeName, DecodeOptions options = DecodeOptions.None) =>
            FromJson(json, GetType(typeName), options);

        /// <summary>
        /// Reads JSON written with the JSON Encoding Rules as a value of the given type.
        /// </summary>
        public Asn1Element FromJson(string json, Asn1Type type, DecodeOptions options = DecodeOptions.None)
        {
            _ = json ?? throw new ArgumentNullException(nameof(json));
            _ = type ?? throw new ArgumentNullException(nameof(type));
            string name = type.Name ?? type.ToString();
            object? value;
            reading = [];
            try
            {
                value = JsonToValue(JsonValue.Parse(json), type, name);
            }
            finally
            {
                reading = null;
            }
            Node node;
            try
            {
                node = ToNode(type, value);
            }
            catch (ArgumentException ex)
            {
                // The values came from the text: an invalid one is an error of the data.
                throw new Asn1ParseException($"Invalid JSON value: {ex.Message}", ex);
            }
            return Decode(node, type, null, null, options.HasFlag(DecodeOptions.CheckConstraints));
        }

        private static string HexOf(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes)
            {
                sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>
        /// The number of bits of a BIT STRING whose size a constraint fixes, "(SIZE (n))", written at the
        /// position or at a type it refers to: such a value is a plain string of digits in JER.
        /// </summary>
        private static int? FixedBitSize(Asn1Type? type)
        {
            for (int guard = 0; type != null && guard < 1000; guard++)
            {
                var text = type.Constraint?.Replace(" ", "");
                if (text != null && text.StartsWith("(SIZE(", StringComparison.Ordinal) && text.EndsWith("))", StringComparison.Ordinal) &&
                    JsonValue.TryNumber(text, 6, text.Length - 8, 10, out int size))
                {
                    return size;
                }
                type = type.Kind == Asn1TypeKind.Reference ? type.Target : null;
            }
            return null;
        }

        private static void WriteJson(JsonValue.Writer w, Asn1Element e, Asn1Type position)
        {
            switch (e.Kind)
            {
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                {
                    w.Open('{');
                    bool first = true;
                    foreach (var field in e.Fields)
                    {
                        if (field.IsDefault) continue;
                        w.Next(first);
                        first = false;
                        w.Name(field.Name);
                        WriteJson(w, field, field.Type);
                    }
                    w.Close('}', first);
                    break;
                }
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                {
                    w.Open('[');
                    bool first = true;
                    foreach (var item in e.Items)
                    {
                        w.Next(first);
                        first = false;
                        WriteJson(w, item, item.Type);
                    }
                    w.Close(']', first);
                    break;
                }
                case Asn1TypeKind.Choice when e.Choice != null && e.Chosen != null:
                    w.Open('{');
                    w.Next(true);
                    w.Name(e.Choice);
                    WriteJson(w, e.Chosen, e.Chosen.Type);
                    w.Close('}', false);
                    break;
                case Asn1TypeKind.Boolean:
                    w.Raw(e.Boolean ? "true" : "false");
                    break;
                case Asn1TypeKind.Integer:
                    w.Raw(e.IntegerText());
                    break;
                case Asn1TypeKind.Enumerated:
                    // The name of the item; an item of a later version has none: its number.
                    if (e.NamedValue != null) w.String(e.NamedValue);
                    else w.Raw(e.IntegerText());
                    break;
                case Asn1TypeKind.Null:
                    w.Raw("null");
                    break;
                case Asn1TypeKind.Real:
                {
                    double real = e.Real;
                    if (double.IsNaN(real)) w.String("NaN");
                    else if (double.IsPositiveInfinity(real)) w.String("INF");
                    else if (double.IsNegativeInfinity(real)) w.String("-INF");
                    else if (real == 0 && BitConverter.DoubleToInt64Bits(real) < 0) w.String("-0");
                    else w.Raw(Asn1RealText.Of(real));
                    break;
                }
                case Asn1TypeKind.BitString:
                {
                    var bits = e.Bits;
                    if (FixedBitSize(position) == bits.Length)
                    {
                        w.String(HexOf(bits.Bytes));
                    }
                    else
                    {
                        w.Open('{');
                        w.Next(true);
                        w.Name("value");
                        w.String(HexOf(bits.Bytes));
                        w.Next(false);
                        w.Name("length");
                        w.Raw(bits.Length.ToString(CultureInfo.InvariantCulture));
                        w.Close('}', false);
                    }
                    break;
                }
                case Asn1TypeKind.OctetString when e.DefinedValue != null:
                    // OCTET STRING (CONTAINING Type): the value in it (X.697 24.2).
                    WriteJson(w, e.DefinedValue, e.DefinedValue.Type);
                    break;
                case Asn1TypeKind.OctetString:
                    w.String(HexOf(e.Bytes));
                    break;
                case Asn1TypeKind.ObjectIdentifier:
                case Asn1TypeKind.RelativeOid:
                    w.String(e.ObjectIdentifier);
                    break;
                case Asn1TypeKind.CharacterString:
                case Asn1TypeKind.Time:
                    w.String(e.Text);
                    break;
                case Asn1TypeKind.Any or Asn1TypeKind.OpenType when e.DefinedValue != null:
                    WriteJson(w, e.DefinedValue, e.DefinedValue.Type);
                    break;
                default:
                    // No type to write it with: the BER encoding of the value, as hexadecimal digits.
                    var node = e.Kind == Asn1TypeKind.Choice ? e.Chosen?.Value as Node : e.Value as Node ?? e.Node;
                    w.String(node == null ? "" : HexOf(Encoder.Encode(node, EncodingRules.Ber)));
                    break;
            }
        }

        private static Asn1ParseException JsonError(string path, string expected, JsonValue found) =>
            new($"{path}: {expected} expected, found {found.Describe()} (position {found.Position}).");

        private static byte[] BytesOf(string hex, string path, JsonValue at)
        {
            if (hex.Length % 2 != 0)
            {
                throw new Asn1ParseException($"{path}: an even number of hexadecimal digits expected (position {at.Position}).");
            }
            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                if (!JsonValue.TryNumber(hex, i * 2, 2, 16, out int octet))
                {
                    throw new Asn1ParseException($"{path}: hexadecimal digits expected (position {at.Position}).");
                }
                bytes[i] = (byte)octet;
            }
            return bytes;
        }

        /// <summary>
        /// The value Encode takes for the type, from its JSON form.
        /// </summary>
        private object? JsonToValue(JsonValue json, Asn1Type position, string path)
        {
            Asn1Type? t = position;
            for (int guard = 0; t != null && t.Kind == Asn1TypeKind.Reference; guard++)
            {
                if (guard > 1000) throw new Asn1ParseException($"{path}: references loop.");
                t = t.Target;
            }

            switch (t?.Kind)
            {
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                {
                    if (json.Kind != JsonValue.Kinds.Object) throw JsonError(path, "an object", json);
                    var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
                    reading!.Add(new KeyValuePair<Asn1Type, IReadOnlyDictionary<string, object?>>(t, fields));
                    List<KeyValuePair<Asn1Component, JsonValue>>? fromTable = null;
                    foreach (var member in json.Members)
                    {
                        var component = t.Components.FirstOrDefault(c => c.Name == member.Key);
                        if (component == null)
                        {
                            // A component of a later version of an extensible type: nothing to read it with.
                            if (t.IsExtensible) continue;
                            throw new Asn1ParseException($"{path}: {member.Key.ForMessage()} is not a component of {t} (position {member.Value.Position}).");
                        }
                        if (TableOfComponent(component.Type, out _) != null)
                        {
                            // Its type is said by another component: read after the others.
                            (fromTable ??= []).Add(new KeyValuePair<Asn1Component, JsonValue>(component, member.Value));
                            continue;
                        }
                        fields[component.Name] = JsonToValue(member.Value, component.Type, $"{path}.{component.Name}");
                    }
                    foreach (var pending in fromTable ?? [])
                    {
                        var component = pending.Key;
                        var member = pending.Value;
                        var open = TableOfComponent(component.Type, out var shape)!;
                        var found = TypeFromTable(open, reference => IdentifyIn(reading, reference), out _);
                        string memberPath = $"{path}.{component.Name}";
                        if (shape == TableShape.Items && found != null && member.Kind == JsonValue.Kinds.Array)
                        {
                            var elementType = component.Type.Resolve()!.ElementType!;
                            fields[component.Name] = member.Items
                                .Select((item, i) => JsonOfFound(item, found, elementType, $"{memberPath}[{i}]", contents: false))
                                .ToList();
                        }
                        else
                        {
                            fields[component.Name] = JsonOfFound(
                                member, shape == TableShape.Items ? null : found, component.Type, memberPath, shape == TableShape.Contents);
                        }
                    }
                    reading.RemoveAt(reading.Count - 1);
                    return fields;
                }
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                {
                    if (json.Kind != JsonValue.Kinds.Array) throw JsonError(path, "an array", json);
                    var items = new List<object?>(json.Items.Count);
                    for (int i = 0; i < json.Items.Count; i++)
                    {
                        items.Add(JsonToValue(json.Items[i], t.ElementType!, $"{path}[{i}]"));
                    }
                    return items;
                }
                case Asn1TypeKind.Choice:
                {
                    if (json.Kind != JsonValue.Kinds.Object || json.Members.Count != 1)
                    {
                        throw JsonError(path, "an object with one member, the alternative,", json);
                    }
                    var member = json.Members[0];
                    var alternative = t.Components.FirstOrDefault(c => c.Name == member.Key)
                        ?? throw new Asn1ParseException($"{path}: {member.Key.ForMessage()} is not an alternative of {t} (position {member.Value.Position}).");
                    return new Asn1Choice(alternative.Name, JsonToValue(member.Value, alternative.Type, $"{path}.{alternative.Name}"));
                }
                case Asn1TypeKind.Boolean:
                    return json.Kind switch
                    {
                        JsonValue.Kinds.True => true,
                        JsonValue.Kinds.False => false,
                        _ => throw JsonError(path, "true or false", json),
                    };
                case Asn1TypeKind.Integer:
                    return IntegerOf(json, path);
                case Asn1TypeKind.Enumerated:
                    // The name of an item; a number for an item of a later version.
                    return json.Kind switch
                    {
                        JsonValue.Kinds.String => json.Text,
                        JsonValue.Kinds.Number => IntegerOf(json, path),
                        _ => throw JsonError(path, "the name of an item", json),
                    };
                case Asn1TypeKind.Null:
                    return json.Kind == JsonValue.Kinds.Null ? Asn1Null.Value : throw JsonError(path, "null", json);
                case Asn1TypeKind.Real:
                    switch (json.Kind)
                    {
                        case JsonValue.Kinds.Number
                            when double.TryParse(json.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real):
                            return Asn1RealText.Read(json.Text, real);
                        case JsonValue.Kinds.String when json.Text == "INF": return double.PositiveInfinity;
                        case JsonValue.Kinds.String when json.Text == "-INF": return double.NegativeInfinity;
                        case JsonValue.Kinds.String when json.Text is "NaN" or "NAN": return double.NaN;
                        case JsonValue.Kinds.String when json.Text == "-0": return -0.0;
                        default: throw JsonError(path, "a number, \"INF\", \"-INF\", \"NaN\" or \"-0\"", json);
                    }
                case Asn1TypeKind.BitString:
                {
                    if (json.Kind == JsonValue.Kinds.String)
                    {
                        // The size is fixed by a constraint; without one, every digit counts.
                        var bytes = BytesOf(json.Text, path, json);
                        return BitsOf(bytes, FixedBitSize(position) ?? bytes.Length * 8, path, json);
                    }
                    var value = json.Kind == JsonValue.Kinds.Object ? json.Members.FirstOrDefault(m => m.Key == "value").Value : null;
                    var length = json.Kind == JsonValue.Kinds.Object ? json.Members.FirstOrDefault(m => m.Key == "length").Value : null;
                    if (value?.Kind != JsonValue.Kinds.String || length?.Kind != JsonValue.Kinds.Number || json.Members.Count != 2 ||
                        !int.TryParse(length.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int bitLength))
                    {
                        throw JsonError(path, "hexadecimal digits, or an object with \"value\" and \"length\",", json);
                    }
                    return BitsOf(BytesOf(value.Text, path, value), bitLength, path, json);
                }
                case Asn1TypeKind.OctetString when containedLevels < MaxContainedLevels && PlainContained(position) is Asn1Type inside &&
                    (json.Kind != JsonValue.Kinds.String || JsonIsString(inside)):
                    // OCTET STRING (CONTAINING Type): the value in it. A type can be the contents of
                    // itself: after the levels decoding reads, the value is the octets.
                    containedLevels++;
                    try
                    {
                        return Encoder.Encode(NodeFromText(inside, JsonToValue(json, inside, path), path, "JSON"), EncodingRules.Der);
                    }
                    finally
                    {
                        containedLevels--;
                    }
                case Asn1TypeKind.OctetString:
                    return json.Kind == JsonValue.Kinds.String ? BytesOf(json.Text, path, json) : throw JsonError(path, "hexadecimal digits", json);
                case Asn1TypeKind.ObjectIdentifier:
                case Asn1TypeKind.RelativeOid:
                case Asn1TypeKind.CharacterString:
                case Asn1TypeKind.Time:
                    return json.Kind == JsonValue.Kinds.String ? json.Text : throw JsonError(path, "a string", json);
                default:
                    // ANY, open types, types of modules not given: the BER encoding, as hexadecimal digits.
                    return json.Kind == JsonValue.Kinds.String
                        ? BytesOf(json.Text, path, json)
                        : throw JsonError(path, "the hexadecimal digits of a BER encoding", json);
            }
        }

        /// <summary>
        /// True if a value of the type can be a JSON string: then a string is the value, and can't be
        /// told from the hexadecimal digits of an encoding.
        /// </summary>
        private static bool JsonIsString(Asn1Type type) => type.Resolve()?.Kind is not (
            Asn1TypeKind.Sequence or Asn1TypeKind.Set or Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf or
            Asn1TypeKind.Choice or Asn1TypeKind.Boolean or Asn1TypeKind.Integer or Asn1TypeKind.Null);

        /// <summary>
        /// A value whose type was found in an object set: read with that type. Without one, or for a
        /// string where the type has none, the hexadecimal digits of an encoding, as the position says.
        /// </summary>
        private object? JsonOfFound(JsonValue json, Asn1Type? found, Asn1Type position, string path, bool contents)
        {
            if (found == null || (json.Kind == JsonValue.Kinds.String && !JsonIsString(found)))
            {
                return JsonToValue(json, position, path);
            }
            var node = NodeFromText(found, JsonToValue(json, found, path), path, "JSON");
            return contents ? Encoder.Encode(node, EncodingRules.Der) : node;
        }

        private static BigInteger IntegerOf(JsonValue json, string path)
        {
            // An integer: no fraction, no exponent. At most 4096 digits: parsing is not linear.
            if (json.Kind != JsonValue.Kinds.Number || json.Text.Any(c => c is '.' or 'e' or 'E') || json.Text.Length > Asn1Element.MaxIntegerDigits ||
                !BigInteger.TryParse(json.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                throw JsonError(path, "an integer", json);
            }
            return number;
        }

        private static BitString BitsOf(byte[] bytes, int length, string path, JsonValue at)
        {
            int unused = bytes.Length * 8 - length;
            if (length < 0 || unused < 0 || unused > 7)
            {
                throw new Asn1ParseException($"{path}: {length} bits don't match {bytes.Length} octets (position {at.Position}).");
            }
            return new BitString(bytes, unused);
        }
    }
}
