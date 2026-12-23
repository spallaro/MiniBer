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
    /// modules, information object classes, objects and object sets (X.681), parameterized types
    /// (X.683). Table constraints and MACROs are not supported: they are reported in Diagnostics, and types depending on them
    /// become Asn1TypeKind.OpenType. Imports from modules that are not given are reported in
    /// Diagnostics too, and their references have a null Target.
    /// </remarks>
    public sealed partial class Asn1Schema
    {
        private readonly List<Asn1Module> modules;
        private readonly List<Asn1Diagnostic> diagnostics;

        /// <summary>
        /// Reads the DEFAULT of a component as decoding does. Nothing where there is no decoding.
        /// </summary>
        partial void ReadDefault(Asn1Component c);

        private Asn1Schema(List<Asn1Module> modules, List<Asn1Diagnostic> diagnostics)
        {
            this.modules = modules;
            this.diagnostics = diagnostics;
            builtin = Asn1Parser.Parse(BuiltinClasses, [])[0];
        }

        /// <summary>
        /// The classes every module has without defining or importing them (X.681 annex A and B).
        /// </summary>
        private const string BuiltinClasses = @"
            ASN1 DEFINITIONS ::= BEGIN
                TYPE-IDENTIFIER ::= CLASS { &id OBJECT IDENTIFIER UNIQUE, &Type }
                    WITH SYNTAX { &Type IDENTIFIED BY &id }
                ABSTRACT-SYNTAX ::= CLASS {
                    &id OBJECT IDENTIFIER UNIQUE,
                    &Type,
                    &property BIT STRING { handles-invalid-encodings(0) } DEFAULT {}
                } WITH SYNTAX { &Type IDENTIFIED BY &id [HAS PROPERTY &property] }
            END";

        // Not one of Modules: it holds the built-in classes alone.
        private readonly Asn1Module builtin;

        private static bool IsBuiltinClass(string name) => name is "TYPE-IDENTIFIER" or "ABSTRACT-SYNTAX";

        /// <summary>
        /// The modules, in the order given.
        /// </summary>
        public IReadOnlyList<Asn1Module> Modules => modules;

        /// <summary>
        /// Warnings: unsupported constructs, imports from modules that were not given.
        /// </summary>
        public IReadOnlyList<Asn1Diagnostic> Diagnostics => diagnostics;

        // Written with the decoder, which reads the constraints: the source generator doesn't have it.
        partial void CheckContainedSubtypes(List<Asn1Type> types);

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
            Ensure.NotNull(texts, nameof(texts));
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
            try
            {
                new Resolver(schema).Run();
            }
            catch (Asn1Parser.UnsupportedAssignment ex)
            {
                // Inside a parameterized type, read when it is used: there is no assignment to skip.
                throw new Asn1SchemaException(
                    ex.Message.Replace(": skipped.", " here."), ex.ModuleName, ex.Line, ex.Column);
            }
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

        /// <summary>
        /// An information object class by name: "CLASS" (defined in a single module) or "Module.CLASS".
        /// </summary>
        /// <exception cref="KeyNotFoundException">No such class, or "CLASS" is defined in more modules.</exception>
        public Asn1Class GetClass(string name) =>
            TryGetClass(name, out var found) ? found! : throw new KeyNotFoundException(
                TryFind(name, m => m.classes, out _, out var error) ? $"{name} not found." : error);

        /// <summary>
        /// An information object class by name: "CLASS" (defined in a single module) or "Module.CLASS".
        /// </summary>
        public bool TryGetClass(string name, out Asn1Class? found)
        {
            if (TryFind(name, m => m.classes, out found, out _))
            {
                return true;
            }
            // TYPE-IDENTIFIER and ABSTRACT-SYNTAX, unless a module defines its own.
            return name != null && IsBuiltinClass(name) && !modules.Any(m => m.classes.ContainsKey(name)) &&
                   builtin.classes.TryGetValue(name, out found);
        }

        /// <summary>
        /// An information object by name: "name" (defined in a single module) or "Module.name".
        /// </summary>
        /// <exception cref="KeyNotFoundException">No such object, or "name" is defined in more modules.</exception>
        public Asn1Object GetObject(string name) =>
            TryFind(name, m => m.objects, out var found, out var error) ? found! : throw new KeyNotFoundException(error);

        /// <summary>
        /// An information object by name: "name" (defined in a single module) or "Module.name".
        /// </summary>
        public bool TryGetObject(string name, out Asn1Object? found) =>
            TryFind(name, m => m.objects, out found, out _);

        /// <summary>
        /// An information object set by name: "Name" (defined in a single module) or "Module.Name".
        /// </summary>
        /// <exception cref="KeyNotFoundException">No such set, or "Name" is defined in more modules.</exception>
        public Asn1ObjectSet GetObjectSet(string name) =>
            TryFind(name, m => m.objectSets, out var found, out var error) ? found! : throw new KeyNotFoundException(error);

        /// <summary>
        /// An information object set by name: "Name" (defined in a single module) or "Module.Name".
        /// </summary>
        public bool TryGetObjectSet(string name, out Asn1ObjectSet? found) =>
            TryFind(name, m => m.objectSets, out found, out _);

        private bool TryFind<T>(string name, Func<Asn1Module, Dictionary<string, T>> table, out T? found, out string error)
            where T : class
        {
            found = null;
            Ensure.NotNull(name, nameof(name));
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
            private int expandDepth;

            public void Run()
            {
                // A module is known by its name and by its identifier: an import that names a module
                // no one has, with the identifier of one that is there, is from that one. (RFC 5911
                // imports from "PKIX-CommonTypes" with the identifier of PKIX-CommonTypes-2009.)
                foreach (var module in schema.modules)
                {
                    if (module.HeaderOid != null)
                    {
                        module.ObjectIdentifier = TryOid(module.HeaderOid, module, allowReferences: false);
                    }
                }
                foreach (var module in schema.modules)
                {
                    foreach (var imported in module.importedModules)
                    {
                        if (imported.Identifier == null || schema.GetModule(imported.Module) != null ||
                            TryOid(imported.Identifier, module, allowReferences: false) is not string identifier)
                        {
                            continue;
                        }
                        var same = schema.modules.Where(m => m.ObjectIdentifier == identifier).ToList();
                        if (same.Count != 1)
                        {
                            continue;
                        }
                        foreach (var symbol in module.imports.Where(p => p.Value == imported.Module).Select(p => p.Key).ToList())
                        {
                            module.imports[symbol] = same[0].Name;
                        }
                        imported.Module = same[0].Name;
                    }
                }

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

                // A name imported from a module that imports it in turn (X.680 13.13: a module exports
                // what it imports too): the import is taken from the module that defines the name.
                foreach (var module in schema.modules)
                {
                    foreach (var name in module.imports.Keys.ToList())
                    {
                        var source = schema.GetModule(module.imports[name]);
                        for (int guard = 0; source != null && guard < 100 && !Defines(source, name) &&
                             source.imports.TryGetValue(name, out var next) && schema.GetModule(next) is Asn1Module further; guard++)
                        {
                            source = further;
                        }
                        if (source != null && Defines(source, name))
                        {
                            module.imports[name] = source.Name;
                        }
                    }
                }

                // The classes every module has: their fields have types of their own.
                foreach (var type in ClassTypes(schema.builtin))
                {
                    Walk(type, LinkReference);
                    Walk(type, Expand);
                    Walk(type, Finish);
                }
                schema.builtin.tokens = null;

                // OTHER-NAME ::= TYPE-IDENTIFIER: another name for a class, read as a type that is a
                // reference. Known only now that every module is there.
                for (int round = 0, renamed = 1; renamed > 0 && round < 100; round++)
                {
                    renamed = 0;
                    foreach (var module in schema.modules)
                    {
                        foreach (var type in module.types.Values.ToList())
                        {
                            if (type is { Kind: Asn1TypeKind.Reference, Tag: null, Constraint: null, Target: null, argumentsStart: < 0 } &&
                                FindClass(type.ReferenceName!, type.ReferenceModule, module) is Asn1Class same)
                            {
                                module.types.Remove(type.Name!);
                                module.classes[type.Name!] = same;
                                module.unsupportedNames.Add(type.Name!);
                                renamed++;
                            }
                        }
                    }
                }

                // The fields of the classes: a field written with the name of a class holds objects, not
                // values. Known only now that every module is there.
                foreach (var module in schema.modules)
                {
                    foreach (var field in module.classes.Values.SelectMany(c => c.fields))
                    {
                        ClassifyField(field, module);
                    }
                }

                // Objects and object sets: read now that the classes, which say how they are written,
                // are known.
                ReadObjects();

                // Parameterized objects and object sets, parameterized types (read once for each way
                // they are used), CLASS.&field as a type and the object sets of the table constraints.
                // What one of these reads can use the others: again, until nothing new comes out.
                for (int round = 0, before = -1; round < 20 && before != allSets.Count + allObjects.Count + instances.Count; round++)
                {
                    before = allSets.Count + allObjects.Count + instances.Count;
                    ExpandParameterizedObjects();
                    ExpandParameterized();
                    ResolveClassFields();
                }
                // 1. References.
                foreach (var type in InstanceTypes()) Walk(type, LinkReference);
                foreach (var type in ObjectTypes()) Walk(type, LinkReference);
                foreach (var module in schema.modules)
                {
                    foreach (var type in ClassTypes(module)) Walk(type, LinkReference);
                    foreach (var type in module.types.Values) Walk(type, LinkReference);
                    foreach (var value in module.values.Values) Walk(value.Type, LinkReference);
                }

                // Information objects of a class that is not there (skipped, or one of the classes
                // every module has) can't be described: dropped.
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
                foreach (var type in InstanceTypes()) Walk(type, Expand);
                foreach (var type in ObjectTypes()) Walk(type, Expand);
                foreach (var module in schema.modules)
                {
                    foreach (var type in ClassTypes(module)) Walk(type, Expand);
                    foreach (var type in module.types.Values) Walk(type, Expand);
                    foreach (var value in module.values.Values) Walk(value.Type, Expand);
                }

                // 3. Tag modes, named numbers.
                foreach (var type in InstanceTypes()) Walk(type, Finish);
                foreach (var type in ObjectTypes()) Walk(type, Finish);
                foreach (var module in schema.modules)
                {
                    foreach (var type in ClassTypes(module)) Walk(type, Finish);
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
                foreach (var type in InstanceTypes()) Walk(type, CheckChoiceNesting);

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
                foreach (var type in InstanceTypes()) Walk(type, ResolveDefaults);
                LinkObjects();

                // 5. Value ranges of INTEGER types (needs the values).
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, ResolveValueRange);
                }
                foreach (var type in InstanceTypes()) Walk(type, ResolveValueRange);

                // A DEFAULT value in which the component itself is absent has no end (needs the values).
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, CheckDefaultNesting);
                }
                foreach (var type in InstanceTypes()) Walk(type, CheckDefaultNesting);

                // A constraint can't include the type it is written for (needs the values).
                var constrained = new List<Asn1Type>();
                void AddConstrained(Asn1Type type)
                {
                    if (type.Constraint != null) constrained.Add(type);
                }
                foreach (var module in schema.modules)
                {
                    foreach (var type in module.types.Values) Walk(type, AddConstrained);
                }
                foreach (var type in InstanceTypes()) Walk(type, AddConstrained);
                schema.CheckContainedSubtypes(constrained);

                // The text of the modules is no longer needed.
                foreach (var module in schema.modules)
                {
                    module.tokens = null;
                }
            }

            /// <summary>
            /// The types that are in no module: parameterized types read for their uses, and the types
            /// in the fields of parameterized classes read for theirs.
            /// </summary>
            private IEnumerable<Asn1Type> InstanceTypes()
            {
                foreach (var type in instances.Values.ToList()) yield return type;
                foreach (var field in classInstances.Values.ToList().SelectMany(c => c.fields))
                {
                    if (field.Type != null) yield return field.Type;
                    if (field.DefaultType != null) yield return field.DefaultType;
                }
            }

            private static bool Defines(Asn1Module module, string name) =>
                module.types.ContainsKey(name) || module.values.ContainsKey(name) || module.classes.ContainsKey(name) ||
                module.parameterized.ContainsKey(name) || module.parameterizedObjects.ContainsKey(name) ||
                module.parameterizedValues.ContainsKey(name) || module.parameterizedClasses.ContainsKey(name) || module.unsupportedNames.Contains(name) ||
                module.pendingSetNames.Contains(name);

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
                if (!TryBound(parts[0].Trim(), "MIN", type, out var minimum) ||
                    !TryBound(parts[1].Trim(), "MAX", type, out var maximum))
                {
                    return;
                }
                type.RangeMinimum = minimum;
                type.RangeMaximum = maximum;
                type.HasValueRange = true;
            }

            private bool TryBound(string text, string unbounded, Asn1Type type, out BigInteger? bound)
            {
                var module = type.Module;
                bound = null;
                if (text == unbounded) return true;
                // A named number of the type: INTEGER { low(0), high(9) } (low..high).
                if (type.Resolve()?.NamedNumbers.FirstOrDefault(n => n.Name == text) is Asn1NamedNumber named)
                {
                    bound = named.Number;
                    return true;
                }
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

            // ---------------------------------------------------------------
            // Information objects and object sets.
            // ---------------------------------------------------------------

            // Every object, those written in place inside sets and other objects included.
            private readonly List<Asn1Object> allObjects = [];
            private readonly List<Asn1ObjectSet> allSets = [];

            // The same, to tell at once if one is there.
            private readonly HashSet<Asn1Object> knownObjects = [];
            private readonly HashSet<Asn1ObjectSet> knownSets = [];

            /// <summary>
            /// A class with a definition among the given modules, by the name written in a module.
            /// </summary>
            private Asn1Class? FindClass(string name, string? qualifier, Asn1Module module)
            {
                Asn1Class? found;
                if (qualifier != null)
                {
                    return schema.GetModule(qualifier)?.classes.TryGetValue(name, out found) == true ? found : null;
                }
                if (module.classes.TryGetValue(name, out found))
                {
                    return found;
                }
                if (module.types.ContainsKey(name))
                {
                    return null;
                }
                if (module.imports.TryGetValue(name, out var from) &&
                    schema.GetModule(from)?.classes.TryGetValue(name, out found) == true)
                {
                    return found;
                }
                // The classes every module has (X.681 annex A and B).
                return IsBuiltinClass(name) && schema.builtin.classes.TryGetValue(name, out found) ? found : null;
            }

            /// <summary>
            /// A class by the name written in a type that is part of a parameterized type: the class
            /// given for a parameter, or a class of the modules.
            /// </summary>
            private Asn1Class? ClassIn(Dictionary<string, Asn1Argument>? environment, string name, string? qualifier, Asn1Module module) =>
                qualifier == null && environment != null && environment.TryGetValue(name, out var given) && given.Class != null
                    ? given.Class
                    : FindClass(name, qualifier, module);

            private void ReadObjects()
            {
                // name{parameters} GOVERNOR ::= { ... }: a parameterized object or object set if the
                // governor is a class, or one of the parameters. A parameterized value otherwise.
                foreach (var module in schema.modules)
                {
                    foreach (var definition in module.parameterizedObjects.Values.ToList())
                    {
                        if (FindClass(definition.Governor!, definition.GovernorModule, module) == null &&
                            (definition.GovernorModule != null || definition.Parameters.All(p => p.Name != definition.Governor)))
                        {
                            module.parameterizedObjects.Remove(definition.Name);
                            if (!definition.IsSet && !module.parameterizedValues.ContainsKey(definition.Name))
                            {
                                // name{...} Type ::= { ... }: a parameterized value of a type, in braces.
                                int typeStart = definition.BodyStart - (definition.GovernorModule != null ? 4 : 2);
                                module.parameterizedValues[definition.Name] = new Asn1ParameterizedType(definition.Name, module, definition.Parameters, typeStart)
                                {
                                    Line = definition.Line,
                                    Column = definition.Column,
                                };
                                continue;
                            }
                            if (definition.IsSet && !module.parameterized.ContainsKey(definition.Name) && !module.types.ContainsKey(definition.Name))
                            {
                                // Name{...} Type ::= { ... }: a parameterized set of values of a type.
                                int typeStart = definition.BodyStart - (definition.GovernorModule != null ? 4 : 2);
                                module.parameterized[definition.Name] = new Asn1ParameterizedType(definition.Name, module, definition.Parameters, typeStart)
                                {
                                    IsValueSet = true,
                                    Line = definition.Line,
                                    Column = definition.Column,
                                };
                                continue;
                            }
                            schema.diagnostics.Add(new Asn1Diagnostic(
                                $"Parameterized assignment {definition.Name} is not supported: skipped.", module.Name, definition.Line, definition.Column));
                        }
                    }
                }

                foreach (var module in schema.modules)
                {
                    // name CLASS ::= { ... } was read as a value: an object, if CLASS is a class.
                    foreach (var value in module.values.Values.Where(v => v.bodyStart >= 0).ToList())
                    {
                        var objectClass = FindClass(value.Type.ReferenceName!, value.Type.ReferenceModule, module);
                        if (objectClass == null && value.Type.argumentsStart >= 0)
                        {
                            // name CLASS{...} ::= { ... }: an object of a parameterized class.
                            try
                            {
                                objectClass = ClassInstance(value.Type.ReferenceName!, value.Type.ReferenceModule, module, value.Type.argumentsStart, value.Type.environment);
                            }
                            catch (Asn1SchemaException ex)
                            {
                                module.values.Remove(value.Name);
                                module.unsupportedNames.Add(value.Name);
                                schema.diagnostics.Add(new Asn1Diagnostic(
                                    $"Information object {value.Name} is not supported ({ex.Message.TrimEnd('.')}): skipped.",
                                    module.Name, value.Value.Line, value.Value.Column));
                                continue;
                            }
                        }
                        if (objectClass == null)
                        {
                            continue;
                        }
                        module.values.Remove(value.Name);
                        try
                        {
                            module.objects[value.Name] = Asn1Parser.ParseObjectAt(module, value.bodyStart, value.Name, objectClass, schema.diagnostics);
                        }
                        catch (Asn1SchemaException ex)
                        {
                            module.unsupportedNames.Add(value.Name);
                            schema.diagnostics.Add(new Asn1Diagnostic(
                                $"Information object {value.Name} is not supported ({ex.Message.TrimEnd('.')}): skipped.",
                                module.Name, value.Value.Line, value.Value.Column));
                        }
                    }

                    foreach (var pending in module.pendingSets)
                    {
                        var objectClass = FindClass(pending.Governor, pending.GovernorModule, module);
                        if (objectClass == null && pending.GovernorArguments >= 0)
                        {
                            // Name CLASS{...} ::= { ... }: an object set of a parameterized class.
                            try
                            {
                                objectClass = ClassInstance(pending.Governor, null, module, pending.GovernorArguments, null);
                            }
                            catch (Asn1SchemaException ex)
                            {
                                schema.diagnostics.Add(new Asn1Diagnostic(
                                    $"Information object set {pending.Name} is not supported ({ex.Message.TrimEnd('.')}): skipped.",
                                    module.Name, pending.Line, pending.Column));
                                continue;
                            }
                        }
                        if (objectClass == null)
                        {
                            // A set of values of a type (X.680 16.6): the type with the set as a constraint.
                            if (ValueSetType(module, pending) is Asn1Type subtype)
                            {
                                subtype.Name = pending.Name;
                                module.types[pending.Name] = subtype;
                                module.unsupportedNames.Remove(pending.Name);
                                continue;
                            }
                            // Or a set of objects of a class that is not there.
                            schema.diagnostics.Add(new Asn1Diagnostic(
                                $"Information object (set) {pending.Name} is not supported: skipped.",
                                module.Name, pending.Line, pending.Column));
                            continue;
                        }
                        try
                        {
                            module.objectSets[pending.Name] = Asn1Parser.ParseObjectSetAt(module, pending.BodyStart, pending.Name, objectClass, schema.diagnostics);
                        }
                        catch (Asn1SchemaException ex)
                        {
                            schema.diagnostics.Add(new Asn1Diagnostic(
                                $"Information object set {pending.Name} is not supported ({ex.Message.TrimEnd('.')}): skipped.",
                                module.Name, pending.Line, pending.Column));
                        }
                    }
                }

                foreach (var module in schema.modules)
                {
                    foreach (var item in module.objects.Values) Collect(item);
                    foreach (var set in module.objectSets.Values) Collect(set);
                    module.pendingSets.Clear();
                    module.pendingSetNames.Clear();
                }
            }

            // ---------------------------------------------------------------
            // Parameterized types (X.683).
            // ---------------------------------------------------------------

            /// <summary>
            /// Parameterized types that never stop expanding (A{T} ::= SEQUENCE { a A{SEQUENCE OF T} })
            /// are refused. Real modules use each parameterized type in a few ways.
            /// </summary>
            internal const int MaxExpansions = 10000;

            // A parameterized type with what is given for its parameters: read once.
            private readonly Dictionary<string, Asn1Type> instances = new(StringComparer.Ordinal);

            /// <summary>
            /// A parameterized type used in a parameterized type, used in another: how many levels are
            /// read. What is given for a parameter can hold the parameter of the level before more than
            /// once, and be twice as large at every level; real modules have a few levels.
            /// </summary>
            internal const int MaxInstantiationDepth = 16;

            private void ExpandParameterized()
            {
                var pending = new Queue<KeyValuePair<Asn1Type, int>>();
                void FindAt(Asn1Type root, int depth) => Walk(root, t =>
                {
                    if (t.argumentsStart >= 0 && t.Target == null && t.Kind == Asn1TypeKind.Reference)
                    {
                        pending.Enqueue(new KeyValuePair<Asn1Type, int>(t, depth));
                    }
                });
                void Find(Asn1Type root) => FindAt(root, 1);

                foreach (var module in schema.modules)
                {
                    foreach (var type in ClassTypes(module)) Find(type);
                    foreach (var type in module.types.Values) Find(type);
                    foreach (var value in module.values.Values) Find(value.Type);
                }
                foreach (var type in ObjectTypes().ToList()) Find(type);

                while (pending.Count > 0)
                {
                    var next = pending.Dequeue();
                    var use = next.Key;
                    if (use.Target != null)
                    {
                        continue;
                    }
                    string name = use.ReferenceModule != null ? $"{use.ReferenceModule}.{use.ReferenceName}" : use.ReferenceName!;
                    var definition = FindNamed(name, use.Module, m => m.parameterized);
                    string reason = "";
                    if (definition != null)
                    {
                        if (instances.Count >= MaxExpansions)
                        {
                            throw Error($"Parameterized types expanded more than {MaxExpansions} times: {use.ReferenceName}{{...}} never ends.", use);
                        }
                        if (next.Value > MaxInstantiationDepth)
                        {
                            throw Error($"Parameterized types used one in the other for more than {MaxInstantiationDepth} levels: {use.ReferenceName}{{...}} never ends.", use);
                        }
                        try
                        {
                            int before = instances.Count;
                            use.Target = Instantiate(use, definition);
                            if (instances.Count > before)
                            {
                                FindAt(use.Target, next.Value + 1); // the parameterized types it uses in turn
                            }
                            continue;
                        }
                        catch (Asn1SchemaException ex)
                        {
                            reason = $" ({ex.Message.TrimEnd('.')})";
                        }
                    }
                    Warn($"Parameterized type {use.ReferenceName}{{...}} is not supported{reason}: its values are kept as plain nodes.", use);
                    use.Kind = Asn1TypeKind.OpenType;
                    use.ReferenceName = null;
                    use.ReferenceModule = null;
                }
            }

            // ---------------------------------------------------------------
            // Fields of classes as types, table constraints (X.681 14, X.682 10).
            // ---------------------------------------------------------------

            private readonly HashSet<Asn1Type> classFieldsDone = [];

            private void ResolveClassFields()
            {
                var found = new List<Asn1Type>();
                void Find(Asn1Type root) => Walk(root, t =>
                {
                    if (t.classReference != null) found.Add(t);
                });
                foreach (var module in schema.modules)
                {
                    foreach (var type in ClassTypes(module)) Find(type);
                    foreach (var type in module.types.Values) Find(type);
                    foreach (var value in module.values.Values) Find(value.Type);
                }
                foreach (var type in ObjectTypes().ToList()) Find(type);
                foreach (var type in InstanceTypes()) Find(type);

                foreach (var type in found.Distinct())
                {
                    if (!classFieldsDone.Add(type))
                    {
                        continue;
                    }
                    Asn1Class? objectClass;
                    if (type.classArgumentsStart >= 0)
                    {
                        // CLASS{...}.&field: the parameterized class, with what is given for its parameters.
                        try
                        {
                            objectClass = ClassInstance(type.classReference!, type.classModule, type.Module, type.classArgumentsStart, type.environment);
                        }
                        catch (Asn1SchemaException)
                        {
                            objectClass = null;
                        }
                    }
                    else
                    {
                        objectClass = ClassIn(type.environment, type.classReference!, type.classModule, type.Module);
                    }
                    if (objectClass != null && type.environment?.ContainsKey(type.classReference!) == true)
                    {
                        type.classReference = objectClass.Name; // a parameter: the class given for it
                    }
                    string written = $"{type.classReference}{(type.classArgumentsStart >= 0 ? "{...}" : "")}.{type.classFieldPath}";
                    var field = objectClass?.GetField(type.classFieldPath!);
                    if (field == null || field.Kind is not (Asn1FieldKind.Type or Asn1FieldKind.FixedTypeValue or Asn1FieldKind.VariableTypeValue))
                    {
                        // A class that is not there, a field of a field, a set: an open type, as before.
                        if (type.instanceOf == null)
                        {
                            Warn($"Information object class field {written} is not supported: its values are kept as plain nodes.", type);
                        }
                        else if (objectClass == null && type.classArgumentsStart < 0 &&
                                 (FindNamed(type.classModule != null ? $"{type.classModule}.{type.classReference}" : type.classReference!, type.Module, m => m.types) != null ||
                                  (type.classModule == null && Builtin(type.classReference!, type) != null)))
                        {
                            // The name of a type: X.681 annex C wants a class.
                            throw Error($"INSTANCE OF needs an information object class: {type.instanceOf} is a type.", type);
                        }
                        else if (type.classFieldPath == "&id")
                        {
                            // A class that is not there (of a module not given), or without &id and &Type.
                            Warn($"INSTANCE OF {type.instanceOf} is not supported: its values are kept as plain nodes.", type);
                        }
                        type.DefinedBy = null;
                        type.atComponents = null;
                        continue;
                    }

                    type.ClassField = field;
                    if (type.tableStart >= 0)
                    {
                        try
                        {
                            type.ObjectSet = TableSet(type, objectClass!);
                        }
                        catch (Asn1SchemaException ex)
                        {
                            Warn($"The table constraint of {written} is not supported ({ex.Message.TrimEnd('.')}): its values are kept as plain nodes.", type);
                        }
                    }
                    if (type.ObjectSet == null)
                    {
                        type.DefinedBy = null;
                        type.atComponents = null;
                    }
                    if (field.Kind == Asn1FieldKind.FixedTypeValue)
                    {
                        // EXTENSION.&id: a value of the type of the field.
                        type.Kind = Asn1TypeKind.Reference;
                        type.ReferenceName = written;
                        type.Target = field.Type;
                        type.DefinedBy = null;
                        type.atComponents = null;
                    }
                }
            }

            /// <summary>
            /// The object set of a table constraint: the one named, if it is one alone.
            /// </summary>
            private Asn1ObjectSet TableSet(Asn1Type type, Asn1Class objectClass)
            {
                var set = Asn1Parser.ParseObjectSetAt(type.Module, type.tableStart, null, objectClass, schema.diagnostics, type.environment);
                var same = TheSetItIs(set);
                if (same == set)
                {
                    Collect(set);
                }
                return same;
            }

            /// <summary>
            /// { OtherSet } is OtherSet: the set a set written in place stands for, if it is one alone.
            /// </summary>
            private Asn1ObjectSet TheSetItIs(Asn1ObjectSet set)
            {
                for (int guard = 0; guard < 100 && set.Name == null && set.elements.Count == 1 && set.elements[0].IsPlain && !set.IsExtensible; guard++)
                {
                    var only = set.elements[0];
                    var other = only.Set ?? (only.Reference != null ? FindNamed(only.Reference, set.Module, m => m.objectSets) : null);
                    if (other == null)
                    {
                        break;
                    }
                    set = other;
                }
                return set;
            }

            /// <summary>
            /// The names of what is given for the parameters. A class is left out when other parameters
            /// follow (the set it governs says more), and is the only name when one of them has none (a
            /// set written in place). Null if something has no name, and no class is given.
            /// </summary>
            private static List<string>? ArgumentNames(List<Asn1Argument> arguments)
            {
                var names = new List<string>();
                string? className = arguments.FirstOrDefault(a => a.Class != null)?.Class!.Name;
                foreach (var argument in arguments)
                {
                    string? name;
                    if (argument.Class != null)
                    {
                        if (arguments.Count > 1) continue;
                        name = argument.Class.Name;
                    }
                    else if (argument.Type is Asn1Type type)
                    {
                        name = type.Kind == Asn1TypeKind.Reference
                            ? (type.argumentsStart < 0 && type.Tag == null ? type.ReferenceName : null)
                            : type.Tag == null && type.ParsedComponents.Count == 0 && type.ElementType == null && type.NamedNumbers.Count == 0
                                ? type.ToString()
                                : null;
                    }
                    else if (argument.Value != null)
                    {
                        name = argument.Value.Kind is Asn1ValueKind.Identifier or Asn1ValueKind.Integer ? argument.Text : null;
                    }
                    else
                    {
                        name = argument.Object?.Name ?? argument.ObjectSet?.Name;
                    }
                    if (name == null || name.Length == 0 || name.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == ' ')))
                    {
                        return className != null ? [className] : null;
                    }
                    names.Add(name);
                }
                return names;
            }

            private readonly Dictionary<object, int> identities = [];

            /// <summary>
            /// What tells an argument from another: two uses with the same arguments are one type.
            /// </summary>
            private string ArgumentKey(Asn1Argument argument, Asn1Module use)
            {
                object? thing = (object?)argument.Object ?? argument.Class;
                if (argument.Type != null)
                {
                    // Through the parameters of the types it is written in, to the type first given.
                    var type = argument.Type;
                    while (type.Kind == Asn1TypeKind.Reference && type.Target != null && type.Tag == null && type.Constraint == null)
                    {
                        type = type.Target;
                    }
                    if (type.Kind == Asn1TypeKind.Reference && type.Tag == null && type.Constraint == null && type.argumentsStart < 0)
                    {
                        return $"type {type.Module.Name}:{type.ReferenceModule}.{type.ReferenceName}";
                    }
                    if (type.Kind != Asn1TypeKind.Reference && type.Tag == null && type.ParsedComponents.Count == 0 &&
                        type.ElementType == null && type.NamedNumbers.Count == 0)
                    {
                        // BOOLEAN, UTF8String (SIZE (1..8)): written again, it is the same type.
                        return $"plain {type.Module.Name}:{type} {type.Constraint}";
                    }
                    thing = type;
                }
                if (thing == null)
                {
                    // Values and object sets: as written, in the module they are written in.
                    return $"{use.Name}:{argument.Text}";
                }
                if (!identities.TryGetValue(thing, out int id))
                {
                    identities[thing] = id = identities.Count;
                }
                return $"#{id}";
            }

            /// <summary>
            /// What a use gives for the parameters of a parameterized type, object or object set.
            /// </summary>
            private List<Asn1Argument> ReadArguments(
                Asn1ParameterizedType definition, Asn1Module use, int argumentsStart, Dictionary<string, Asn1Argument>? environment)
            {
                var kinds = new List<Asn1ParameterKind>();
                var classes = new List<Asn1Class?>();
                foreach (var parameter in definition.Parameters)
                {
                    var objectClass = parameter.Governor != null
                        ? FindClass(parameter.Governor, parameter.GovernorModule, definition.Module)
                        : null;
                    bool lower = char.IsLower(parameter.Name[0]);

                    // Type:Name with a capital letter is a set of values of the type; not if the governor
                    // comes from a module that is not given, where it can be a class.
                    bool unknown = parameter.Governor != null && parameter.GovernorModule == null
                        ? definition.Module.imports.TryGetValue(parameter.Governor, out var from) && schema.GetModule(from) == null
                        : parameter.GovernorModule != null && schema.GetModule(parameter.GovernorModule) == null;
                    classes.Add(objectClass);
                    kinds.Add(
                        !parameter.HasGovernor ? (lower ? Asn1ParameterKind.Unsupported : Asn1ParameterKind.Type) :
                        objectClass != null ? (lower ? Asn1ParameterKind.Object : Asn1ParameterKind.ObjectSet) :
                        lower ? Asn1ParameterKind.Value :
                        unknown ? Asn1ParameterKind.Unsupported : Asn1ParameterKind.ValueSet);
                }

                var arguments = Asn1Parser.ParseArgumentsAt(
                    use, argumentsStart, definition.Parameters, kinds, classes, environment,
                    (name, qualifier) => ClassIn(environment, name, qualifier, use), schema.diagnostics);
                foreach (var argument in arguments.Where(a => a.ObjectSet != null))
                {
                    argument.ObjectSet = TheSetItIs(argument.ObjectSet!);
                }
                foreach (var argument in arguments.Where(a => a.Reference != null))
                {
                    argument.Object = FindNamed(argument.Reference!, use, m => m.objects)
                        ?? throw new Asn1SchemaException($"{argument.Reference} is not available.", use.Name, 0, 0);
                }

                // Sets and objects written in place for a parameter are read like the others.
                foreach (var argument in arguments)
                {
                    if (argument.ObjectSet != null && !knownSets.Contains(argument.ObjectSet)) Collect(argument.ObjectSet);
                    if (argument.Object != null && argument.Reference == null && !knownObjects.Contains(argument.Object)) Collect(argument.Object);
                }
                return arguments;
            }

            // ---------------------------------------------------------------
            // Parameterized classes and values (X.683).
            // ---------------------------------------------------------------

            // A parameterized class, or value, with what is given for its parameters: read once.
            private readonly Dictionary<string, Asn1Class> classInstances = new(StringComparer.Ordinal);
            private readonly Dictionary<string, Asn1ValueAssignment> valueInstances = new(StringComparer.Ordinal);

            /// <summary>
            /// CLASS{...}: the parameterized class, read with what is given for its parameters. Null if
            /// no parameterized class has that name.
            /// </summary>
            private Asn1Class? ClassInstance(string name, string? qualifier, Asn1Module module, int argumentsStart, Dictionary<string, Asn1Argument>? environment)
            {
                var definition = FindNamed(qualifier != null ? $"{qualifier}.{name}" : name, module, m => m.parameterizedClasses);
                if (definition == null)
                {
                    return null;
                }
                var arguments = ReadArguments(definition, module, argumentsStart, environment);
                string key = $"{definition.Module.Name}.{definition.Name}: {string.Join(" , ", arguments.Select(a => ArgumentKey(a, module)))}";
                if (classInstances.TryGetValue(key, out var known))
                {
                    return known;
                }
                if (classInstances.Count >= MaxExpansions)
                {
                    throw new Asn1SchemaException($"Parameterized classes expanded more than {MaxExpansions} times.", module.Name, definition.Line, definition.Column);
                }
                var given = new Dictionary<string, Asn1Argument>(StringComparer.Ordinal);
                for (int i = 0; i < arguments.Count; i++)
                {
                    given[definition.Parameters[i].Name] = arguments[i];
                }
                var instance = Asn1Parser.ParseClassAt(definition.Module, definition.BodyStart, definition.Name, given, schema.diagnostics);
                foreach (var field in instance.fields)
                {
                    ClassifyField(field, definition.Module);
                }
                classInstances[key] = instance;
                return instance;
            }

            /// <summary>
            /// name{...}: the parameterized value, read with what is given for its parameters. Null if
            /// no parameterized value has that name.
            /// </summary>
            private Asn1ValueAssignment? ValueInstance(Asn1Value use, Asn1Module module)
            {
                var definition = FindNamed(use.Text, module, m => m.parameterizedValues);
                if (definition == null)
                {
                    return null;
                }
                var arguments = ReadArguments(definition, module, use.argumentsStart, use.environment);
                string key = $"{definition.Module.Name}.{definition.Name}: {string.Join(" , ", arguments.Select(a => ArgumentKey(a, module)))}";
                if (valueInstances.TryGetValue(key, out var known))
                {
                    return known;
                }
                if (valueInstances.Count >= MaxExpansions)
                {
                    throw Error($"Parameterized values expanded more than {MaxExpansions} times: {use.Text}{{...}} never ends.", use, module);
                }
                var given = new Dictionary<string, Asn1Argument>(StringComparer.Ordinal);
                for (int i = 0; i < arguments.Count; i++)
                {
                    given[definition.Parameters[i].Name] = arguments[i];
                }
                var read = Asn1Parser.ParseValueDefinitionAt(definition.Module, definition.BodyStart, given, schema.diagnostics);
                Walk(read.Key, LinkReference);
                Walk(read.Key, Expand);
                Walk(read.Key, Finish);
                var instance = new Asn1ValueAssignment(definition.Name, read.Key, read.Value, definition.Module);
                valueInstances[key] = instance;
                return instance;
            }

            /// <summary>
            /// The value a name in a value stands for: a value of the modules, or a parameterized value
            /// with what is given for its parameters.
            /// </summary>
            private Asn1ValueAssignment? ReferencedValue(Asn1Value reference, Asn1Module module) =>
                reference.argumentsStart >= 0 ? ValueInstance(reference, module) : FindValue(reference.Text, module);

            // ---------------------------------------------------------------
            // Parameterized objects and object sets (X.683).
            // ---------------------------------------------------------------

            // A parameterized object or object set with what is given for its parameters: read once.
            private readonly Dictionary<string, object> objectInstances = new(StringComparer.Ordinal);
            private int checkedSets;

            /// <summary>
            /// Name{...} in the object sets read so far: the object or the set, read with what is given
            /// for the parameters.
            /// </summary>
            private void ExpandParameterizedObjects()
            {
                for (; checkedSets < allSets.Count; checkedSets++)
                {
                    var set = allSets[checkedSets];
                    foreach (var element in set.elements.SelectMany(e => e.All()).ToList())
                    {
                        if (element.ArgumentsStart < 0 || element.Object != null || element.Set != null || element.Reference == null)
                        {
                            continue;
                        }
                        var definition = FindNamed(element.Reference, set.Module, m => m.parameterizedObjects);
                        if (definition == null)
                        {
                            continue; // reported when the objects of the set are put together
                        }
                        if (objectInstances.Count >= MaxExpansions)
                        {
                            throw new Asn1SchemaException(
                                $"Parameterized objects expanded more than {MaxExpansions} times: {element.Reference}{{...}} never ends.",
                                set.Module.Name, element.Line, element.Column);
                        }
                        try
                        {
                            var arguments = ReadArguments(definition, set.Module, element.ArgumentsStart, element.Environment);
                            var environment = new Dictionary<string, Asn1Argument>(StringComparer.Ordinal);
                            for (int i = 0; i < arguments.Count; i++)
                            {
                                environment[definition.Parameters[i].Name] = arguments[i];
                            }
                            var objectClass = ClassIn(environment, definition.Governor!, definition.GovernorModule, definition.Module)
                                ?? throw new Asn1SchemaException($"{definition.Governor} is not a class.", set.Module.Name, element.Line, element.Column);

                            string key = $"{definition.Module.Name}.{definition.Name}: {string.Join(" , ", arguments.Select(a => ArgumentKey(a, set.Module)))}";
                            if (!objectInstances.TryGetValue(key, out var instance))
                            {
                                if (definition.IsSet)
                                {
                                    var read = Asn1Parser.ParseObjectSetAt(definition.Module, definition.BodyStart, null, objectClass, schema.diagnostics, environment);
                                    Collect(read);
                                    instance = read;
                                }
                                else
                                {
                                    var read = Asn1Parser.ParseObjectAt(definition.Module, definition.BodyStart, null, objectClass, schema.diagnostics, environment);
                                    Collect(read);
                                    instance = read;
                                }
                                objectInstances[key] = instance;
                            }
                            element.Set = instance as Asn1ObjectSet;
                            element.Object = instance as Asn1Object;
                        }
                        catch (Asn1SchemaException ex)
                        {
                            schema.diagnostics.Add(new Asn1Diagnostic(
                                $"Parameterized {element.Reference}{{...}} is not supported ({ex.Message.TrimEnd('.')}): left out of the object set{(set.Name != null ? " " + set.Name : "")}.",
                                set.Module.Name, element.Line, element.Column));
                            element.Reference = null;
                            element.ArgumentsStart = -1;
                            element.Union = []; // nothing
                        }
                    }
                }
            }

            /// <summary>
            /// The type, read with what the use gives for the parameters; the one already read, if
            /// the same was given before.
            /// </summary>
            private Asn1Type Instantiate(Asn1Type use, Asn1ParameterizedType definition)
            {
                var arguments = ReadArguments(definition, use.Module, use.argumentsStart, use.environment);
                string key = $"{definition.Module.Name}.{definition.Name}: {string.Join(" , ", arguments.Select(a => ArgumentKey(a, use.Module)))}";
                if (instances.TryGetValue(key, out var known))
                {
                    return known;
                }

                var environment = new Dictionary<string, Asn1Argument>(StringComparer.Ordinal);
                for (int i = 0; i < arguments.Count; i++)
                {
                    environment[definition.Parameters[i].Name] = arguments[i];
                }
                var instance = definition.IsValueSet
                    ? Asn1Parser.ParseValueSetTypeAt(definition.Module, definition.BodyStart, schema.diagnostics, environment)
                    : Asn1Parser.ParseTypeAt(definition.Module, definition.BodyStart, environment, schema.diagnostics);
                instance.Name = definition.Name;
                instance.argumentNames = ArgumentNames(arguments);
                instances[key] = instance;

                foreach (var argument in arguments)
                {
                    if (argument.ObjectSet != null && !knownSets.Contains(argument.ObjectSet)) Collect(argument.ObjectSet);
                    if (argument.Object != null && argument.Reference == null && !knownObjects.Contains(argument.Object)) Collect(argument.Object);
                }
                return instance;
            }

            /// <summary>
            /// "Name Governor ::= { ... }" where the governor is a type that is there: the value set
            /// as a type. Null if the governor is not a type (a class of a module not given, a name
            /// that is not defined).
            /// </summary>
            private Asn1Type? ValueSetType(Asn1Module module, Asn1PendingSet pending)
            {
                try
                {
                    var type = Asn1Parser.ParseValueSetTypeAt(module, pending.GovernorStart, schema.diagnostics);
                    var governor = type;
                    while (governor.Kind == Asn1TypeKind.Reference && governor.Target != null)
                    {
                        governor = governor.Target;
                    }
                    if (governor.Kind == Asn1TypeKind.Reference)
                    {
                        var found = Lookup(governor);
                        if (found == null || found.Kind == Asn1TypeKind.OpenType)
                        {
                            return null;
                        }
                    }
                    return type;
                }
                catch (Asn1SchemaException)
                {
                    return null;
                }
            }

            private void Collect(Asn1Object item)
            {
                allObjects.Add(item);
                knownObjects.Add(item);
                foreach (var setting in item.settings)
                {
                    if (setting.Object != null) Collect(setting.Object);
                    if (setting.ObjectSet != null) Collect(setting.ObjectSet);
                }
            }

            private void Collect(Asn1ObjectSet set)
            {
                allSets.Add(set);
                knownSets.Add(set);
                foreach (var element in set.elements.SelectMany(e => e.All()))
                {
                    if (element.Object != null && !knownObjects.Contains(element.Object)) Collect(element.Object);
                }
            }

            /// <summary>
            /// The types the objects give for their type fields.
            /// </summary>
            private IEnumerable<Asn1Type> ObjectTypes() =>
                allObjects.SelectMany(o => o.settings).Where(s => s.Type != null).Select(s => s.Type!);

            private T? FindNamed<T>(string name, Asn1Module module, Func<Asn1Module, Dictionary<string, T>> table)
                where T : class
            {
                int dot = name.IndexOf('.');
                if (dot > 0)
                {
                    var other = schema.GetModule(name.Substring(0, dot));
                    return other != null && table(other).TryGetValue(name.Substring(dot + 1), out var qualified) ? qualified : null;
                }
                if (table(module).TryGetValue(name, out var local))
                {
                    return local;
                }
                return module.imports.TryGetValue(name, out var from) && schema.GetModule(from) is Asn1Module source &&
                       table(source).TryGetValue(name, out var imported) ? imported : null;
            }

            /// <summary>
            /// References between objects and sets, the values of the fields, the objects of each set.
            /// </summary>
            private void LinkObjects()
            {
                foreach (var item in allObjects)
                {
                    foreach (var setting in item.settings)
                    {
                        if (setting.reference != null)
                        {
                            if (setting.Field.Kind == Asn1FieldKind.Object)
                            {
                                setting.Object = FindNamed(setting.reference, item.Module, m => m.objects);
                            }
                            else
                            {
                                setting.ObjectSet = FindNamed(setting.reference, item.Module, m => m.objectSets);
                            }
                            if (setting.Object == null && setting.ObjectSet == null)
                            {
                                // Not defined, skipped, or of a module that was not given.
                                schema.diagnostics.Add(new Asn1Diagnostic(
                                    $"{setting.reference}, given for &{setting.Name}, is not available: the field is left empty.",
                                    item.Module.Name, setting.Line, setting.Column));
                            }
                        }
                        else if (setting.Value != null && setting.Field.Kind is Asn1FieldKind.FixedTypeValue or Asn1FieldKind.VariableTypeValue)
                        {
                            ResolveSetting(item, setting);
                        }
                    }
                }

                var done = new HashSet<Asn1ObjectSet>();
                foreach (var set in allSets)
                {
                    Flatten(set, done, []);
                }
            }

            private void ResolveSetting(Asn1Object item, Asn1FieldSetting setting)
            {
                // The type of the value: the one of the field, or the one the object gives for the
                // field that holds it.
                var type = setting.Field.Kind == Asn1FieldKind.FixedTypeValue
                    ? setting.Field.Type?.Resolve()
                    : item[setting.Field.TypeField!]?.Type?.Resolve();
                var value = setting.Value!;
                try
                {
                    if (type?.Kind is Asn1TypeKind.ObjectIdentifier or Asn1TypeKind.RelativeOid)
                    {
                        value.ObjectIdentifier ??= Oid(value, item.Module, [], relative: type.Kind == Asn1TypeKind.RelativeOid);
                    }
                    else if (type?.Kind is Asn1TypeKind.Integer or Asn1TypeKind.Enumerated)
                    {
                        value.Number ??= IntegerValue(value, item.Module, [], type);
                    }
                }
                catch (MissingModuleValue)
                {
                    // Reported by the missing module diagnostic.
                }
            }

            // The objects the object sets of the modules can hold, counted in each set that lists them.
            private const int MaxObjectsInSets = 1000000;

            private long objectsInSets;

            // A set that includes a set that includes a set, written before them: how far it is followed.
            private const int MaxSetNesting = 100;

            private List<Asn1Object> Flatten(Asn1ObjectSet set, HashSet<Asn1ObjectSet> done, HashSet<Asn1ObjectSet> visiting)
            {
                if (done.Contains(set))
                {
                    return set.objects;
                }
                if (!visiting.Add(set))
                {
                    throw new Asn1SchemaException($"Object set {set.Name} refers back to itself.", set.Module.Name, set.Line, set.Column);
                }
                if (visiting.Count > MaxSetNesting)
                {
                    // Each set is read inside the one that includes it: the stack of the process has an end.
                    throw new Asn1SchemaException(
                        $"Object sets that include other object sets, more than {MaxSetNesting} levels: {set.Name ?? "a set"} never ends.",
                        set.Module.Name, set.Line, set.Column);
                }
                var objects = new List<Asn1Object>();
                var seen = new HashSet<Asn1Object>();
                void Add(Asn1Object item, Asn1ObjectSet.Element at)
                {
                    if (item.Class != set.Class)
                    {
                        throw new Asn1SchemaException(
                            $"{item.Name ?? "An object"} is of class {item.Class.Name}, not {set.Class.Name}.", set.Module.Name, at.Line, at.Column);
                    }
                    if (seen.Add(item)) objects.Add(item);
                }

                foreach (var element in set.elements)
                {
                    foreach (var item in Evaluate(element, set, done, visiting)) Add(item, element);
                }
                // A set can include another, which includes another: each one lists all its objects,
                // and a chain of them takes a memory that grows with the square of its length.
                objectsInSets += objects.Count;
                if (objectsInSets > MaxObjectsInSets)
                {
                    throw new Asn1SchemaException(
                        $"The object sets hold more than {MaxObjectsInSets} objects in all.", set.Module.Name, set.Line, set.Column);
                }
                set.objects = objects;
                visiting.Remove(set);
                done.Add(set);
                return objects;
            }

            /// <summary>
            /// Two objects are the same if they are one object, or have the same value in the UNIQUE
            /// field of their class (an object written in place twice).
            /// </summary>
            private readonly Dictionary<Asn1Object, Asn1Value?> uniqueValues = [];

            private sealed class SameObjects
            {
                // Found at once, however many the objects are: a set that includes a set that includes
                // a set compares each object with all the others otherwise.
                private readonly HashSet<Asn1Object> items = [];
                private readonly Dictionary<Asn1Class, HashSet<string>> identifiers = [];
                private readonly Dictionary<Asn1Class, HashSet<BigInteger>> numbers = [];

                // What each object gives for the UNIQUE field of its class: looked for once.
                private readonly Dictionary<Asn1Object, Asn1Value?> uniqueValues;

                public SameObjects(Dictionary<Asn1Object, Asn1Value?> uniqueValues, IEnumerable<Asn1Object>? objects = null)
                {
                    this.uniqueValues = uniqueValues;
                    foreach (var item in objects ?? []) Add(item);
                }

                private Asn1Value? UniqueValue(Asn1Object item)
                {
                    if (!uniqueValues.TryGetValue(item, out var value))
                    {
                        var unique = item.Class.Fields.FirstOrDefault(f => f.IsUnique);
                        uniqueValues[item] = value = unique != null ? item[unique.Name]?.Value : null;
                    }
                    return value;
                }

                public bool Contains(Asn1Object item)
                {
                    if (items.Contains(item))
                    {
                        return true;
                    }
                    var value = UniqueValue(item);
                    return value != null &&
                           ((value.ObjectIdentifier != null && identifiers.TryGetValue(item.Class, out var known) && known.Contains(value.ObjectIdentifier)) ||
                            (value.Number is BigInteger number && numbers.TryGetValue(item.Class, out var knownNumbers) && knownNumbers.Contains(number)));
                }

                public void Add(Asn1Object item)
                {
                    if (!items.Add(item))
                    {
                        return;
                    }
                    var value = UniqueValue(item);
                    if (value?.ObjectIdentifier != null)
                    {
                        if (!identifiers.TryGetValue(item.Class, out var known)) identifiers[item.Class] = known = new HashSet<string>(StringComparer.Ordinal);
                        known.Add(value.ObjectIdentifier);
                    }
                    if (value?.Number is BigInteger number)
                    {
                        if (!numbers.TryGetValue(item.Class, out var known)) numbers[item.Class] = known = [];
                        known.Add(number);
                    }
                }
            }

            /// <summary>
            /// The objects of an element of a set: an object, the objects of a set, or those of the
            /// elements it is made of, joined (UNION), in common (INTERSECTION), taken away (EXCEPT).
            /// </summary>
            private List<Asn1Object> Evaluate(Asn1ObjectSet.Element element, Asn1ObjectSet set, HashSet<Asn1ObjectSet> done, HashSet<Asn1ObjectSet> visiting)
            {
                var result = new List<Asn1Object>();
                if (element.AllOfClass)
                {
                    // ALL: the objects of the class that have a name in the modules given. Others can
                    // be met too: the set is open, like one with "...".
                    var seen = new SameObjects(uniqueValues);
                    foreach (var item in allObjects.Where(o => o.Name != null && o.Class == set.Class))
                    {
                        if (!seen.Contains(item))
                        {
                            result.Add(item);
                            seen.Add(item);
                        }
                    }
                    set.IsExtensible = true;
                }
                else if (element.Union != null)
                {
                    var seen = new SameObjects(uniqueValues);
                    foreach (var part in element.Union)
                    {
                        foreach (var item in Evaluate(part, set, done, visiting))
                        {
                            if (!seen.Contains(item))
                            {
                                result.Add(item);
                                seen.Add(item);
                            }
                        }
                    }
                }
                else if (element.Intersection != null)
                {
                    result = Evaluate(element.Intersection[0], set, done, visiting);
                    foreach (var part in element.Intersection.Skip(1))
                    {
                        var other = new SameObjects(uniqueValues, Evaluate(part, set, done, visiting));
                        result = result.Where(other.Contains).ToList();
                    }
                }
                else if (element.Object != null)
                {
                    result.Add(element.Object);
                }
                else if (element.Set != null)
                {
                    result.AddRange(Flatten(element.Set, done, visiting));
                    set.IsExtensible |= element.Set.IsExtensible;
                }
                else if (element.ArgumentsStart < 0 && FindNamed(element.Reference!, set.Module, m => m.objects) is Asn1Object named)
                {
                    if (element.Field == null)
                    {
                        result.Add(named);
                    }
                    else if (named.Class.GetField(element.Field)?.Kind is not (Asn1FieldKind.Object or Asn1FieldKind.ObjectSet))
                    {
                        schema.diagnostics.Add(new Asn1Diagnostic(
                            $"{element.Reference}.&{element.Field} is not an object or an object set: left out of the object set{(set.Name != null ? " " + set.Name : "")}.",
                            set.Module.Name, element.Line, element.Column));
                    }
                    else if (named[element.Field] is Asn1FieldSetting given)
                    {
                        // object.&field: the object, or the objects of the set, given for the field.
                        if (given.Object != null) result.Add(given.Object);
                        if (given.ObjectSet != null) result.AddRange(Flatten(given.ObjectSet, done, visiting));
                    }
                }
                else if (element.ArgumentsStart < 0 && FindNamed(element.Reference!, set.Module, m => m.objectSets) is Asn1ObjectSet inner)
                {
                    result.AddRange(Flatten(inner, done, visiting));
                    set.IsExtensible |= inner.IsExtensible; // objects not listed can be met in it too
                }
                else
                {
                    // Not defined, skipped, or of a module that was not given.
                    schema.diagnostics.Add(new Asn1Diagnostic(
                        $"{element.Reference}{(element.ArgumentsStart >= 0 ? "{...}" : "")} is not available: left out of the object set{(set.Name != null ? " " + set.Name : "")}.",
                        set.Module.Name, element.Line, element.Column));
                }

                if (element.Except != null)
                {
                    var without = new SameObjects(uniqueValues, Evaluate(element.Except, set, done, visiting));
                    result = result.Where(o => !without.Contains(o)).ToList();
                }
                return result;
            }

            /// <summary>
            /// The types written in the fields of the classes of a module.
            /// </summary>
            private static IEnumerable<Asn1Type> ClassTypes(Asn1Module module)
            {
                foreach (var field in module.classes.Values.SelectMany(c => c.fields))
                {
                    if (field.Type != null) yield return field.Type;
                    if (field.DefaultType != null) yield return field.DefaultType;
                }
            }

            /// <summary>
            /// X.681 9.9, 9.11: a field followed by the name of a class is an object field (lower
            /// case) or an object set field (upper case).
            /// </summary>
            private void ClassifyField(Asn1ClassField field, Asn1Module module)
            {
                if (field.Type is not { Kind: Asn1TypeKind.Reference, Tag: null } reference)
                {
                    return;
                }
                string name = reference.ReferenceName!;
                var found = FindClass(name, reference.ReferenceModule, module);
                if (found == null)
                {
                    return;
                }
                field.Kind = field.Kind == Asn1FieldKind.ValueSet ? Asn1FieldKind.ObjectSet : Asn1FieldKind.Object;
                field.ClassName = name;
                field.Class = found;
                field.Type = null;
            }

            /// <summary>
            /// Visits a type and the types inside it (not through references), once per pass.
            /// </summary>
            private static void Walk(Asn1Type root, Action<Asn1Type> action)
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
                    if (t.Contained != null) stack.Push(t.Contained);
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
                if (type.selection != null)
                {
                    type.Target = Selected(type);
                    return;
                }
                type.Target = Lookup(type);
            }

            /// <summary>
            /// identifier &lt; Type (X.680 30): the type of that alternative of the CHOICE, with its tag.
            /// An open type if the CHOICE can't be resolved.
            /// </summary>
            private Asn1Type Selected(Asn1Type type)
            {
                Walk(type.selectionOf!, LinkReference);
                var choice = type.selectionOf;
                for (int guard = 0; choice != null && choice.Kind == Asn1TypeKind.Reference && guard < 1000; guard++)
                {
                    choice = choice.Target;
                }
                if (choice == null || choice.Kind is Asn1TypeKind.OpenType or Asn1TypeKind.Reference)
                {
                    return Unsupported(type.ReferenceName!, type); // of a module not given: reported there
                }
                if (choice.Kind != Asn1TypeKind.Choice)
                {
                    throw Error($"{type.selectionOf} is not a CHOICE: {type.ReferenceName} selects nothing.", type);
                }
                var alternative = choice.ParsedComponents.FirstOrDefault(c => c.Name == type.selection)
                    ?? throw Error($"{type.selection} is not an alternative of {type.selectionOf}.", type);
                return alternative.Type;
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

            // The components a type can have, once those of COMPONENTS OF are in it.
            private const int MaxComponents = 10000;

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
                    if (++expandDepth > Asn1Parser.MaxNesting)
                    {
                        throw Error($"COMPONENTS OF nested more than {Asn1Parser.MaxNesting} levels.", c.ComponentsOf);
                    }
                    Expand(of);
                    expandDepth--;
                    // X.690 25.5: only the root components are included, as copies (they may be re-tagged).
                    foreach (var included in of.Components.Where(x => !x.IsExtensionAddition))
                    {
                        // A type can include another twice over, which includes another twice over: the
                        // components double at every level.
                        if (components.Count >= MaxComponents)
                        {
                            throw Error($"A type with COMPONENTS OF can't have more than {MaxComponents} components.", type);
                        }
                        components.Add(included.With(included.Type.Clone(), c.IsExtensionAddition));
                    }
                }
                if (components.Count > MaxComponents && type.ParsedComponents.Any(c => c.ComponentsOf != null))
                {
                    throw Error($"A type with COMPONENTS OF can't have more than {MaxComponents} components.", type);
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

                // COMPONENTS OF can bring in a second component without a name: it is named as one written here.
                Asn1Parser.NameUnnamed(components);
                type.Components = components;
                // The types written inside the components, while this one is still being expanded: one
                // that includes the components of this type would hold itself, and be expanded without end.
                foreach (var c in components)
                {
                    ExpandInside(c.Type);
                }
                expanding.Remove(type);
                expanded.Add(type);
            }

            /// <summary>
            /// Expands the SEQUENCE, SET or CHOICE written inside a type: the type itself, or what its
            /// elements or its contents are. Not through references.
            /// </summary>
            private void ExpandInside(Asn1Type? type)
            {
                while (type != null && type.Kind != Asn1TypeKind.Reference)
                {
                    if (type.Kind is Asn1TypeKind.Sequence or Asn1TypeKind.Set or Asn1TypeKind.Choice)
                    {
                        Expand(type);
                        return;
                    }
                    type = type.ElementType ?? type.Contained;
                }
            }

            /// <summary>
            /// Reads the DEFAULT values that are read as data is (those of the structured types), as
            /// decoding does the first time one is needed: one that holds its own component, absent, is
            /// found now.
            /// </summary>
            private void CheckDefaultNesting(Asn1Type type)
            {
                foreach (var c in type.Components)
                {
                    if (c.DefaultValue == null || !Asn1Component.IsStructuredDefault(c.Type.Resolve()))
                    {
                        continue;
                    }
                    schema.ReadDefault(c);
                }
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
                    if (type.Kind == Asn1TypeKind.BitString)
                    {
                        // The number of a bit is its place in the string: a value with the bit set has
                        // all the octets before it.
                        foreach (var bit in type.NamedNumbers)
                        {
                            if (bit.Number < 0 || bit.Number > MaxNamedBit)
                            {
                                throw Error($"{bit.Name}: the number of a named bit must be from 0 to {MaxNamedBit}.", type);
                            }
                        }
                    }
                }
            }

            // The largest number a named bit can have: a string of 128 KiB.
            private const int MaxNamedBit = 1048575;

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

            // A value that refers to a value that refers to a value: how far it is followed. A
            // parameterized value can refer to itself with other arguments, and never end.
            private const int MaxValueNesting = 100;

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
                if (visiting.Count > MaxValueNesting)
                {
                    visiting.Remove(assignment);
                    throw Error($"Values that refer to other values, more than {MaxValueNesting} levels: {assignment.Name} never ends.", assignment.Value, assignment.Module);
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
                    else if (t?.Kind == Asn1TypeKind.ObjectIdentifier && value.Kind is Asn1ValueKind.Braces or Asn1ValueKind.Identifier)
                    {
                        value.ObjectIdentifier = TryOid(value, type.Module, allowReferences: true);
                    }
                    else if (Asn1Component.IsStructuredDefault(t))
                    {
                        LinkReferences(value, type.Module, 0);
                    }
                }
            }

            /// <summary>
            /// The names in a DEFAULT value that are value assignments: what they refer to is kept with them.
            /// </summary>
            private void LinkReferences(Asn1Value value, Asn1Module module, int depth)
            {
                if (depth > MaxValueNesting) return;
                if (value.Kind == Asn1ValueKind.Identifier)
                {
                    if (value.referenced == null && value.argumentsStart < 0 && FindValue(value.Text, module) is Asn1ValueAssignment assignment)
                    {
                        ResolveValueAssignment(assignment, []);
                        value.referenced = assignment;
                        LinkReferences(assignment.Value, assignment.Module, depth + 1);
                    }
                    return;
                }
                foreach (var inner in value.Elements)
                {
                    LinkReferences(inner, module, depth + 1);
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
                var assignment = ReferencedValue(value, module);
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
                    var target = value.argumentsStart >= 0
                        ? ValueInstance(value, module) ?? throw Error($"Parameterized value {value.Text}{{...}} is not defined.", value, module)
                        : FindValueOrThrow(value, value.Text, module);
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
                    // name{...}: a parameterized value with what is given for its parameters, written here
                    // (the braces are the next element) or given for a parameter. First, it can be an
                    // OBJECT IDENTIFIER the others follow; anywhere, an INTEGER.
                    var use = e.argumentsStart >= 0 ? e : null;
                    if (use == null && i + 1 < value.Elements.Count && value.Elements[i + 1] is { Kind: Asn1ValueKind.Braces, bracesStart: >= 0 } given &&
                        FindNamed(e.Text, module, m => m.parameterizedValues) != null)
                    {
                        use = new Asn1Value(Asn1ValueKind.Identifier, e.Text, e.Line, e.Column)
                        {
                            argumentsStart = given.bracesStart,
                            environment = given.environment,
                        };
                        i++;
                    }
                    if (use != null && visiting != null)
                    {
                        var instance = ValueInstance(use, module)
                            ?? throw Error($"Parameterized value {e.Text}{{...}} is not defined.", e, module);
                        ResolveValueAssignment(instance, visiting);
                        if (arcs.Count == 0 && instance.Value.ObjectIdentifier is string start)
                        {
                            arcs.AddRange(start.Split('.').Select(BigInteger.Parse));
                        }
                        else if (instance.Value.Number is BigInteger one && one >= 0)
                        {
                            arcs.Add(one);
                        }
                        else
                        {
                            throw Error($"{e.Text}{{...}} is not an INTEGER value.", e, module);
                        }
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
                // A value can start with another, which starts with another: each one is written whole,
                // and a chain of them takes a memory that grows with the square of its length.
                if (arcs.Count > MaxOidComponents)
                {
                    throw Error($"An OBJECT IDENTIFIER value of more than {MaxOidComponents} components is not supported.", value, module);
                }
                // What no encoding can hold (Node.MaxOidSubidentifierOctets).
                if (arcs.Any(a => a > MaxOidComponent))
                {
                    throw Error($"{(relative ? "RELATIVE-OID" : "OBJECT IDENTIFIER")} arc too large (maximum 64 octets).", value, module);
                }
                return string.Join(".", arcs.Select(a => a.ToString()));
            }

            // The components an OBJECT IDENTIFIER or RELATIVE-OID value can have in a module.
            private const int MaxOidComponents = 256;

            // The largest component: 64 octets of 7 bits.
            private static readonly BigInteger MaxOidComponent = BigInteger.Pow(2, 448) - 1;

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
