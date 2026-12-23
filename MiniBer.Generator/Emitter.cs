/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;
using System.Text;
using MiniBer.Schema;

namespace MiniBer.Generator
{
    /// <summary>
    /// How a value of an ASN.1 type is represented in C#.
    /// </summary>
    internal enum ValueKind
    {
        Bool, Int32, Int64, BigInt, Real, Text, Oid, Bytes, Bits, Time, TimeText, Null, Node,
        /// <summary>OCTET STRING implicitly tagged as a string type (1988 modules, e.g. PKIX UTF8String).</summary>
        OctetText,
        Class, Enum, Flags, List
    }

    internal sealed class CsType
    {
        public ValueKind Kind;
        public string Name = "";
        public bool IsValueType;
        public CsType? Element;
        public int Universal;
        public Decl? Decl;

        /// <summary>The nullable form: Nullable&lt;T&gt; for value types, a nullable annotation for reference types.</summary>
        public string Nullable => Name + "?";
    }

    internal enum DeclKind { Sequence, Choice, Enum, Flags }

    /// <summary>
    /// A generated C# type: a class for SEQUENCE/SET/CHOICE, an enum for ENUMERATED and named bits.
    /// </summary>
    internal sealed class Decl
    {
        public DeclKind Kind;
        public string Name = "";
        public string FullName = "";
        public Asn1Type Type = null!;
        public Asn1Module Module = null!;
        /// <summary>For named types: "Module.Name", used to find the type at run time.</summary>
        public string? SchemaName;
        public Decl? Owner;
        public readonly List<Decl> Nested = [];
        public readonly HashSet<string> UsedNames = new(StringComparer.Ordinal);
        public readonly List<Member> Members = [];
        public readonly List<(string Asn1Name, string CsName, BigInteger Number)> Items = [];
        public bool Extensible;
        public string AlternativesEnum = "";
    }

    internal sealed class Member
    {
        public string Asn1Name = "";
        public string CsName = "";
        public CsType Type = null!;
        public bool Optional;
        public string? DefaultLiteral;
        /// <summary>The component has a DEFAULT, with or without a C# literal for it.</summary>
        public bool HasDefault;

        // A value whose type is found when decoding (in an object set, or in a contents constraint):
        // the property that gives it decoded, its type (null: object, the type depends on the data),
        // and whether it is a list of such values.
        public string? DecodedName;
        public CsType? DecodedType;
        public bool DecodedList;
    }

    /// <summary>
    /// Emits C# classes for the types of a schema.
    /// </summary>
    internal sealed class Emitter
    {
        private const string Holder = "MiniBerGeneratedSchema";

        private readonly Asn1Schema schema;
        private readonly string rootNamespace;
        private readonly Dictionary<Asn1Type, Decl> named = [];
        private readonly Dictionary<Asn1Type, Decl> inline = [];
        private readonly Dictionary<Asn1Module, HashSet<string>> moduleNames = [];
        private readonly List<string> warnings = [];
        private readonly Dictionary<(Asn1Module, string), CsType> moduleTypes = [];

        public Emitter(Asn1Schema schema, string rootNamespace)
        {
            this.schema = schema;
            this.rootNamespace = rootNamespace;
        }

        public IReadOnlyList<string> Warnings => warnings;

        private string Namespace(Asn1Module module) => $"{rootNamespace}.{Names.Pascal(module.Name)}";

        public List<(string HintName, string Source)> Emit(IReadOnlyList<string> texts)
        {
            // 1. Named declarations, so that references can use them.
            foreach (var module in schema.Modules)
            {
                var used = new HashSet<string>(StringComparer.Ordinal) { ModuleClassName(module) };
                moduleNames[module] = used;
                foreach (var pair in module.Types)
                {
                    var kind = DeclKindOf(pair.Value);
                    if (kind == null) continue;
                    var name = DeclName(Names.Pascal(pair.Key), kind.Value, used);
                    if (kind == DeclKind.Flags) used.Add(name + "Bits");
                    named[pair.Value] = new Decl
                    {
                        Kind = kind.Value,
                        Name = name,
                        FullName = $"global::{Namespace(module)}.{name}",
                        Type = pair.Value,
                        Module = module,
                        SchemaName = $"{module.Name}.{pair.Key}",
                    };
                }
            }

            // A type that is a parameterized type with its parameters (Certificate ::= SIGNED{TBSCertificate})
            // gives its name to the class of that use, which is beside it.
            foreach (var module in schema.Modules)
            {
                foreach (var pair in module.Types)
                {
                    var use = pair.Value.Kind == Asn1TypeKind.Reference ? pair.Value.Target : null;
                    if (use?.Name == null || use.Kind == Asn1TypeKind.Reference || named.ContainsKey(use) || DeclKindOf(use) is not DeclKind kind)
                    {
                        continue;
                    }
                    var used = moduleNames[module];
                    var name = DeclName(Names.Pascal(pair.Key), kind, used);
                    if (kind == DeclKind.Flags) used.Add(name + "Bits");
                    named[use] = new Decl
                    {
                        Kind = kind,
                        Name = name,
                        FullName = $"global::{Namespace(module)}.{name}",
                        Type = use,
                        Module = module,
                        SchemaName = $"{module.Name}.{pair.Key}",
                    };
                }
            }

            // 2. Members (creates the inline declarations too), and the C# type of every named type.
            foreach (var decl in named.Values.ToList())
            {
                Fill(decl);
            }
            foreach (var module in schema.Modules)
            {
                foreach (var pair in module.Types)
                {
                    moduleTypes[(module, pair.Key)] = Map(pair.Value, null, Names.Pascal(pair.Key));
                }
            }

            // 3. Code.
            var files = new List<(string, string)> { ($"{Holder}.g.cs", EmitHolder(texts)) };
            foreach (var module in schema.Modules)
            {
                files.Add(($"{Names.Pascal(module.Name)}.g.cs", EmitModule(module)));
            }
            return files;
        }

        private static string ModuleClassName(Asn1Module module) => Names.Pascal(module.Name) + "Module";

        private static DeclKind? DeclKindOf(Asn1Type t) => t.Kind switch
        {
            Asn1TypeKind.Sequence or Asn1TypeKind.Set => DeclKind.Sequence,
            Asn1TypeKind.Choice => DeclKind.Choice,
            Asn1TypeKind.Enumerated => DeclKind.Enum,
            Asn1TypeKind.BitString when IsFlags(t) => DeclKind.Flags,
            _ => null,
        };

        private static bool IsFlags(Asn1Type t) =>
            t.NamedNumbers.Count > 0 && t.NamedNumbers.All(n => n.Number >= 0 && n.Number < 64);

        // ---------------------------------------------------------------
        // Mapping.
        // ---------------------------------------------------------------

        // The members every generated class has: a component can't have their names, nor can the class
        // (a member can't be named as its type).
        private static readonly string[] SequenceMembers =
            ["Decode", "Encode", "FromElement", "ToValue", "AsnType", "UnknownExtensions", "ToJson", "FromJson", "ToXml", "FromXml"];

        private static readonly string[] ChoiceMembers =
            ["Decode", "Encode", "FromElement", "ToValue", "AsnType", "Choice", "UnknownAlternative", "Set", "None", "ToJson", "FromJson", "ToXml", "FromXml"];

        /// <summary>
        /// The name of a declaration: the name asked for, with 2, 3... if it is taken, or if it is the
        /// name of a member the class of that kind has (Decode ::= SEQUENCE { ... } is class Decode2).
        /// </summary>
        private static string DeclName(string name, DeclKind kind, HashSet<string> used)
        {
            string[] members = kind == DeclKind.Sequence ? SequenceMembers : kind == DeclKind.Choice ? ChoiceMembers : [];
            var candidate = name;
            for (int i = 2; Array.IndexOf(members, candidate) >= 0 || !used.Add(candidate); i++)
            {
                candidate = name + i;
            }
            return candidate;
        }

        private void Fill(Decl decl)
        {
            decl.UsedNames.Add(decl.Name);
            switch (decl.Kind)
            {
                case DeclKind.Sequence:
                    foreach (var reserved in SequenceMembers)
                        decl.UsedNames.Add(reserved);
                    decl.Extensible = decl.Type.IsExtensible;
                    bool unnamedSeen = false;
                    foreach (var c in decl.Type.Components)
                    {
                        // 1988 syntax: a component without a name. One per type can be told apart (its
                        // name is ""): it takes the name of its type.
                        string baseName = c.Name;
                        if (c.Name.Length == 0)
                        {
                            if (unnamedSeen)
                            {
                                warnings.Add($"{decl.SchemaName ?? decl.Name}: only one component without a name per type is supported: the others are not generated.");
                                continue;
                            }
                            unnamedSeen = true;
                            baseName = c.Type.ReferenceName ?? "Value";
                        }
                        var csName = Names.Unique(Names.Pascal(baseName), decl.UsedNames);
                        var type = Map(c.Type, decl, Names.Pascal(baseName));
                        var member = new Member
                        {
                            Asn1Name = c.Name,
                            CsName = csName,
                            Type = type,
                            Optional = c.IsOptional || c.IsExtensionAddition || (c.DefaultValue != null && DefaultLiteral(type, c) == null),
                            DefaultLiteral = c.DefaultValue != null ? DefaultLiteral(type, c) : null,
                            HasDefault = c.DefaultValue != null,
                        };
                        decl.Members.Add(member);
                        if (c.Name.Length > 0)
                        {
                            FindDecoded(member, c.Type, decl);
                        }
                    }
                    break;

                case DeclKind.Choice:
                    foreach (var reserved in ChoiceMembers)
                        decl.UsedNames.Add(reserved);
                    decl.Extensible = decl.Type.IsExtensible;
                    decl.AlternativesEnum = Names.Unique("Alternatives", decl.UsedNames);
                    foreach (var c in decl.Type.Components)
                    {
                        if (c.Name.Length == 0) continue;
                        var csName = Names.Unique(Names.Pascal(c.Name), decl.UsedNames);
                        decl.Members.Add(new Member { Asn1Name = c.Name, CsName = csName, Type = Map(c.Type, decl, Names.Pascal(c.Name)), Optional = true });
                    }
                    break;

                case DeclKind.Enum:
                case DeclKind.Flags:
                {
                    var used = new HashSet<string>(StringComparer.Ordinal);
                    if (decl.Kind == DeclKind.Flags) used.Add("None");
                    foreach (var n in decl.Type.NamedNumbers)
                    {
                        decl.Items.Add((n.Name, Names.Unique(Names.Pascal(n.Name), used), n.Number));
                    }
                    break;
                }
            }
        }

        /// <summary>
        /// The open type of a position whose type is found in an object set: CLASS.&amp;Type({Set}{@id}).
        /// </summary>
        private static Asn1Type? TableOf(Asn1Type? type)
        {
            for (int guard = 0; type != null && guard < 1000; guard++)
            {
                if (type.Kind == Asn1TypeKind.OpenType)
                {
                    return type.ObjectSet != null && type.atComponents != null && type.atComponents.Count > 0 && type.ClassField != null ? type : null;
                }
                type = type.Kind == Asn1TypeKind.Reference ? type.Target : null;
            }
            return null;
        }

        private static Asn1Type? ContainedOf(Asn1Type? type)
        {
            for (int guard = 0; type != null && guard < 1000; guard++)
            {
                if (type.Contained != null) return type.Contained;
                type = type.Kind == Asn1TypeKind.Reference ? type.Target : null;
            }
            return null;
        }

        /// <summary>
        /// A component whose value has a type found when decoding gets one more property, with the
        /// value decoded: of that type when the schema says it (OCTET STRING (CONTAINING Type)), an
        /// object when it depends on the data (a type found in an object set).
        /// </summary>
        private void FindDecoded(Member member, Asn1Type position, Decl decl)
        {
            var definition = position.Resolve();
            var contained = definition?.Kind is Asn1TypeKind.OctetString or Asn1TypeKind.BitString ? ContainedOf(position) : null;
            if (definition?.Kind == Asn1TypeKind.OpenType && TableOf(position) != null)
            {
                // The type is found in an object set.
            }
            else if (definition?.Kind is Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf && TableOf(definition.ElementType) != null)
            {
                member.DecodedList = true;
            }
            else if (contained != null && TableOf(contained) != null)
            {
                // The type of the contents is found in an object set.
            }
            else if (contained != null && contained.Resolve()?.Kind is not (null or Asn1TypeKind.OpenType or Asn1TypeKind.Any))
            {
                member.DecodedType = Map(contained, decl, member.CsName + "Decoded");
            }
            else
            {
                return;
            }
            member.DecodedName = Names.Unique(member.CsName + "Decoded", decl.UsedNames);
        }

        /// <summary>
        /// The C# type for a value at a position (a component, an element of SEQUENCE OF...).
        /// </summary>
        private CsType Map(Asn1Type position, Decl? owner, string baseName)
        {
            Asn1Type? t = position;
            string? range = null;
            int implicitString = 0;
            for (int guard = 0; ; guard++)
            {
                if (t == null || guard > 1000) return Simple(ValueKind.Node, "global::MiniBer.Node", false);
                if (named.TryGetValue(t, out var decl)) return DeclType(decl);
                if (range == null && t.Constraint != null && RangeOf(t.Constraint, t.Module) is string r) range = r;
                if (t.Tag is Tag tag && tag.Class == Classes.Universal && t.TagMode == Asn1TagMode.Implicit && IsStringUniversal(tag.Number))
                {
                    implicitString = tag.Number;
                }
                if (t.Kind != Asn1TypeKind.Reference) break;
                t = t.Target;
            }

            // A type with a name that is not a type of a module (those were found above): a
            // parameterized type, read for the parameters given here. One class for every use with
            // the same parameters, beside the types of the module that uses it first, named after the
            // parameterized type and what is given for its parameters: Pair{BOOLEAN} is PairBoolean.
            if (t.Name != null && DeclKindOf(t) != null)
            {
                baseName = Names.Pascal(t.Name) + string.Concat((t.argumentNames ?? []).Select(ArgumentName));
                return DeclType(Inline(t, null, baseName, DeclKindOf(t)!.Value, position.Module));
            }

            switch (t.Kind)
            {
                case Asn1TypeKind.Boolean:
                    return Simple(ValueKind.Bool, "bool", true);
                case Asn1TypeKind.Integer:
                    return range switch
                    {
                        "int" => Simple(ValueKind.Int32, "int", true),
                        "long" => Simple(ValueKind.Int64, "long", true),
                        _ => Simple(ValueKind.BigInt, "global::System.Numerics.BigInteger", true),
                    };
                case Asn1TypeKind.Null:
                    return Simple(ValueKind.Null, "global::MiniBer.Schema.Asn1Null", true);
                case Asn1TypeKind.Real:
                    return Simple(ValueKind.Real, "double", true);
                case Asn1TypeKind.OctetString when implicitString != 0:
                    return new CsType { Kind = ValueKind.OctetText, Name = "string", Universal = implicitString };
                case Asn1TypeKind.OctetString:
                    return Simple(ValueKind.Bytes, "byte[]", false);
                case Asn1TypeKind.BitString when IsFlags(t):
                    return DeclType(Inline(t, owner, baseName + "Flags", DeclKind.Flags));
                case Asn1TypeKind.BitString:
                    return Simple(ValueKind.Bits, "global::MiniBer.BitString", false);
                case Asn1TypeKind.ObjectIdentifier:
                case Asn1TypeKind.RelativeOid:
                    return Simple(ValueKind.Oid, "string", false);
                case Asn1TypeKind.CharacterString:
                    return Simple(ValueKind.Text, "string", false);
                case Asn1TypeKind.Time when t.UniversalType is UniversalTypes.UtcTime or UniversalTypes.GeneralizedTime:
                    return Simple(ValueKind.Time, "global::System.DateTimeOffset", true);
                case Asn1TypeKind.Time:
                    return Simple(ValueKind.TimeText, "string", false);
                case Asn1TypeKind.Enumerated:
                    return DeclType(Inline(t, owner, baseName + "Kind", DeclKind.Enum));
                case Asn1TypeKind.Sequence:
                case Asn1TypeKind.Set:
                    return DeclType(Inline(t, owner, baseName + "Value", DeclKind.Sequence));
                case Asn1TypeKind.Choice:
                    return DeclType(Inline(t, owner, baseName + "Choice", DeclKind.Choice));
                case Asn1TypeKind.SequenceOf:
                case Asn1TypeKind.SetOf:
                {
                    // T ::= SEQUENCE OF T: a list of lists of lists, without end.
                    if (!mappingLists.Add(t))
                    {
                        throw new Asn1SchemaException(
                            $"{t.Name ?? "A type"} is a list of itself: no C# type can be written for it.", t.Module.Name, t.Line, t.Column);
                    }
                    CsType element;
                    try
                    {
                        element = Map(t.ElementType!, owner, baseName + "Item");
                    }
                    finally
                    {
                        mappingLists.Remove(t);
                    }
                    return new CsType
                    {
                        Kind = ValueKind.List,
                        Name = $"global::System.Collections.Generic.List<{element.Name}>",
                        Element = element,
                    };
                }
                default:
                    // ANY, open types, REAL, EXTERNAL, EMBEDDED PDV, CHARACTER STRING: kept as nodes.
                    return Simple(ValueKind.Node, "global::MiniBer.Node", false);
            }
        }

        /// <summary>
        /// A part of a class name from the name of what is given for a parameter: BOOLEAN is Boolean,
        /// OCTET STRING is OctetString, ub-name is UbName, UTF8String and CertExtensions as they are.
        /// </summary>
        private static string ArgumentName(string name) =>
            name.Any(char.IsLower)
                ? Names.Pascal(name)
                : string.Concat(name.Split(' ', '-').Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant()));

        private Decl Inline(Asn1Type t, Decl? owner, string name, DeclKind kind, Asn1Module? beside = null)
        {
            if (inline.TryGetValue(t, out var existing)) return existing;
            Decl decl;
            if (owner == null)
            {
                var module = beside ?? t.Module;
                var used = moduleNames[module];
                var unique = DeclName(name, kind, used);
                if (kind == DeclKind.Flags) used.Add(unique + "Bits");
                decl = new Decl { Kind = kind, Name = unique, FullName = $"global::{Namespace(module)}.{unique}", Type = t, Module = module };
                topLevelInline.Add(decl);
            }
            else
            {
                var unique = DeclName(name, kind, owner.UsedNames);
                if (kind == DeclKind.Flags) owner.UsedNames.Add(unique + "Bits");
                decl = new Decl { Kind = kind, Name = unique, FullName = $"{owner.FullName}.{unique}", Type = t, Module = owner.Module, Owner = owner };
                owner.Nested.Add(decl);
            }
            inline[t] = decl;
            Fill(decl);
            return decl;
        }

        private readonly List<Decl> topLevelInline = [];

        /// <summary>
        /// The SEQUENCE OF and SET OF types whose element type is being worked out.
        /// </summary>
        private readonly HashSet<Asn1Type> mappingLists = [];

        private static CsType DeclType(Decl decl) => new()
        {
            Kind = decl.Kind switch
            {
                DeclKind.Enum => ValueKind.Enum,
                DeclKind.Flags => ValueKind.Flags,
                _ => ValueKind.Class,
            },
            Name = decl.FullName,
            IsValueType = decl.Kind is DeclKind.Enum or DeclKind.Flags,
            Decl = decl,
        };

        private static CsType Simple(ValueKind kind, string name, bool valueType) =>
            new() { Kind = kind, Name = name, IsValueType = valueType };

        private static bool IsStringUniversal(int number) => (UniversalTypes)number is
            UniversalTypes.Utf8String or UniversalTypes.NumericString or UniversalTypes.PrintableString or
            UniversalTypes.T61String or UniversalTypes.VideotexString or UniversalTypes.IA5String or
            UniversalTypes.GraphicString or UniversalTypes.VisibleString or UniversalTypes.GeneralString or
            UniversalTypes.UniversalString or UniversalTypes.BmpString;

        /// <summary>
        /// "int" or "long" for an INTEGER constraint "(lo..hi)" that fits, else null. Bounds can be
        /// numbers or INTEGER value references (e.g. "(0..maxInt)").
        /// </summary>
        // Between the two ends of a range.
        private static readonly string[] RangeSign = [".."];

        private string? RangeOf(string constraint, Asn1Module module)
        {
            var text = constraint.Trim();
            if (text.Length < 2 || text[0] != '(' || text[text.Length - 1] != ')') return null;
            var parts = text.Substring(1, text.Length - 2).Split(RangeSign, StringSplitOptions.None);
            if (parts.Length != 2) return null;
            if (Bound(parts[0].Trim(), module) is not BigInteger lo || Bound(parts[1].Trim(), module) is not BigInteger hi)
            {
                return null;
            }
            if (lo >= int.MinValue && hi <= int.MaxValue) return "int";
            if (lo >= long.MinValue && hi <= long.MaxValue) return "long";
            return null;
        }

        private BigInteger? Bound(string text, Asn1Module module)
        {
            if (BigInteger.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                return number;
            }
            if (module.Values.TryGetValue(text, out var local)) return local.Value.Number;
            if (module.Imports.TryGetValue(text, out var from) && schema.TryGetValue($"{from}.{text}", out var imported))
            {
                return imported!.Value.Number;
            }
            return null;
        }

        private static string? DefaultLiteral(CsType type, Asn1Component c)
        {
            var v = c.DefaultValue!;
            switch (type.Kind)
            {
                case ValueKind.Bool when v.Kind == Asn1ValueKind.Boolean:
                    return v.Text == "TRUE" ? "true" : "false";
                case ValueKind.Int32 when v.Number is BigInteger i32:
                    return i32.ToString(CultureInfo.InvariantCulture);
                case ValueKind.Int64 when v.Number is BigInteger i64:
                    return i64.ToString(CultureInfo.InvariantCulture) + "L";
                case ValueKind.BigInt when v.Number is BigInteger big:
                    return big >= long.MinValue && big <= long.MaxValue
                        ? big.ToString(CultureInfo.InvariantCulture) + "L"
                        : $"global::System.Numerics.BigInteger.Parse({Names.Literal(big.ToString(CultureInfo.InvariantCulture))}, global::System.Globalization.CultureInfo.InvariantCulture)";
                case ValueKind.Enum when v.Number is BigInteger e:
                    return $"({type.Name})({e.ToString(CultureInfo.InvariantCulture)}L)";
                case ValueKind.Oid when v.ObjectIdentifier != null:
                    return Names.Literal(v.ObjectIdentifier);
                default:
                    return null;
            }
        }

        // ---------------------------------------------------------------
        // Conversions.
        // ---------------------------------------------------------------

        /// <summary>
        /// Expression converting an Asn1Element to the C# value.
        /// </summary>
        private static string FromElement(string e, CsType type, int depth = 0) => type.Kind switch
        {
            ValueKind.Bool => $"{e}.Boolean",
            ValueKind.Int32 => $"{e}.Int32",
            ValueKind.Int64 => $"{e}.Int64",
            ValueKind.BigInt => $"{e}.Integer",
            ValueKind.Real => $"{e}.Real",
            ValueKind.Text or ValueKind.TimeText => $"{e}.Text",
            ValueKind.Oid => $"{e}.ObjectIdentifier",
            ValueKind.Bytes => $"{e}.Bytes",
            ValueKind.Bits => $"{e}.Bits",
            ValueKind.Time => $"{e}.Time",
            // The element is asked for, though NULL has one value: the data is decoded, and checked.
            ValueKind.Null => $"global::{"{ns}"}.{Holder}.NullOf({e})",
            ValueKind.Node => $"(global::MiniBer.Node){e}.Value!",
            ValueKind.OctetText => $"global::{"{ns}"}.{Holder}.TextFromOctets({e}.Bytes, {type.Universal})",
            ValueKind.Class => $"{type.Name}.FromElement({e})",
            ValueKind.Enum => $"({type.Name}){e}.Int64",
            ValueKind.Flags => $"{BitsHelper(type.Decl!)}.From({e})",
            ValueKind.List => $"global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select({e}.Items, x{depth} => {FromElement($"x{depth}", type.Element!, depth + 1)}))",
            _ => throw new InvalidOperationException(type.Kind.ToString()),
        };

        /// <summary>
        /// Expression converting a C# value (not null) to the value Asn1Schema.Encode takes.
        /// </summary>
        private static string ToValue(string v, CsType type, int depth = 0) => type.Kind switch
        {
            ValueKind.OctetText => $"global::{"{ns}"}.{Holder}.OctetsFromText({v}, {type.Universal})",
            ValueKind.Class => $"{v}.ToValue()",
            ValueKind.Enum => $"(long){v}",
            ValueKind.Flags => $"{BitsHelper(type.Decl!)}.ToValue({v})",
            ValueKind.List => $"global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select({v}, x{depth} => (object?){ToValue($"x{depth}", type.Element!, depth + 1)}))",
            _ => $"(object){v}",
        };

        private static string BitsHelper(Decl flags) =>
            flags.FullName.Remove(flags.FullName.Length - flags.Name.Length) + flags.Name + "Bits";

        private string Fix(string code) => code.Replace("global::{ns}.", $"global::{rootNamespace}.");

        // ---------------------------------------------------------------
        // Code.
        // ---------------------------------------------------------------

        private static void Header(CodeWriter w)
        {
            w.Line("// <auto-generated>");
            w.Line("//     Generated by MiniBer.Generator from ASN.1 modules. Changes will be lost.");
            w.Line("// </auto-generated>");
            w.Line("#nullable enable");
            w.Line("#pragma warning disable CS1591, CS0108, CS0114");
            w.Line();
        }

        private string EmitHolder(IReadOnlyList<string> texts)
        {
            var w = new CodeWriter();
            Header(w);
            w.Open($"namespace {rootNamespace}");
            w.Line("/// <summary>The ASN.1 modules the classes were generated from.</summary>");
            w.Open($"internal static class {Holder}");
            w.Line("private static readonly global::System.Lazy<global::MiniBer.Schema.Asn1Schema> schema = new(() => global::MiniBer.Schema.Asn1Schema.Parse(new string[]");
            w.Line("{");
            foreach (var text in texts)
            {
                w.Line("    " + Names.Verbatim(text) + ",");
            }
            w.Line("}));");
            w.Line();
            w.Line("/// <summary>The parsed modules.</summary>");
            w.Line("internal static global::MiniBer.Schema.Asn1Schema Schema => schema.Value;");
            w.Line();
            w.Line("internal static string TextFromOctets(byte[] octets, int universalType) =>");
            w.Line("    global::MiniBer.Node.Create(global::MiniBer.Tag.Universal((global::MiniBer.UniversalTypes)universalType), octets).ReadString((global::MiniBer.UniversalTypes)universalType);");
            w.Line();
            w.Line("internal static global::MiniBer.Schema.Asn1Null NullOf(global::MiniBer.Schema.Asn1Element e) =>");
            w.Line("    e.Kind == global::MiniBer.Schema.Asn1TypeKind.Null ? global::MiniBer.Schema.Asn1Null.Value : throw new global::MiniBer.Asn1ParseException(\"NULL expected.\");");
            w.Line();
            w.Line("internal static byte[] OctetsFromText(string text, int universalType) =>");
            w.Line("    global::MiniBer.Node.String((global::MiniBer.UniversalTypes)universalType, text).Contents!;");
            w.Line();
            w.Line("private static global::System.Collections.Generic.Dictionary<global::MiniBer.Schema.Asn1Type, global::System.Func<global::MiniBer.Schema.Asn1Element, object?>>? converters;");
            w.Line();
            w.Line("/// <summary>A decoded value as the generated code gives it: the class, enum or value of its type if it is a type of the modules; otherwise a plain value, or the element.</summary>");
            w.Open("internal static object? ValueOf(global::MiniBer.Schema.Asn1Element? e)");
            w.Line("if (e == null) return null;");
            w.Line("var map = converters ??= Converters();");
            w.Open("for (var t = e.Type; t != null; t = t.Kind == global::MiniBer.Schema.Asn1TypeKind.Reference ? t.Target : null)");
            w.Line("if (map.TryGetValue(t, out var convert)) return convert(e);");
            w.Close();
            w.Line("if (e.Kind == global::MiniBer.Schema.Asn1TypeKind.Null) return global::MiniBer.Schema.Asn1Null.Value;");
            w.Line("return e.Kind is global::MiniBer.Schema.Asn1TypeKind.Sequence or global::MiniBer.Schema.Asn1TypeKind.Set or global::MiniBer.Schema.Asn1TypeKind.SequenceOf or global::MiniBer.Schema.Asn1TypeKind.SetOf or global::MiniBer.Schema.Asn1TypeKind.Choice ? e : e.Value;");
            w.Close();
            w.Line();
            w.Open("private static global::System.Collections.Generic.Dictionary<global::MiniBer.Schema.Asn1Type, global::System.Func<global::MiniBer.Schema.Asn1Element, object?>> Converters()");
            w.Line("var map = new global::System.Collections.Generic.Dictionary<global::MiniBer.Schema.Asn1Type, global::System.Func<global::MiniBer.Schema.Asn1Element, object?>>();");
            foreach (var pair in moduleTypes.OrderBy(p => p.Key.Item1.Name, StringComparer.Ordinal).ThenBy(p => p.Key.Item2, StringComparer.Ordinal))
            {
                if (pair.Value.Kind == ValueKind.Node) continue;
                w.Line($"map[Schema.GetType({Names.Literal(pair.Key.Item1.Name + "." + pair.Key.Item2)})] = e => (object?){FromElement("e", pair.Value)};");
            }
            w.Line("return map;");
            w.Close();
            w.Close();
            w.Close();
            return Fix(w.ToString());
        }

        private string EmitModule(Asn1Module module)
        {
            var w = new CodeWriter();
            Header(w);
            w.Open($"namespace {Namespace(module)}");

            foreach (var decl in named.Values.Where(d => d.Module == module))
            {
                EmitDecl(w, decl);
                w.Line();
            }
            foreach (var decl in topLevelInline.Where(d => d.Module == module))
            {
                EmitDecl(w, decl);
                w.Line();
            }
            EmitModuleClass(w, module);
            w.Close();
            return Fix(w.ToString());
        }

        private static string Summary(string text)
        {
            if (text.Length > 300) text = text.Remove(300) + "...";
            // The text is written in a comment of one line. A string of the module can hold line
            // ends, and what follows one would be read as C#: every character that ends a line for
            // the compiler, and the other control characters, become a space.
            var line = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                line.Append(char.IsControl(c) || c == '\u2028' || c == '\u2029' ? ' ' : c);
            }
            return line.ToString().Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private void EmitDecl(CodeWriter w, Decl decl)
        {
            var what = decl.SchemaName != null ? $"{decl.SchemaName} ::= {decl.Type}" : decl.Type.ToString();
            w.Line($"/// <summary>ASN.1: {Summary(what)}</summary>");
            switch (decl.Kind)
            {
                case DeclKind.Enum:
                    w.Open($"public enum {decl.Name} : long");
                    foreach (var (_, cs, number) in decl.Items)
                    {
                        w.Line($"{cs} = {number.ToString(CultureInfo.InvariantCulture)},");
                    }
                    w.Close();
                    break;

                case DeclKind.Flags:
                    w.Line("[global::System.Flags]");
                    w.Open($"public enum {decl.Name} : ulong");
                    w.Line("None = 0,");
                    foreach (var (_, cs, number) in decl.Items)
                    {
                        w.Line($"{cs} = 1UL << {number.ToString(CultureInfo.InvariantCulture)},");
                    }
                    w.Close();
                    w.Line();
                    w.Line($"/// <summary>Named bits of {decl.Name}.</summary>");
                    w.Open($"internal static class {decl.Name}Bits");
                    w.Open($"internal static {decl.FullName} FromNames(global::System.Collections.Generic.IReadOnlyList<string> names)");
                    w.Line($"var value = {decl.FullName}.None;");
                    w.Open("foreach (var name in names)");
                    w.Open("switch (name)");
                    foreach (var (asn, cs, _) in decl.Items)
                    {
                        w.Line($"case {Names.Literal(asn)}: value |= {decl.FullName}.{cs}; break;");
                    }
                    w.Close();
                    w.Close();
                    w.Line("return value;");
                    w.Close();
                    w.Line();
                    w.Open($"internal static global::System.Collections.Generic.List<string> ToNames({decl.FullName} value)");
                    w.Line("var names = new global::System.Collections.Generic.List<string>();");
                    foreach (var (asn, cs, _) in decl.Items)
                    {
                        w.Line($"if ((value & {decl.FullName}.{cs}) != 0) names.Add({Names.Literal(asn)});");
                    }
                    w.Line("return names;");
                    w.Close();
                    w.Line();
                    // A bit that is set and has no name is kept too. The enum holds the first 64 bits.
                    w.Open($"internal static {decl.FullName} From(global::MiniBer.Schema.Asn1Element element)");
                    w.Line("var value = (ulong)FromNames(element.NamedBits);");
                    w.Open("if (element.Value is global::MiniBer.BitString bits)");
                    w.Open("for (int i = 0; i < bits.Length; i++)");
                    w.Line("if (!bits[i]) continue;");
                    // As an INTEGER that doesn't fit its property: said, not lost.
                    w.Line($"if (i >= 64) throw new global::MiniBer.Asn1ParseException(\"Bit \" + i + \" is set: {decl.Name} holds the first 64 bits.\");");
                    w.Line("value |= 1UL << i;");
                    w.Close();
                    w.Close();
                    w.Line($"return ({decl.FullName})value;");
                    w.Close();
                    w.Line();
                    // Names alone are what the schema takes for named bits; with other bits, the bits themselves.
                    string named = string.Join(" | ", decl.Items.Select(i => $"{decl.FullName}.{i.CsName}"));
                    w.Open($"internal static object ToValue({decl.FullName} value)");
                    w.Line($"if ((value & ~({named})) == 0) return ToNames(value);");
                    w.Line("int length = 64;");
                    w.Line("while (((ulong)value & (1UL << (length - 1))) == 0) length--;");
                    w.Line("var bytes = new byte[(length + 7) / 8];");
                    w.Open("for (int i = 0; i < length; i++)");
                    w.Line("if (((ulong)value & (1UL << i)) != 0) bytes[i / 8] |= (byte)(0x80 >> (i % 8));");
                    w.Close();
                    w.Line("return new global::MiniBer.BitString(bytes, bytes.Length * 8 - length);");
                    w.Close();
                    w.Close();
                    break;

                case DeclKind.Sequence:
                    EmitSequence(w, decl);
                    break;

                case DeclKind.Choice:
                    EmitChoice(w, decl);
                    break;
            }
        }

        private void EmitNestedAndCodec(CodeWriter w, Decl decl)
        {
            foreach (var nested in decl.Nested)
            {
                EmitDecl(w, nested);
                w.Line();
            }
            if (decl.SchemaName == null) return;

            w.Line($"private static global::MiniBer.Schema.Asn1Type? asnType;");
            w.Line();
            w.Line("/// <summary>The ASN.1 type of this class.</summary>");
            w.Line($"internal static global::MiniBer.Schema.Asn1Type AsnType => asnType ??= global::{rootNamespace}.{Holder}.Schema.GetType({Names.Literal(decl.SchemaName)});");
            w.Line();
            w.Line($"/// <summary>Decodes BER, DER or CER data.</summary>");
            w.Line($"public static {decl.Name} Decode(byte[] data, global::MiniBer.DecodeOptions options = global::MiniBer.DecodeOptions.None) =>");
            w.Line($"    FromElement(global::{rootNamespace}.{Holder}.Schema.Decode(data, AsnType, options));");
            w.Line();
            w.Line($"/// <summary>Decodes BER, DER or CER data, with limits on its nesting and on its number of nodes (see Decoder.Decode).</summary>");
            w.Line($"public static {decl.Name} Decode(byte[] data, global::MiniBer.DecodeOptions options, int maxDepth, int maxNodes) =>");
            w.Line($"    FromElement(global::{rootNamespace}.{Holder}.Schema.Decode(data, AsnType, options, maxDepth, maxNodes));");
            w.Line();
            w.Line($"/// <summary>Encodes the value.</summary>");
            w.Line($"public byte[] Encode(global::MiniBer.EncodingRules rules = global::MiniBer.EncodingRules.Der) =>");
            w.Line($"    global::{rootNamespace}.{Holder}.Schema.Encode(AsnType, ToValue(), rules);");
            w.Line();
            w.Line($"/// <summary>The value as JSON, with the JSON Encoding Rules (X.697).</summary>");
            w.Line($"public string ToJson(bool indented = false) =>");
            w.Line($"    global::{rootNamespace}.{Holder}.Schema.ToJson(AsnType, ToValue(), indented);");
            w.Line();
            w.Line($"/// <summary>Reads JSON written with the JSON Encoding Rules.</summary>");
            w.Line($"public static {decl.Name} FromJson(string json, global::MiniBer.DecodeOptions options = global::MiniBer.DecodeOptions.None) =>");
            w.Line($"    FromElement(global::{rootNamespace}.{Holder}.Schema.FromJson(json, AsnType, options));");
            w.Line();
            w.Line($"/// <summary>The value as XML, with the basic XML Encoding Rules (X.693).</summary>");
            w.Line($"public string ToXml(bool indented = false) =>");
            w.Line($"    global::{rootNamespace}.{Holder}.Schema.ToXml(AsnType, ToValue(), indented);");
            w.Line();
            w.Line($"/// <summary>Reads XML written with the basic XML Encoding Rules.</summary>");
            w.Line($"public static {decl.Name} FromXml(string xml, global::MiniBer.DecodeOptions options = global::MiniBer.DecodeOptions.None) =>");
            w.Line($"    FromElement(global::{rootNamespace}.{Holder}.Schema.FromXml(xml, AsnType, options));");
            w.Line();
        }

        private void EmitSequence(CodeWriter w, Decl decl)
        {
            w.Open($"public sealed partial class {decl.Name}");
            EmitNestedAndCodec(w, decl);

            foreach (var m in decl.Members)
            {
                var type = m.Optional ? m.Type.Nullable : m.Type.Name;
                // A required SEQUENCE OF or SET OF starts as an empty list, so that it can be filled
                // (Items.Add, or a collection initializer) without creating it first.
                var init = m.DefaultLiteral != null ? $" = {m.DefaultLiteral};"
                    : !m.Optional && m.Type.Kind == ValueKind.List ? $" = new {m.Type.Name}();"
                    : !m.Optional && !m.Type.IsValueType ? " = default!;"
                    : "";
                w.Line($"/// <summary>{Summary(m.Asn1Name)}{(m.Optional ? " (optional)" : "")}{(m.DefaultLiteral != null ? " (has a DEFAULT)" : "")}</summary>");
                w.Line($"public {type} {m.CsName} {{ get; set; }}{init}");
                w.Line();
                if (m.DecodedName != null)
                {
                    string decoded = m.DecodedList ? "global::System.Collections.Generic.List<object?>?"
                        : m.DecodedType != null ? m.DecodedType.Nullable
                        : "object?";
                    string what = m.DecodedType != null
                        ? "with the type the schema says it contains"
                        : "with the type the object set of the schema gives for it: a generated class, enum or plain value, to cast";
                    w.Line($"/// <summary>The value in {Summary(m.Asn1Name)} as it was when this object was decoded, {what}. Null if there is none, or if the object was not decoded. It is not used to encode.</summary>");
                    w.Line($"public {decoded} {m.DecodedName} {{ get; private set; }}");
                    w.Line();
                }
            }
            if (decl.Extensible)
            {
                w.Line("/// <summary>Components of later versions of the type, kept as they are.</summary>");
                w.Line("public global::System.Collections.Generic.List<global::MiniBer.Node> UnknownExtensions { get; } = new();");
                w.Line();
            }

            w.Open($"internal static {decl.Name} FromElement(global::MiniBer.Schema.Asn1Element e)");
            w.Line($"var r = new {decl.Name}();");
            int i = 0;
            foreach (var m in decl.Members)
            {
                // An absent component with a DEFAULT that the library can't give as a value (one of a NULL, or a
                // value it can't read) has an element without a value and without a node: the property is
                // left as it is.
                string given = m.HasDefault ? $" && (!f{i}.IsDefault || f{i}.Value != null || f{i}.Node != null)" : "";
                w.Line($"if (e[{Names.Literal(m.Asn1Name)}] is {{ }} f{i}{given}) r.{m.CsName} = {FromElement($"f{i}", m.Type)};");
                if (m.DecodedName != null)
                {
                    string holder = $"global::{rootNamespace}.{Holder}";
                    if (m.DecodedList)
                    {
                        w.Line($"if (e[{Names.Literal(m.Asn1Name)}] is {{ }} g{i}) r.{m.DecodedName} = global::System.Linq.Enumerable.ToList(global::System.Linq.Enumerable.Select(g{i}.Items, x => {holder}.ValueOf(x.DefinedValue)));");
                    }
                    else if (m.DecodedType != null)
                    {
                        w.Line($"if (e[{Names.Literal(m.Asn1Name)}]?.DefinedValue is {{ }} g{i}) r.{m.DecodedName} = {FromElement($"g{i}", m.DecodedType)};");
                    }
                    else
                    {
                        w.Line($"if (e[{Names.Literal(m.Asn1Name)}]?.DefinedValue is {{ }} g{i}) r.{m.DecodedName} = {holder}.ValueOf(g{i});");
                    }
                }
                i++;
            }
            if (decl.Extensible) w.Line("r.UnknownExtensions.AddRange(e.UnknownExtensions);");
            w.Line("return r;");
            w.Close();
            w.Line();

            w.Open("internal global::MiniBer.Schema.Asn1Fields ToValue()");
            w.Line("var d = new global::MiniBer.Schema.Asn1Fields();");
            foreach (var m in decl.Members)
            {
                if (m.Optional && m.Type.IsValueType)
                {
                    w.Line($"if ({m.CsName}.HasValue) d[{Names.Literal(m.Asn1Name)}] = {ToValue($"{m.CsName}.Value", m.Type)};");
                }
                else if (!m.Type.IsValueType)
                {
                    w.Line($"if ({m.CsName} is not null) d[{Names.Literal(m.Asn1Name)}] = {ToValue(m.CsName, m.Type)};");
                }
                else
                {
                    w.Line($"d[{Names.Literal(m.Asn1Name)}] = {ToValue(m.CsName, m.Type)};");
                }
            }
            if (decl.Extensible) w.Line("d.UnknownExtensions.AddRange(UnknownExtensions);");
            w.Line("return d;");
            w.Close();
            w.Close();
        }

        private void EmitChoice(CodeWriter w, Decl decl)
        {
            var alternatives = decl.AlternativesEnum;
            w.Open($"public sealed partial class {decl.Name}");
            EmitNestedAndCodec(w, decl);

            w.Line("/// <summary>The alternatives of the CHOICE.</summary>");
            w.Open($"public enum {alternatives}");
            w.Line("None,");
            foreach (var m in decl.Members) w.Line($"{m.CsName},");
            w.Close();
            w.Line();
            w.Line("private object? value;");
            w.Line();
            w.Line("/// <summary>The chosen alternative (None if not set, or unknown).</summary>");
            w.Line($"public {alternatives} Choice {{ get; private set; }}");
            w.Line();

            foreach (var m in decl.Members)
            {
                var getter = m.Type.IsValueType
                    ? $"Choice == {alternatives}.{m.CsName} ? ({m.Type.Name}?)value : null"
                    : $"Choice == {alternatives}.{m.CsName} ? ({m.Type.Name})value! : null";
                w.Line($"/// <summary>{Summary(m.Asn1Name)}: set to choose this alternative.</summary>");
                w.Open($"public {m.Type.Nullable} {m.CsName}");
                w.Line($"get => {getter};");
                w.Line($"set => Set({alternatives}.{m.CsName}, value);");
                w.Close();
                w.Line();
            }
            if (decl.Extensible)
            {
                w.Line("/// <summary>An alternative of a later version of the type, kept as it is.</summary>");
                w.Open("public global::MiniBer.Node? UnknownAlternative");
                w.Line($"get => Choice == {alternatives}.None ? value as global::MiniBer.Node : null;");
                w.Line($"set => Set({alternatives}.None, value);");
                w.Close();
                w.Line();
            }

            w.Open($"private void Set({alternatives} choice, object? newValue)");
            w.Open("if (newValue is null)");
            w.Open("if (Choice == choice)");
            w.Line($"Choice = {alternatives}.None;");
            w.Line("value = null;");
            w.Close();
            w.Close();
            w.Open("else");
            w.Line("Choice = choice;");
            w.Line("value = newValue;");
            w.Close();
            w.Close();
            w.Line();

            w.Open($"internal static {decl.Name} FromElement(global::MiniBer.Schema.Asn1Element e)");
            w.Line($"var r = new {decl.Name}();");
            w.Open("switch (e.Choice)");
            foreach (var m in decl.Members)
            {
                w.Line($"case {Names.Literal(m.Asn1Name)}: r.{m.CsName} = {FromElement("e.Chosen!", m.Type)}; break;");
            }
            if (decl.Extensible)
            {
                w.Line("default: if (e.Chosen?.Value is global::MiniBer.Node unknown) r.UnknownAlternative = unknown; break;");
            }
            w.Close();
            w.Line("return r;");
            w.Close();
            w.Line();

            w.Open("internal object ToValue()");
            w.Open("switch (Choice)");
            foreach (var m in decl.Members)
            {
                var v = m.Type.IsValueType ? $"{m.CsName}!.Value" : $"{m.CsName}!";
                w.Line($"case {alternatives}.{m.CsName}: return new global::MiniBer.Schema.Asn1Choice({Names.Literal(m.Asn1Name)}, {ToValue(v, m.Type)});");
            }
            w.Close();
            w.Line(decl.Extensible
                ? $"return (object?)UnknownAlternative ?? throw new global::System.InvalidOperationException(\"{decl.Name}: no alternative chosen.\");"
                : $"throw new global::System.InvalidOperationException(\"{decl.Name}: no alternative chosen.\");");
            w.Close();
            w.Close();
        }

        private void EmitModuleClass(CodeWriter w, Asn1Module module)
        {
            var className = ModuleClassName(module);
            var used = new HashSet<string>(StringComparer.Ordinal);
            w.Line($"/// <summary>Values, decoders and encoders of the types of module {Summary(module.Name)}.</summary>");
            w.Open($"public static partial class {className}");

            foreach (var pair in module.Values)
            {
                var v = pair.Value.Value;
                var name = Names.Unique(Names.Pascal(pair.Key), used);
                if (v.ObjectIdentifier != null)
                {
                    w.Line($"/// <summary>{Summary(pair.Value.ToString())}</summary>");
                    w.Line($"public const string {name} = {Names.Literal(v.ObjectIdentifier)};");
                }
                else if (v.Number is BigInteger n && n >= long.MinValue && n <= long.MaxValue)
                {
                    w.Line($"/// <summary>{Summary(pair.Value.ToString())}</summary>");
                    w.Line($"public const long {name} = {n.ToString(CultureInfo.InvariantCulture)}L;");
                }
            }
            if (module.Values.Count > 0) w.Line();

            foreach (var pair in module.Types)
            {
                var schemaName = $"{module.Name}.{pair.Key}";
                var type = moduleTypes[(module, pair.Key)];
                var suffix = Names.Unique(Names.Pascal(pair.Key), used);
                var asnType = $"global::{rootNamespace}.{Holder}.Schema.GetType({Names.Literal(schemaName)})";
                w.Line($"/// <summary>Decodes a value of {Summary(schemaName)}.</summary>");
                w.Line($"public static {type.Name} Decode{suffix}(byte[] data, global::MiniBer.DecodeOptions options = global::MiniBer.DecodeOptions.None) =>");
                w.Line($"    {FromElement($"global::{rootNamespace}.{Holder}.Schema.Decode(data, {asnType}, options)", type)};");
                w.Line();
                w.Line($"/// <summary>Decodes a value of {Summary(schemaName)}, with limits on the nesting and on the number of nodes of the data.</summary>");
                w.Line($"public static {type.Name} Decode{suffix}(byte[] data, global::MiniBer.DecodeOptions options, int maxDepth, int maxNodes) =>");
                w.Line($"    {FromElement($"global::{rootNamespace}.{Holder}.Schema.Decode(data, {asnType}, options, maxDepth, maxNodes)", type)};");
                w.Line();
                w.Line($"/// <summary>Encodes a value of {Summary(schemaName)}.</summary>");
                w.Line($"public static byte[] Encode{suffix}({type.Name} value, global::MiniBer.EncodingRules rules = global::MiniBer.EncodingRules.Der) =>");
                w.Line($"    global::{rootNamespace}.{Holder}.Schema.Encode({asnType}, {ToValue("value", type)}, rules);");
                w.Line();
            }
            w.Close();
        }
    }
}
