/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Text;

namespace MiniBer.Schema
{
    /// <summary>
    /// What a field of an information object class holds (X.681 9).
    /// </summary>
    public enum Asn1FieldKind
    {
        /// <summary>A type: &amp;Type.</summary>
        Type,

        /// <summary>A value of a given type: &amp;id OBJECT IDENTIFIER.</summary>
        FixedTypeValue,

        /// <summary>A value of the type held by another field: &amp;value &amp;Type.</summary>
        VariableTypeValue,

        /// <summary>A set of values of a given type: &amp;Values INTEGER.</summary>
        ValueSet,

        /// <summary>A set of values of the type held by another field: &amp;Values &amp;Type.</summary>
        VariableTypeValueSet,

        /// <summary>An object of a class: &amp;algorithm ALGORITHM.</summary>
        Object,

        /// <summary>A set of objects of a class: &amp;Algorithms ALGORITHM.</summary>
        ObjectSet,
    }

    /// <summary>
    /// A field of an information object class.
    /// </summary>
    public sealed class Asn1ClassField
    {
        internal Asn1ClassField(string name, Asn1FieldKind kind, int line, int column)
        {
            Name = name;
            Kind = kind;
            Line = line;
            Column = column;
        }

        /// <summary>
        /// The name, without the ampersand: "id" for &amp;id, "Type" for &amp;Type.
        /// </summary>
        public string Name { get; }

        public Asn1FieldKind Kind { get; internal set; }

        /// <summary>
        /// The type of the values: for FixedTypeValue and ValueSet.
        /// </summary>
        public Asn1Type? Type { get; internal set; }

        /// <summary>
        /// The field that holds the type of the values, as written (e.g. "&amp;Type"): for
        /// VariableTypeValue and VariableTypeValueSet.
        /// </summary>
        public string? TypeField { get; internal set; }

        /// <summary>
        /// The name of the class of the objects: for Object and ObjectSet.
        /// </summary>
        public string? ClassName { get; internal set; }

        /// <summary>
        /// The class of the objects, if it is among the given modules (null for the built-in
        /// TYPE-IDENTIFIER and ABSTRACT-SYNTAX, and for classes of modules not given).
        /// </summary>
        public Asn1Class? Class { get; internal set; }

        /// <summary>
        /// UNIQUE: no two objects of a set have the same value in this field, which so identifies them.
        /// </summary>
        public bool IsUnique { get; internal set; }

        public bool IsOptional { get; internal set; }

        /// <summary>
        /// True if the field has a DEFAULT, of any kind.
        /// </summary>
        public bool HasDefault { get; internal set; }

        /// <summary>
        /// The DEFAULT of a FixedTypeValue or VariableTypeValue field.
        /// </summary>
        public Asn1Value? DefaultValue { get; internal set; }

        /// <summary>
        /// The DEFAULT of a Type field.
        /// </summary>
        public Asn1Type? DefaultType { get; internal set; }

        /// <summary>
        /// True if an object can leave the field out: OPTIONAL or with a DEFAULT.
        /// </summary>
        public bool CanBeAbsent => IsOptional || HasDefault;

        public int Line { get; }
        public int Column { get; }

        /// <summary>
        /// ASN.1 notation, e.g. "&amp;id OBJECT IDENTIFIER UNIQUE".
        /// </summary>
        public override string ToString()
        {
            var sb = new StringBuilder("&").Append(Name);
            if (Type != null) sb.Append(' ').Append(Type);
            if (TypeField != null) sb.Append(' ').Append(TypeField);
            if (ClassName != null) sb.Append(' ').Append(ClassName);
            if (IsUnique) sb.Append(" UNIQUE");
            if (IsOptional) sb.Append(" OPTIONAL");
            if (DefaultValue != null) sb.Append(" DEFAULT ").Append(DefaultValue);
            else if (DefaultType != null) sb.Append(" DEFAULT ").Append(DefaultType);
            else if (HasDefault) sb.Append(" DEFAULT ...");
            return sb.ToString();
        }
    }

    /// <summary>
    /// An item of the WITH SYNTAX of a class (X.681 10): a word to write, a field to give, or a group
    /// of items that can be left out.
    /// </summary>
    public sealed class Asn1SyntaxItem
    {
        internal Asn1SyntaxItem(string? literal, string? field, IReadOnlyList<Asn1SyntaxItem>? group)
        {
            Literal = literal;
            Field = field;
            Group = group;
        }

        /// <summary>
        /// A word (or a comma) written as it is, e.g. "IDENTIFIED" or "BY"; null for a field or a group.
        /// </summary>
        public string? Literal { get; }

        /// <summary>
        /// The name of a field, without the ampersand; null for a word or a group.
        /// </summary>
        public string? Field { get; }

        /// <summary>
        /// The items of an optional group, written in brackets; null for a word or a field.
        /// </summary>
        public IReadOnlyList<Asn1SyntaxItem>? Group { get; }

        public override string ToString() =>
            Literal ?? (Field != null ? "&" + Field : "[" + string.Join(" ", Group!) + "]");
    }

    /// <summary>
    /// An information object class (X.681): the definition of the rows of a table, each row being an
    /// information object, e.g. the extensions of a certificate with their identifier and their type.
    /// </summary>
    public sealed class Asn1Class
    {
        internal Asn1Class(string name, Asn1Module module, List<Asn1ClassField> fields, List<Asn1SyntaxItem>? syntax, int line, int column)
        {
            Name = name;
            Module = module;
            this.fields = fields;
            Syntax = syntax;
            Line = line;
            Column = column;
        }

        internal readonly List<Asn1ClassField> fields;

        public string Name { get; }

        /// <summary>
        /// The module the class is defined in.
        /// </summary>
        public Asn1Module Module { get; }

        /// <summary>
        /// The fields, in the order of the definition.
        /// </summary>
        public IReadOnlyList<Asn1ClassField> Fields => fields;

        /// <summary>
        /// The WITH SYNTAX of the class: how its objects are written. Null if it has none (objects are
        /// then written as a list of fields: { &amp;id value, &amp;Type Type }).
        /// </summary>
        public IReadOnlyList<Asn1SyntaxItem>? Syntax { get; }

        public int Line { get; }
        public int Column { get; }

        /// <summary>
        /// A field by name, with or without the ampersand; null if the class has no such field.
        /// </summary>
        public Asn1ClassField? GetField(string name)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }
            if (name.StartsWith("&", StringComparison.Ordinal))
            {
                name = name.Substring(1);
            }
            return fields.FirstOrDefault(f => f.Name == name);
        }

        /// <summary>
        /// ASN.1 notation: CLASS { fields } [WITH SYNTAX { ... }].
        /// </summary>
        public override string ToString()
        {
            var sb = new StringBuilder("CLASS { ").Append(string.Join(", ", fields)).Append(" }");
            if (Syntax != null)
            {
                sb.Append(" WITH SYNTAX { ").Append(string.Join(" ", Syntax)).Append(" }");
            }
            return sb.ToString();
        }
    }
}
