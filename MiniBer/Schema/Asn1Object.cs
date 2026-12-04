/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Text;

namespace MiniBer.Schema
{
    /// <summary>
    /// What an information object gives for a field of its class (X.681 11).
    /// </summary>
    public sealed class Asn1FieldSetting
    {
        internal Asn1FieldSetting(Asn1ClassField field, int line, int column)
        {
            Field = field;
            Line = line;
            Column = column;
        }

        /// <summary>
        /// The field of the class.
        /// </summary>
        public Asn1ClassField Field { get; }

        /// <summary>
        /// The name of the field, without the ampersand.
        /// </summary>
        public string Name => Field.Name;

        /// <summary>
        /// The type: for a Type field.
        /// </summary>
        public Asn1Type? Type { get; internal set; }

        /// <summary>
        /// The value: for a FixedTypeValue or VariableTypeValue field (ObjectIdentifier and Number are
        /// resolved for OBJECT IDENTIFIER and INTEGER values). For a ValueSet or VariableTypeValueSet
        /// field, the set as it is written, in braces, not interpreted.
        /// </summary>
        public Asn1Value? Value { get; internal set; }

        /// <summary>
        /// The object: for an Object field.
        /// </summary>
        public Asn1Object? Object { get; internal set; }

        /// <summary>
        /// The object set: for an ObjectSet field.
        /// </summary>
        public Asn1ObjectSet? ObjectSet { get; internal set; }

        // A reference to an object or to an object set, until it is linked.
        internal string? reference;

        public int Line { get; }
        public int Column { get; }

        /// <summary>
        /// ASN.1 notation, e.g. "&amp;id 2.5.29.15" or "&amp;ExtnType KeyUsage".
        /// </summary>
        public override string ToString()
        {
            string what =
                Type != null ? Type.ToString() :
                Value != null ? Value.ObjectIdentifier ?? Value.Number?.ToString() ?? Value.ToString() :
                Object != null ? Object.Name ?? Object.ToString() :
                ObjectSet != null ? ObjectSet.Name ?? ObjectSet.ToString() :
                reference ?? "";
            return $"&{Name} {what}";
        }
    }

    /// <summary>
    /// An information object (X.681 11): a row of the table its class describes, e.g. an extension of
    /// a certificate with its identifier and the type of its value.
    /// </summary>
    public sealed class Asn1Object
    {
        internal Asn1Object(string? name, Asn1Class objectClass, Asn1Module module, int line, int column)
        {
            Name = name;
            Class = objectClass;
            Module = module;
            Line = line;
            Column = column;
        }

        internal readonly List<Asn1FieldSetting> settings = [];

        /// <summary>
        /// The name; null for an object written in place, inside an object set or another object.
        /// </summary>
        public string? Name { get; }

        public Asn1Class Class { get; }

        /// <summary>
        /// The module the object is defined in.
        /// </summary>
        public Asn1Module Module { get; }

        /// <summary>
        /// The fields the object gives, in the order they are written. Fields left out (OPTIONAL, or
        /// with a DEFAULT) are not there.
        /// </summary>
        public IReadOnlyList<Asn1FieldSetting> Settings => settings;

        /// <summary>
        /// What the object gives for a field, by name, with or without the ampersand; null if the
        /// object leaves the field out, or the class has no such field.
        /// </summary>
        public Asn1FieldSetting? this[string field]
        {
            get
            {
                _ = field ?? throw new ArgumentNullException(nameof(field));
                if (field.Length > 0 && field[0] == '&')
                {
                    field = field.Substring(1);
                }
                return settings.FirstOrDefault(s => s.Name == field);
            }
        }

        public int Line { get; }
        public int Column { get; }

        /// <summary>
        /// The fields, in the notation every class has: { &amp;id 2.5.29.15, &amp;ExtnType KeyUsage }.
        /// </summary>
        public override string ToString() =>
            settings.Count == 0 ? "{ }" : "{ " + string.Join(", ", settings) + " }";
    }

    /// <summary>
    /// An information object set (X.681 12): the rows of a table, e.g. the extensions a certificate
    /// can have.
    /// </summary>
    public sealed class Asn1ObjectSet
    {
        internal Asn1ObjectSet(string? name, Asn1Class objectClass, Asn1Module module, int line, int column)
        {
            Name = name;
            Class = objectClass;
            Module = module;
            Line = line;
            Column = column;
        }

        /// <summary>
        /// An element as written: an object in place, or a reference to an object or to a set.
        /// </summary>
        internal sealed class Element
        {
            public Asn1Object? Object;
            public Asn1ObjectSet? Set;
            public string? Reference;

            // object.&field: the object, or the objects of the set, the object gives for the field.
            public string? Field;

            // Name{...}: a parameterized object or object set. Where the "{" is among the tokens of the
            // module, and what was given for the parameters of the type the element is written in.
            public int ArgumentsStart = -1;
            public Dictionary<string, Asn1Argument>? Environment;

            // The elements joined with "|" or UNION, or with "^" or INTERSECTION; what EXCEPT takes away.
            public List<Element>? Union;
            public List<Element>? Intersection;
            public Element? Except;

            // ALL EXCEPT ...: the objects of the class that are known, without those taken away.
            public bool AllOfClass;

            public int Line;
            public int Column;

            /// <summary>True for one object or one set alone, as written.</summary>
            public bool IsPlain => Union == null && Intersection == null && Except == null && Field == null && ArgumentsStart < 0 && !AllOfClass;

            /// <summary>This element and those it is made of.</summary>
            public IEnumerable<Element> All()
            {
                yield return this;
                foreach (var part in (Union ?? []).Concat(Intersection ?? []).Concat(Except != null ? [Except] : []))
                {
                    foreach (var inner in part.All()) yield return inner;
                }
            }
        }

        internal readonly List<Element> elements = [];
        internal List<Asn1Object> objects = [];

        /// <summary>
        /// The name; null for a set written in place, inside an object.
        /// </summary>
        public string? Name { get; }

        public Asn1Class Class { get; }

        /// <summary>
        /// The module the set is defined in.
        /// </summary>
        public Asn1Module Module { get; }

        /// <summary>
        /// The objects of the set, those of the sets it refers to included, each once, in the order
        /// they are written.
        /// </summary>
        public IReadOnlyList<Asn1Object> Objects => objects;

        /// <summary>
        /// True if the set has an extension marker ("..."): objects not listed can be met.
        /// </summary>
        public bool IsExtensible { get; internal set; }

        public int Line { get; }
        public int Column { get; }

        /// <summary>
        /// The object with the given OBJECT IDENTIFIER (dotted) in the given field, e.g.
        /// Find("id", "2.5.29.15"); null if the set has no such object.
        /// </summary>
        public Asn1Object? Find(string field, string objectIdentifier)
        {
            _ = objectIdentifier ?? throw new ArgumentNullException(nameof(objectIdentifier));
            return objects.FirstOrDefault(o => o[field]?.Value?.ObjectIdentifier == objectIdentifier);
        }

        /// <summary>
        /// The names of the objects (their fields, for objects written in place), e.g.
        /// "{ ext-KeyUsage | ext-BasicConstraints, ... }".
        /// </summary>
        public override string ToString()
        {
            var sb = new StringBuilder("{ ").Append(string.Join(" | ", objects.Select(o => o.Name ?? o.ToString())));
            if (IsExtensible)
            {
                sb.Append(objects.Count > 0 ? ", ..." : "...");
            }
            return sb.Append(" }").ToString();
        }
    }
}
