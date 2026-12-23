/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Collections;
using System.Globalization;
using System.Numerics;

namespace MiniBer.Schema
{
    /// <summary>
    /// Decoding and encoding of values with the types of the schema.
    /// </summary>
    public sealed partial class Asn1Schema
    {
        /// <summary>
        /// Decodes BER/DER/CER data as a value of the given type.
        /// </summary>
        /// <param name="data">The data: exactly one value.</param>
        /// <param name="typeName">"Type" or "Module.Type".</param>
        /// <param name="options">Decoder options. With RequireDer or RequireCer, the rules that need the
        /// schema are checked too: contents of implicitly tagged values, DEFAULT values not encoded,
        /// SET in tag order and SET OF in encoding order.</param>
        /// <param name="definedBy">Types for ANY DEFINED BY: the key is the value of the identifying
        /// component (dotted OBJECT IDENTIFIER, or INTEGER); see Asn1Element.DefinedValue.</param>
        /// <exception cref="Asn1ParseException">The data is not a valid value of the type.</exception>
        public Asn1Element Decode(byte[] data, string typeName, DecodeOptions options = DecodeOptions.None,
            IReadOnlyDictionary<string, Asn1Type>? definedBy = null) =>
            Decode(data, GetType(typeName), options, definedBy);

        /// <summary>
        /// Decodes BER/DER/CER data as a value of the given type.
        /// </summary>
        /// <exception cref="Asn1ParseException">The data is not a valid value of the type.</exception>
        public Asn1Element Decode(byte[] data, Asn1Type type, DecodeOptions options = DecodeOptions.None,
            IReadOnlyDictionary<string, Asn1Type>? definedBy = null) =>
            Decode(data, type, options, Decoder.DefaultMaxDepth, Decoder.NoNodeLimit, definedBy);

        /// <summary>
        /// Decodes data as a value of the given type, with limits on the nesting and on the number
        /// of nodes of the data (see Decoder.Decode).
        /// </summary>
        public Asn1Element Decode(byte[] data, string typeName, DecodeOptions options, int maxDepth, int maxNodes,
            IReadOnlyDictionary<string, Asn1Type>? definedBy = null) =>
            Decode(data, GetType(typeName), options, maxDepth, maxNodes, definedBy);

        /// <summary>
        /// Decodes data as a value of the given type, with limits on the nesting and on the number
        /// of nodes of the data (see Decoder.Decode).
        /// </summary>
        public Asn1Element Decode(byte[] data, Asn1Type type, DecodeOptions options, int maxDepth, int maxNodes,
            IReadOnlyDictionary<string, Asn1Type>? definedBy = null) =>
            Decode(data ?? [], 0, data?.Length ?? 0, type, options, maxDepth, maxNodes, definedBy);

        /// <summary>
        /// Decodes a part of an array as a value of the given type (see Decoder.Decode).
        /// </summary>
        public Asn1Element Decode(byte[] data, int offset, int count, string typeName, DecodeOptions options = DecodeOptions.None,
            IReadOnlyDictionary<string, Asn1Type>? definedBy = null) =>
            Decode(data, offset, count, GetType(typeName), options, Decoder.DefaultMaxDepth, Decoder.NoNodeLimit, definedBy);

        /// <summary>
        /// Decodes a part of an array as a value of the given type, with limits on the nesting and on
        /// the number of nodes of the data (see Decoder.Decode).
        /// </summary>
        public Asn1Element Decode(byte[] data, int offset, int count, Asn1Type type, DecodeOptions options, int maxDepth, int maxNodes,
            IReadOnlyDictionary<string, Asn1Type>? definedBy = null)
        {
            Ensure.NotNull(type, nameof(type));
            // The schema reads the nodes it needs at once: reading them later would only move the errors.
            int nodeCount = 0;
            var nodes = TlvReader.Read(data ?? throw new ArgumentNullException(nameof(data)), offset, count, 0,
                options & ~DecodeOptions.Lazy, maxDepth, maxNodes, 1, ref nodeCount);
            if (nodes.Count != 1)
            {
                throw new Asn1ParseException(nodes.Count == 0
                    ? "No value in the data."
                    : $"The data holds {nodes.Count} values, one expected (offset {nodes[1].Offset}).");
            }
            var name = type.Name ?? type.ToString();
            // The limits hold for what is read later from the contents of a string too (CONTAINING).
            return new SchemaDecoder(this, StrictRules.FromOptions(options), definedBy, options.HasFlag(DecodeOptions.CheckConstraints))
            {
                MaxDepth = maxDepth,
                MaxNodes = maxNodes,
                NodeCount = nodeCount,
            }.Decode(type, nodes[0], name, name);
        }

        /// <summary>
        /// Decodes an already decoded node as a value of the given type.
        /// </summary>
        /// <exception cref="Asn1ParseException">The node is not a valid value of the type.</exception>
        public Asn1Element Decode(Node node, Asn1Type type, IReadOnlyDictionary<string, Asn1Type>? definedBy = null) =>
            Decode(node, type, null, definedBy);

        /// <summary>
        /// Decodes an already decoded node as a value of the given type, with options: e.g. the contents
        /// of an OCTET STRING, parsed with TryParseSubNodes or decoded apart.
        /// </summary>
        /// <param name="options">RequireDer or RequireCer check the rules that need the schema (DEFAULT
        /// values, SET order, contents under implicit tags...); the rules on identifier and length octets
        /// were, or were not, checked when the node was decoded. CheckConstraints checks the constraints.</param>
        /// <exception cref="Asn1ParseException">The node is not a valid value of the type.</exception>
        public Asn1Element Decode(Node node, Asn1Type type, DecodeOptions options,
            IReadOnlyDictionary<string, Asn1Type>? definedBy = null) =>
            Decode(node, type ?? throw new ArgumentNullException(nameof(type)), StrictRules.FromOptions(options), definedBy,
                options.HasFlag(DecodeOptions.CheckConstraints));

        private Asn1Element Decode(Node node, Asn1Type type, EncodingRules? strict, IReadOnlyDictionary<string, Asn1Type>? definedBy,
            bool checkConstraints = false)
        {
            Ensure.NotNull(node, nameof(node));
            var name = type.Name ?? type.ToString();
            return new SchemaDecoder(this, strict, definedBy, checkConstraints).Decode(type, node, name, name);
        }

        /// <summary>
        /// Encodes a value of the given type.
        /// </summary>
        /// <param name="typeName">"Type" or "Module.Type".</param>
        /// <param name="value">
        /// The value: bool, an integer (int, long, BigInteger, or a named number as string), string
        /// (character strings, OBJECT IDENTIFIER, ENUMERATED item), byte[] (OCTET STRING), BitString,
        /// byte[] or the names of the bits set (BIT STRING), DateTimeOffset (times), a dictionary of
        /// field names (SEQUENCE, SET), an enumerable (SEQUENCE OF, SET OF), Asn1Choice (CHOICE),
        /// Node or encoded byte[] (ANY, open types), or an Asn1Element (at any level).
        /// A DateTime without a kind is taken as UTC.
        /// </param>
        /// <param name="rules">The encoding rules.</param>
        /// <exception cref="ArgumentException">The value doesn't fit the type.</exception>
        public byte[] Encode(string typeName, object? value, EncodingRules rules = EncodingRules.Der) =>
            Encode(GetType(typeName), value, rules);

        /// <summary>
        /// Encodes a value of the given type: see Encode(string, object, EncodingRules).
        /// </summary>
        public byte[] Encode(Asn1Type type, object? value, EncodingRules rules = EncodingRules.Der) =>
            Encoder.Encode(ToNode(type, value), rules);

        /// <summary>
        /// Encodes a value of the given type and, if asked, checks it against the constraints of the
        /// schema first (the ones DecodeOptions.CheckConstraints checks when decoding).
        /// </summary>
        /// <exception cref="ArgumentException">The value can't be encoded as the type, or a constraint
        /// doesn't allow it.</exception>
        public byte[] Encode(string typeName, object? value, EncodingRules rules, bool checkConstraints) =>
            Encode(GetType(typeName), value, rules, checkConstraints);

        /// <summary>
        /// Encodes a value of the given type and, if asked, checks it against the constraints first.
        /// </summary>
        public byte[] Encode(Asn1Type type, object? value, EncodingRules rules, bool checkConstraints)
        {
            var node = ToNode(type, value);
            if (checkConstraints)
            {
                try
                {
                    // The node just built, read back with the schema: the same check as in decoding.
                    Decode(node, type, null, null, checkConstraints: true);
                }
                catch (Asn1ParseException ex)
                {
                    int offset = ex.Message.LastIndexOf(" (offset ", StringComparison.Ordinal);
                    throw new ArgumentException((offset > 0 ? ex.Message.Substring(0, offset) : ex.Message.TrimEnd('.')) + ".", nameof(value));
                }
            }
            return Encoder.Encode(node, rules);
        }

        /// <summary>
        /// Encodes a decoded element again, from its values: the result is canonical for the rules
        /// (e.g. a DEFAULT value written in BER is left out). For a byte-for-byte copy of BER data use
        /// Encoder.Encode(element.Node, EncodingRules.Ber). Elements are read-only: to change a value,
        /// give Encode(type, value) a dictionary mixing decoded elements and new values.
        /// </summary>
        /// <exception cref="Asn1ParseException">A value of the element can't be written: it was decoded
        /// from data that is not valid for its type, and accepted without the strict options (a
        /// character a string type doesn't have, for one).</exception>
        public byte[] Encode(Asn1Element element, EncodingRules rules = EncodingRules.Der)
        {
            _ = element ?? throw new ArgumentNullException(nameof(element));
            try
            {
                return Encode(element.Type, element, rules);
            }
            catch (ArgumentException ex)
            {
                // The values came from the data: an invalid one is an error of the data.
                throw new Asn1ParseException(ex.Message, ex);
            }
        }

        /// <summary>
        /// Builds the node of a value of the given type (see Encode), to be encoded later or nested.
        /// </summary>
#pragma warning disable CA1822 // Public: a static method would not be called on a schema any more.
        public Node ToNode(Asn1Type type, object? value)
#pragma warning restore CA1822
        {
            Ensure.NotNull(type, nameof(type));
            var name = type.Name ?? type.ToString();
            return new SchemaEncoder().Build(type, value, name);
        }

        // ---------------------------------------------------------------
        // Constraints.
        // ---------------------------------------------------------------

        /// <summary>
        /// The constraint of a type, parsed the first time it is needed. The schema doesn't change
        /// after Parse, so concurrent decoders at worst parse the same text twice.
        /// </summary>
        private Asn1Constraint ConstraintOf(Asn1Type type)
        {
            if (Volatile.Read(ref type.ConstraintCache) is Asn1Constraint cached)
            {
                return cached;
            }
            // A name in the constraint is a named number of the type (INTEGER { low(0) } (low..5)) or an
            // item of the ENUMERATED, before being a value of the module.
            var named = type.Resolve()?.NamedNumbers ?? [];
            var parsed = Asn1Constraint.Parse(
                type.Constraint ?? "",
                type.Module,
                (name, module) => named.FirstOrDefault(n => n.Name == name) is Asn1NamedNumber number ? number.Number : ConstantOf(name, module));
            Volatile.Write(ref type.ConstraintCache, parsed);
            return parsed;
        }

        /// <summary>
        /// The value a name stands for in a constraint: an INTEGER, or an OBJECT IDENTIFIER (dotted).
        /// </summary>
        private object? ConstantOf(string name, Asn1Module module)
        {
            if (!module.Values.TryGetValue(name, out var found) &&
                !(module.Imports.TryGetValue(name, out var from) && TryGetValue($"{from}.{name}", out found)))
            {
                return null;
            }
            return found!.Value.Number is BigInteger number ? number : found.Value.ObjectIdentifier;
        }

        private Asn1Constraint.Context NewConstraintContext() => new(FindTypeFrom, TestConstraintsOf);

        private Asn1Type? FindTypeFrom(string name, Asn1Module module)
        {
            if (name.IndexOf('.') < 0)
            {
                if (module.Types.TryGetValue(name, out var local))
                {
                    return local;
                }
                if (module.Imports.TryGetValue(name, out var from))
                {
                    name = $"{from}.{name}";
                }
            }
            return TryGetType(name, out var found) ? found : null;
        }

        /// <summary>
        /// A contained subtype: the constraints of the type and of the types it refers to.
        /// </summary>
        private Asn1Constraint.Answer TestConstraintsOf(Asn1Type type, object? value, Asn1Constraint.Context context)
        {
            if (context.Depth > 50)
            {
                return Asn1Constraint.Answer.Unknown; // types that contain each other
            }
            // The same type can be included many times over, by the types that include it: the answer
            // for a value is found once in a test. One that is being found is not known yet.
            if (context.Known(type, value, out var known))
            {
                return known;
            }
            context.Remember(type, value, Asn1Constraint.Answer.Unknown);
            context.Depth++;
            var result = Asn1Constraint.Answer.Yes;
            Asn1Type? t = type;
            for (int guard = 0; t != null && guard < 1000; guard++)
            {
                if (t.Constraint != null)
                {
                    var answer = ConstraintOf(t).Test(value, false, context);
                    if (answer == Asn1Constraint.Answer.No)
                    {
                        result = answer;
                        break;
                    }
                    if (answer == Asn1Constraint.Answer.Unknown) result = answer;
                }
                t = t.Kind == Asn1TypeKind.Reference ? t.Target : null;
            }
            context.Depth--;
            context.Remember(type, value, result);
            return result;
        }

        /// <summary>
        /// A constraint that includes the type it is written for, as in D ::= INTEGER (D), says nothing
        /// about its values: an error when the modules are read. The type can be named in the
        /// constraint by another name too (D ::= INTEGER (E) with E ::= D). Two types that include
        /// each other, each in its own constraint, are not an error: their constraints are not decided.
        /// </summary>
        partial void CheckContainedSubtypes(List<Asn1Type> types)
        {
            var included = new List<Asn1Constraint.Contained>();
            foreach (var type in types)
            {
                included.Clear();
                ConstraintOf(type).AddContained(included);
                foreach (var contained in included)
                {
                    // Through the references, to the type the name stands for.
                    var named = FindTypeFrom(contained.TypeName, contained.Module);
                    for (int guard = 0; named != null && guard < 1000; guard++)
                    {
                        if (named == type)
                        {
                            throw new Asn1SchemaException(
                                $"The constraint {type.Constraint!.Shortened()} includes the type it is written for.",
                                type.Module.Name, type.Line, type.Column);
                        }
                        named = named.Kind == Asn1TypeKind.Reference ? named.Target : null;
                    }
                }
            }
        }

        // ---------------------------------------------------------------
        // Table and contents constraints (X.682 10 and 11).
        // ---------------------------------------------------------------

        /// <summary>
        /// The open type of a position whose type is found in an object set, by the value of another
        /// component: CLASS.&amp;Type({ObjectSet}{@component}). Null if the position is not one.
        /// </summary>
        private static Asn1Type? TableOf(Asn1Type? type)
        {
            for (int guard = 0; type != null && guard < 1000; guard++)
            {
                if (type.Kind == Asn1TypeKind.OpenType)
                {
                    return type.ObjectSet != null && type.atComponents is { Count: > 0 } && type.ClassField != null ? type : null;
                }
                type = type.Kind == Asn1TypeKind.Reference ? type.Target : null;
            }
            return null;
        }

        /// <summary>
        /// The type of the contents constraint of a position, written there or at a reference behind it.
        /// </summary>
        private static Asn1Type? ContainedOf(Asn1Type? type)
        {
            for (int guard = 0; type != null && guard < 1000; guard++)
            {
                if (type.Contained != null)
                {
                    return type.Contained;
                }
                type = type.Kind == Asn1TypeKind.Reference ? type.Target : null;
            }
            return null;
        }

        /// <summary>
        /// The type the object set gives for the values of the identifying components.
        /// </summary>
        /// <param name="open">From TableOf.</param>
        /// <param name="identify">For an identifying component: its value (an OBJECT IDENTIFIER or an
        /// INTEGER, or the element or dictionary entry that holds it) and its type, or nothing.</param>
        /// <param name="unknown">True if the set has no object for the values, and is not extensible.</param>
        private static Asn1Type? TypeFromTable(Asn1Type open, Func<Asn1AtReference, KeyValuePair<object?, Asn1Type?>> identify, out bool unknown)
        {
            unknown = false;
            var set = open.ObjectSet!;
            var conditions = new List<KeyValuePair<Asn1ClassField, object>>();
            foreach (var reference in open.atComponents!)
            {
                var identified = identify(reference);
                object? key = identified.Key;
                if (key is Asn1Dynamic decoded) key = decoded.Element;
                if (key is Asn1Element element) key = element.Value;
                if (key == null)
                {
                    return null;
                }

                // The field the identifying component is of (EXTENSION.&id); for one component alone,
                // otherwise the UNIQUE field of the class.
                Asn1ClassField? keyField = null;
                var identifying = identified.Value;
                for (int guard = 0; identifying != null && keyField == null && guard < 1000; guard++)
                {
                    keyField = identifying.ClassField;
                    identifying = identifying.Kind == Asn1TypeKind.Reference ? identifying.Target : null;
                }
                if (keyField == null || keyField.Kind != Asn1FieldKind.FixedTypeValue || set.Class.GetField(keyField.Name) != keyField)
                {
                    keyField = open.atComponents.Count == 1 ? set.Class.Fields.FirstOrDefault(f => f.IsUnique) : null;
                }
                if (keyField == null)
                {
                    return null;
                }
                conditions.Add(new KeyValuePair<Asn1ClassField, object>(keyField, key));
            }

            var found = set.Objects.FirstOrDefault(item => conditions.All(condition =>
            {
                var value = item[condition.Key.Name]?.Value;
                return condition.Value switch
                {
                    string oid => value?.ObjectIdentifier == oid,
                    BigInteger number => value?.Number == number,
                    int number => value?.Number == number,
                    long number => value?.Number == number,
                    _ => false,
                };
            }));
            if (found == null)
            {
                unknown = !set.IsExtensible;
                return null;
            }

            // The type the object gives for the field; for a value of that type (CLASS.&value), the same.
            var field = open.ClassField!;
            string? typeField = field.Kind == Asn1FieldKind.Type ? field.Name : field.TypeField;
            return typeField != null ? found[typeField]?.Type : null;
        }

        /// <summary>
        /// An identifying component among values given as dictionaries (to encode, or read from JSON
        /// or XML): the SEQUENCE or SET types being built, the innermost last, each with its values.
        /// </summary>
        private static KeyValuePair<object?, Asn1Type?> IdentifyIn(
            List<KeyValuePair<Asn1Type, IReadOnlyDictionary<string, object?>>> frames, Asn1AtReference reference)
        {
            // "@.a" is of the innermost type, one more dot one level out; "@a" is searched from the innermost out.
            int first = reference.Levels >= 1 ? frames.Count - reference.Levels : frames.Count - 1;
            int last = reference.Levels >= 1 ? first : 0;
            for (int i = first; i >= last && i >= 0; i--)
            {
                var component = frames[i].Key.Components.FirstOrDefault(c => c.Name == reference.Path[0]);
                if (component == null || !frames[i].Value.TryGetValue(reference.Path[0], out object? value))
                {
                    continue;
                }
                var type = component.Type;
                for (int k = 1; k < reference.Path.Length && value != null; k++)
                {
                    string name = reference.Path[k];
                    var inner = type.Resolve()?.Components.FirstOrDefault(c => c.Name == name);
                    if (value is Asn1Dynamic dynamic) value = dynamic.Element;
                    value = value switch
                    {
                        Asn1Element element => element[name],
                        IEnumerable<KeyValuePair<string, object?>> pairs => pairs.FirstOrDefault(p => p.Key == name).Value,
                        _ => null,
                    };
                    if (inner == null)
                    {
                        value = null;
                        break;
                    }
                    type = inner.Type;
                }
                if (value != null)
                {
                    return new KeyValuePair<object?, Asn1Type?>(value, type);
                }
            }
            return default;
        }

        // While JSON or XML is read: the SEQUENCE and SET values being read, the innermost last, each
        // with the components read so far. Per thread: reading is one call, not shared between calls.
        [ThreadStatic]
        private static List<KeyValuePair<Asn1Type, IReadOnlyDictionary<string, object?>>>? reading;

        /// <summary>
        /// Contents constraints inside contents constraints: the levels read when a value is given
        /// as text or as plain values, as many as decoding reads.
        /// </summary>
        private const int MaxContainedLevels = 16;

        [ThreadStatic]
        private static int containedLevels;

        /// <summary>How a component holds the values whose type an object set gives.</summary>
        private enum TableShape
        {
            /// <summary>The component is the open type.</summary>
            Value,

            /// <summary>An OCTET STRING, with the value encoded in it.</summary>
            Contents,

            /// <summary>A SEQUENCE OF or SET OF the open type.</summary>
            Items,
        }

        /// <summary>
        /// The open type that says, with another component, the type of the values of a component;
        /// null if the component is not one of these.
        /// </summary>
        private static Asn1Type? TableOfComponent(Asn1Type type, out TableShape shape)
        {
            var definition = type.Resolve();
            switch (definition?.Kind)
            {
                case Asn1TypeKind.OctetString:
                    shape = TableShape.Contents;
                    return TableOf(ContainedOf(type));
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                    shape = TableShape.Items;
                    return TableOf(definition.ElementType);
                default:
                    shape = TableShape.Value;
                    return definition?.Kind == Asn1TypeKind.OpenType ? TableOf(type) : null;
            }
        }

        // The byte written by two hexadecimal digits of a text.
        private static byte HexByte(string hex, int index) =>
#if NET6_0_OR_GREATER
            byte.Parse(hex.AsSpan(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
#else
            byte.Parse(hex.Substring(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
#endif

        /// <summary>
        /// The type of a contents constraint that needs nothing else to be known: OCTET STRING
        /// (CONTAINING Type), with a type that is not open.
        /// </summary>
        private static Asn1Type? PlainContained(Asn1Type position) =>
            ContainedOf(position) is Asn1Type contained && TableOf(contained) == null &&
            contained.Resolve()?.Kind is not (null or Asn1TypeKind.OpenType or Asn1TypeKind.Any)
                ? contained
                : null;

        /// <summary>
        /// A value read from JSON or XML, of a type found for it: as a node, which says by itself what it is.
        /// </summary>
        private static Node NodeFromText(Asn1Type type, object? value, string path, string format)
        {
            try
            {
                return new SchemaEncoder().Build(type, value, path);
            }
            catch (ArgumentException ex)
            {
                throw new Asn1ParseException($"Invalid {format} value: {ex.Message}", ex);
            }
        }

        // ---------------------------------------------------------------
        // Shared helpers.
        // ---------------------------------------------------------------

        /// <summary>
        /// Tags a value of the type can start with; null means any tag (ANY, open types, unresolved).
        /// </summary>
        private static HashSet<Tag>? FirstTags(Asn1Type? type, int depth)
        {
            // Through the references, to the type that has a tag or says what it is.
            for (int guard = 0; type != null && type.Tag == null && type.Kind == Asn1TypeKind.Reference; guard++)
            {
                if (guard > 1000) return null;
                type = type.Target;
            }
            if (type == null || depth > 200) return null;
            if (type.Tag is Tag tag) return [tag];
            switch (type.Kind)
            {
                case Asn1TypeKind.Choice:
                    var all = new HashSet<Tag>();
                    foreach (var c in type.Components)
                    {
                        // Found once for each type: an alternative can be the type of many others.
                        var tags = CachedFirstTags(c.Type, depth + 1);
                        if (tags == null) return null;
                        all.UnionWith(tags);
                    }
                    return all;
                case Asn1TypeKind.Any:
                case Asn1TypeKind.OpenType:
                    return null;
                default:
                    return type.UniversalType is UniversalTypes u ? [Tag.Universal(u)] : null;
            }
        }

        private static bool CanStart(Asn1Type type, Node node) =>
            CachedFirstTags(type) is not HashSet<Tag> tags || tags.Contains(node.Tag);

        private static readonly object AnyTag = new();

        /// <summary>
        /// FirstTags, computed once per type: decoding asks it for every component of every value.
        /// The schema doesn't change after Parse, and the set is never modified once stored, so
        /// concurrent decoders at worst compute the same set twice.
        /// </summary>
        private static HashSet<Tag>? CachedFirstTags(Asn1Type type, int depth = 0)
        {
            var cached = Volatile.Read(ref type.FirstTagsCache);
            if (cached == null)
            {
                cached = FirstTags(type, depth) ?? AnyTag;
                Volatile.Write(ref type.FirstTagsCache, cached);
            }
            return cached as HashSet<Tag>;
        }

        /// <summary>
        /// The value of a DEFAULT, as the decoder would give it (null if it can't be represented).
        /// </summary>
        private static object? DefaultValueOf(Asn1Type? type, Asn1Value value, out string? named)
        {
            named = null;
            switch (type?.Kind)
            {
                case Asn1TypeKind.Boolean when value.Kind == Asn1ValueKind.Boolean:
                    return value.Text == "TRUE";
                case Asn1TypeKind.Integer:
                case Asn1TypeKind.Enumerated:
                    if (value.Number is BigInteger n)
                    {
                        named = type.NamedNumbers.FirstOrDefault(x => x.Number == n)?.Name;
                        return n;
                    }
                    return null;
                case Asn1TypeKind.ObjectIdentifier:
                    return value.ObjectIdentifier;
                case Asn1TypeKind.BitString when value.Kind == Asn1ValueKind.BinaryString:
                {
                    var bits = value.Text;
                    var bytes = new byte[(bits.Length + 7) / 8];
                    for (int i = 0; i < bits.Length; i++)
                    {
                        if (bits[i] == '1') bytes[i / 8] |= (byte)(0x80 >> (i % 8));
                    }
                    return new BitString(bytes, (8 - bits.Length % 8) % 8);
                }
                case Asn1TypeKind.BitString when value.Kind == Asn1ValueKind.HexString:
                    return new BitString(HexBytes(value.Text), value.Text.Length % 2 * 4);
                case Asn1TypeKind.BitString when value.Kind == Asn1ValueKind.Braces:
                {
                    // { read, write }: the bits with those names (X.680 22.13), up to the last one.
                    var positions = new List<int>();
                    foreach (var item in value.Elements)
                    {
                        var bit = item.Kind == Asn1ValueKind.Identifier ? type.NamedNumbers.FirstOrDefault(x => x.Name == item.Text) : null;
                        if (bit == null || bit.Number < 0 || bit.Number > MaxDefaultBit) return null;
                        positions.Add((int)bit.Number);
                    }
                    var bytes = new byte[positions.Count == 0 ? 0 : positions.Max() / 8 + 1];
                    foreach (int position in positions)
                    {
                        bytes[position / 8] |= (byte)(0x80 >> (position % 8));
                    }
                    return new BitString(bytes, positions.Count == 0 ? 0 : 7 - positions.Max() % 8);
                }
                case Asn1TypeKind.OctetString when value.Kind == Asn1ValueKind.HexString:
                    return HexBytes(value.Text);
                case Asn1TypeKind.CharacterString when value.Kind == Asn1ValueKind.String:
                    return value.Text;
                default:
                    return null;
            }
        }

        private static readonly object NoDefaultNode = new();

        /// <summary>
        /// The node of the DEFAULT of a component (null if the value can't be read as one of its type).
        /// </summary>
        private static Node? DefaultNodeOf(Asn1Component c)
        {
            var cached = Volatile.Read(ref c.defaultNode);
            if (cached == null)
            {
                cached = NoDefaultNode;
                try
                {
                    if (c.DefaultValue != null && DefaultInput(c.Type, c.DefaultValue, 0, out var input))
                    {
                        cached = new SchemaEncoder().Build(c.Type, input, c.Name);
                    }
                }
                catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
                {
                    // Not a value of the type: the component has no value when it is absent.
                }
                Volatile.Write(ref c.defaultNode, cached);
            }
            return cached as Node;
        }

        private static bool SameEncoding(Node a, Node b) =>
            Encoder.Encode(a, EncodingRules.Der).SequenceEqual(Encoder.Encode(b, EncodingRules.Der));

        /// <summary>
        /// The DEFAULT of a UTCTime or GeneralizedTime component, as the time it is: the same time
        /// can be written in more than one way. Null for the other types, and for a text that is not a time.
        /// </summary>
        private static DateTimeOffset? DefaultTimeOf(Asn1Component c)
        {
            var definition = c.Type.Resolve();
            if (definition?.Kind != Asn1TypeKind.Time || c.DefaultValue is not { Kind: Asn1ValueKind.String } value)
            {
                return null;
            }
            return TimeOf(definition, value.Text);
        }

        private static DateTimeOffset? TimeOf(Asn1Type definition, string text)
        {
            if (definition.UniversalType is not (UniversalTypes.UtcTime or UniversalTypes.GeneralizedTime))
            {
                return null;
            }
            try
            {
                var node = Node.Create(Tag.Universal(definition.UniversalType.Value), Node.String(UniversalTypes.VisibleString, text).Contents!);
                return definition.UniversalType == UniversalTypes.UtcTime ? node.ReadUtcTime() : node.ReadGeneralizedTime();
            }
            catch (Exception ex) when (ex is ArgumentException or Asn1ParseException)
            {
                return null;
            }
        }

        /// <summary>
        /// X.690 11.5: true if a value is the DEFAULT of its component, whatever the type: the two are
        /// written in the same way, or are the same time.
        /// </summary>
        /// <param name="node">The value, with its tags.</param>
        /// <param name="time">The value, if it is a time.</param>
        private static bool IsTheDefault(Asn1Component c, Node node, DateTimeOffset? time) =>
            (DefaultNodeOf(c) is Node sameAs && SameEncoding(sameAs, node)) ||
            (time is DateTimeOffset given && DefaultTimeOf(c) is DateTimeOffset written && given == written);

        // Values inside values, and references to values, are not followed further than this.
        private const int MaxDefaultDepth = 32;

        /// <summary>
        /// A value written in a module, as the value the encoder takes for the type.
        /// </summary>
        private static bool DefaultInput(Asn1Type position, Asn1Value value, int depth, out object? input)
        {
            input = null;
            var t = position.Resolve();
            if (t == null || depth > MaxDefaultDepth) return false;

            bool isName = value.Kind == Asn1ValueKind.Identifier;
            if (isName && t.Kind is Asn1TypeKind.Integer or Asn1TypeKind.Enumerated && t.NamedNumbers.Any(n => n.Name == value.Text))
            {
                input = value.Text;
                return true;
            }
            if (isName && value.referenced != null)
            {
                return DefaultInput(position, value.referenced.Value, depth + 1, out input);
            }
            switch (t.Kind)
            {
                case Asn1TypeKind.Real:
                    return RealInput(value, out input);
                case Asn1TypeKind.Null:
                    return value.Kind == Asn1ValueKind.Null;
                case Asn1TypeKind.Time when value.Kind == Asn1ValueKind.String:
                    input = value.Text; // as written
                    return true;
                case Asn1TypeKind.RelativeOid when value.ObjectIdentifier != null:
                    input = value.ObjectIdentifier;
                    return true;
                case Asn1TypeKind.OctetString when value.Kind == Asn1ValueKind.BinaryString && value.Text.Length % 8 == 0:
                    input = Enumerable.Range(0, value.Text.Length / 8).Select(i => Convert.ToByte(value.Text.Substring(i * 8, 8), 2)).ToArray();
                    return true;
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                {
                    // { name value, name value }
                    if (value.Kind != Asn1ValueKind.Braces || value.Elements.Count % 2 != 0) return false;
                    var fields = new Dictionary<string, object?>();
                    for (int i = 0; i < value.Elements.Count; i += 2)
                    {
                        var name = value.Elements[i];
                        var c = name.Kind == Asn1ValueKind.Identifier ? t.Components.FirstOrDefault(x => x.Name == name.Text) : null;
                        if (c == null || fields.ContainsKey(c.Name) || !DefaultInput(c.Type, value.Elements[i + 1], depth + 1, out var field))
                        {
                            return false;
                        }
                        fields[c.Name] = field;
                    }
                    input = fields;
                    return true;
                }
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                {
                    if (value.Kind != Asn1ValueKind.Braces || t.ElementType == null) return false;
                    var items = new List<object?>();
                    foreach (var item in value.Elements)
                    {
                        if (!DefaultInput(t.ElementType, item, depth + 1, out var one)) return false;
                        items.Add(one);
                    }
                    input = items;
                    return true;
                }
                case Asn1TypeKind.Choice:
                {
                    var alternative = value.Kind == Asn1ValueKind.Choice ? t.Components.FirstOrDefault(x => x.Name == value.Text) : null;
                    if (alternative == null || !DefaultInput(alternative.Type, value.Elements[0], depth + 1, out var chosen)) return false;
                    input = new Asn1Choice(alternative.Name, chosen);
                    return true;
                }
                case Asn1TypeKind.ObjectIdentifier or Asn1TypeKind.RelativeOid when value.ObjectIdentifier == null:
                    // Inside another value: the numbers alone.
                    if (value.Kind != Asn1ValueKind.Braces || value.Elements.Count < (t.Kind == Asn1TypeKind.RelativeOid ? 1 : 2) ||
                        value.Elements.Any(e => e.Number == null))
                    {
                        return false;
                    }
                    input = string.Join(".", value.Elements.Select(e => e.Number!.Value.ToString(CultureInfo.InvariantCulture)));
                    return true;
                default:
                    input = DefaultValueOf(t, value, out _);
                    return input != null;
            }
        }

        /// <summary>
        /// X.680 21.6: a REAL as a number, as PLUS-INFINITY, MINUS-INFINITY or NOT-A-NUMBER, or as
        /// { mantissa m, base b, exponent e } with base 2 or 10.
        /// </summary>
        private static bool RealInput(Asn1Value value, out object? input)
        {
            input = null;
            switch (value.Kind)
            {
                case Asn1ValueKind.Integer when value.Number is BigInteger whole:
                    input = (double)whole;
                    return true;
                case Asn1ValueKind.Real:
                    input = RealOf(value.Text);
                    return true;
                case Asn1ValueKind.Special when value.Text == "PLUS-INFINITY":
                    input = double.PositiveInfinity;
                    return true;
                case Asn1ValueKind.Special when value.Text == "MINUS-INFINITY":
                    input = double.NegativeInfinity;
                    return true;
                case Asn1ValueKind.Identifier when value.Text == "NOT-A-NUMBER":
                    input = double.NaN;
                    return true;
                case Asn1ValueKind.Braces when value.Elements.Count == 6:
                {
                    BigInteger? Part(int index, string name) =>
                        value.Elements[index] is { Kind: Asn1ValueKind.Identifier } word && word.Text == name ? value.Elements[index + 1].Number : null;
                    if (Part(0, "mantissa") is not BigInteger mantissa || Part(2, "base") is not BigInteger numberBase ||
                        Part(4, "exponent") is not BigInteger exponent || BigInteger.Abs(exponent) > 100000)
                    {
                        return false;
                    }
                    if (numberBase == 10)
                    {
                        input = RealOf(string.Format(CultureInfo.InvariantCulture, "{0}E{1}", mantissa, exponent));
                        return true;
                    }
                    if (numberBase == 2)
                    {
                        input = (double)mantissa * Math.Pow(2, (double)exponent);
                        return true;
                    }
                    return false;
                }
                default:
                    return false;
            }
        }

        private static double RealOf(string text) =>
            Asn1RealText.Read(text, double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture));

        // A named bit of a DEFAULT written by names is not looked for further than this.
        private const int MaxDefaultBit = 65535;

        /// <summary>The bytes of 'hex digits'H: an odd digit at the end is the high half of a byte.</summary>
        private static byte[] HexBytes(string digits)
        {
            var hex = digits.Length % 2 == 0 ? digits : digits + "0";
            return Enumerable.Range(0, hex.Length / 2)
                .Select(i => HexByte(hex, i * 2))
                .ToArray();
        }

        /// <summary>The names of the bits that are set, among those the type names.</summary>
        private static List<string> NamedBitsOf(Asn1Type type, BitString bits) =>
            type.NamedNumbers
                .Where(x => x.Number >= 0 && x.Number < bits.Length && bits[(int)x.Number])
                .Select(x => x.Name)
                .ToList();

        /// <param name="namedBits">The type is a BIT STRING with named bits: trailing zero bits don't
        /// change its value (X.680 22.7). Without named bits, they do.</param>
        private static bool SameValue(object? a, object? b, bool namedBits) => a switch
        {
            null => false,
            bool x => b is bool y && x == y,
            BigInteger x => b is BigInteger y && x == y,
            string x => b is string y && x == y,
            byte[] x => b is byte[] y && x.SequenceEqual(y),
            BitString x => b is BitString y && (namedBits
                ? x.ToString().TrimEnd('0') == y.ToString().TrimEnd('0')
                : x.ToString() == y.ToString()),
            _ => false,
        };

        private static bool HasNamedBits(Asn1Type type) => type.Resolve()?.NamedNumbers.Count > 0;

        // ---------------------------------------------------------------
        // Decoder.
        // ---------------------------------------------------------------

        /// <summary>
        /// Reads the DEFAULT of a component as decoding does the first time it is needed, when the
        /// modules are read: a value that holds its own component stops with its error now.
        /// </summary>
        partial void ReadDefault(Asn1Component c)
        {
            try
            {
                new SchemaDecoder(this, null, null, false).ReadDefault(c);
            }
            catch (Exception ex) when (ex is not Asn1SchemaException)
            {
                // What decoding gives when the value is needed, as before.
            }
        }

        private sealed class SchemaDecoder(Asn1Schema schema, EncodingRules? strict, IReadOnlyDictionary<string, Asn1Type>? definedBy, bool checkConstraints,
            Asn1Component[]? readingDefaults = null)
        {
            /// <summary>
            /// The element of an absent component with a DEFAULT, as decoding gives it.
            /// </summary>
            internal Asn1Element ReadDefault(Asn1Component c) => DefaultElement(c);

            /// <summary>
            /// Contents constraints inside contents constraints: the levels the data can ask for.
            /// </summary>
            private const int MaxContainedDepth = 16;

            private int containedDepth;

            /// <summary>
            /// The limits of the call, and the nodes read so far: they hold for the nodes read from the
            /// contents of a string as well.
            /// </summary>
            internal int MaxDepth { get; set; } = Decoder.DefaultMaxDepth;

            internal int MaxNodes { get; set; } = Decoder.NoNodeLimit;

            internal int NodeCount { get; set; }

            // The nesting level of the node given to Decode: 1 for the outermost.
            private int depth = 1;

            public Asn1Element Decode(Asn1Type position, Node node, string name, string path)
            {
                var element = DecodeValue(position, node, name, path);
                if (element.Kind is Asn1TypeKind.OctetString or Asn1TypeKind.BitString && ContainedOf(position) is Asn1Type contained)
                {
                    if (TableOf(contained) != null)
                    {
                        element.containedType = contained; // found with another component: see ResolveTables
                    }
                    else if (PlainContained(position) != null)
                    {
                        DecodeContained(element, contained, path);
                    }
                }
                return element;
            }

            /// <summary>
            /// OCTET STRING (CONTAINING Type), BIT STRING (CONTAINING Type): the value encoded in the
            /// string. Contents that are not a value of the type are an error only when the constraints
            /// are checked; otherwise the string is left as it is.
            /// </summary>
            private void DecodeContained(Asn1Element element, Asn1Type type, string path)
            {
                byte[]? contents = element.Value switch
                {
                    byte[] bytes => bytes,
                    BitString bits when bits.UnusedBits == 0 => bits.Bytes,
                    _ => null,
                };
                if (contents == null || element.Node == null)
                {
                    return;
                }
                if (containedDepth >= MaxContainedDepth)
                {
                    if (checkConstraints)
                    {
                        throw Error(path, $"contents constraints nested more than {MaxContainedDepth} levels", element.Node);
                    }
                    return;
                }
                containedDepth++;
                try
                {
                    var options = strict switch
                    {
                        EncodingRules.Der => DecodeOptions.RequireDer,
                        EncodingRules.Cer => DecodeOptions.RequireCer,
                        _ => DecodeOptions.None,
                    };
                    // The nodes in the contents are one level inside the string, and count with the others.
                    int count = NodeCount;
                    var nodes = TlvReader.Read(contents, 0, contents.Length, 0, options, MaxDepth, MaxNodes, element.depth + 1, ref count);
                    NodeCount = count;
                    if (nodes.Count != 1)
                    {
                        throw Error(path, $"the contents must be one value of {type}, found {nodes.Count}", element.Node);
                    }
                    depth = element.depth + 1;
                    element.DefinedValue = Decode(type, nodes[0], element.Name, path);
                }
                catch (Asn1ParseException ex) when (ex.IsLimit)
                {
                    // Beyond the limits of the call: an error of the data in every mode.
                    throw ex.Message.StartsWith(path, StringComparison.Ordinal)
                        ? ex
                        : new Asn1ParseException($"{path}: {ex.Message}", ex) { IsLimit = true };
                }
                catch (Asn1ParseException ex) when (checkConstraints)
                {
                    throw ex.Message.StartsWith(path, StringComparison.Ordinal)
                        ? ex
                        : Error(path, $"the contents are not a value of {type}: {ex.Message.TrimEnd('.')}", element.Node);
                }
                catch (Asn1ParseException)
                {
                    element.DefinedValue = null;
                }
                finally
                {
                    containedDepth--;
                }
            }

            /// <summary>
            /// Table constraints: the values whose type the object set gives, for the value of another
            /// component of the same SEQUENCE or SET.
            /// </summary>
            private void ResolveTables(List<Asn1Element> fields, Asn1Type container, string path)
            {
                foreach (var field in fields)
                {
                    if (field.DefinedValue != null || field.Node == null)
                    {
                        continue;
                    }
                    if (field.Kind == Asn1TypeKind.OpenType)
                    {
                        if (TableOf(field.Type) is Asn1Type open && FromTable(open, container, fields, field, path) is Asn1Type type)
                        {
                            DecodeOpen(field, type, $"{path}.{field.Name}");
                        }
                    }
                    else if (field.containedType != null)
                    {
                        if (FromTable(TableOf(field.containedType)!, container, fields, field, path) is Asn1Type type)
                        {
                            DecodeContained(field, type, $"{path}.{field.Name}");
                        }
                    }
                    else if (field.Kind is Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf &&
                             TableOf(field.Definition!.ElementType) is Asn1Type element &&
                             FromTable(element, container, fields, field, path) is Asn1Type itemType)
                    {
                        // values SET OF ATTRIBUTE.&Type({Set}{@type})
                        for (int i = 0; i < field.Items.Count; i++)
                        {
                            DecodeOpen(field.Items[i], itemType, $"{path}.{field.Name}[{i}]");
                        }
                    }
                }
            }

            private Asn1Type? FromTable(Asn1Type open, Asn1Type container, List<Asn1Element> fields, Asn1Element field, string path)
            {
                var type = TypeFromTable(open, Identify, out bool unknown);
                if (unknown && checkConstraints)
                {
                    throw Error($"{path}.{field.Name}", $"the value of {string.Join(", ", open.atComponents!)} is not of an object of the set {open.ObjectSet!.Name ?? open.ObjectSet.ToString()}", field.Node!);
                }
                return type;
            }

            // The SEQUENCE and SET values being decoded, the innermost last, each with the components decoded so far.
            private readonly List<KeyValuePair<Asn1Type, List<Asn1Element>>> frames = [];

            /// <summary>
            /// An identifying component among the values decoded so far: of the innermost SEQUENCE or
            /// SET ("@.a"), of one further out ("@..a"), or the nearest that has it ("@a").
            /// </summary>
            private KeyValuePair<object?, Asn1Type?> Identify(Asn1AtReference reference)
            {
                int first = reference.Levels >= 1 ? frames.Count - reference.Levels : frames.Count - 1;
                int last = reference.Levels >= 1 ? first : 0;
                for (int i = first; i >= last && i >= 0; i--)
                {
                    var element = frames[i].Value.FirstOrDefault(f => f.Name == reference.Path[0]);
                    for (int k = 1; k < reference.Path.Length && element != null; k++)
                    {
                        element = element[reference.Path[k]];
                    }
                    if (element != null)
                    {
                        return new KeyValuePair<object?, Asn1Type?>(element, element.Type);
                    }
                }
                return default;
            }

            /// <summary>
            /// An open type, with the type found for it. A value that is not of the type is an error only
            /// when the constraints are checked; otherwise it stays a node.
            /// </summary>
            private void DecodeOpen(Asn1Element element, Asn1Type type, string path)
            {
                if (element.Value is not Node value || element.DefinedValue != null)
                {
                    return;
                }
                try
                {
                    depth = element.depth;
                    element.DefinedValue = Decode(type, value, element.Name, path);
                }
                catch (Asn1ParseException ex) when (!checkConstraints && !ex.IsLimit)
                {
                    element.DefinedValue = null;
                }
            }

            private Asn1Element DecodeValue(Asn1Type position, Node node, string name, string path)
            {
                // Tags of the position and of the references behind it, outermost first.
                Asn1Type? t = position;
                Node n = node;
                int level = depth; // of n: one more at every explicit tag
                bool matched = false; // the outermost tag of the next level was replaced by an implicit tag
                List<Asn1Type>? ranges = null; // value ranges written at the position or at a reference behind it
                List<Asn1Type>? constrained = null; // the same, for DecodeOptions.CheckConstraints
                for (int guard = 0; ; guard++)
                {
                    if (guard > 1000) throw Error(path, "references loop", node);
                    if (t != null && t.HasValueRange && strict != null)
                    {
                        (ranges ??= []).Add(t);
                    }
                    if (checkConstraints && t != null && t.Constraint != null)
                    {
                        (constrained ??= []).Add(t);
                    }
                    if (t == null)
                    {
                        // Import from a module that was not given.
                        return new Asn1Element(name, position, null, node) { Value = n };
                    }
                    if (t.Tag is Tag tag)
                    {
                        if (!matched && n.Tag != tag)
                        {
                            throw Error(path, $"expected {tag}, found {n.Tag}", n);
                        }
                        if (t.TagMode == Asn1TagMode.Explicit)
                        {
                            if (!n.IsConstructed || n.Nodes?.Count != 1)
                            {
                                throw Error(path, $"the explicit tag {tag} must hold exactly one value", n);
                            }
                            n = n.Nodes[0];
                            level++;
                            matched = false;
                        }
                        else
                        {
                            matched = true;
                        }
                    }
                    if (t.Kind != Asn1TypeKind.Reference) break;
                    t = t.Target;
                }

                var element = new Asn1Element(name, position, t, node) { depth = level };
                if (t.Kind is Asn1TypeKind.Choice)
                {
                    DecodeChoice(element, t, n, path);
                    CheckConstraints(constrained, element, path, n);
                    return element;
                }
                if (t.Kind is Asn1TypeKind.Any or Asn1TypeKind.OpenType)
                {
                    element.Value = n;
                    return element;
                }

                if (!matched && t.UniversalType is UniversalTypes universal && n.Tag != Tag.Universal(universal))
                {
                    throw Error(path, $"expected {Tag.Universal(universal)} ({t}), found {n.Tag}", n);
                }
                if (matched && strict is EncodingRules rules && t.UniversalType is UniversalTypes baseType &&
                    t.Kind is not (Asn1TypeKind.Sequence or Asn1TypeKind.Set or Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf))
                {
                    // The decoder couldn't check an implicitly tagged value: check it as its base type.
                    Guard(path, () => StrictRules.CheckContents(AsUniversal(n, baseType), rules, [], 0));
                }

                if (t.Kind is Asn1TypeKind.Sequence or Asn1TypeKind.Set or Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf &&
                    !n.IsConstructed)
                {
                    // X.690 8.9.1, 8.10.1, 8.11.1, 8.12.1: always constructed, in every encoding rule.
                    throw Error(path, $"{t} must use the constructed form", n);
                }

                switch (t.Kind)
                {
                    case Asn1TypeKind.Sequence:
                        DecodeSequence(element, t, n, path);
                        CheckConstraints(constrained, element, path, n);
                        break;
                    case Asn1TypeKind.Set:
                        DecodeSet(element, t, n, path);
                        CheckConstraints(constrained, element, path, n);
                        break;
                    case Asn1TypeKind.SequenceOf:
                    case Asn1TypeKind.SetOf:
                        DecodeOf(element, t, n, path);
                        CheckConstraints(constrained, element, path, n);
                        break;
                    default:
                        Guard(path, () => ReadPrimitive(element, t, n));
                        CheckEnumerated(t, element, path, n);
                        CheckValueRanges(ranges, t, element, path, n);
                        CheckNamedBits(position, t, element, path, n);
                        CheckConstraints(constrained, element, path, n);
                        break;
                }
                return element;
            }

            private static void ReadPrimitive(Asn1Element element, Asn1Type t, Node n)
            {
                switch (t.Kind)
                {
                    case Asn1TypeKind.Boolean:
                        element.Value = n.ReadBoolean();
                        break;
                    case Asn1TypeKind.Integer:
                    case Asn1TypeKind.Enumerated:
                        var number = n.ReadInteger();
                        element.Value = number;
                        element.NamedValue = t.NamedNumbers.FirstOrDefault(x => x.Number == number)?.Name;
                        break;
                    case Asn1TypeKind.Null:
                        n.ReadNull();
                        break;
                    case Asn1TypeKind.BitString:
                        var bits = n.ReadBitString();
                        element.Value = bits;
                        element.NamedBits = NamedBitsOf(t, bits);
                        break;
                    case Asn1TypeKind.OctetString:
                        element.Value = n.ReadOctetString();
                        break;
                    case Asn1TypeKind.ObjectIdentifier:
                        element.Value = n.ReadObjectIdentifier();
                        break;
                    case Asn1TypeKind.RelativeOid:
                        element.Value = n.ReadRelativeObjectIdentifier();
                        break;
                    case Asn1TypeKind.CharacterString:
                        element.Value = n.ReadString(t.UniversalType!.Value);
                        break;
                    case Asn1TypeKind.Time when t.UniversalType == UniversalTypes.UtcTime:
                        element.TimeText = n.ReadString(UniversalTypes.UtcTime);
                        element.Value = n.ReadUtcTime();
                        break;
                    case Asn1TypeKind.Time when t.UniversalType == UniversalTypes.GeneralizedTime:
                        element.TimeText = n.ReadString(UniversalTypes.GeneralizedTime);
                        element.Value = n.ReadGeneralizedTime();
                        break;
                    case Asn1TypeKind.Time:
                        element.Value = n.ReadString(UniversalTypes.VisibleString); // DATE, TIME-OF-DAY...: as text
                        break;
                    default:
                        element.Value = n; // REAL, EXTERNAL, EMBEDDED PDV, CHARACTER STRING: as a node
                        break;
                }
            }

            /// <summary>
            /// X.680 20: the values of an ENUMERATED are its enumeration items; others can only come from
            /// a later version of an extensible type. Like an unknown CHOICE alternative, an unknown item
            /// of a type that is not extensible is an error in every mode.
            /// </summary>
            private static void CheckEnumerated(Asn1Type t, Asn1Element element, string path, Node n)
            {
                if (t.Kind == Asn1TypeKind.Enumerated && !t.IsExtensible && t.NamedNumbers.Count > 0 &&
                    element.NamedValue == null)
                {
                    throw Error(path, $"the value is not an item of {t}", n);
                }
            }

            /// <summary>
            /// Strict decoding: an INTEGER must be within its value range constraints (X.680 51.4). Like
            /// the character sets, not a rule of DER or CER alone, but checked when strictly valid data
            /// is asked for.
            /// </summary>
            private void CheckValueRanges(List<Asn1Type>? ranges, Asn1Type t, Asn1Element element, string path, Node n)
            {
                if (ranges == null || strict is not EncodingRules rules || t.Kind != Asn1TypeKind.Integer ||
                    element.Value is not BigInteger value)
                {
                    return;
                }
                foreach (var range in ranges)
                {
                    if ((range.RangeMinimum is BigInteger minimum && value < minimum) ||
                        (range.RangeMaximum is BigInteger maximum && value > maximum))
                    {
                        throw Error(path, $"Not valid {rules.ToString().ToUpperInvariant()}: the INTEGER is out of the range {range.Constraint} (X.680 51.4)", n);
                    }
                }
            }

            /// <summary>
            /// DecodeOptions.CheckConstraints: the value against the constraints written at the position
            /// and at the references behind it (X.680 49 to 51). Only a definite "no" rejects it.
            /// </summary>
            private void CheckConstraints(List<Asn1Type>? constrained, Asn1Element element, string path, Node n)
            {
                if (constrained == null)
                {
                    return;
                }
                var value = Asn1Constraint.ValueOf(element);
                foreach (var type in constrained)
                {
                    var context = schema.NewConstraintContext();
                    if (schema.ConstraintOf(type).Test(value, false, context) == Asn1Constraint.Answer.No)
                    {
                        string what = context.Reason ?? (element.Kind == Asn1TypeKind.Integer ? "the INTEGER" : "the value");
                        throw Error(path, $"{what} is not allowed by the constraint {type.Constraint}", n);
                    }
                }
            }

            /// <summary>
            /// X.690 11.2.2: in DER and CER a BIT STRING with named bits has no trailing zero bits.
            /// Not checked with a SIZE constraint, whose lower bound can require them.
            /// </summary>
            private void CheckNamedBits(Asn1Type position, Asn1Type t, Asn1Element element, string path, Node n)
            {
                if (strict is EncodingRules rules &&
                    t.Kind == Asn1TypeKind.BitString && t.NamedNumbers.Count > 0 &&
                    element.Value is BitString bits && bits.Length > 0 && !bits[bits.Length - 1] &&
                    !HasSizeConstraint(position))
                {
                    throw Error(path, $"Not valid {rules.ToString().ToUpperInvariant()}: a BIT STRING with named bits must not end with zero bits (11.2.2)", n);
                }
            }

            internal static bool HasSizeConstraint(Asn1Type? type)
            {
                for (int guard = 0; type != null && guard < 1000; guard++)
                {
                    if (type.Constraint?.Contains("SIZE") == true) return true;
                    type = type.Kind == Asn1TypeKind.Reference ? type.Target : null;
                }
                return false;
            }

            private void DecodeChoice(Asn1Element element, Asn1Type t, Node n, string path)
            {
                foreach (var c in t.Components)
                {
                    if (CanStart(c.Type, n))
                    {
                        element.Choice = c.Name;
                        depth = element.depth; // the alternative is the same node
                        element.Chosen = Decode(c.Type, n, c.Name, $"{path}.{c.Name}");
                        return;
                    }
                }
                if (t.IsExtensible)
                {
                    // An alternative added in a later version.
                    element.Chosen = new Asn1Element("?", t, null, n) { Value = n };
                    return;
                }
                throw Error(path, $"{n.Tag} is not an alternative of {t}", n);
            }

            private void DecodeSequence(Asn1Element element, Asn1Type t, Node n, string path)
            {
                var fields = new List<Asn1Element>();
                frames.Add(new KeyValuePair<Asn1Type, List<Asn1Element>>(t, fields));
                try
                {
                    DecodeSequence(element, t, n, path, fields);
                }
                finally
                {
                    frames.RemoveAt(frames.Count - 1);
                }
            }

            // What a node without nodes inside is read as: never changed.
            private static readonly Nodes NoNodes = new();

            private void DecodeSequence(Asn1Element element, Asn1Type t, Node n, string path, List<Asn1Element> fields)
            {
                var children = n.Nodes ?? NoNodes;
                var unknown = new List<Node>();
                int i = 0;
                var components = t.Components;
                for (int k = 0; k < components.Count; k++)
                {
                    var c = components[k];
                    // Elements of later versions (extensible types) before a known component are skipped.
                    while (t.IsExtensible && i < children.Count && !CanStart(c.Type, children[i]) &&
                           !components.Skip(k).Any(later => CanStart(later.Type, children[i])))
                    {
                        unknown.Add(children[i++]);
                    }

                    if (i < children.Count && CanStart(c.Type, children[i]))
                    {
                        depth = element.depth + 1;
                        var field = Decode(c.Type, children[i], c.Name, $"{path}.{c.Name}");
                        CheckNotDefault(c, field, path, children[i]);
                        fields.Add(field);
                        i++;
                    }
                    else if (c.CanBeAbsent)
                    {
                        if (c.DefaultValue != null) fields.Add(DefaultElement(c));
                    }
                    else
                    {
                        throw Error(path, i < children.Count
                            ? $"component {c.Name} ({c.Type}) expected, found {children[i].Tag}"
                            : $"component {c.Name} ({c.Type}) is missing", i < children.Count ? children[i] : n);
                    }
                }
                for (; i < children.Count; i++)
                {
                    if (!t.IsExtensible)
                    {
                        throw Error(path, $"unexpected {children[i].Tag} after the last component", children[i]);
                    }
                    unknown.Add(children[i]);
                }
                element.Fields = fields;
                element.UnknownExtensions = unknown;
                ResolveDefinedBy(fields, path);
                ResolveTables(fields, t, path);
            }

            private void DecodeSet(Asn1Element element, Asn1Type t, Node n, string path)
            {
                var decoded = new List<Asn1Element>();
                frames.Add(new KeyValuePair<Asn1Type, List<Asn1Element>>(t, decoded));
                try
                {
                    DecodeSet(element, t, n, path, decoded);
                }
                finally
                {
                    frames.RemoveAt(frames.Count - 1);
                }
            }

            private void DecodeSet(Asn1Element element, Asn1Type t, Node n, string path, List<Asn1Element> decoded)
            {
                var children = n.Nodes ?? NoNodes;
                var found = new Dictionary<Asn1Component, Asn1Element>();
                var unknown = new List<Node>();
                foreach (var child in children)
                {
                    var c = t.Components.FirstOrDefault(x => !found.ContainsKey(x) && CanStart(x.Type, child));
                    if (c == null)
                    {
                        if (!t.IsExtensible) throw Error(path, $"{child.Tag} is not a component of {t}", child);
                        unknown.Add(child);
                        continue;
                    }
                    depth = element.depth + 1;
                    var field = Decode(c.Type, child, c.Name, $"{path}.{c.Name}");
                    CheckNotDefault(c, field, path, child);
                    found[c] = field;
                    decoded.Add(field);
                }

                // X.690 10.3: DER and CER put SET components in tag order.
                if (strict is EncodingRules rules)
                {
                    for (int i = 1; i < children.Count; i++)
                    {
                        if (Encoder.CompareTags(children[i - 1].Tag, children[i].Tag) > 0)
                        {
                            throw Error(path, $"Not valid {rules.ToString().ToUpperInvariant()}: SET components must be in tag order (10.3)", children[i]);
                        }
                    }
                }

                var fields = new List<Asn1Element>();
                foreach (var c in t.Components)
                {
                    if (found.TryGetValue(c, out var field)) fields.Add(field);
                    else if (c.DefaultValue != null) fields.Add(DefaultElement(c));
                    else if (!c.CanBeAbsent) throw Error(path, $"component {c.Name} ({c.Type}) is missing", n);
                }
                decoded.Clear();
                decoded.AddRange(fields); // with the DEFAULT values, in the order of the definition
                element.Fields = fields;
                element.UnknownExtensions = unknown;
                ResolveDefinedBy(fields, path);
                ResolveTables(fields, t, path);
            }

            private void DecodeOf(Asn1Element element, Asn1Type t, Node n, string path)
            {
                var children = n.Nodes ?? NoNodes;
                string itemName = t.ElementName ?? t.ElementType?.Name ?? t.ElementType?.ReferenceName ?? "item";
                var items = new List<Asn1Element>(children.Count);
                for (int i = 0; i < children.Count; i++)
                {
                    depth = element.depth + 1;
                    items.Add(Decode(t.ElementType!, children[i], itemName, $"{path}[{i}]"));
                }

                // X.690 11.6: DER and CER put SET OF components in the order of their encodings.
                if (t.Kind == Asn1TypeKind.SetOf && strict is EncodingRules rules)
                {
                    for (int i = 1; i < children.Count; i++)
                    {
                        if (Encoder.CompareEncodings(
                                Encoder.Encode(children[i - 1], EncodingRules.Ber),
                                Encoder.Encode(children[i], EncodingRules.Ber)) > 0)
                        {
                            throw Error($"{path}[{i}]", $"Not valid {rules.ToString().ToUpperInvariant()}: SET OF components must be in the order of their encodings (11.6)", children[i]);
                        }
                    }
                }
                element.Items = items;
            }

            /// <summary>
            /// X.690 11.5: in DER and CER a component equal to its DEFAULT value is not encoded.
            /// </summary>
            private void CheckNotDefault(Asn1Component c, Asn1Element field, string path, Node node)
            {
                if (strict is EncodingRules rules && c.DefaultValue != null &&
                    (SameValue(DefaultValueOf(c.Type.Resolve(), c.DefaultValue, out _), field.Value, HasNamedBits(c.Type)) ||
                     IsTheDefault(c, node, field.Value as DateTimeOffset?)))
                {
                    throw Error($"{path}.{c.Name}", $"Not valid {rules.ToString().ToUpperInvariant()}: a value equal to the DEFAULT must not be encoded (11.5)", node);
                }
            }

            private Asn1Element DefaultElement(Asn1Component c)
            {
                var definition = c.Type.Resolve();
                // readingDefaults are the components whose DEFAULT is being read: a value that is absent
                // in its own DEFAULT would be read without end.
                if (Asn1Component.IsStructuredDefault(definition) && readingDefaults != null && Array.IndexOf(readingDefaults, c) >= 0)
                {
                    throw new Asn1SchemaException(
                        $"The DEFAULT of {(c.Name.Length == 0 ? "a component without a name" : "component " + c.Name)} holds the component itself: the value has no end.",
                        c.Type.Module.Name, c.Line, c.Column);
                }
                if (Asn1Component.IsStructuredDefault(definition) && DefaultNodeOf(c) is Node node)
                {
                    try
                    {
                        // The value is read from its node, as one in the data is: so it has all of an element.
                        var read = new SchemaDecoder(schema, null, null, false, [.. readingDefaults ?? [], c]).Decode(c.Type, node, c.Name, c.Name);
                        read.IsDefault = true;
                        return read;
                    }
                    catch (Asn1ParseException)
                    {
                        // Not a value the decoder reads: the element has no value, as before.
                    }
                }
                var element = new Asn1Element(c.Name, c.Type, definition, null) { IsDefault = true };
                element.Value = DefaultValueOf(definition, c.DefaultValue!, out var named);
                element.NamedValue = named;
                if (definition != null && element.Value is BitString bits)
                {
                    element.NamedBits = NamedBitsOf(definition, bits);
                }
                return element;
            }

            /// <summary>
            /// ANY DEFINED BY: decodes the value with the type registered for the identifying component.
            /// </summary>
            private void ResolveDefinedBy(List<Asn1Element> fields, string path)
            {
                if (definedBy == null) return;
                foreach (var field in fields)
                {
                    if (field.Kind is not (Asn1TypeKind.Any or Asn1TypeKind.OpenType) || field.Definition?.DefinedBy is not string by || field.Value is not Node value)
                    {
                        continue;
                    }
                    var key = fields.FirstOrDefault(f => f.Name == by)?.Value switch
                    {
                        string oid => oid,
                        BigInteger number => number.ToString(CultureInfo.InvariantCulture),
                        _ => null,
                    };
                    if (key != null && definedBy.TryGetValue(key, out var type))
                    {
                        depth = field.depth;
                        field.DefinedValue = Decode(type, value, field.Name, $"{path}.{field.Name}");
                    }
                }
            }

            private static Node AsUniversal(Node n, UniversalTypes type) => new()
            {
                Class = Classes.Universal,
                TagNumber = (int)type,
                ContentType = n.ContentType,
                IdentifierOctets = n.IdentifierOctets,
                LengthOctets = n.LengthOctets,
                Length = n.Length,
                Contents = n.Contents,
                Nodes = n.Nodes,
                Offset = n.Offset,
                IndefiniteLength = n.IndefiniteLength,
            };

            private static void Guard(string path, Action action)
            {
                try
                {
                    action();
                }
                catch (Asn1ParseException ex)
                {
                    throw new Asn1ParseException($"{path}: {ex.Message}", ex);
                }
            }

            private static Asn1ParseException Error(string path, string message, Node at) =>
                new($"{path}: {message} (offset {at.Offset}).");
        }

        // ---------------------------------------------------------------
        // Encoder.
        // ---------------------------------------------------------------

        private sealed class SchemaEncoder
        {
            public Node Build(Asn1Type position, object? value, string path)
            {
                // Tags of the position and of the references behind it, outermost first.
                var layers = new List<Asn1Type>();
                Asn1Type? t = position;
                for (int guard = 0; t != null; guard++)
                {
                    if (guard > 1000) throw new ArgumentException($"{path}: references loop.");
                    layers.Add(t);
                    if (t.Kind != Asn1TypeKind.Reference) break;
                    t = t.Target;
                }

                Node body = t == null
                    ? RawNode(value, path, $"its type can't be resolved")
                    : Body(t, position, value, path);

                // Innermost tag first: an outer IMPLICIT tag replaces an inner one.
                for (int i = layers.Count - 1; i >= 0; i--)
                {
                    if (layers[i].Tag is Tag tag)
                    {
                        body = layers[i].TagMode == Asn1TagMode.Explicit ? Node.Create(tag, body) : body.Implicit(tag);
                    }
                }
                return body;
            }

            private Node Body(Asn1Type t, Asn1Type position, object? value, string path)
            {
                if (value is Asn1Dynamic decoded)
                {
                    value = decoded.Element; // a value read with AsDynamic(), given back
                }
                if (value is Asn1Element element)
                {
                    value = FromElement(element);
                }

                switch (t.Kind)
                {
                    case Asn1TypeKind.Boolean:
                        return value is bool b ? Node.Boolean(b) : throw Expected(path, "bool", value);
                    case Asn1TypeKind.Integer:
                        return Node.Integer(ToInteger(t, value, path));
                    case Asn1TypeKind.Enumerated:
                        return Node.Create(Tag.Enumerated, Node.IntegerContents(ToInteger(t, value, path)));
                    case Asn1TypeKind.Null:
                        return Node.Null();
                    // A number; a Node or its encoding are still accepted (the default case).
                    case Asn1TypeKind.Real when value is double or float or decimal or int or long:
                        return Node.Real(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                    case Asn1TypeKind.BitString:
                        return Node.BitString(WithoutTrailingZeroBits(t, position, ToBitString(t, value, path)));
                    case Asn1TypeKind.OctetString:
                        if (value is not byte[] && value != null && containedLevels < MaxContainedLevels &&
                            ContainedOf(position) is Asn1Type contained && TableOf(contained) == null)
                        {
                            // OCTET STRING (CONTAINING Type), given the value: its DER encoding. A type
                            // can be the contents of itself: after the levels decoding reads, the
                            // octets must be given.
                            containedLevels++;
                            try
                            {
                                return Node.OctetString(Encoder.Encode(Build(contained, value, path), EncodingRules.Der));
                            }
                            finally
                            {
                                containedLevels--;
                            }
                        }
                        return value is byte[] bytes ? Node.OctetString(bytes) : throw Expected(path, "byte[]", value);
                    case Asn1TypeKind.ObjectIdentifier:
                        return value is string oid ? Guard(path, () => Node.ObjectIdentifier(oid)) : throw Expected(path, "string (dotted OBJECT IDENTIFIER)", value);
                    case Asn1TypeKind.RelativeOid:
                        return value is string rel ? Guard(path, () => Node.RelativeObjectIdentifier(rel)) : throw Expected(path, "string (dotted RELATIVE-OID)", value);
                    case Asn1TypeKind.CharacterString:
                        return value is string text
                            ? Guard(path, () => Node.String(t.UniversalType!.Value, text))
                            : throw Expected(path, "string", value);
                    case Asn1TypeKind.Time:
                        return value switch
                        {
                            DateTimeOffset time when t.UniversalType == UniversalTypes.UtcTime => Guard(path, () => Node.UtcTime(time)),
                            DateTimeOffset time when t.UniversalType == UniversalTypes.GeneralizedTime => Node.GeneralizedTime(time),
                            // A DateTime without a kind is taken as UTC (not as local time).
                            DateTime time when t.UniversalType == UniversalTypes.UtcTime => Guard(path, () => Node.UtcTime(AsOffset(time))),
                            DateTime time when t.UniversalType == UniversalTypes.GeneralizedTime => Node.GeneralizedTime(AsOffset(time)),
                            // As written: UTCTime/GeneralizedTime text, or DATE, TIME-OF-DAY... values.
                            string timeText => Guard(path, () => Node.Create(
                                Tag.Universal(t.UniversalType!.Value),
                                Node.String(UniversalTypes.VisibleString, timeText).Contents!)),
                            _ => throw Expected(path, "DateTimeOffset", value),
                        };
                    case Asn1TypeKind.Sequence:
                    case Asn1TypeKind.Set:
                        return Constructed(t, value, path);
                    case Asn1TypeKind.SequenceOf:
                    case Asn1TypeKind.SetOf:
                    {
                        if (value is not IEnumerable items || value is string || value is byte[])
                        {
                            throw Expected(path, "an enumerable of values", value);
                        }
                        var nodes = new List<Node>();
                        int i = 0;
                        foreach (var item in items)
                        {
                            nodes.Add(Build(t.ElementType!, item, $"{path}[{i++}]"));
                        }
                        return t.Kind == Asn1TypeKind.SetOf ? Node.SetOf(nodes) : Node.Sequence(nodes);
                    }
                    case Asn1TypeKind.Choice:
                    {
                        string alternative;
                        object? chosen;
                        switch (value)
                        {
                            case Asn1Choice choice:
                                alternative = choice.Alternative;
                                chosen = choice.Value;
                                break;
                            case KeyValuePair<string, object?> pair:
                                alternative = pair.Key;
                                chosen = pair.Value;
                                break;
                            // A dictionary (or an ExpandoObject) with one entry: the alternative and its value.
                            case IEnumerable<KeyValuePair<string, object?>> one when one.Take(2).Count() == 1:
                                alternative = one.First().Key;
                                chosen = one.First().Value;
                                break;
                            case Node raw when t.IsExtensible:
                                return raw; // unknown alternative kept from decoding
                            default:
                                throw Expected(path, "Asn1Choice", value);
                        }
                        var c = t.Components.FirstOrDefault(x => x.Name == (ComponentName(t, alternative) ?? alternative))
                            ?? throw new ArgumentException($"{path}: {alternative.Shortened()} is not an alternative of {t}.");
                        return Build(c.Type, chosen, $"{path}.{c.Name}");
                    }
                    default:
                        // ANY, open types, REAL, EXTERNAL...: an already built node, or its encoding.
                        return RawNode(value, path, $"{t} has no typed representation");
                }
            }

            private Node Constructed(Asn1Type t, object? value, string path)
            {
                IEnumerable<KeyValuePair<string, object?>> pairs = value switch
                {
                    IEnumerable<KeyValuePair<string, object?>> dictionary => dictionary,
                    _ => throw Expected(path, "a dictionary of field names and values", value),
                };
                var values = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (var pair in pairs)
                {
                    var name = ComponentName(t, pair.Key)
                        ?? throw new ArgumentException($"{path}: {pair.Key.Shortened()} is not a component of {t}.");
                    values[name] = pair.Value;
                }

                var nodes = new List<Node>();
                building.Add(new KeyValuePair<Asn1Type, IReadOnlyDictionary<string, object?>>(t, values));
                try
                {
                    BuildComponents(t, values, nodes, path);
                }
                finally
                {
                    building.RemoveAt(building.Count - 1);
                }
                if (value is Asn1Fields withUnknown)
                {
                    nodes.AddRange(withUnknown.UnknownExtensions);
                }
                return t.Kind == Asn1TypeKind.Set ? Node.Set(nodes) : Node.Sequence(nodes);
            }

            // The SEQUENCE and SET values being built, the innermost last: an identifying component can be of an outer one.
            private readonly List<KeyValuePair<Asn1Type, IReadOnlyDictionary<string, object?>>> building = [];

            private void BuildComponents(Asn1Type t, Dictionary<string, object?> values, List<Node> nodes, string path)
            {
                foreach (var c in t.Components)
                {
                    if (!values.TryGetValue(c.Name, out var v) || (v == null && c.CanBeAbsent && c.Type.Resolve()?.Kind != Asn1TypeKind.Null))
                    {
                        if (!c.CanBeAbsent) throw new ArgumentException($"{path}: component {c.Name} is missing.");
                        continue;
                    }
                    // X.690 11.5: a value equal to the DEFAULT is not encoded.
                    if (c.DefaultValue != null && SameValue(DefaultValueOf(c.Type.Resolve(), c.DefaultValue, out _), Normalize(c.Type.Resolve(), v), HasNamedBits(c.Type)))
                    {
                        continue;
                    }
                    var built = Build(c.Type, WithTable(t, c, v, values, $"{path}.{c.Name}"), $"{path}.{c.Name}");
                    if (c.DefaultValue != null && IsTheDefault(c, built, TimeGiven(c.Type.Resolve(), v)))
                    {
                        continue;
                    }
                    nodes.Add(built);
                }
            }

            /// <summary>
            /// The value of an element in the form Body() takes.
            /// </summary>
            /// <summary>
            /// The component a key stands for: its ASN.1 name, or, for keys that come from C# members
            /// (ExpandoObject, where a hyphen can't be written), the name without hyphens, underscores
            /// and case: ship_to, shipTo and ShipTo are ship-to. Null if none, or more than one, matches.
            /// </summary>
            private static string? ComponentName(Asn1Type t, string key)
            {
                foreach (var c in t.Components)
                {
                    if (c.Name == key) return c.Name;
                }
                string Fold(string name) => name.Replace("-", "").Replace("_", "").ToUpperInvariant();
                var wanted = Fold(key);
                string? found = null;
                foreach (var c in t.Components)
                {
                    if (c.Name.Length > 0 && Fold(c.Name) == wanted)
                    {
                        if (found != null) return null;
                        found = c.Name;
                    }
                }
                return found;
            }

            private static bool IsEncoded(object? value) =>
                value is null or Node or byte[] or Asn1Element or Asn1Dynamic;

            /// <summary>
            /// A value whose type the object set gives, for the value of another component: built with
            /// that type. Values already encoded (a Node, bytes, a decoded element) are left as they are.
            /// </summary>
            private object? WithTable(Asn1Type container, Asn1Component c, object? value, Dictionary<string, object?> values, string path)
            {
                if (IsEncoded(value))
                {
                    return value;
                }
                var definition = c.Type.Resolve();
                Asn1Type? Found(Asn1Type? open) =>
                    open != null ? TypeFromTable(open, reference => IdentifyIn(building, reference), out _) : null;

                switch (definition?.Kind)
                {
                    case Asn1TypeKind.OpenType:
                        return Found(TableOf(c.Type)) is Asn1Type type ? Build(type, value, path) : value;
                    case Asn1TypeKind.OctetString:
                        return Found(TableOf(ContainedOf(c.Type))) is Asn1Type contained
                            ? Encoder.Encode(Build(contained, value, path), EncodingRules.Der)
                            : value;
                    case Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf when value is IEnumerable items and not string:
                    {
                        if (Found(TableOf(definition.ElementType)) is not Asn1Type itemType)
                        {
                            return value;
                        }
                        var built = new List<object?>();
                        foreach (var item in items)
                        {
                            built.Add(IsEncoded(item) ? item : Build(itemType, item, $"{path}[{built.Count}]"));
                        }
                        return built;
                    }
                    default:
                        return value;
                }
            }

            private static object? FromElement(Asn1Element e) => e.Kind switch
            {
                Asn1TypeKind.Sequence or Asn1TypeKind.Set => Asn1Fields.From(e),
                Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf => e.Items,
                Asn1TypeKind.Choice => e.Choice != null ? new Asn1Choice(e.Choice, e.Chosen) : e.Chosen?.Value,
                _ => e.Value,
            };

            /// <summary>
            /// A value in the form DefaultValueOf gives, to compare with the DEFAULT.
            /// </summary>
            private static object? Normalize(Asn1Type? type, object? value)
            {
                if (value is Asn1Element e) value = e.Value;
                try
                {
                    return type?.Kind switch
                    {
                        Asn1TypeKind.Integer or Asn1TypeKind.Enumerated => ToInteger(type, value, ""),
                        Asn1TypeKind.BitString => ToBitString(type, value, ""),
                        _ => value,
                    };
                }
                catch (ArgumentException)
                {
                    return value;
                }
            }

            /// <summary>The time a value given for a UTCTime or GeneralizedTime is, to compare with the DEFAULT.</summary>
            private static DateTimeOffset? TimeGiven(Asn1Type? definition, object? value)
            {
                if (definition?.Kind != Asn1TypeKind.Time)
                {
                    return null;
                }
                if (value is Asn1Dynamic dynamic) value = dynamic.Element;
                if (value is Asn1Element element) value = element.Value;
                return value switch
                {
                    DateTimeOffset time => time,
                    DateTime time => AsOffset(time),
                    string text => TimeOf(definition, text),
                    _ => null,
                };
            }

            private static DateTimeOffset AsOffset(DateTime time) =>
                new(time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time);

            private static BigInteger ToInteger(Asn1Type t, object? value, string path) => value switch
            {
                BigInteger b => b,
                int i => i,
                long l => l,
                short s => s,
                byte b8 => b8,
                uint u => u,
                ulong ul => ul,
                string name => t.NamedNumbers.FirstOrDefault(n => n.Name == name)?.Number
                    ?? throw new ArgumentException($"{path}: {name.Shortened()} is not a named number of {t}."),
                _ => throw Expected(path, "an integer or a named number", value),
            };

            /// <summary>
            /// X.690 11.2.2: a BIT STRING with named bits is written without trailing zero bits, whatever
            /// form the value was given in (DER and CER require it, BER allows it). Kept with a SIZE
            /// constraint, whose lower bound can require them (the decoder doesn't check those either).
            /// </summary>
            private static BitString WithoutTrailingZeroBits(Asn1Type t, Asn1Type position, BitString bits)
            {
                if (t.NamedNumbers.Count == 0 || SchemaDecoder.HasSizeConstraint(position)) return bits;
                int length = bits.Length;
                while (length > 0 && !bits[length - 1]) length--;
                if (length == bits.Length) return bits;
                var data = new byte[(length + 7) / 8];
                Array.Copy(bits.Bytes, data, data.Length);
                int unused = data.Length * 8 - length;
                if (data.Length > 0) data[data.Length - 1] &= (byte)(0xFF << unused);
                return new BitString(data, unused);
            }

            private static BitString ToBitString(Asn1Type t, object? value, string path)
            {
                switch (value)
                {
                    case BitString bits:
                        return bits;
                    case byte[] bytes:
                        return new BitString(bytes, 0);
                    case IEnumerable<string> names:
                    {
                        // Named bits: the bits set, without trailing zero bits (X.690 11.2.2).
                        var positions = names.Select(name => t.NamedNumbers.FirstOrDefault(n => n.Name == name)?.Number
                            ?? throw new ArgumentException($"{path}: {name.Shortened()} is not a named bit of {t}.")).Select(n => (int)n).ToList();
                        if (positions.Count == 0) return new BitString([], 0);
                        int length = positions.Max() + 1;
                        var data = new byte[(length + 7) / 8];
                        foreach (var p in positions) data[p / 8] |= (byte)(0x80 >> (p % 8));
                        return new BitString(data, data.Length * 8 - length);
                    }
                    default:
                        throw Expected(path, "BitString, byte[] or names of bits", value);
                }
            }

            private static Node RawNode(object? value, string path, string why) => value switch
            {
                Node node => node,
                byte[] encoded => Decoder.Decode(encoded) is { Count: 1 } nodes
                    ? nodes[0]
                    : throw new ArgumentException($"{path}: the bytes must hold exactly one encoded value."),
                Asn1Element { Value: Node node } => node,
                _ => throw new ArgumentException($"{path}: {why}: give a Node or its encoded bytes, found {Describe(value)}."),
            };

            private static Node Guard(string path, Func<Node> build)
            {
                try
                {
                    return build();
                }
                catch (ArgumentException ex)
                {
                    throw new ArgumentException($"{path}: {ex.Message}", ex);
                }
            }

            private static ArgumentException Expected(string path, string expected, object? value) =>
                new($"{path}: expected {expected}, found {Describe(value)}.");

            private static string Describe(object? value) => value == null ? "null" : value.GetType().Name;
        }
    }
}
