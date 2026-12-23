/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MiniBer.Schema
{
    public sealed partial class Asn1Schema
    {
        // ---------------------------------------------------------------
        // XML Encoding Rules (X.693, BASIC-XER).
        // ---------------------------------------------------------------

        /// <summary>
        /// The value as XML, with the basic XML Encoding Rules (BASIC-XER, X.693).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The outermost element is named after the type; the components of a SEQUENCE or SET are
        /// elements named after them (absent ones, and those with their DEFAULT value, are left out);
        /// the elements of a SEQUENCE OF or SET OF are named after their type. BOOLEAN, ENUMERATED and
        /// the chosen alternative of a CHOICE are empty or nested elements (&lt;true/&gt;,
        /// &lt;shipped/&gt;, &lt;cash/&gt;); NULL is an empty element; INTEGER and REAL are numbers
        /// (&lt;PLUS-INFINITY/&gt;, &lt;MINUS-INFINITY/&gt;, &lt;NOT-A-NUMBER/&gt; for the special
        /// values); BIT STRING is binary digits, OCTET STRING hexadecimal digits; OBJECT IDENTIFIER,
        /// character strings and time types are text.
        /// </para>
        /// <para>
        /// As for JSON, a value whose type the schema doesn't give (ANY, open types) is written as the
        /// hexadecimal digits of its BER encoding, unless a definedBy table decoded it; components of
        /// a later version are left out. Characters that XML 1.0 can't hold (most control characters)
        /// are not supported in strings: the escapes of X.693 for them are not implemented.
        /// </para>
        /// </remarks>
        /// <param name="element">A decoded value.</param>
        /// <param name="indented">Line breaks and two spaces per level, for people; otherwise no white space.</param>
        /// <exception cref="Asn1ParseException">A value can't be written: a string holds a character that
        /// XML can't, an INTEGER has more than 4096 digits. The element was decoded from data: the error
        /// is of the data.</exception>
        public string ToXml(Asn1Element element, bool indented = false)
        {
            _ = element ?? throw new ArgumentNullException(nameof(element));
            try
            {
                return WriteXml(element, indented);
            }
            catch (ArgumentException ex)
            {
                // The values came from the data: one that can't be written is an error of the data.
                throw new Asn1ParseException(ex.Message, ex);
            }
        }

        private string WriteXml(Asn1Element element, bool indented)
        {
            var sb = new StringBuilder();
            WriteXmlElement(sb, XmlNameOf(element.Type), element, element.Type, indented, 0);
            return sb.ToString();
        }

        /// <summary>
        /// A value of the given type as XML: the value is given as for Encode.
        /// </summary>
        public string ToXml(string typeName, object? value, bool indented = false) =>
            ToXml(GetType(typeName), value, indented);

        /// <summary>
        /// A value of the given type as XML: the value is given as for Encode.
        /// </summary>
        /// <exception cref="ArgumentException">The value is not one of the type, or a string holds a
        /// character that XML can't.</exception>
        public string ToXml(Asn1Type type, object? value, bool indented = false) =>
            WriteXml(Decode(ToNode(type, value), type, null, null), indented);

        /// <summary>
        /// Reads XML written with the basic XML Encoding Rules as a value of the given type.
        /// </summary>
        /// <param name="options">CheckConstraints checks the constraints of the schema.</param>
        /// <exception cref="Asn1ParseException">The text is not XML, or not a value of the type.</exception>
        public Asn1Element FromXml(string xml, string typeName, DecodeOptions options = DecodeOptions.None) =>
            FromXml(xml, GetType(typeName), options);

        /// <summary>
        /// Reads XML written with the basic XML Encoding Rules as a value of the given type.
        /// </summary>
        public Asn1Element FromXml(string xml, Asn1Type type, DecodeOptions options = DecodeOptions.None)
        {
            _ = xml ?? throw new ArgumentNullException(nameof(xml));
            _ = type ?? throw new ArgumentNullException(nameof(type));

            XElement root;
            try
            {
                // No DTD, no external entities: the text is not trusted.
                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true,
                };
                // The limits, before anything is built from the text: an element takes many times the
                // memory of its text, and one inside the other they are read one call inside the other.
                using (var scan = XmlReader.Create(new StringReader(xml), settings))
                {
                    int elements = 0;
                    while (scan.Read())
                    {
                        if (scan.NodeType != XmlNodeType.Element)
                        {
                            continue;
                        }
                        var at = (IXmlLineInfo)scan;
                        // The values nest for 64 levels (the check is where they are read, and says where);
                        // the last can hold an empty element, as <true/>. Nothing is read beyond.
                        if (scan.Depth > JsonValue.MaxDepth)
                        {
                            throw new Asn1ParseException(
                                $"Invalid XML: more than {JsonValue.MaxDepth} levels of nesting (line {at.LineNumber}, position {at.LinePosition}).");
                        }
                        if (++elements > JsonValue.MaxValues)
                        {
                            throw new Asn1ParseException(
                                $"Invalid XML: more than {JsonValue.MaxValues} elements (line {at.LineNumber}, position {at.LinePosition}).");
                        }
                    }
                }
                using var reader = XmlReader.Create(new StringReader(xml), settings);
                root = XDocument.Load(reader, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo).Root
                    ?? throw new Asn1ParseException("Invalid XML: no element.");
            }
            catch (XmlException ex)
            {
                // The message is of the framework, and can name what is in the text.
                throw new Asn1ParseException($"Invalid XML: {ex.Message.Shortened(200)}", ex);
            }

            string name = XmlNameOf(type);
            if (root.Name.LocalName != name)
            {
                throw XmlError(root, name, $"element <{name}> expected, found <{root.Name.LocalName.ForMessage().Trim('"')}>");
            }
            object? value;
            reading = [];
            try
            {
                value = XmlToValue(root, type, name, 1);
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
                throw new Asn1ParseException($"Invalid XML value: {ex.Message}", ex);
            }
            return Decode(node, type, null, null, options.HasFlag(DecodeOptions.CheckConstraints));
        }

        // ---------------------------------------------------------------
        // Names.
        // ---------------------------------------------------------------

        /// <summary>
        /// The element name of a type (X.693 8.1 and X.680 table 5): the name of the type it is or
        /// refers to, or the name of the built-in type, with an underscore for the space.
        /// </summary>
        private static string XmlNameOf(Asn1Component component) => XmlNameOf(component.Name, component.Type);

        /// <summary>
        /// The element name of a component: its name. The one component of a type that has none (1988)
        /// can't be an element without a name: it is named after its type, as a value that stands alone.
        /// </summary>
        private static string XmlNameOf(string name, Asn1Type type) => name.Length > 0 ? name : XmlNameOf(type);

        private static string XmlNameOf(Asn1Type type)
        {
            if (type.Name != null)
            {
                return type.Name;
            }
            if (type.Kind == Asn1TypeKind.Reference && type.ReferenceName != null && type.Target?.Name != null)
            {
                return type.Target.Name;
            }
            var t = type.Kind == Asn1TypeKind.Reference ? type.Resolve() ?? type : type;
            return t.Kind switch
            {
                Asn1TypeKind.Boolean => "BOOLEAN",
                Asn1TypeKind.Integer => "INTEGER",
                Asn1TypeKind.Enumerated => "ENUMERATED",
                Asn1TypeKind.Real => "REAL",
                Asn1TypeKind.Null => "NULL",
                Asn1TypeKind.BitString => "BIT_STRING",
                Asn1TypeKind.OctetString => "OCTET_STRING",
                Asn1TypeKind.ObjectIdentifier => "OBJECT_IDENTIFIER",
                Asn1TypeKind.RelativeOid => "RELATIVE_OID",
                Asn1TypeKind.Sequence => "SEQUENCE",
                Asn1TypeKind.Set => "SET",
                Asn1TypeKind.SequenceOf => "SEQUENCE_OF",
                Asn1TypeKind.SetOf => "SET_OF",
                Asn1TypeKind.Choice => "CHOICE",
                Asn1TypeKind.CharacterString or Asn1TypeKind.Time => t.UniversalType switch
                {
                    UniversalTypes.Utf8String => "UTF8String",
                    UniversalTypes.BmpString => "BMPString",
                    UniversalTypes.UtcTime => "UTCTime",
                    UniversalTypes.Date => "DATE",
                    UniversalTypes.TimeOfDay => "TIME_OF_DAY",
                    UniversalTypes.DateTime => "DATE_TIME",
                    UniversalTypes.Duration => "DURATION",
                    UniversalTypes.Time => "TIME",
                    UniversalTypes other => other.ToString(),
                    null => "STRING",
                },
                Asn1TypeKind.Any => "ANY",
                _ => "OPEN_TYPE",
            };
        }

        /// <summary>
        /// X.693 8.3.2: in a SEQUENCE OF or SET OF, a BOOLEAN, an ENUMERATED, a NULL and a CHOICE have no
        /// element of their own: their value already is one (true, an item, NULL, the alternative).
        /// </summary>
        private static bool XmlItemIsItsOwnElement(Asn1Type? itemType) =>
            itemType?.Resolve()?.Kind is Asn1TypeKind.Boolean or Asn1TypeKind.Enumerated or Asn1TypeKind.Null or Asn1TypeKind.Choice;

        // ---------------------------------------------------------------
        // Writer.
        // ---------------------------------------------------------------

        private static void XmlText(StringBuilder sb, string text)
        {
            foreach (char c in text)
            {
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    // Kept as they are by a reader only if written this way.
                    case '\r': sb.Append("&#13;"); break;
                    default:
                        if (c < 0x20 && c != '\t' && c != '\n' || c == 0xFFFE || c == 0xFFFF)
                        {
                            throw new ArgumentException($"Character U+{(int)c:X4} can't be written in XML.");
                        }
                        sb.Append(c);
                        break;
                }
            }
        }

        private static void XmlIndent(StringBuilder sb, bool indented, int level)
        {
            if (indented)
            {
                sb.Append('\n').Append(' ', level * 2);
            }
        }

        /// <summary>
        /// &lt;name&gt;value&lt;/name&gt;, or &lt;name/&gt; for a value without contents.
        /// </summary>
        private void WriteXmlElement(StringBuilder sb, string name, Asn1Element e, Asn1Type position, bool indented, int level)
        {
            int start = sb.Length;
            sb.Append('<').Append(name).Append('>');
            int contents = sb.Length;
            bool nested = WriteXmlValue(sb, e, position, indented, level + 1);
            if (sb.Length == contents)
            {
                sb.Length = start;
                sb.Append('<').Append(name).Append("/>");
                return;
            }
            if (nested)
            {
                XmlIndent(sb, indented, level);
            }
            sb.Append("</").Append(name).Append('>');
        }

        /// <summary>
        /// The contents of an element. True if they are elements on lines of their own.
        /// </summary>
        private bool WriteXmlValue(StringBuilder sb, Asn1Element e, Asn1Type position, bool indented, int level)
        {
            switch (e.Kind)
            {
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                {
                    bool any = false;
                    foreach (var field in e.Fields)
                    {
                        if (field.IsDefault) continue;
                        XmlIndent(sb, indented, level);
                        WriteXmlElement(sb, XmlNameOf(field.Name, field.Type), field, field.Type, indented, level);
                        any = true;
                    }
                    return any;
                }
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                {
                    var list = e.Definition;
                    bool own = XmlItemIsItsOwnElement(list?.ElementType);
                    string? itemName = list?.ElementName;
                    foreach (var item in e.Items)
                    {
                        // The alternative of a CHOICE starts its own line.
                        if (!(own && item.Kind == Asn1TypeKind.Choice))
                        {
                            XmlIndent(sb, indented, level);
                        }
                        if (own && item.Kind == Asn1TypeKind.Null)
                        {
                            sb.Append("<NULL/>"); // alone, a NULL has no contents to stand for it
                        }
                        else if (own)
                        {
                            WriteXmlValue(sb, item, item.Type, indented, level);
                        }
                        else
                        {
                            WriteXmlElement(sb, itemName ?? XmlNameOf(item.Type), item, item.Type, indented, level);
                        }
                    }
                    return e.Items.Count > 0;
                }
                case Asn1TypeKind.Choice when e.Choice != null && e.Chosen != null:
                    XmlIndent(sb, indented, level);
                    WriteXmlElement(sb, XmlNameOf(e.Choice, e.Chosen.Type), e.Chosen, e.Chosen.Type, indented, level);
                    return true;
                case Asn1TypeKind.Boolean:
                    sb.Append(e.Boolean ? "<true/>" : "<false/>");
                    return false;
                case Asn1TypeKind.Integer:
                    // A named number, as an empty element (X.680 19.9); any other value as a number.
                    if (e.NamedValue != null) sb.Append('<').Append(e.NamedValue).Append("/>");
                    else sb.Append(e.IntegerText());
                    return false;
                case Asn1TypeKind.Enumerated:
                    // The item, as an empty element; an item of a later version has no name: its number.
                    if (e.NamedValue != null) sb.Append('<').Append(e.NamedValue).Append("/>");
                    else sb.Append(e.IntegerText());
                    return false;
                case Asn1TypeKind.Null:
                    return false;
                case Asn1TypeKind.Real:
                {
                    double real = e.Real;
                    if (double.IsNaN(real)) sb.Append("<NOT-A-NUMBER/>");
                    else if (double.IsPositiveInfinity(real)) sb.Append("<PLUS-INFINITY/>");
                    else if (double.IsNegativeInfinity(real)) sb.Append("<MINUS-INFINITY/>");
                    else if (real == 0 && BitConverter.DoubleToInt64Bits(real) < 0) sb.Append("-0");
                    else sb.Append(Asn1RealText.Of(real));
                    return false;
                }
                case Asn1TypeKind.BitString:
                    sb.Append(e.Bits.ToString());
                    return false;
                case Asn1TypeKind.OctetString when e.DefinedValue != null:
                    // OCTET STRING (CONTAINING Type): the value in it, as an element.
                    XmlIndent(sb, indented, level);
                    WriteXmlElement(sb, XmlNameOf(e.DefinedValue.Type), e.DefinedValue, e.DefinedValue.Type, indented, level);
                    return true;
                case Asn1TypeKind.OctetString:
                    sb.Append(HexOf(e.Bytes));
                    return false;
                case Asn1TypeKind.ObjectIdentifier:
                case Asn1TypeKind.RelativeOid:
                    sb.Append(e.ObjectIdentifier);
                    return false;
                case Asn1TypeKind.CharacterString:
                case Asn1TypeKind.Time:
                    XmlText(sb, e.Text);
                    return false;
                case Asn1TypeKind.Any or Asn1TypeKind.OpenType when e.DefinedValue != null:
                    XmlIndent(sb, indented, level);
                    WriteXmlElement(sb, XmlNameOf(e.DefinedValue.Type), e.DefinedValue, e.DefinedValue.Type, indented, level);
                    return true;
                default:
                    // No type to write it with: the BER encoding of the value, as hexadecimal digits.
                    var node = e.Kind == Asn1TypeKind.Choice ? e.Chosen?.Value as Node : e.Value as Node ?? e.Node;
                    sb.Append(node == null ? "" : HexOf(Encoder.Encode(node, EncodingRules.Ber)));
                    return false;
            }
        }

        // ---------------------------------------------------------------
        // Reader.
        // ---------------------------------------------------------------

        private static Asn1ParseException XmlError(XObject at, string path, string message)
        {
            var info = (IXmlLineInfo)at;
            return new Asn1ParseException(info.HasLineInfo()
                ? $"{path}: {message} (line {info.LineNumber}, position {info.LinePosition})."
                : $"{path}: {message}.");
        }

        /// <summary>The text of an element that holds no elements, without the white space around it.</summary>
        private static string XmlTextOf(XElement element, string path, string what)
        {
            if (element.HasElements)
            {
                throw XmlError(element, path, $"{what} expected, found elements");
            }
            return element.Value.Trim();
        }

        /// <summary>The single element inside an element, or null if it holds only text.</summary>
        private static XElement? XmlOnlyChild(XElement element, string path)
        {
            XElement? only = null;
            foreach (var child in element.Elements())
            {
                if (only != null)
                {
                    throw XmlError(child, path, "one element expected, found more");
                }
                only = child;
            }
            if (only != null && element.Nodes().OfType<XText>().Any(t => t.Value.Trim().Length > 0))
            {
                throw XmlError(element, path, "an element or text expected, found both");
            }
            return only;
        }

        private static byte[] XmlHex(XElement element, string path)
        {
            // The digits, without the white space among them: in one pass over the text.
            string text = XmlTextOf(element, path, "hexadecimal digits");
            var bytes = new byte[text.Length / 2];
            int digits = 0;
            int high = 0;
            bool valid = true;
            foreach (char c in text)
            {
                if (char.IsWhiteSpace(c))
                {
                    continue;
                }
                int digit = c >= '0' && c <= '9' ? c - '0'
                    : c >= 'A' && c <= 'F' ? c - 'A' + 10
                    : c >= 'a' && c <= 'f' ? c - 'a' + 10
                    : -1;
                valid &= digit >= 0;
                if (digits % 2 == 0) high = digit;
                else bytes[digits / 2] = (byte)((high << 4) | (digit & 0xF));
                digits++;
            }
            if (digits % 2 != 0)
            {
                throw XmlError(element, path, "an even number of hexadecimal digits expected");
            }
            if (!valid)
            {
                throw XmlError(element, path, "hexadecimal digits expected");
            }
            if (bytes.Length != digits / 2) Array.Resize(ref bytes, digits / 2);
            return bytes;
        }

        private static BigInteger XmlInteger(XElement element, string text, string path)
        {
            // At most 4096 digits: parsing is not linear.
            if (text.Length == 0 || text.Length > Asn1Element.MaxIntegerDigits ||
                !BigInteger.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                throw XmlError(element, path, "an integer expected");
            }
            return number;
        }

        /// <summary>
        /// The value Encode takes for the type, from the contents of its element.
        /// </summary>
        private object? XmlToValue(XElement element, Asn1Type position, string path, int depth)
        {
            if (depth > JsonValue.MaxDepth)
            {
                throw XmlError(element, path, $"more than {JsonValue.MaxDepth} levels of nesting");
            }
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
                    var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
                    reading!.Add(new KeyValuePair<Asn1Type, IReadOnlyDictionary<string, object?>>(t, fields));
                    List<KeyValuePair<Asn1Component, XElement>>? fromTable = null;
                    foreach (var child in element.Elements())
                    {
                        string name = child.Name.LocalName;
                        var component = t.Components.FirstOrDefault(c => XmlNameOf(c) == name);
                        if (component == null)
                        {
                            // A component of a later version of an extensible type: nothing to read it with.
                            if (t.IsExtensible) continue;
                            throw XmlError(child, path, $"<{name.ForMessage().Trim('"')}> is not a component of {t}");
                        }
                        if (fields.ContainsKey(component.Name) || fromTable?.Any(f => f.Key == component) == true)
                        {
                            throw XmlError(child, path, $"<{name}> is repeated");
                        }
                        if (TableOfComponent(component.Type, out _) != null)
                        {
                            // Its type is said by another component: read after the others.
                            (fromTable ??= []).Add(new KeyValuePair<Asn1Component, XElement>(component, child));
                            continue;
                        }
                        fields[component.Name] = XmlToValue(child, component.Type, $"{path}.{name}", depth + 1);
                    }
                    foreach (var pending in fromTable ?? [])
                    {
                        var component = pending.Key;
                        var child = pending.Value;
                        var open = TableOfComponent(component.Type, out var shape)!;
                        var found = TypeFromTable(open, reference => IdentifyIn(reading, reference), out _);
                        string childPath = $"{path}.{component.Name}";
                        if (shape == TableShape.Items && found != null)
                        {
                            var elementType = component.Type.Resolve()!.ElementType!;
                            fields[component.Name] = child.Elements()
                                .Select((item, i) => XmlOfFound(item, found, elementType, $"{childPath}[{i}]", depth + 2, contents: false))
                                .ToList();
                        }
                        else
                        {
                            fields[component.Name] = XmlOfFound(
                                child, shape == TableShape.Items ? null : found, component.Type, childPath, depth + 1, shape == TableShape.Contents);
                        }
                    }
                    reading.RemoveAt(reading.Count - 1);
                    return fields;
                }
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                {
                    bool own = XmlItemIsItsOwnElement(t.ElementType);
                    var items = new List<object?>();
                    foreach (var child in element.Elements())
                    {
                        string itemPath = $"{path}[{items.Count}]";
                        items.Add(own
                            ? XmlItemToValue(child, t.ElementType!, itemPath, depth + 1)
                            : XmlToValue(child, t.ElementType!, itemPath, depth + 1));
                    }
                    return items;
                }
                case Asn1TypeKind.Choice:
                {
                    var chosen = XmlOnlyChild(element, path) ?? throw XmlError(element, path, "the element of an alternative expected");
                    return XmlItemToValue(chosen, t, path, depth);
                }
                case Asn1TypeKind.Boolean:
                {
                    // <true/> and <false/>; the text "true" and "false" of later editions is read too.
                    string word = XmlOnlyChild(element, path)?.Name.LocalName ?? element.Value.Trim();
                    return word switch
                    {
                        "true" or "1" => true,
                        "false" or "0" => false,
                        _ => throw XmlError(element, path, "<true/> or <false/> expected"),
                    };
                }
                case Asn1TypeKind.Integer:
                {
                    // A number, or the name of a named number as an empty element.
                    var named = XmlOnlyChild(element, path);
                    return named != null ? named.Name.LocalName : XmlInteger(element, element.Value.Trim(), path);
                }
                case Asn1TypeKind.Enumerated:
                {
                    // The item as an empty element, or as text; a number for an item of a later version.
                    string item = XmlOnlyChild(element, path)?.Name.LocalName ?? element.Value.Trim();
                    return item.Length > 0 && ((item[0] >= '0' && item[0] <= '9') || item[0] == '-') ? XmlInteger(element, item, path) : item;
                }
                case Asn1TypeKind.Null:
                    // Empty; <NULL/> inside it is read too.
                    if (element.Value.Trim().Length > 0 || element.Elements().Any(c => c.Name.LocalName != "NULL"))
                    {
                        throw XmlError(element, path, "an empty element expected");
                    }
                    return Asn1Null.Value;
                case Asn1TypeKind.Real:
                {
                    string real = XmlOnlyChild(element, path)?.Name.LocalName ?? element.Value.Trim();
                    switch (real)
                    {
                        case "PLUS-INFINITY" or "INF": return double.PositiveInfinity;
                        case "MINUS-INFINITY" or "-INF": return double.NegativeInfinity;
                        case "NOT-A-NUMBER" or "NaN": return double.NaN;
                        case "-0": return -0.0;
                    }
                    return real.Length <= 400 && double.TryParse(real, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                        ? Asn1RealText.Read(real, number)
                        : throw XmlError(element, path, "a number expected");
                }
                case Asn1TypeKind.BitString:
                {
                    if (element.HasElements)
                    {
                        // Named bits, as empty elements: the bits that are set.
                        return element.Elements().Select(c => c.Name.LocalName).ToList();
                    }
                    var bits = new List<bool>();
                    foreach (char c in element.Value)
                    {
                        if (char.IsWhiteSpace(c)) continue;
                        if (c != '0' && c != '1') throw XmlError(element, path, "binary digits expected");
                        bits.Add(c == '1');
                    }
                    var bytes = new byte[(bits.Count + 7) / 8];
                    for (int i = 0; i < bits.Count; i++)
                    {
                        if (bits[i]) bytes[i / 8] |= (byte)(0x80 >> (i % 8));
                    }
                    return new BitString(bytes, bytes.Length * 8 - bits.Count);
                }
                case Asn1TypeKind.OctetString when element.HasElements && PlainContained(position) is Asn1Type inside:
                    // OCTET STRING (CONTAINING Type): the value in it, as an element.
                    return XmlOfFound(element, inside, position, path, depth, contents: true);
                case Asn1TypeKind.OctetString:
                    return XmlHex(element, path);
                case Asn1TypeKind.ObjectIdentifier:
                case Asn1TypeKind.RelativeOid:
                case Asn1TypeKind.Time:
                    return XmlTextOf(element, path, "text");
                case Asn1TypeKind.CharacterString:
                    // Every character counts, white space included.
                    return element.HasElements ? throw XmlError(element, path, "text expected, found elements") : element.Value;
                default:
                    // ANY, open types, types of modules not given: the BER encoding, as hexadecimal digits.
                    return XmlHex(element, path);
            }
        }

        /// <summary>
        /// A value whose type was found: the element inside, read with that type. Without a type, or
        /// with digits in place of an element, the hexadecimal digits of an encoding, as the position says.
        /// </summary>
        private object? XmlOfFound(XElement element, Asn1Type? found, Asn1Type position, string path, int depth, bool contents)
        {
            var inner = found != null && element.HasElements ? XmlOnlyChild(element, path) : null;
            if (inner == null)
            {
                return found != null && contents ? XmlHex(element, path) : XmlToValue(element, position, path, depth);
            }
            var node = NodeFromText(found!, XmlToValue(inner, found!, path, depth + 1), path, "XML");
            return contents ? Encoder.Encode(node, EncodingRules.Der) : node;
        }

        /// <summary>
        /// A value that is its own element: an item of a SEQUENCE OF BOOLEAN, ENUMERATED, NULL or
        /// CHOICE, and the alternative of a CHOICE.
        /// </summary>
        private object? XmlItemToValue(XElement element, Asn1Type itemType, string path, int depth)
        {
            var t = itemType.Resolve();
            string name = element.Name.LocalName;
            switch (t?.Kind)
            {
                case Asn1TypeKind.Boolean:
                    return name switch
                    {
                        "true" => true,
                        "false" => false,
                        _ => throw XmlError(element, path, "<true/> or <false/> expected"),
                    };
                case Asn1TypeKind.Enumerated:
                    return name;
                case Asn1TypeKind.Null:
                    return name == "NULL" ? Asn1Null.Value : throw XmlError(element, path, "<NULL/> expected");
                case Asn1TypeKind.Choice:
                {
                    var alternative = t.Components.FirstOrDefault(c => XmlNameOf(c) == name)
                        ?? throw XmlError(element, path, $"<{name.ForMessage().Trim('"')}> is not an alternative of {t}");
                    return new Asn1Choice(alternative.Name, XmlToValue(element, alternative.Type, $"{path}.{alternative.Name}", depth + 1));
                }
                default:
                    return XmlToValue(element, itemType, path, depth);
            }
        }
    }
}
