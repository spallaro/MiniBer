/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Numerics;
using System.Text;

namespace MiniBer.Schema
{
    /// <summary>
    /// The tagging environment of a module (X.680 13.1).
    /// </summary>
    public enum Asn1TagDefault
    {
        Explicit,
        Implicit,
        Automatic
    }

    /// <summary>
    /// How a tag is applied (X.680 31.2).
    /// </summary>
    public enum Asn1TagMode
    {
        /// <summary>The tag wraps the encoding of the inner type ([n] EXPLICIT).</summary>
        Explicit,
        /// <summary>The tag replaces the tag of the inner type ([n] IMPLICIT).</summary>
        Implicit
    }

    /// <summary>
    /// The kind of an ASN.1 type.
    /// </summary>
    public enum Asn1TypeKind
    {
        Boolean,
        Integer,
        Enumerated,
        Real,
        Null,
        BitString,
        OctetString,
        ObjectIdentifier,
        RelativeOid,
        /// <summary>A restricted character string: UniversalType says which one.</summary>
        CharacterString,
        /// <summary>UTCTime, GeneralizedTime and the X.680 time types: UniversalType says which one.</summary>
        Time,
        Sequence,
        Set,
        SequenceOf,
        SetOf,
        Choice,
        /// <summary>ANY or ANY DEFINED BY (1988 syntax).</summary>
        Any,
        /// <summary>
        /// A type MiniBer can't describe (information object class fields, parameterized
        /// references, INSTANCE OF): its values are kept as plain nodes.
        /// </summary>
        OpenType,
        /// <summary>EXTERNAL, EMBEDDED PDV, CHARACTER STRING.</summary>
        Other,
        /// <summary>A reference to a type defined elsewhere: see ReferenceName and Resolve().</summary>
        Reference
    }

    /// <summary>
    /// The kind of an ASN.1 value in module text.
    /// </summary>
    public enum Asn1ValueKind
    {
        Integer,
        Boolean,
        Null,
        /// <summary>"text"</summary>
        String,
        /// <summary>'0101'B</summary>
        BinaryString,
        /// <summary>'0AFF'H</summary>
        HexString,
        /// <summary>A name: a value reference, a named number, an enumeration item; Number is set for name(number).</summary>
        Identifier,
        /// <summary>{ ... }: OBJECT IDENTIFIER, SEQUENCE, SET, BIT STRING named bits... Elements has the contents.</summary>
        Braces,
        /// <summary>name : value, a CHOICE value.</summary>
        Choice,
        /// <summary>MIN, MAX, PLUS-INFINITY, MINUS-INFINITY.</summary>
        Special,
        /// <summary>A real number with a fraction or an exponent: 3.14, 1.5E3.</summary>
        Real
    }

    /// <summary>
    /// A warning about a module: a construct MiniBer doesn't support, an import from a module
    /// that was not given. Parsing goes on: unsupported types become Asn1TypeKind.OpenType.
    /// </summary>
    public sealed class Asn1Diagnostic
    {
        internal Asn1Diagnostic(string message, string? moduleName, int line, int column)
        {
            Message = message;
            ModuleName = moduleName;
            Line = line;
            Column = column;
        }

        public string Message { get; }
        public string? ModuleName { get; }
        public int Line { get; }
        public int Column { get; }

        public override string ToString() =>
            ModuleName == null
                ? $"{Message} (line {Line}, column {Column})"
                : $"{Message} (module {ModuleName}, line {Line}, column {Column})";
    }

    /// <summary>
    /// A name and number: INTEGER named numbers, ENUMERATED items, BIT STRING named bits.
    /// </summary>
    public sealed class Asn1NamedNumber
    {
        internal Asn1NamedNumber(string name, Asn1Value? value, bool isExtension)
        {
            Name = name;
            Value = value;
            IsExtensionAddition = isExtension;
        }

        public string Name { get; }

        /// <summary>
        /// The number, once resolved (ENUMERATED items without a number are numbered automatically).
        /// </summary>
        public BigInteger Number { get; internal set; }

        /// <summary>
        /// The value as written (a number, or a value reference), null if not written.
        /// </summary>
        public Asn1Value? Value { get; }

        /// <summary>
        /// True for ENUMERATED items after the extension marker.
        /// </summary>
        public bool IsExtensionAddition { get; }

        public override string ToString() => $"{Name}({Number})";
    }

    /// <summary>
    /// A component of a SEQUENCE or SET, or an alternative of a CHOICE.
    /// </summary>
    public sealed class Asn1Component
    {
        internal Asn1Component(string name, Asn1Type type, bool optional, Asn1Value? defaultValue, bool isExtension, int line, int column)
        {
            Name = name;
            Type = type;
            IsOptional = optional;
            DefaultValue = defaultValue;
            IsExtensionAddition = isExtension;
            Line = line;
            Column = column;
        }

        public string Name { get; internal set; }

        public Asn1Type Type { get; internal set; }

        /// <summary>
        /// OPTIONAL.
        /// </summary>
        public bool IsOptional { get; }

        /// <summary>
        /// DEFAULT value, or null.
        /// </summary>
        public Asn1Value? DefaultValue { get; }

        /// <summary>
        /// True for components after the extension marker "...".
        /// </summary>
        public bool IsExtensionAddition { get; }

        /// <summary>
        /// True if the component can be absent: OPTIONAL, DEFAULT, or an extension addition.
        /// </summary>
        public bool CanBeAbsent => IsOptional || DefaultValue != null || IsExtensionAddition;

        public int Line { get; }
        public int Column { get; }

        /// <summary>
        /// For COMPONENTS OF: the type whose components are included (replaced by them during resolution).
        /// </summary>
        internal Asn1Type? ComponentsOf { get; set; }

        // The DEFAULT value as a node, for the values that are given as one (see Asn1Schema.DefaultNodeOf):
        // built once.
#pragma warning disable CS0649 // Not assigned where the model is compiled without the codec (the generator).
        internal object? defaultNode;
#pragma warning restore CS0649

        /// <summary>
        /// The types whose DEFAULT is given as a node, built from the value written in the module, and
        /// as the element decoded from it: a REAL, and what has other values inside.
        /// </summary>
        internal static bool IsStructuredDefault(Asn1Type? definition) => definition?.Kind is
            Asn1TypeKind.Real or Asn1TypeKind.Sequence or Asn1TypeKind.Set or
            Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf or Asn1TypeKind.Choice;

        internal Asn1Component With(Asn1Type type, bool isExtension) =>
            new(Name, type, IsOptional, DefaultValue, isExtension, Line, Column);

        public override string ToString()
        {
            var sb = new StringBuilder($"{Name} {Type}");
            if (IsOptional) sb.Append(" OPTIONAL");
            if (DefaultValue != null) sb.Append(" DEFAULT ").Append(DefaultValue);
            return sb.ToString();
        }
    }

    /// <summary>
    /// A value written in module text: DEFAULT values and value assignments.
    /// </summary>
    public sealed class Asn1Value
    {
        internal Asn1Value(Asn1ValueKind kind, string text, int line, int column)
        {
            Kind = kind;
            Text = text;
            Line = line;
            Column = column;
        }

        public Asn1ValueKind Kind { get; }

        /// <summary>
        /// The value as written: the number, the name, the string without quotes, the digits of a
        /// binary or hexadecimal string.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// The integer value: of a number, of name(number), or of a value reference to an INTEGER once resolved.
        /// </summary>
        public BigInteger? Number { get; internal set; }

        /// <summary>
        /// For name(number) in braces: the number as written.
        /// </summary>
        internal BigInteger? WrittenNumber { get; set; }

        /// <summary>
        /// The dotted OBJECT IDENTIFIER (or RELATIVE-OID), once resolved.
        /// </summary>
        public string? ObjectIdentifier { get; internal set; }

        /// <summary>
        /// For Braces: the values inside, in order (commas are not kept). For Choice: the chosen value.
        /// </summary>
        public IReadOnlyList<Asn1Value> Elements { get; internal set; } = [];

        // name{...}: a parameterized value. Where the "{" is among the tokens of the module, and what
        // was given for the parameters of the type the value is written in.
        internal int argumentsStart = -1;
        internal Dictionary<string, Asn1Argument>? environment;

        // { ... }: where the "{" is among the tokens of the module. After a name inside other braces,
        // it is what is given for the parameters of a parameterized value: { 1 2 arc{3} }.
        internal int bracesStart = -1;

        // For a name inside a DEFAULT value: the value assignment it refers to, if it is one.
        internal Asn1ValueAssignment? referenced;

        public int Line { get; }
        public int Column { get; }

        public override string ToString() => Kind switch
        {
            Asn1ValueKind.String => $"\"{Text}\"",
            Asn1ValueKind.BinaryString => $"'{Text}'B",
            Asn1ValueKind.HexString => $"'{Text}'H",
            Asn1ValueKind.Identifier when WrittenNumber != null => $"{Text}({WrittenNumber})",
            Asn1ValueKind.Braces => "{ " + string.Join(" ", Elements) + " }",
            Asn1ValueKind.Choice => $"{Text} : {Elements[0]}",
            _ => Text,
        };
    }

    /// <summary>
    /// A value assignment: name Type ::= value.
    /// </summary>
    public sealed class Asn1ValueAssignment
    {
        internal Asn1ValueAssignment(string name, Asn1Type type, Asn1Value value, Asn1Module module)
        {
            Name = name;
            Type = type;
            Value = value;
            Module = module;
        }

        public string Name { get; }
        public Asn1Type Type { get; }
        public Asn1Value Value { get; }
        public Asn1Module Module { get; }

        // Where the "{" of the value is among the tokens of the module, if the value is in braces and
        // its type is a plain reference: it may turn out to be an information object. -1 otherwise.
        internal int bodyStart = -1;

        public override string ToString() => $"{Name} {Type} ::= {Value}";
    }

    /// <summary>
    /// "@component" in a table constraint (X.682 10.7): the component that identifies the object.
    /// </summary>
    /// <param name="levels">The dots after "@": 1 for a component of the innermost SEQUENCE or SET
    /// the constraint is written in, one more for each level out; 0 for a path from the outermost.</param>
    /// <param name="path">The component, and the components inside it.</param>
    internal sealed class Asn1AtReference(int levels, string[] path)
    {
        public int Levels { get; } = levels;
        public string[] Path { get; } = path;

        public override string ToString() => string.Join(".", Path);
    }

    internal enum Asn1ParameterKind
    {
        Type,
        Value,
        Object,
        ObjectSet,
        Class,
        ValueSet,
        Unsupported,
    }

    /// <summary>
    /// A parameter of a parameterized type (X.683 8): "Name", or "Governor : name".
    /// </summary>
    internal sealed class Asn1Parameter(string name, bool hasGovernor, string? governor, string? governorModule)
    {
        public string Name { get; } = name;
        public bool HasGovernor { get; } = hasGovernor;

        // The governor, when it is a reference: a type or a class. Null for other types (INTEGER...).
        public string? Governor { get; } = governor;
        public string? GovernorModule { get; } = governorModule;
    }

    /// <summary>
    /// "Name { parameters } ::= Type", kept as it is: the type is read each time it is used, with
    /// what is given for the parameters.
    /// </summary>
    internal sealed class Asn1ParameterizedType(string name, Asn1Module module, List<Asn1Parameter> parameters, int bodyStart)
    {
        public string Name { get; } = name;
        public Asn1Module Module { get; } = module;
        public List<Asn1Parameter> Parameters { get; } = parameters;
        public int BodyStart { get; } = bodyStart;

        // For a parameterized object or object set, "name { parameters } CLASS ::= { ... }": the class
        // as written (it can be one of the parameters), and whether it is a set.
        public string? Governor { get; set; }
        public string? GovernorModule { get; set; }
        public bool IsSet { get; set; }

        // Name { parameters } Type ::= { values }: a parameterized set of values of a type. The body
        // starts at the type.
        public bool IsValueSet { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
    }

    /// <summary>
    /// What is given for a parameter where a parameterized type is used.
    /// </summary>
    internal sealed class Asn1Argument
    {
        public Asn1Type? Type;
        public Asn1Value? Value;
        public Asn1Object? Object;
        public Asn1ObjectSet? ObjectSet;

        // For a parameter that stands for a class: AlgorithmIdentifier{SIGNATURE-ALGORITHM, {...}}.
        public Asn1Class? Class;

        // An object given by name, until it is found.
        public string? Reference;

        // As written, with the parameters of the type it is written in replaced.
        public string Text = "";
    }

    /// <summary>
    /// "Name GOVERNOR ::= { ... }", kept until the modules are resolved: an object set if the
    /// governor is a class.
    /// </summary>
    internal sealed class Asn1PendingSet(string name, string governor, string? governorModule, int bodyStart, int line, int column)
    {
        // Where the governor is among the tokens: one name, or Module.Name, then "::=" and the "{".
        public int GovernorStart => GovernorArguments >= 0 ? GovernorArguments - 1 : BodyStart - (GovernorModule != null ? 4 : 2);

        // Name CLASS{...} ::= { ... }: where the "{" of what is given for the parameters of the class is.
        public int GovernorArguments { get; set; } = -1;

        public string Name { get; } = name;
        public string Governor { get; } = governor;
        public string? GovernorModule { get; } = governorModule;
        public int BodyStart { get; } = bodyStart;
        public int Line { get; } = line;
        public int Column { get; } = column;
    }

    /// <summary>
    /// An ASN.1 module: its type and value assignments.
    /// </summary>
    public sealed class Asn1Module
    {
        internal Asn1Module(string name, int line, int column)
        {
            Name = name;
            Line = line;
            Column = column;
        }

        public string Name { get; }

        /// <summary>
        /// The module identifier (DefinitiveIdentification), dotted, if given and resolvable.
        /// </summary>
        public string? ObjectIdentifier { get; internal set; }

        public Asn1TagDefault TagDefault { get; internal set; } = Asn1TagDefault.Explicit;

        /// <summary>
        /// EXTENSIBILITY IMPLIED: every SEQUENCE, SET, CHOICE and ENUMERATED is extensible.
        /// </summary>
        public bool ExtensibilityImplied { get; internal set; }

        /// <summary>
        /// Type assignments, by name, in text order.
        /// </summary>
        public IReadOnlyDictionary<string, Asn1Type> Types => types;

        /// <summary>
        /// Value assignments, by name.
        /// </summary>
        public IReadOnlyDictionary<string, Asn1ValueAssignment> Values => values;

        /// <summary>
        /// Information object classes (X.681), by name.
        /// </summary>
        public IReadOnlyDictionary<string, Asn1Class> Classes => classes;

        /// <summary>
        /// Information objects (X.681), by name.
        /// </summary>
        public IReadOnlyDictionary<string, Asn1Object> Objects => objects;

        /// <summary>
        /// Information object sets (X.681), by name.
        /// </summary>
        public IReadOnlyDictionary<string, Asn1ObjectSet> ObjectSets => objectSets;

        /// <summary>
        /// Imported symbols, with the name of the module they come from.
        /// </summary>
        public IReadOnlyDictionary<string, string> Imports => imports;

        public int Line { get; }
        public int Column { get; }

        /// <summary>
        /// The module identifier as written, resolved into ObjectIdentifier.
        /// </summary>
        internal Asn1Value? HeaderOid { get; set; }

        internal readonly Dictionary<string, Asn1Type> types = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1ValueAssignment> values = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> imports = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1Class> classes = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1Object> objects = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1ObjectSet> objectSets = new(StringComparer.Ordinal);

        // Until the modules are resolved: objects and object sets are read then, when their classes
        // are known, from the tokens of the module.
        internal readonly List<Asn1PendingSet> pendingSets = [];

        // Their names: asked for every assignment of the module.
        internal readonly HashSet<string> pendingSetNames = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1ParameterizedType> parameterized = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1ParameterizedType> parameterizedObjects = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1ParameterizedType> parameterizedValues = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, Asn1ParameterizedType> parameterizedClasses = new(StringComparer.Ordinal);
        internal List<Asn1Token>? tokens;

        /// <summary>
        /// Names of skipped assignments (classes, object sets, parameterized assignments, MACROs):
        /// references to them become open types instead of errors.
        /// </summary>
        internal readonly HashSet<string> unsupportedNames = new(StringComparer.Ordinal);
        internal readonly List<ImportedModule> importedModules = [];

        public override string ToString() => Name;
    }

    /// <summary>
    /// A module named in IMPORTS, with the position of its name.
    /// </summary>
    /// <remarks>A class, not a tuple: .NET Framework 4.6.2 has no System.ValueTuple.</remarks>
    internal sealed class ImportedModule(string module, int line, int column)
    {
        // The name as written; the name of the module with the same identifier, if no module has that name.
        public string Module { get; set; } = module;
        public int Line { get; } = line;
        public int Column { get; } = column;

        // The identifier written after the name: FROM Name { iso(1) ... }.
        public Asn1Value? Identifier { get; set; }
    }

    /// <summary>
    /// An ASN.1 type, as written in a module.
    /// </summary>
    /// <remarks>
    /// Tag and TagMode describe the tag written on this type (after automatic tagging). A Reference
    /// keeps its own tag; Resolve() gives the referenced definition. Use Asn1Schema to get types.
    /// </remarks>
    public sealed class Asn1Type
    {
        internal Asn1Type(Asn1TypeKind kind, Asn1Module module, int line, int column)
        {
            Kind = kind;
            Module = module;
            Line = line;
            Column = column;
        }

        public Asn1TypeKind Kind { get; internal set; }

        /// <summary>
        /// The module where the type is written.
        /// </summary>
        public Asn1Module Module { get; }

        /// <summary>
        /// The name, for types defined by a type assignment (Name ::= ...); null for inner types.
        /// </summary>
        public string? Name { get; internal set; }

        /// <summary>
        /// The universal type, for built-in types (e.g. Utf8String for a CharacterString,
        /// UtcTime for a Time, Sequence for a SEQUENCE). Null for CHOICE, ANY, open types and references.
        /// </summary>
        public UniversalTypes? UniversalType { get; internal set; }

        /// <summary>
        /// The tag written on this type ([APPLICATION 1], [0]...), or null.
        /// </summary>
        public Tag? Tag { get; internal set; }

        /// <summary>
        /// The mode of Tag, as resolved from the text (IMPLICIT/EXPLICIT) and the module's tag default.
        /// Null if the type has no tag.
        /// </summary>
        public Asn1TagMode? TagMode { get; internal set; }

        /// <summary>
        /// The mode written in the text, if any.
        /// </summary>
        internal Asn1TagMode? WrittenTagMode { get; set; }

        /// <summary>
        /// Components of a SEQUENCE or SET, alternatives of a CHOICE (COMPONENTS OF already expanded).
        /// </summary>
        public IReadOnlyList<Asn1Component> Components { get; internal set; } = [];

        /// <summary>
        /// True if SEQUENCE, SET, CHOICE or ENUMERATED has the extension marker "...".
        /// </summary>
        public bool IsExtensible { get; internal set; }

        /// <summary>
        /// The element type of SEQUENCE OF and SET OF.
        /// </summary>
        public Asn1Type? ElementType { get; internal set; }

        /// <summary>
        /// The element name of SEQUENCE OF and SET OF, if written (SEQUENCE OF name Type).
        /// </summary>
        public string? ElementName { get; internal set; }

        /// <summary>
        /// Named numbers of INTEGER, items of ENUMERATED, named bits of BIT STRING.
        /// </summary>
        public IReadOnlyList<Asn1NamedNumber> NamedNumbers { get; internal set; } = [];

        /// <summary>
        /// For ANY DEFINED BY: the name of the component that identifies the type.
        /// </summary>
        public string? DefinedBy { get; internal set; }

        /// <summary>
        /// For references: the name of the referenced type.
        /// </summary>
        public string? ReferenceName { get; internal set; }

        // Name{...}: where the "{" is among the tokens of the module; -1 for a plain reference.
        internal int argumentsStart = -1;

        // CLASS{...}.&field: where the "{" is, for a field of a parameterized class.
        internal int classArgumentsStart = -1;

        // identifier < Type, a selection type (X.680 30): the alternative, and the CHOICE as written.
        internal string? selection;
        internal Asn1Type? selectionOf;

        /// <summary>
        /// For a type written as a field of an information object class: the field. EXTENSION.&amp;id
        /// is a reference to the type of the field; EXTENSION.&amp;ExtnType is an open type.
        /// </summary>
        public Asn1ClassField? ClassField { get; internal set; }

        /// <summary>
        /// The object set of a table constraint (X.682 10), e.g. CertExtensions for
        /// EXTENSION.&amp;ExtnType({CertExtensions}{@extnID}): the value is of an object of the set, the
        /// one DefinedBy says.
        /// </summary>
        public Asn1ObjectSet? ObjectSet { get; internal set; }

        /// <summary>
        /// The type of a contents constraint (X.682 11): for OCTET STRING (CONTAINING Type) and
        /// BIT STRING (CONTAINING Type), the type of the value encoded in the string.
        /// </summary>
        public Asn1Type? Contained { get; internal set; }

        // CLASS.&field as written, until the modules are resolved.
        internal string? classReference;
        internal string? classModule;
        internal string? classFieldPath;

        // The class of an INSTANCE OF, on the two components it stands for.
        internal string? instanceOf;

        // ({ObjectSet}...): where the "{" is among the tokens of the module.
        internal int tableStart = -1;

        // ({ObjectSet}{@a, @.b}): the components that say which object of the set the value is of.
        internal List<Asn1AtReference>? atComponents;

        // For a type read as part of a parameterized type: what was given for the parameters.
        internal Dictionary<string, Asn1Argument>? environment;

        // For a parameterized type read for one of its uses: the names of what was given for its
        // parameters, when each has one (a type, a value, an object or an object set by name). The
        // generator names the class after them.
        internal List<string>? argumentNames;

        /// <summary>
        /// For references written as Module.Type: the module name.
        /// </summary>
        public string? ReferenceModule { get; internal set; }

        /// <summary>
        /// For references, after resolution: the referenced type. Null if it comes from a module that
        /// was not given (see Asn1Schema.Diagnostics).
        /// </summary>
        public Asn1Type? Target { get; internal set; }

        /// <summary>
        /// The constraint text, if any (e.g. "SIZE (1..MAX)"), not interpreted.
        /// </summary>
        public string? Constraint { get; internal set; }

        /// <summary>
        /// True when Constraint is a single value range, "(lower..upper)", whose bounds could be
        /// resolved (numbers, MIN, MAX, INTEGER value references) and that is not extensible.
        /// </summary>
        internal bool HasValueRange { get; set; }

        /// <summary>
        /// Used by the decoder: the tags a value of this type can start with, once computed
        /// (a set of tags, or a marker for "any tag").
        /// </summary>
#if !MINIBER_GENERATOR
        internal object? FirstTagsCache;

        /// <summary>
        /// Used by the decoder: Constraint, parsed (an Asn1Constraint), once it was needed.
        /// </summary>
        internal object? ConstraintCache;
#endif

        /// <summary>
        /// Bounds of the value range; null for MIN and MAX.
        /// </summary>
        internal BigInteger? RangeMinimum { get; set; }

        internal BigInteger? RangeMaximum { get; set; }

        public int Line { get; }
        public int Column { get; }

        internal List<Asn1Component> ParsedComponents { get; } = [];

        /// <summary>
        /// The definition behind references: follows Target until a type that is not a reference.
        /// Returns null if a reference can't be resolved (import from a module not given).
        /// Tags of the references followed are not part of the result: see Tag on each type.
        /// </summary>
        public Asn1Type? Resolve()
        {
            var t = this;
            for (int guard = 0; t != null && t.Kind == Asn1TypeKind.Reference; guard++)
            {
                if (guard > 1000) return null;
                t = t.Target;
            }
            return t;
        }

        internal Asn1Type Clone() => (Asn1Type)MemberwiseClone();

        public override string ToString()
        {
            var sb = new StringBuilder();
            if (Tag is Tag tag)
            {
                sb.Append(tag).Append(' ');
                if (TagMode != null) sb.Append(TagMode == Asn1TagMode.Explicit ? "EXPLICIT " : "IMPLICIT ");
            }
            switch (Kind)
            {
                case Asn1TypeKind.Reference:
                    sb.Append(ReferenceModule != null ? $"{ReferenceModule}.{ReferenceName}" : ReferenceName);
                    break;
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                case Asn1TypeKind.Choice:
                    sb.Append(Kind == Asn1TypeKind.Sequence ? "SEQUENCE" : Kind == Asn1TypeKind.Set ? "SET" : "CHOICE");
                    sb.Append(" { ").Append(string.Join(", ", Components.Select(c => c.ToString())));
                    if (IsExtensible) sb.Append(Components.Count > 0 ? ", ..." : "...");
                    sb.Append(" }");
                    break;
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                    sb.Append(Kind == Asn1TypeKind.SequenceOf ? "SEQUENCE OF " : "SET OF ");
                    if (ElementName != null) sb.Append(ElementName).Append(' ');
                    sb.Append(ElementType);
                    break;
                case Asn1TypeKind.Any:
                    sb.Append(DefinedBy != null ? $"ANY DEFINED BY {DefinedBy}" : "ANY");
                    break;
                case Asn1TypeKind.OpenType:
                    sb.Append(ClassField != null ? $"{classReference}.{classFieldPath}" : "open type");
                    break;
                default:
                    sb.Append(KeywordFor(Kind, UniversalType));
                    if (NamedNumbers.Count > 0)
                    {
                        sb.Append(" { ").Append(string.Join(", ", NamedNumbers)).Append(" }");
                    }
                    break;
            }
            return sb.ToString();
        }

        private static string KeywordFor(Asn1TypeKind kind, UniversalTypes? type) => kind switch
        {
            Asn1TypeKind.Boolean => "BOOLEAN",
            Asn1TypeKind.Integer => "INTEGER",
            Asn1TypeKind.Enumerated => "ENUMERATED",
            Asn1TypeKind.Real => "REAL",
            Asn1TypeKind.Null => "NULL",
            Asn1TypeKind.BitString => "BIT STRING",
            Asn1TypeKind.OctetString => "OCTET STRING",
            Asn1TypeKind.ObjectIdentifier => "OBJECT IDENTIFIER",
            Asn1TypeKind.RelativeOid => "RELATIVE-OID",
            _ => type switch
            {
                UniversalTypes.Utf8String => "UTF8String",
                UniversalTypes.IA5String => "IA5String",
                UniversalTypes.BmpString => "BMPString",
                UniversalTypes.UtcTime => "UTCTime",
                UniversalTypes.External => "EXTERNAL",
                UniversalTypes.EmbeddedPdv => "EMBEDDED PDV",
                UniversalTypes.CharacterString => "CHARACTER STRING",
                UniversalTypes.TimeOfDay => "TIME-OF-DAY",
                UniversalTypes.DateTime => "DATE-TIME",
                UniversalTypes.Date => "DATE",
                UniversalTypes.Duration => "DURATION",
                UniversalTypes.Time => "TIME",
                UniversalTypes.T61String => "TeletexString",
                UniversalTypes.ObjectDescriptor => "ObjectDescriptor",
                UniversalTypes.OidIri => "OID-IRI",
                UniversalTypes.RelativeOidIri => "RELATIVE-OID-IRI",
                null => kind.ToString(),
                _ => type.ToString()!,
            },
        };
    }
}
