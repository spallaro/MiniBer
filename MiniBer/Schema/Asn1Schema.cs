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
    /// A set of ASN.1 modules, parsed from text, with references resolved across them.
    /// </summary>
    /// <remarks>
    /// Supported: the X.680 type notation (SEQUENCE, SET, CHOICE, OF, OPTIONAL, DEFAULT, extensions,
    /// COMPONENTS OF, tags with EXPLICIT/IMPLICIT/AUTOMATIC TAGS), the 1988 ANY DEFINED BY, value
    /// assignments (OBJECT IDENTIFIER and INTEGER values are resolved), IMPORTS between the given
    /// modules. Constraints are kept as text. Information object classes, object sets, parameterization
    /// and MACROs are not supported: they are reported in Diagnostics, and types depending on them
    /// become Asn1TypeKind.OpenType. Imports from modules that are not given are reported in
    /// Diagnostics too, and their references have a null Target.
    /// </remarks>
    public sealed partial class Asn1Schema
    {
        private readonly List<Asn1Module> modules;
        private readonly List<Asn1Diagnostic> diagnostics;

        private Asn1Schema(List<Asn1Module> modules, List<Asn1Diagnostic> diagnostics)
        {
            this.modules = modules;
            this.diagnostics = diagnostics;
        }

        /// <summary>
        /// The modules, in the order given.
        /// </summary>
        public IReadOnlyList<Asn1Module> Modules => modules;

        /// <summary>
        /// Warnings: unsupported constructs, imports from modules that were not given.
        /// </summary>
        public IReadOnlyList<Asn1Diagnostic> Diagnostics => diagnostics;

        /// <summary>
        /// Parses ASN.1 modules. Each text can hold one or more modules; modules can import from each other.
        /// </summary>
        /// <exception cref="Asn1SchemaException">Syntax error, unknown reference, invalid value.</exception>
        public static Asn1Schema Parse(params string[] texts) => Parse((IEnumerable<string>)texts);

        /// <summary>
        /// Parses ASN.1 modules. Each text can hold one or more modules; modules can import from each other.
        /// </summary>
        /// <exception cref="Asn1SchemaException">Syntax error, unknown reference, invalid value.</exception>
        public static Asn1Schema Parse(IEnumerable<string> texts)
        {
            if (texts == null)
            {
                throw new ArgumentNullException(nameof(texts));
            }
            var diagnostics = new List<Asn1Diagnostic>();
            var modules = new List<Asn1Module>();
            foreach (var text in texts)
            {
                modules.AddRange(Asn1Parser.Parse(text ?? throw new ArgumentNullException(nameof(texts)), diagnostics));
            }
            var duplicate = modules.GroupBy(m => m.Name).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null)
            {
                var second = duplicate.ElementAt(1);
                throw new Asn1SchemaException($"Module {duplicate.Key} is given twice.", second.Name, second.Line, second.Column);
            }

            var schema = new Asn1Schema(modules, diagnostics);
            new Resolver(schema).Run();
            return schema;
        }

        /// <summary>
        /// The module with the given name, or null.
        /// </summary>
        public Asn1Module? GetModule(string name) => modules.FirstOrDefault(m => m.Name == name);

        /// <summary>
        /// A type by name: "Type" (it must be defined in a single module) or "Module.Type".
        /// </summary>
        /// <exception cref="KeyNotFoundException">No such type, or "Type" is defined in more modules.</exception>
        public Asn1Type GetType(string name) =>
            TryFind(name, m => m.types, out var type, out var error) ? type! : throw new KeyNotFoundException(error);

        /// <summary>
        /// A type by name: "Type" (it must be defined in a single module) or "Module.Type".
        /// </summary>
        public bool TryGetType(string name, out Asn1Type? type) =>
            TryFind(name, m => m.types, out type, out _);

        /// <summary>
        /// A value assignment by name: "value" (defined in a single module) or "Module.value".
        /// </summary>
        /// <exception cref="KeyNotFoundException">No such value, or "value" is defined in more modules.</exception>
        public Asn1ValueAssignment GetValue(string name) =>
            TryFind(name, m => m.values, out var value, out var error) ? value! : throw new KeyNotFoundException(error);

        /// <summary>
        /// A value assignment by name: "value" (defined in a single module) or "Module.value".
        /// </summary>
        public bool TryGetValue(string name, out Asn1ValueAssignment? value) =>
            TryFind(name, m => m.values, out value, out _);

        private bool TryFind<T>(string name, Func<Asn1Module, Dictionary<string, T>> table, out T? found, out string error)
            where T : class
        {
            found = null;
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }
            int dot = name.IndexOf('.');
            if (dot > 0)
            {
                var module = GetModule(name.Substring(0, dot));
                if (module != null && table(module).TryGetValue(name.Substring(dot + 1), out found))
                {
                    error = "";
                    return true;
                }
                error = $"{name} not found.";
                return false;
            }
            var matches = modules.Where(m => table(m).ContainsKey(name)).ToList();
            if (matches.Count == 1)
            {
                found = table(matches[0])[name];
                error = "";
                return true;
            }
            error = matches.Count == 0
                ? $"{name} not found."
                : $"{name} is defined in more modules ({string.Join(", ", matches.Select(m => m.Name))}): use Module.{name}.";
            return false;
        }

        // ---------------------------------------------------------------
        // Resolution.
        // ---------------------------------------------------------------

        private sealed class Resolver(Asn1Schema schema)
        {
            private readonly HashSet<string> reportedMissingModules = [];
            private readonly HashSet<Asn1Type> expanded = [];
            private readonly HashSet<Asn1Type> expanding = [];

            public void Run()
            {
                foreach (var module in schema.modules)
                {
                    foreach (var imported in module.importedModules)
                    {
                        if (schema.GetModule(imported.Module) == null && reportedMissingModules.Add($"{module.Name}>{imported.Module}"))
                        {
                            schema.diagnostics.Add(new Asn1Diagnostic(
                                $"Module {imported.Module} is not given: types imported from it can't be resolved.",
                                module.Name, imported.Line, imported.Column));
                        }
                    }
                }

                // 1. References.
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, LinkReference);
                    foreach (var value in module.values.Values) Walk(value.Type, LinkReference);
                }

                // Information objects (values of a skipped class) can't be described: dropped.
                foreach (var module in schema.modules)
                {
                    foreach (var value in module.values.Values.Where(v => v.Type.Resolve()?.Kind == Asn1TypeKind.OpenType).ToList())
                    {
                        module.values.Remove(value.Name);
                        module.unsupportedNames.Add(value.Name);
                        schema.diagnostics.Add(new Asn1Diagnostic(
                            $"Information object {value.Name} is not supported: skipped.",
                            module.Name, value.Value.Line, value.Value.Column));
                    }
                }

                // 2. COMPONENTS OF and automatic tagging (needs the referenced SEQUENCEs).
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, Expand);
                    foreach (var value in module.values.Values) Walk(value.Type, Expand);
                }

                // 3. Tag modes, named numbers.
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, Finish);
                    foreach (var value in module.values.Values) Walk(value.Type, Finish);
                }

                // A CHOICE can't be one of its own alternatives without a tag in between: no data could
                // tell the levels apart, and decoding would never end.
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, CheckChoiceNesting);
                    foreach (var value in module.values.Values) Walk(value.Type, CheckChoiceNesting);
                }

                // 4. Values.
                foreach (var module in schema.modules)
                {
                    if (module.HeaderOid != null)
                    {
                        module.ObjectIdentifier = TryOid(module.HeaderOid, module, allowReferences: false);
                    }
                    foreach (var value in module.values.Values)
                    {
                        ResolveValueAssignment(value, []);
                    }
                }
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, ResolveDefaults);
                }

                // 5. Value ranges of INTEGER types (needs the values).
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, ResolveValueRange);
                    foreach (var type in module.types.Values) Walk(type, ResolveConstraints);
                }
            }

            private static readonly string[] RangeSeparator = [".."];

            /// <summary>
            /// "(lower..upper)" alone: other constraints (unions, extensible ranges, SIZE, FROM...) are
            /// left as text.
            /// </summary>
            private void ResolveValueRange(Asn1Type type)
            {
                var text = type.Constraint?.Trim();
                if (text == null || text.Length < 2 || text[0] != '(' || text[text.Length - 1] != ')') return;
                var parts = text.Substring(1, text.Length - 2).Split(RangeSeparator, StringSplitOptions.None);
                if (parts.Length != 2) return;
                if (!TryBound(parts[0].Trim(), "MIN", type.Module, out var minimum) ||
                    !TryBound(parts[1].Trim(), "MAX", type.Module, out var maximum))
                {
                    return;
                }
                type.RangeMinimum = minimum;
                type.RangeMaximum = maximum;
                type.HasValueRange = true;
            }

            /// <summary>
            /// The constraints DecodeOptions.CheckConstraints checks: the text of the constraint is a
            /// sequence of "(...)" groups, or "SIZE (...)" before OF. A group that is a union of values
            /// and ranges, or SIZE of one, is kept; any other group is left as text.
            /// </summary>
            private void ResolveConstraints(Asn1Type type)
            {
                var text = type.Constraint;
                if (text == null) return;

                int i = 0;
                while (i < text.Length)
                {
                    while (i < text.Length && text[i] == ' ') i++;
                    if (i >= text.Length) break;

                    bool size = false;
                    if (string.CompareOrdinal(text, i, "SIZE", 0, 4) == 0)
                    {
                        size = true;
                        i += 4;
                        while (i < text.Length && text[i] == ' ') i++;
                    }
                    if (i >= text.Length || text[i] != '(') return;
                    int close = MatchingParenthesis(text, i);
                    if (close < 0) return;
                    AddConstraint(type, text.Substring(i + 1, close - i - 1).Trim(), size);
                    i = close + 1;
                }
            }

            private static int MatchingParenthesis(string text, int open)
            {
                int depth = 0;
                bool quoted = false;
                for (int i = open; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c == '"') quoted = !quoted;
                    if (quoted) continue;
                    if (c == '(') depth++;
                    else if (c == ')' && --depth == 0) return i;
                }
                return -1;
            }

            private void AddConstraint(Asn1Type type, string inner, bool size)
            {
                if (!size && inner.StartsWith("SIZE", StringComparison.Ordinal))
                {
                    // (SIZE (...)) and nothing else in the group.
                    var rest = inner.Substring(4).Trim();
                    if (rest.Length > 1 && rest[0] == '(' && MatchingParenthesis(rest, 0) == rest.Length - 1)
                    {
                        AddConstraint(type, rest.Substring(1, rest.Length - 2).Trim(), size: true);
                    }
                    return;
                }
                // Extensible, or not made of values and ranges only: not interpreted.
                if (inner.Length == 0 || inner.Contains("...") || inner.Any(IsNotOfAUnionOfRanges))
                {
                    return;
                }

                var ranges = new List<Asn1Range>();
                foreach (var part in inner.Replace(" UNION ", "|").Split('|'))
                {
                    var bounds = part.Split(RangeSeparator, StringSplitOptions.None);
                    BigInteger? minimum, maximum;
                    if (bounds.Length == 1)
                    {
                        // A single value: neither MIN nor MAX.
                        if (!TryBound(bounds[0].Trim(), "", type.Module, out minimum) || minimum == null) return;
                        maximum = minimum;
                    }
                    else if (bounds.Length != 2 ||
                             !TryBound(bounds[0].Trim(), "MIN", type.Module, out minimum) ||
                             !TryBound(bounds[1].Trim(), "MAX", type.Module, out maximum))
                    {
                        return;
                    }
                    ranges.Add(new Asn1Range(minimum, maximum));
                }

                if (size)
                {
                    (type.SizeConstraints ??= []).Add([.. ranges]);
                }
                else
                {
                    (type.ValueConstraints ??= []).Add([.. ranges]);
                }
            }

            /// <summary>
            /// Characters that only appear in the kinds of constraint that are not interpreted.
            /// </summary>
            private static bool IsNotOfAUnionOfRanges(char c) =>
                c is '(' or ')' or '"' or '\'' or '<' or '{' or ',' or '^' or '!' or ':';

            private bool TryBound(string text, string unbounded, Asn1Module module, out BigInteger? bound)
            {
                bound = null;
                if (text == unbounded) return true;
                if (BigInteger.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var number))
                {
                    bound = number;
                    return true;
                }
                if (text.Length > 0 && char.IsLower(text[0]) && FindValue(text, module)?.Value.Number is BigInteger value)
                {
                    bound = value;
                    return true;
                }
                return false;
            }

            /// <summary>
            /// Visits a type and the types inside it (not through references), once per pass.
            /// </summary>
            private void Walk(Asn1Type root, Action<Asn1Type> action)
            {
                var stack = new Stack<Asn1Type>();
                stack.Push(root);
                var seen = new HashSet<Asn1Type>();
                while (stack.Count > 0)
                {
                    var t = stack.Pop();
                    if (!seen.Add(t)) continue;
                    action(t);
                    foreach (var c in t.ParsedComponents)
                    {
                        stack.Push(c.Type);
                    }
                    foreach (var c in t.Components)
                    {
                        stack.Push(c.Type);
                    }
                    if (t.ElementType != null) stack.Push(t.ElementType);
                    if (t.Kind == Asn1TypeKind.Reference && t.Target != null && t.Target.Name == null) stack.Push(t.Target);
                }
            }

            // --- 1. References ---

            private void LinkReference(Asn1Type type)
            {
                if (type.Kind != Asn1TypeKind.Reference || type.Target != null)
                {
                    return;
                }
                type.Target = Lookup(type);
            }

            private Asn1Type? Lookup(Asn1Type reference)
            {
                var module = reference.Module;
                string name = reference.ReferenceName!;

                if (reference.ReferenceModule != null)
                {
                    var other = schema.GetModule(reference.ReferenceModule);
                    if (other == null)
                    {
                        Warn($"Module {reference.ReferenceModule} is not given: {reference.ReferenceModule}.{name} can't be resolved.", reference);
                        return null;
                    }
                    return other.types.TryGetValue(name, out var t)
                        ? t
                        : throw Error($"Type {name} is not defined in module {other.Name}.", reference);
                }

                if (module.types.TryGetValue(name, out var local))
                {
                    return local;
                }
                if (module.unsupportedNames.Contains(name))
                {
                    return Unsupported(name, reference);
                }
                if (module.imports.TryGetValue(name, out var from))
                {
                    var other = schema.GetModule(from);
                    if (other == null)
                    {
                        return null; // reported once per module
                    }
                    if (other.types.TryGetValue(name, out var imported))
                    {
                        return imported;
                    }
                    if (other.unsupportedNames.Contains(name) || name is "TYPE-IDENTIFIER" or "ABSTRACT-SYNTAX")
                    {
                        return Unsupported(name, reference);
                    }
                    var builtinImported = Builtin(name, reference);
                    return builtinImported ?? throw Error($"Type {name} is imported from {from}, but {from} doesn't define it.", reference);
                }
                if (name is "TYPE-IDENTIFIER" or "ABSTRACT-SYNTAX")
                {
                    return Unsupported(name, reference); // built-in information object classes (X.681 annex A, B)
                }
                return Builtin(name, reference) ?? throw Error($"Type {name} is not defined.", reference);
            }

            /// <summary>
            /// A reference to something skipped (information object class, object set, parameterized
            /// assignment, MACRO): an open type.
            /// </summary>
            private static Asn1Type Unsupported(string name, Asn1Type at) =>
                new(Asn1TypeKind.OpenType, at.Module, at.Line, at.Column) { Name = name };

            /// <summary>
            /// Useful and character string types written as type references (X.680 41, 45, 46, 47).
            /// </summary>
            private static Asn1Type? Builtin(string name, Asn1Type at)
            {
                UniversalTypes? universal = name switch
                {
                    "UTF8String" => UniversalTypes.Utf8String,
                    "NumericString" => UniversalTypes.NumericString,
                    "PrintableString" => UniversalTypes.PrintableString,
                    "TeletexString" or "T61String" => UniversalTypes.T61String,
                    "VideotexString" => UniversalTypes.VideotexString,
                    "IA5String" => UniversalTypes.IA5String,
                    "GraphicString" => UniversalTypes.GraphicString,
                    "VisibleString" or "ISO646String" => UniversalTypes.VisibleString,
                    "GeneralString" => UniversalTypes.GeneralString,
                    "UniversalString" => UniversalTypes.UniversalString,
                    "BMPString" => UniversalTypes.BmpString,
                    "ObjectDescriptor" => UniversalTypes.ObjectDescriptor,
                    "UTCTime" => UniversalTypes.UtcTime,
                    "GeneralizedTime" => UniversalTypes.GeneralizedTime,
                    "DATE" => UniversalTypes.Date,
                    "TIME-OF-DAY" => UniversalTypes.TimeOfDay,
                    "DATE-TIME" => UniversalTypes.DateTime,
                    "DURATION" => UniversalTypes.Duration,
                    "TIME" => UniversalTypes.Time,
                    _ => null,
                };
                if (universal == null)
                {
                    return null;
                }
                var kind = universal switch
                {
                    UniversalTypes.UtcTime or UniversalTypes.GeneralizedTime or UniversalTypes.Date or
                    UniversalTypes.TimeOfDay or UniversalTypes.DateTime or UniversalTypes.Duration or
                    UniversalTypes.Time => Asn1TypeKind.Time,
                    _ => Asn1TypeKind.CharacterString,
                };
                return new Asn1Type(kind, at.Module, at.Line, at.Column) { UniversalType = universal, Name = name };
            }

            // --- 2. COMPONENTS OF, automatic tagging ---

            private void Expand(Asn1Type type)
            {
                if (type.Kind != Asn1TypeKind.Sequence && type.Kind != Asn1TypeKind.Set && type.Kind != Asn1TypeKind.Choice)
                {
                    return;
                }
                if (expanded.Contains(type))
                {
                    return;
                }
                if (!expanding.Add(type))
                {
                    throw Error("COMPONENTS OF refers back to the type itself.", type);
                }

                var components = new List<Asn1Component>();
                foreach (var c in type.ParsedComponents)
                {
                    if (c.ComponentsOf == null)
                    {
                        components.Add(c);
                        continue;
                    }
                    var of = c.ComponentsOf.Resolve();
                    if (of == null)
                    {
                        Warn("COMPONENTS OF a type that can't be resolved: no components included.", c.ComponentsOf);
                        continue;
                    }
                    if (of.Kind != type.Kind)
                    {
                        throw Error($"COMPONENTS OF in a {type.Kind} must refer to a {type.Kind}.", c.ComponentsOf);
                    }
                    Expand(of);
                    // X.690 25.5: only the root components are included, as copies (they may be re-tagged).
                    foreach (var included in of.Components.Where(x => !x.IsExtensionAddition))
                    {
                        components.Add(included.With(included.Type.Clone(), c.IsExtensionAddition));
                    }
                }

                // X.680 25.3: AUTOMATIC TAGS tags the components [0], [1]... if none of the root
                // components written in this type has a tag.
                if (type.Module.TagDefault == Asn1TagDefault.Automatic &&
                    !type.ParsedComponents.Any(c => c.ComponentsOf == null && !c.IsExtensionAddition && c.Type.Tag != null))
                {
                    int number = 0;
                    var ordered = components.Where(c => !c.IsExtensionAddition).Concat(components.Where(c => c.IsExtensionAddition)).ToList();
                    foreach (var c in ordered)
                    {
                        var tagged = c.Type.Tag != null ? c.Type.Clone() : c.Type;
                        if (tagged != c.Type) c.Type = tagged;
                        tagged.Tag = Tag.Context(number++);
                        tagged.WrittenTagMode = null;
                        tagged.TagMode = null;
                    }
                }

                type.Components = components;
                expanding.Remove(type);
                expanded.Add(type);
            }

            // --- 3. Tag modes, named numbers ---

            private void Finish(Asn1Type type)
            {
                if (type.Tag != null && type.TagMode == null)
                {
                    bool choiceLike = IsUntaggedChoiceLike(type);
                    if (type.WrittenTagMode == Asn1TagMode.Implicit && choiceLike)
                    {
                        Warn("IMPLICIT can't be used on an untagged CHOICE, ANY or open type (X.680 31.2.9): taken as EXPLICIT.", type);
                        type.TagMode = Asn1TagMode.Explicit;
                    }
                    else if (type.WrittenTagMode != null)
                    {
                        type.TagMode = type.WrittenTagMode;
                    }
                    else
                    {
                        // X.680 31.2.7: in IMPLICIT and AUTOMATIC modules, tags are implicit unless the
                        // tagged type is an untagged CHOICE, ANY or open type.
                        type.TagMode = type.Module.TagDefault == Asn1TagDefault.Explicit || choiceLike
                            ? Asn1TagMode.Explicit
                            : Asn1TagMode.Implicit;
                    }
                }

                if (type.Module.ExtensibilityImplied &&
                    type.Kind is Asn1TypeKind.Sequence or Asn1TypeKind.Set or Asn1TypeKind.Choice or Asn1TypeKind.Enumerated)
                {
                    type.IsExtensible = true;
                }

                if (type.NamedNumbers.Count > 0)
                {
                    ResolveNamedNumbers(type);
                }
            }

            private const int MaxChoiceNesting = 100;

            private readonly HashSet<Asn1Type> checkedChoices = [];

            private void CheckChoiceNesting(Asn1Type type)
            {
                if (type.Kind == Asn1TypeKind.Choice)
                {
                    CheckChoiceNesting(type, [], type);
                }
            }

            /// <summary>
            /// Follows the alternatives that are untagged CHOICEs (directly or through references).
            /// </summary>
            private void CheckChoiceNesting(Asn1Type choice, HashSet<Asn1Type> path, Asn1Type root)
            {
                if (checkedChoices.Contains(choice)) return;
                if (!path.Add(choice))
                {
                    throw Error("A CHOICE can't be an alternative of itself without a tag.", root);
                }
                if (path.Count > MaxChoiceNesting)
                {
                    throw Error($"Untagged CHOICEs nested more than {MaxChoiceNesting} levels.", root);
                }
                foreach (var alternative in choice.Components)
                {
                    Asn1Type? t = alternative.Type;
                    for (int guard = 0; t != null && t.Tag == null && guard < 1000; guard++)
                    {
                        if (t.Kind == Asn1TypeKind.Choice)
                        {
                            CheckChoiceNesting(t, path, root);
                            break;
                        }
                        t = t.Kind == Asn1TypeKind.Reference ? t.Target : null;
                    }
                }
                path.Remove(choice);
                checkedChoices.Add(choice);
            }

            /// <summary>
            /// The type, without its own tag, is an untagged CHOICE, ANY or open type.
            /// </summary>
            private static bool IsUntaggedChoiceLike(Asn1Type type)
            {
                if (type.Kind is Asn1TypeKind.Choice or Asn1TypeKind.Any or Asn1TypeKind.OpenType)
                {
                    return true;
                }
                var t = type.Kind == Asn1TypeKind.Reference ? type.Target : null;
                for (int guard = 0; t != null && guard < 1000; guard++)
                {
                    if (t.Tag != null) return false;
                    if (t.Kind != Asn1TypeKind.Reference) return t.Kind is Asn1TypeKind.Choice or Asn1TypeKind.Any or Asn1TypeKind.OpenType;
                    t = t.Target;
                }
                return false;
            }

            private void ResolveNamedNumbers(Asn1Type type)
            {
                var used = new HashSet<BigInteger>();
                foreach (var n in type.NamedNumbers)
                {
                    if (n.Value == null) continue;
                    BigInteger? number;
                    try
                    {
                        number = IntegerValue(n.Value, type.Module, []);
                    }
                    catch (MissingModuleValue)
                    {
                        number = null;
                    }
                    if (number == null && n.Value.Kind == Asn1ValueKind.Identifier && FromMissingModule(n.Value.Text, type.Module))
                    {
                        Warn($"{n.Name}: {n.Value} comes from a module that is not given: numbered 0.", type);
                        number = 0;
                    }
                    n.Number = number ?? throw Error($"{n.Name}: {n.Value} is not an INTEGER value.", type);
                    used.Add(n.Number);
                }

                // X.680 20.3: ENUMERATED items without a number get the lowest numbers not used.
                BigInteger next = 0;
                BigInteger maxRoot = used.Count > 0 ? used.Max() : -1;
                foreach (var n in type.NamedNumbers.Where(x => x.Value == null))
                {
                    if (n.IsExtensionAddition)
                    {
                        next = BigInteger.Max(next, maxRoot + 1);
                    }
                    while (used.Contains(next)) next++;
                    n.Number = next;
                    used.Add(next);
                    if (!n.IsExtensionAddition) maxRoot = BigInteger.Max(maxRoot, next);
                }
            }

            // --- 4. Values ---

            /// <summary>
            /// A value depends on a module that was not given: it stays unresolved (null).
            /// </summary>
            private sealed class MissingModuleValue : Exception;

            private readonly HashSet<Asn1ValueAssignment> resolved = [];

            private void ResolveValueAssignment(Asn1ValueAssignment assignment, HashSet<Asn1ValueAssignment> visiting)
            {
                if (resolved.Contains(assignment))
                {
                    return;
                }
                if (!visiting.Add(assignment))
                {
                    throw Error($"Value {assignment.Name} refers back to itself.", assignment.Value, assignment.Module);
                }
                try
                {
                    var type = assignment.Type.Resolve();
                    var value = assignment.Value;
                    if (type?.Kind == Asn1TypeKind.ObjectIdentifier || type?.Kind == Asn1TypeKind.RelativeOid)
                    {
                        value.ObjectIdentifier ??= Oid(value, assignment.Module, visiting, relative: type.Kind == Asn1TypeKind.RelativeOid);
                    }
                    else if (type?.Kind == Asn1TypeKind.Integer || type?.Kind == Asn1TypeKind.Enumerated)
                    {
                        value.Number ??= IntegerValue(value, assignment.Module, visiting, type);
                    }
                }
                catch (MissingModuleValue)
                {
                    // Reported by the missing module diagnostic: ObjectIdentifier and Number stay null.
                }
                finally
                {
                    visiting.Remove(assignment);
                    resolved.Add(assignment);
                }
            }

            /// <summary>
            /// True if the name is imported from a module that was not given (or is Module.value of one).
            /// </summary>
            private bool FromMissingModule(string name, Asn1Module module)
            {
                int dot = name.IndexOf('.');
                if (dot > 0)
                {
                    return schema.GetModule(name.Substring(0, dot)) == null;
                }
                return !module.values.ContainsKey(name) &&
                       module.imports.TryGetValue(name, out var from) &&
                       schema.GetModule(from) == null;
            }

            private Asn1ValueAssignment FindValueOrThrow(Asn1Value at, string name, Asn1Module module)
            {
                var found = FindValue(name, module);
                if (found != null) return found;
                if (FromMissingModule(name, module)) throw new MissingModuleValue();
                throw Error($"Value {name} is not defined.", at, module);
            }

            private void ResolveDefaults(Asn1Type type)
            {
                foreach (var c in type.Components)
                {
                    var value = c.DefaultValue;
                    if (value == null || value.Number != null) continue;
                    var t = c.Type.Resolve();
                    if (t?.Kind is Asn1TypeKind.Integer or Asn1TypeKind.Enumerated)
                    {
                        value.Number = IntegerValue(value, type.Module, [], t);
                    }
                    else if (t?.Kind == Asn1TypeKind.ObjectIdentifier && value.Kind == Asn1ValueKind.Braces)
                    {
                        value.ObjectIdentifier = TryOid(value, type.Module, allowReferences: true);
                    }
                }
            }

            /// <summary>
            /// INTEGER value: a number, a named number of the type, or a reference to an INTEGER value.
            /// </summary>
            private BigInteger? IntegerValue(Asn1Value value, Asn1Module module, HashSet<Asn1ValueAssignment> visiting, Asn1Type? type = null)
            {
                if (value.Number != null) return value.Number;
                if (value.Kind != Asn1ValueKind.Identifier) return null;

                var named = type?.NamedNumbers.FirstOrDefault(n => n.Name == value.Text);
                if (named != null)
                {
                    return named.Value != null ? IntegerValue(named.Value, module, visiting) : named.Number;
                }
                var assignment = FindValue(value.Text, module);
                if (assignment == null) return null;
                ResolveValueAssignment(assignment, visiting);
                return assignment.Value.Number;
            }

            private Asn1ValueAssignment? FindValue(string name, Asn1Module module)
            {
                int dot = name.IndexOf('.');
                if (dot > 0)
                {
                    var other = schema.GetModule(name.Substring(0, dot));
                    return other != null && other.values.TryGetValue(name.Substring(dot + 1), out var v) ? v : null;
                }
                if (module.values.TryGetValue(name, out var local)) return local;
                if (module.imports.TryGetValue(name, out var from) &&
                    schema.GetModule(from) is Asn1Module source &&
                    source.values.TryGetValue(name, out var imported))
                {
                    return imported;
                }
                return null;
            }

            private string? TryOid(Asn1Value value, Asn1Module module, bool allowReferences)
            {
                try
                {
                    return Oid(value, module, allowReferences ? [] : null, relative: false);
                }
                catch (Asn1SchemaException)
                {
                    return null;
                }
                catch (MissingModuleValue)
                {
                    return null;
                }
            }

            /// <summary>
            /// A resolved value assignment whose value stayed null because of a missing module.
            /// </summary>
            private static bool FromUnresolved(Asn1ValueAssignment assignment) =>
                assignment.Value.ObjectIdentifier == null && assignment.Value.Number == null &&
                assignment.Type.Resolve()?.Kind is Asn1TypeKind.ObjectIdentifier or Asn1TypeKind.RelativeOid or null;

            /// <summary>
            /// OBJECT IDENTIFIER value { ... } (X.680 32.3): numbers, name(number), well-known names,
            /// a reference to another OBJECT IDENTIFIER as first component.
            /// </summary>
            private string Oid(Asn1Value value, Asn1Module module, HashSet<Asn1ValueAssignment>? visiting, bool relative)
            {
                if (value.Kind == Asn1ValueKind.Identifier && visiting != null)
                {
                    // oid-value ::= other-oid-value
                    var target = FindValueOrThrow(value, value.Text, module);
                    ResolveValueAssignment(target, visiting);
                    return target.Value.ObjectIdentifier
                        ?? (FromUnresolved(target) ? throw new MissingModuleValue() : throw Error($"{value.Text} is not an OBJECT IDENTIFIER value.", value, module));
                }
                if (value.Kind != Asn1ValueKind.Braces)
                {
                    throw Error($"Expected an OBJECT IDENTIFIER value, found {value}.", value, module);
                }

                var arcs = new List<BigInteger>();
                for (int i = 0; i < value.Elements.Count; i++)
                {
                    var e = value.Elements[i];
                    if (e.Kind == Asn1ValueKind.Integer && e.Number is BigInteger n && n >= 0)
                    {
                        arcs.Add(n);
                        continue;
                    }
                    if (e.Kind != Asn1ValueKind.Identifier)
                    {
                        throw Error($"Invalid OBJECT IDENTIFIER component {e}.", e, module);
                    }
                    if (e.WrittenNumber is BigInteger written)
                    {
                        arcs.Add(written);
                        continue;
                    }
                    if (e.Elements.Count == 1)
                    {
                        // name(valuereference)
                        var number = IntegerValue(e.Elements[0], module, visiting ?? [])
                            ?? throw Error($"{e.Elements[0]} is not an INTEGER value.", e, module);
                        arcs.Add(number);
                        continue;
                    }
                    if (!relative && arcs.Count == 0 && WellKnownRoot(e.Text) is int root)
                    {
                        arcs.Add(root);
                        continue;
                    }
                    if (!relative && arcs.Count == 1 && WellKnownSecond((int)arcs[0], e.Text) is int second)
                    {
                        arcs.Add(second);
                        continue;
                    }
                    if (i == 0 && visiting != null)
                    {
                        if (FindValue(e.Text, module) == null && FromMissingModule(e.Text, module))
                        {
                            throw new MissingModuleValue();
                        }
                        var target = FindValueOrThrow(e, e.Text, module);
                        ResolveValueAssignment(target, visiting);
                        var prefix = target.Value.ObjectIdentifier
                            ?? (FromUnresolved(target) ? throw new MissingModuleValue() : throw Error($"{e.Text} is not an OBJECT IDENTIFIER value.", e, module));
                        arcs.AddRange(prefix.Split('.').Select(BigInteger.Parse));
                        continue;
                    }
                    if (visiting != null && FindValue(e.Text, module) is Asn1ValueAssignment numberValue)
                    {
                        ResolveValueAssignment(numberValue, visiting);
                        if (numberValue.Value.Number is BigInteger arc)
                        {
                            arcs.Add(arc);
                            continue;
                        }
                    }
                    if (FromMissingModule(e.Text, module))
                    {
                        throw new MissingModuleValue();
                    }
                    throw Error($"Unknown OBJECT IDENTIFIER component {e.Text}.", e, module);
                }
                if (arcs.Count == 0 || (!relative && arcs.Count < 2))
                {
                    throw Error("An OBJECT IDENTIFIER needs at least two components.", value, module);
                }
                return string.Join(".", arcs.Select(a => a.ToString()));
            }

            /// <summary>
            /// X.660 A.2 names of the root arcs.
            /// </summary>
            private static int? WellKnownRoot(string name) => name switch
            {
                "itu-t" or "ccitt" or "itu-r" => 0,
                "iso" => 1,
                "joint-iso-itu-t" or "joint-iso-ccitt" => 2,
                _ => null,
            };

            /// <summary>
            /// X.660 A.3 and A.4 names of the arcs under itu-t and iso.
            /// </summary>
            private static int? WellKnownSecond(int root, string name) => root switch
            {
                0 => name switch
                {
                    "recommendation" => 0,
                    "question" => 1,
                    "administration" => 2,
                    "network-operator" => 3,
                    "identified-organization" => 4,
                    _ => null,
                },
                1 => name switch
                {
                    "standard" => 0,
                    "registration-authority" => 1,
                    "member-body" => 2,
                    "identified-organization" => 3,
                    _ => null,
                },
                _ => null,
            };

            private void Warn(string message, Asn1Type at) =>
                schema.diagnostics.Add(new Asn1Diagnostic(message, at.Module.Name, at.Line, at.Column));

            private static Asn1SchemaException Error(string message, Asn1Type at) =>
                new(message, at.Module.Name, at.Line, at.Column);

            private static Asn1SchemaException Error(string message, Asn1Value at, Asn1Module module) =>
                new(message, module.Name, at.Line, at.Column);
        }
    }
}
