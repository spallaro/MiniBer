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
    /// Recursive-descent parser of ASN.1 modules (X.680), 1988 syntax included (ANY DEFINED BY).
    /// </summary>
    /// <remarks>
    /// MACROs and parameterized assignments other than types are skipped with a diagnostic. Inside
    /// types, selection types become open types, with a diagnostic.
    /// References are resolved afterwards by Asn1Schema.
    /// </remarks>
    internal sealed class Asn1Parser
    {
        private readonly List<Asn1Token> tokens;
        private readonly List<Asn1Diagnostic> diagnostics;
        private int pos;
        private Asn1Module? module;

        /// <summary>
        /// An assignment that can't be parsed as a whole: it is skipped with a diagnostic.
        /// </summary>
        internal sealed class UnsupportedAssignment(string message, string? moduleName = null, int line = 0, int column = 0) : Exception(message)
        {
            // Where it is, for the one that is thrown while a parameterized type is read.
            public string? ModuleName { get; } = moduleName;
            public int Line { get; } = line;
            public int Column { get; } = column;
        }

        private Asn1Parser(List<Asn1Token> tokens, List<Asn1Diagnostic> diagnostics)
        {
            this.tokens = tokens;
            this.diagnostics = diagnostics;
        }

        internal static List<Asn1Module> Parse(string text, List<Asn1Diagnostic> diagnostics)
        {
            var parser = new Asn1Parser(Asn1Lexer.Tokenize(text), diagnostics);
            var modules = new List<Asn1Module>();
            while (parser.Peek().Kind != Asn1TokenKind.EndOfText)
            {
                modules.Add(parser.ParseModule());
            }
            if (modules.Count == 0)
            {
                throw parser.Error("No ASN.1 module found.", parser.Peek());
            }
            return modules;
        }

        // ---------------------------------------------------------------
        // Tokens.
        // ---------------------------------------------------------------

        private Asn1Token Peek(int ahead = 0) => tokens[Math.Min(pos + ahead, tokens.Count - 1)];

        private Asn1Token Next()
        {
            var t = tokens[pos];
            if (t.Kind != Asn1TokenKind.EndOfText) pos++;
            return t;
        }

        private bool Accept(string text)
        {
            if (Peek().Is(text))
            {
                pos++;
                return true;
            }
            return false;
        }

        private Asn1Token Expect(string text)
        {
            var t = Peek();
            if (!t.Is(text))
            {
                throw Error($"Expected \"{text}\", found {t}.", t);
            }
            return Next();
        }

        private Asn1Token ExpectIdentifier(string what)
        {
            var t = Peek();
            if (t.Kind != Asn1TokenKind.Identifier)
            {
                throw Error($"Expected {what}, found {t}.", t);
            }
            return Next();
        }

        private Asn1SchemaException Error(string message, Asn1Token at) =>
            new(message, module?.Name, at.Line, at.Column);

        // True while a type is read only to find where it ends: nothing is reported.
        private bool muted;

        private void Warn(string message, Asn1Token at)
        {
            if (!muted)
            {
                diagnostics.Add(new Asn1Diagnostic(message, module?.Name, at.Line, at.Column));
            }
        }

        // ---------------------------------------------------------------
        // Modules.
        // ---------------------------------------------------------------

        private Asn1Module ParseModule()
        {
            var nameToken = ExpectIdentifier("a module name");
            if (!nameToken.IsTypeReference)
            {
                throw Error($"Module names start with an upper-case letter: {nameToken}.", nameToken);
            }
            module = new Asn1Module(nameToken.Text, nameToken.Line, nameToken.Column) { tokens = tokens };

            if (Peek().Is("{"))
            {
                module.HeaderOid = ParseBraces();
            }
            if (Peek().Kind == Asn1TokenKind.CString)
            {
                Next(); // IRI value of the module
            }

            Expect("DEFINITIONS");
            if (Peek().Kind == Asn1TokenKind.Identifier && Peek(1).Is("INSTRUCTIONS"))
            {
                pos += 2; // encoding reference default, e.g. XER INSTRUCTIONS
            }
            if (Accept("EXPLICIT"))
            {
                Expect("TAGS");
                module.TagDefault = Asn1TagDefault.Explicit;
            }
            else if (Accept("IMPLICIT"))
            {
                Expect("TAGS");
                module.TagDefault = Asn1TagDefault.Implicit;
            }
            else if (Accept("AUTOMATIC"))
            {
                Expect("TAGS");
                module.TagDefault = Asn1TagDefault.Automatic;
            }
            if (Accept("EXTENSIBILITY"))
            {
                Expect("IMPLIED");
                module.ExtensibilityImplied = true;
            }
            Expect("::=");
            Expect("BEGIN");

            if (Accept("EXPORTS"))
            {
                while (!Accept(";"))
                {
                    if (Peek().Kind == Asn1TokenKind.EndOfText || Peek().Is("END"))
                    {
                        throw Error("Expected \";\" at the end of EXPORTS.", Peek());
                    }
                    Next();
                }
            }
            if (Accept("IMPORTS"))
            {
                ParseImports();
            }

            while (!Peek().Is("END"))
            {
                if (Peek().Kind == Asn1TokenKind.EndOfText)
                {
                    throw Error($"Module {module.Name} has no END.", Peek());
                }
                ParseAssignment();
            }
            Expect("END");

            var parsed = module;
            module = null;
            return parsed;
        }

        private void ParseImports()
        {
            while (!Accept(";"))
            {
                var symbols = new List<Asn1Token>();
                do
                {
                    var symbol = ExpectIdentifier("an imported symbol");
                    if (Peek().Is("{") && Peek(1).Is("}"))
                    {
                        pos += 2; // parameterized reference: Name{}
                    }
                    symbols.Add(symbol);
                } while (Accept(","));

                Expect("FROM");
                var from = ExpectIdentifier("a module name");

                // AssignedIdentifier: an OID, or a value reference not followed by "," or FROM (X.680 13.13).
                Asn1Value? identifier = null;
                if (Peek().Is("{"))
                {
                    identifier = ParseBraces();
                }
                else if (Peek().IsValueReference && !Peek(1).Is(",") && !Peek(1).Is("FROM"))
                {
                    Next();
                }
                if (Peek().Is("WITH") && (Peek(1).Is("SUCCESSORS") || Peek(1).Is("DESCENDANTS")))
                {
                    pos += 2;
                }

                module!.importedModules.Add(new ImportedModule(from.Text, from.Line, from.Column) { Identifier = identifier });
                foreach (var symbol in symbols)
                {
                    module.imports[symbol.Text] = from.Text;
                }

                if (Peek().Kind == Asn1TokenKind.EndOfText || Peek().Is("END"))
                {
                    throw Error("Expected \";\" at the end of IMPORTS.", Peek());
                }
            }
        }

        // ---------------------------------------------------------------
        // Assignments.
        // ---------------------------------------------------------------

        private void ParseAssignment()
        {
            int start = pos;
            var first = Peek();
            try
            {
                if (first.IsTypeReference)
                {
                    if (Peek(1).Is("::="))
                    {
                        pos += 2;
                        if (Peek().Is("CLASS"))
                        {
                            Asn1Class parsed;
                            try
                            {
                                parsed = ParseClass(first);
                            }
                            catch (Asn1SchemaException ex)
                            {
                                // A form of class definition that is not understood: the module is still read.
                                syntaxHalf = 0;
                                throw new UnsupportedAssignment($"Information object class {first.Text} is not supported ({ex.Message.TrimEnd('.')}): skipped.");
                            }
                            if (module!.classes.ContainsKey(first.Text) || module.types.ContainsKey(first.Text))
                            {
                                throw Error($"{first.Text} is defined twice.", first);
                            }
                            module.classes[first.Text] = parsed;
                            // Not a type: where it is written as one, it stands for an open type.
                            module.unsupportedNames.Add(first.Text);
                            return;
                        }
                        var type = ParseType();
                        type.Name = first.Text;
                        AddType(first, type);
                        return;
                    }
                    if (Peek(1).Is("MACRO"))
                    {
                        SkipMacro(first);
                        return;
                    }
                    if (Peek(1).Is("{"))
                    {
                        // Name { parameters } ::= Type: kept, and read where it is used.
                        pos++;
                        var parameters = ParseParameters();
                        if (parameters != null && TryParameterizedObjects(first, parameters, isSet: true))
                        {
                            return;
                        }
                        if (parameters != null && !Peek().Is("::=") && IsValueSetOfType(skip: 0))
                        {
                            // Name { parameters } Type ::= { values }: a parameterized set of values of a
                            // type (X.683), kept and read where it is used.
                            if (module!.types.ContainsKey(first.Text) || module.classes.ContainsKey(first.Text) ||
                                module.parameterized.ContainsKey(first.Text) || module.pendingSetNames.Contains(first.Text))
                            {
                                throw Error($"{first.Text} is defined twice.", first);
                            }
                            module.parameterized[first.Text] = new Asn1ParameterizedType(first.Text, module, parameters, pos)
                            {
                                IsValueSet = true,
                                Line = first.Line,
                                Column = first.Column,
                            };
                            module.unsupportedNames.Add(first.Text); // without parameters, it is not a type
                            SkipDefinition(start, () => ParseValueSetType());
                            return;
                        }
                        if (parameters == null || !Accept("::="))
                        {
                            pos = start;
                            throw new UnsupportedAssignment($"Parameterized assignment {first.Text} is not supported: skipped.");
                        }
                        if (Peek().Is("CLASS"))
                        {
                            // NAME { parameters } ::= CLASS { ... }: kept, and read for the objects and
                            // the object sets that are of it.
                            if (module!.classes.ContainsKey(first.Text) || module.types.ContainsKey(first.Text) ||
                                module.parameterizedClasses.ContainsKey(first.Text) || module.parameterized.ContainsKey(first.Text))
                            {
                                throw Error($"{first.Text} is defined twice.", first);
                            }
                            module.parameterizedClasses[first.Text] = new Asn1ParameterizedType(first.Text, module, parameters, pos)
                            {
                                Line = first.Line,
                                Column = first.Column,
                            };
                            module.unsupportedNames.Add(first.Text); // not a type
                            SkipDefinition(start, () => ParseClass(first));
                            return;
                        }
                        if (module!.types.ContainsKey(first.Text) || module.classes.ContainsKey(first.Text) ||
                            module.parameterized.ContainsKey(first.Text) || module.pendingSetNames.Contains(first.Text))
                        {
                            throw Error($"{first.Text} is defined twice.", first);
                        }
                        module.parameterized[first.Text] = new Asn1ParameterizedType(first.Text, module, parameters, pos);
                        module.unsupportedNames.Add(first.Text); // without parameters, it is not a type

                        // To the end of the type: read once, with the parameters as plain names. If it
                        // is not understood, that is reported where the type is used.
                        muted = true;
                        try
                        {
                            ParseType();
                        }
                        catch (Asn1SchemaException)
                        {
                            nesting = 0;
                            SkipToNextAssignment(start);
                        }
                        finally
                        {
                            muted = false;
                        }
                        return;
                    }
                    // Name GOVERNOR ::= { ... }, Name Module.GOVERNOR ::= { ... }: an object set, if the
                    // governor is a class. Known when the modules are resolved.
                    int after = Peek(1).IsTypeReference && Peek(2).Is(".") && Peek(3).IsTypeReference ? 4 : 2;
                    if (Peek(1).IsTypeReference && Peek(after).Is("::="))
                    {
                        if (!Peek(after + 1).Is("{"))
                        {
                            throw new UnsupportedAssignment($"Information object (set) {first.Text} is not supported: skipped.");
                        }
                        if (module!.types.ContainsKey(first.Text) || module.classes.ContainsKey(first.Text) ||
                            module.pendingSetNames.Contains(first.Text))
                        {
                            throw Error($"{first.Text} is defined twice.", first);
                        }
                        string governor = Peek(after - 1).Text;
                        string? governorModule = after == 4 ? Peek(1).Text : null;
                        pos += after + 1;
                        module.pendingSets.Add(new Asn1PendingSet(first.Text, governor, governorModule, pos, first.Line, first.Column));
                        module.pendingSetNames.Add(first.Text);
                        module.unsupportedNames.Add(first.Text); // not a type either
                        SkipBalanced("{", "}");
                        return;
                    }
                    if (Peek(1).IsTypeReference && Peek(2).Is("{"))
                    {
                        // Name CLASS{...} ::= { ... }: an object set of a parameterized class, if CLASS is one.
                        int close = pos + 2;
                        for (int depth = 0; close < tokens.Count; close++)
                        {
                            if (tokens[close].Is("{")) depth++;
                            else if (tokens[close].Is("}") && --depth == 0) break;
                        }
                        if (close + 2 < tokens.Count && tokens[close + 1].Is("::=") && tokens[close + 2].Is("{") &&
                            !module!.types.ContainsKey(first.Text) && !module.classes.ContainsKey(first.Text) &&
                            !module.pendingSetNames.Contains(first.Text))
                        {
                            module.pendingSets.Add(new Asn1PendingSet(first.Text, Peek(1).Text, null, close + 2, first.Line, first.Column)
                            {
                                GovernorArguments = pos + 2,
                            });
                            module.pendingSetNames.Add(first.Text);
                            module.unsupportedNames.Add(first.Text);
                            pos = close + 2;
                            SkipBalanced("{", "}");
                            return;
                        }
                    }
                    if (IsValueSetOfType())
                    {
                        // Name OBJECT IDENTIFIER ::= { a | b, ... }: a set of values of a type (X.680 16.6).
                        pos++;
                        var subtype = ParseValueSetType();
                        subtype.Name = first.Text;
                        AddType(first, subtype);
                        return;
                    }
                    throw Error($"Expected \"::=\" after {first}, found {Peek(1)}.", Peek(1));
                }

                if (first.IsValueReference)
                {
                    if (Peek(1).Is("{"))
                    {
                        // name { parameters } CLASS ::= { ... }: a parameterized object, kept and read where it is used.
                        pos++;
                        var parameters = ParseParameters();
                        if (parameters != null && TryParameterizedObjects(first, parameters, isSet: false))
                        {
                            return;
                        }
                        if (parameters != null && TryParameterizedValue(first, parameters, start))
                        {
                            return;
                        }
                        pos = start;
                        throw new UnsupportedAssignment($"Parameterized assignment {first.Text} is not supported: skipped.");
                    }
                    Next();
                    var type = ParseType();
                    Expect("::=");
                    int bodyStart = type.Kind == Asn1TypeKind.Reference && type.Tag == null && Peek().Is("{") ? pos : -1;
                    var value = ParseValueOrUse();
                    if (module!.values.ContainsKey(first.Text))
                    {
                        throw Error($"Value {first.Text} is defined twice.", first);
                    }
                    module.values[first.Text] = new Asn1ValueAssignment(first.Text, type, value, module) { bodyStart = bodyStart };
                    return;
                }

                throw Error($"Expected an assignment, found {first}.", first);
            }
            catch (UnsupportedAssignment unsupported)
            {
                Warn(unsupported.Message, first);
                module!.unsupportedNames.Add(first.Text);
                SkipToNextAssignment(start);
            }
        }

        /// <summary>
        /// Reads a definition that is kept as it is, only to find where it ends: nothing is reported.
        /// If it is not understood (that is reported where it is used), the next assignment is looked for.
        /// </summary>
        private void SkipDefinition(int start, Action read)
        {
            bool wasMuted = muted;
            muted = true;
            try
            {
                read();
            }
            catch (Asn1SchemaException)
            {
                nesting = 0;
                syntaxHalf = 0;
                SkipToNextAssignment(start);
            }
            catch (UnsupportedAssignment)
            {
                nesting = 0;
                SkipToNextAssignment(start);
            }
            finally
            {
                muted = wasMuted;
            }
        }

        /// <summary>
        /// After the parameters: Type "::=" value, a parameterized value. Kept as it is, and read
        /// where it is used. False (and nothing kept) if what follows is something else.
        /// </summary>
        private bool TryParameterizedValue(Asn1Token name, List<Asn1Parameter> parameters, int start)
        {
            int typeStart = pos;
            int depth = nesting;
            bool wasMuted = muted;
            muted = true;
            try
            {
                ParseType();
                Expect("::=");
                ParseValueOrUse();
            }
            catch (Asn1SchemaException)
            {
                nesting = depth;
                return false;
            }
            catch (UnsupportedAssignment)
            {
                nesting = depth;
                return false;
            }
            finally
            {
                muted = wasMuted;
            }
            if (module!.parameterizedValues.ContainsKey(name.Text) || module.values.ContainsKey(name.Text))
            {
                throw Error($"{name.Text} is defined twice.", name);
            }
            module.parameterizedValues[name.Text] = new Asn1ParameterizedType(name.Text, module, parameters, typeStart)
            {
                Line = name.Line,
                Column = name.Column,
            };
            return true;
        }

        /// <summary>
        /// A value, or name{...}: a parameterized value with what is given for its parameters, read
        /// when the modules are resolved. Where a value stands alone: after "::=" and after DEFAULT.
        /// </summary>
        private Asn1Value ParseValueOrUse()
        {
            var t = Peek();
            if (!t.IsValueReference || !Peek(1).Is("{"))
            {
                return ParseValue();
            }
            pos++;
            var use = new Asn1Value(Asn1ValueKind.Identifier, t.Text, t.Line, t.Column)
            {
                argumentsStart = pos,
                environment = environment,
            };
            SkipBalanced("{", "}");
            return use;
        }

        internal static Asn1Class ParseClassAt(Asn1Module module, int start, string name, Dictionary<string, Asn1Argument> environment, List<Asn1Diagnostic> diagnostics)
        {
            var parser = new Asn1Parser(module.tokens!, diagnostics);
            parser.module = module;
            parser.pos = start;
            parser.environment = environment;
            var at = module.tokens![start];
            return parser.ParseClass(new Asn1Token(Asn1TokenKind.Identifier, name, at.Line, at.Column, false));
        }

        /// <summary>Type "::=" value, of a parameterized value read for one of its uses.</summary>
        internal static KeyValuePair<Asn1Type, Asn1Value> ParseValueDefinitionAt(
            Asn1Module module, int start, Dictionary<string, Asn1Argument> environment, List<Asn1Diagnostic> diagnostics)
        {
            var parser = new Asn1Parser(module.tokens!, diagnostics);
            parser.module = module;
            parser.pos = start;
            parser.environment = environment;
            var type = parser.ParseType();
            parser.Expect("::=");
            return new KeyValuePair<Asn1Type, Asn1Value>(type, parser.ParseValueOrUse());
        }

        /// <summary>
        /// After the parameters: CLASS "::=" "{" ... "}", a parameterized object or object set. Kept as
        /// it is, and read where it is used. False (and nothing read) if what follows is something else.
        /// </summary>
        private bool TryParameterizedObjects(Asn1Token name, List<Asn1Parameter> parameters, bool isSet)
        {
            bool qualified = Peek().IsTypeReference && Peek(1).Is(".") && Peek(2).IsTypeReference;
            int after = qualified ? 3 : 1;
            if (!Peek().IsTypeReference || !Peek(after).Is("::=") || !Peek(after + 1).Is("{"))
            {
                return false;
            }
            if (module!.parameterizedObjects.ContainsKey(name.Text) || module.types.ContainsKey(name.Text) ||
                module.values.ContainsKey(name.Text) || module.classes.ContainsKey(name.Text))
            {
                throw Error($"{name.Text} is defined twice.", name);
            }
            string governor = Peek(after - 1).Text;
            string? governorModule = qualified ? Peek().Text : null;
            pos += after + 1;
            module.parameterizedObjects[name.Text] = new Asn1ParameterizedType(name.Text, module, parameters, pos)
            {
                Governor = governor,
                GovernorModule = governorModule,
                IsSet = isSet,
                Line = name.Line,
                Column = name.Column,
            };
            if (isSet)
            {
                module.unsupportedNames.Add(name.Text); // not a type
            }
            SkipBalanced("{", "}");
            return true;
        }

        /// <summary>
        /// True if after the name comes a type, then "::=" and "{": a value set of a built-in type.
        /// </summary>
        private bool IsValueSetOfType(int skip = 1)
        {
            int saved = pos;
            int depth = nesting;
            bool wasMuted = muted;
            muted = true;
            try
            {
                pos += skip;
                ParseType();
                return Peek().Is("::=") && Peek(1).Is("{");
            }
            catch (Asn1SchemaException)
            {
                return false;
            }
            catch (UnsupportedAssignment)
            {
                return false;
            }
            finally
            {
                pos = saved;
                nesting = depth;
                muted = wasMuted;
            }
        }

        // ---------------------------------------------------------------
        // Information object classes (X.681 9 and 10).
        // ---------------------------------------------------------------

        /// <summary>
        /// CLASS "{" field "," ... "}" [ WITH SYNTAX "{" ... "}" ]
        /// </summary>
        private Asn1Class ParseClass(Asn1Token name)
        {
            Expect("CLASS");
            Expect("{");
            var fields = new List<Asn1ClassField>();
            do
            {
                var field = ParseClassField();
                if (fields.Any(f => f.Name == field.Name))
                {
                    throw Error($"Field &{field.Name} is defined twice.", Peek());
                }
                fields.Add(field);
            }
            while (Accept(","));
            Expect("}");

            List<Asn1SyntaxItem>? syntax = null;
            if (Accept("WITH"))
            {
                Expect("SYNTAX");
                Expect("{");
                syntax = ParseSyntaxItems("}");
                foreach (var item in AllSyntaxFields(syntax))
                {
                    if (fields.All(f => f.Name != item))
                    {
                        throw Error($"WITH SYNTAX names &{item}, which is not a field of the class.", name);
                    }
                }
            }
            return new Asn1Class(name.Text, module!, fields, syntax, name.Line, name.Column);
        }

        private static IEnumerable<string> AllSyntaxFields(IEnumerable<Asn1SyntaxItem> items)
        {
            foreach (var item in items)
            {
                if (item.Field != null) yield return item.Field;
                if (item.Group != null)
                {
                    foreach (var inner in AllSyntaxFields(item.Group)) yield return inner;
                }
            }
        }

        /// <summary>
        /// A field: its name says whether it holds one thing (lower case: a value or an object) or a
        /// type or a set (upper case); what follows says of what.
        /// </summary>
        private Asn1ClassField ParseClassField()
        {
            Expect("&");
            var name = ExpectIdentifier("a field name");
            bool upper = char.IsUpper(name.Text[0]);
            var field = new Asn1ClassField(name.Text, upper ? Asn1FieldKind.Type : Asn1FieldKind.FixedTypeValue, name.Line, name.Column);
            bool ends = Peek().Is(",") || Peek().Is("}") || Peek().Is("OPTIONAL") || Peek().Is("DEFAULT");

            if (upper && ends)
            {
                // &Type [OPTIONAL | DEFAULT Type]
                if (Accept("OPTIONAL"))
                {
                    field.IsOptional = true;
                }
                else if (Accept("DEFAULT"))
                {
                    field.HasDefault = true;
                    field.DefaultType = ParseType();
                }
                return field;
            }

            if (Peek().Is("&"))
            {
                // The type is the one held by another field: &value &Type, &Values &Type.
                field.Kind = upper ? Asn1FieldKind.VariableTypeValueSet : Asn1FieldKind.VariableTypeValue;
                var path = new System.Text.StringBuilder();
                do
                {
                    Expect("&");
                    path.Append(path.Length > 0 ? ".&" : "&").Append(ExpectIdentifier("a field name").Text);
                }
                while (Accept("."));
                field.TypeField = path.ToString();
            }
            else
            {
                // A type, or the name of a class: which one is known when the modules are resolved.
                field.Kind = upper ? Asn1FieldKind.ValueSet : Asn1FieldKind.FixedTypeValue;
                field.Type = ParseType();
                if (!upper && Accept("UNIQUE"))
                {
                    field.IsUnique = true;
                }
            }

            if (Accept("OPTIONAL"))
            {
                field.IsOptional = true;
            }
            else if (Accept("DEFAULT"))
            {
                field.HasDefault = true;
                if (upper)
                {
                    // A value set or an object set: kept out of the model.
                    SkipBalanced("{", "}");
                }
                else
                {
                    field.DefaultValue = ParseValue();
                }
            }
            return field;
        }

        // "[[" and "]]" are single tokens for the lexer (version brackets); in a WITH SYNTAX they are
        // two brackets each. This is 1 when the first half of such a token was already taken.
        private int syntaxHalf;

        private string SyntaxSymbol()
        {
            var t = Peek();
            if (t.Is("[[") || t.Is("]]"))
            {
                string half = t.Text.Substring(0, 1);
                if (syntaxHalf == 0)
                {
                    syntaxHalf = 1;
                }
                else
                {
                    syntaxHalf = 0;
                    pos++;
                }
                return half;
            }
            pos++;
            return t.Kind == Asn1TokenKind.Symbol ? t.Text : "";
        }

        /// <summary>
        /// The items of a WITH SYNTAX, up to the closing "}" or "]": words in capital letters and
        /// commas, &amp;fields, and optional groups in brackets.
        /// </summary>
        private List<Asn1SyntaxItem> ParseSyntaxItems(string close)
        {
            Enter(Peek());
            try
            {
                var items = new List<Asn1SyntaxItem>();
                while (true)
                {
                    var t = Peek();
                    if (t.Kind == Asn1TokenKind.EndOfText)
                    {
                        throw Error("WITH SYNTAX not closed.", t);
                    }
                    if (t.Kind == Asn1TokenKind.Identifier)
                    {
                        if (t.Text.Any(char.IsLower))
                        {
                            throw Error($"A word of a WITH SYNTAX is in capital letters, found {t}.", t);
                        }
                        pos++;
                        items.Add(new Asn1SyntaxItem(t.Text, null, null));
                        continue;
                    }
                    string symbol = SyntaxSymbol();
                    if (symbol == close)
                    {
                        if (items.Count == 0)
                        {
                            throw Error("An empty WITH SYNTAX or optional group.", t);
                        }
                        return items;
                    }
                    switch (symbol)
                    {
                        case "&":
                            items.Add(new Asn1SyntaxItem(null, ExpectIdentifier("a field name").Text, null));
                            break;
                        case ",":
                            items.Add(new Asn1SyntaxItem(",", null, null));
                            break;
                        case "[":
                            items.Add(new Asn1SyntaxItem(null, null, ParseSyntaxItems("]")));
                            break;
                        default:
                            throw Error($"Unexpected {t} in a WITH SYNTAX.", t);
                    }
                }
            }
            finally
            {
                nesting--;
            }
        }

        // ---------------------------------------------------------------
        // Information objects and object sets (X.681 11 and 12). Read when the modules are
        // resolved, from the tokens of the module: the class says how an object is written.
        // ---------------------------------------------------------------

        internal static Asn1Object ParseObjectAt(
            Asn1Module module, int start, string? name, Asn1Class objectClass, List<Asn1Diagnostic> diagnostics,
            Dictionary<string, Asn1Argument>? environment = null)
        {
            var parser = new Asn1Parser(module.tokens!, diagnostics);
            parser.module = module;
            parser.pos = start;
            parser.environment = environment;
            return parser.ParseObjectDefinition(name, objectClass);
        }

        internal static Asn1ObjectSet ParseObjectSetAt(
            Asn1Module module, int start, string? name, Asn1Class objectClass, List<Asn1Diagnostic> diagnostics,
            Dictionary<string, Asn1Argument>? environment = null)
        {
            var parser = new Asn1Parser(module.tokens!, diagnostics);
            parser.module = module;
            parser.pos = start;
            parser.environment = environment;
            return parser.ParseObjectSetDefinition(name, objectClass);
        }

        /// <summary>
        /// "{" ... "}": the fields in the WITH SYNTAX of the class or, if it has none, as
        /// &amp;field setting, ...
        /// </summary>
        private Asn1Object ParseObjectDefinition(string? name, Asn1Class objectClass)
        {
            var open = Expect("{");
            Enter(open);
            try
            {
                var result = new Asn1Object(name, objectClass, module!, open.Line, open.Column);
                if (objectClass.Syntax == null || Peek().Is("&"))
                {
                    if (!Peek().Is("}"))
                    {
                        do
                        {
                            Expect("&");
                            var fieldName = ExpectIdentifier("a field name");
                            var field = objectClass.GetField(fieldName.Text)
                                ?? throw Error($"Class {objectClass.Name} has no field &{fieldName.Text}.", fieldName);
                            AddSetting(result, field);
                        }
                        while (Accept(","));
                    }
                }
                else
                {
                    ParseDefinedSyntax(objectClass.Syntax, result, null);
                }
                Expect("}");

                var missing = objectClass.Fields.FirstOrDefault(f => !f.CanBeAbsent && result[f.Name] == null);
                if (missing != null)
                {
                    throw Error($"Field &{missing.Name} of class {objectClass.Name} is not given.", open);
                }
                return result;
            }
            finally
            {
                nesting--;
            }
        }

        /// <summary>
        /// Reads an object as the items of the WITH SYNTAX say. <paramref name="after"/> is the word
        /// that comes after the items, null if there is none or it is not a word.
        /// </summary>
        private void ParseDefinedSyntax(IReadOnlyList<Asn1SyntaxItem> items, Asn1Object result, string? after)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.Literal != null)
                {
                    var t = Peek();
                    if (!IsLiteral(t, item.Literal))
                    {
                        throw Error($"Expected {item.Literal}, found {t}.", t);
                    }
                    pos++;
                }
                else if (item.Field != null)
                {
                    AddSetting(result, result.Class.GetField(item.Field)!);
                }
                else
                {
                    string? next = i + 1 < items.Count ? items[i + 1].Literal : after;
                    if (GroupStarts(item.Group!, next))
                    {
                        ParseDefinedSyntax(item.Group!, result, next);
                    }
                }
            }
        }

        private static bool IsLiteral(Asn1Token t, string literal) =>
            t.Kind is Asn1TokenKind.Identifier or Asn1TokenKind.Symbol && t.Text == literal;

        /// <summary>
        /// True if what comes next is the beginning of the optional group. A group that begins with a
        /// field is not there when what comes next is the word that comes after it.
        /// </summary>
        private bool GroupStarts(IReadOnlyList<Asn1SyntaxItem> group, string? after)
        {
            foreach (var item in group)
            {
                if (item.Group == null)
                {
                    if (item.Literal != null) return IsLiteral(Peek(), item.Literal);
                    return !Peek().Is("}") && (after == null || !IsLiteral(Peek(), after));
                }
                if (GroupStarts(item.Group, after))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// What an object gives for a field: a type, a value, a set in braces, an object or an object set.
        /// </summary>
        private void AddSetting(Asn1Object result, Asn1ClassField field)
        {
            var t = Peek();
            if (result[field.Name] != null)
            {
                throw Error($"Field &{field.Name} is given twice.", t);
            }
            var setting = new Asn1FieldSetting(field, t.Line, t.Column);
            switch (field.Kind)
            {
                case Asn1FieldKind.Type:
                    setting.Type = ParseType();
                    break;
                case Asn1FieldKind.FixedTypeValue:
                case Asn1FieldKind.VariableTypeValue:
                    setting.Value = ParseValue();
                    break;
                case Asn1FieldKind.ValueSet:
                case Asn1FieldKind.VariableTypeValueSet:
                    if (!t.Is("{"))
                    {
                        throw Error($"Expected a value set in braces for &{field.Name}, found {t}.", t);
                    }
                    setting.Value = ParseBraces();
                    break;
                case Asn1FieldKind.Object:
                    if (t.Is("{"))
                    {
                        setting.Object = ParseObjectDefinition(null, ClassOf(field, t));
                    }
                    else
                    {
                        setting.reference = ParseObjectReference(lower: true);
                    }
                    break;
                default:
                    if (t.Is("{"))
                    {
                        setting.ObjectSet = ParseObjectSetDefinition(null, ClassOf(field, t));
                    }
                    else
                    {
                        setting.reference = ParseObjectReference(lower: false);
                    }
                    break;
            }
            result.settings.Add(setting);
        }

        private Asn1Class ClassOf(Asn1ClassField field, Asn1Token at) =>
            field.Class ?? throw Error($"Objects of class {field.ClassName} are not supported.", at);

        /// <summary>
        /// name, Module.name (an object), Name, Module.Name (an object set); with lower null, either.
        /// </summary>
        private string ParseObjectReference(bool? lower, bool fieldAllowed = false)
        {
            var t = ExpectIdentifier(lower == false ? "an object set" : "an object");
            string text = t.Text;
            var last = t;
            if (t.IsTypeReference && Peek().Is(".") && Peek(1).Kind == Asn1TokenKind.Identifier)
            {
                Next();
                last = Next();
                text += "." + last.Text;
            }
            if (lower != null && last.IsValueReference != lower)
            {
                throw Error(lower == true ? $"Expected an object, found {t}." : $"Expected an object set, found {t}.", t);
            }
            if (Peek().Is(".") && !fieldAllowed)
            {
                throw Error($"A field of {text} ({text}.&...) as an object or object set is not supported.", t);
            }
            return text;
        }

        /// <summary>
        /// "{" objects and object sets "}" (X.681 12): joined with "|" or UNION, "^" or INTERSECTION,
        /// EXCEPT and parentheses, with "..." for an extensible set.
        /// </summary>
        private Asn1ObjectSet ParseObjectSetDefinition(string? name, Asn1Class objectClass)
        {
            var open = Expect("{");
            Enter(open);
            try
            {
                var result = new Asn1ObjectSet(name, objectClass, module!, open.Line, open.Column);
                while (!Accept("}"))
                {
                    var t = Peek();
                    if (t.Kind == Asn1TokenKind.EndOfText)
                    {
                        throw Error("\"{\" not closed.", open);
                    }
                    if (Accept(","))
                    {
                        continue;
                    }
                    if (Accept("..."))
                    {
                        result.IsExtensible = true;
                        continue;
                    }
                    result.elements.Add(ParseSetUnion(objectClass));
                }
                return result;
            }
            finally
            {
                nesting--;
            }
        }

        private Asn1ObjectSet.Element ParseSetUnion(Asn1Class objectClass)
        {
            if (Peek().Is("ALL") && Peek(1).Is("EXCEPT"))
            {
                // ALL EXCEPT elements (X.680 50.3): every object of the class, without those.
                var all = Peek();
                pos += 2;
                return new Asn1ObjectSet.Element
                {
                    AllOfClass = true,
                    Except = ParseSetElement(objectClass),
                    Line = all.Line,
                    Column = all.Column,
                };
            }
            var first = ParseSetIntersection(objectClass);
            if (!Peek().Is("|") && !Peek().Is("UNION"))
            {
                return first;
            }
            var parts = new List<Asn1ObjectSet.Element> { first };
            while (Accept("|") || Accept("UNION"))
            {
                parts.Add(ParseSetIntersection(objectClass));
            }
            return new Asn1ObjectSet.Element { Union = parts, Line = first.Line, Column = first.Column };
        }

        private Asn1ObjectSet.Element ParseSetIntersection(Asn1Class objectClass)
        {
            var first = ParseSetExclusion(objectClass);
            if (!Peek().Is("^") && !Peek().Is("INTERSECTION"))
            {
                return first;
            }
            var parts = new List<Asn1ObjectSet.Element> { first };
            while (Accept("^") || Accept("INTERSECTION"))
            {
                parts.Add(ParseSetExclusion(objectClass));
            }
            return new Asn1ObjectSet.Element { Intersection = parts, Line = first.Line, Column = first.Column };
        }

        private Asn1ObjectSet.Element ParseSetExclusion(Asn1Class objectClass)
        {
            var first = ParseSetElement(objectClass);
            if (!Accept("EXCEPT"))
            {
                return first;
            }
            return new Asn1ObjectSet.Element { Union = [first], Except = ParseSetElement(objectClass), Line = first.Line, Column = first.Column };
        }

        private Asn1ObjectSet.Element ParseSetElement(Asn1Class objectClass)
        {
            var t = Peek();
            if (t.Is("("))
            {
                Enter(t);
                try
                {
                    Next();
                    var inner = ParseSetUnion(objectClass);
                    Expect(")");
                    return inner;
                }
                finally
                {
                    nesting--;
                }
            }

            var element = new Asn1ObjectSet.Element { Line = t.Line, Column = t.Column };
            if (t.Is("{"))
            {
                element.Object = ParseObjectDefinition(null, objectClass);
            }
            else if (environment != null && environment.TryGetValue(t.Text, out var given) &&
                     (given.ObjectSet != null || given.Object != null) && !Peek(1).Is("."))
            {
                // A parameter: the object set, or the object, given for it.
                pos++;
                element.Set = given.ObjectSet;
                element.Object = given.Object;
            }
            else if (t.Kind == Asn1TokenKind.Identifier && !t.Is("EXCEPT") && !t.Is("INTERSECTION") && !t.Is("UNION") && !t.Is("ALL"))
            {
                element.Reference = ParseObjectReference(lower: null, fieldAllowed: true);
                if (Peek().Is(".") && Peek(1).Is("&"))
                {
                    // object.&field: what the object gives for a field that holds objects.
                    pos += 2;
                    element.Field = ExpectIdentifier("a field name").Text;
                    if (Peek().Is("."))
                    {
                        throw Error($"A field of a field ({element.Reference}.&{element.Field}.&...) in an object set is not supported.", t);
                    }
                }
                else if (Peek().Is("{"))
                {
                    // Name{...}: a parameterized object or object set, read when the modules are resolved.
                    element.ArgumentsStart = pos;
                    element.Environment = environment;
                    SkipBalanced("{", "}");
                }
            }
            else
            {
                throw Error($"{t} in an object set is not supported.", t);
            }
            return element;
        }

        // ---------------------------------------------------------------
        // Parameterized types (X.683).
        // ---------------------------------------------------------------

        // While a parameterized type is read for one of its uses: what was given for its parameters.
        private Dictionary<string, Asn1Argument>? environment;

        /// <summary>
        /// "{" Name | Governor ":" name, ... "}". Null if the list is not understood.
        /// </summary>
        private List<Asn1Parameter>? ParseParameters()
        {
            if (!Accept("{"))
            {
                return null;
            }
            var list = new List<Asn1Parameter>();
            do
            {
                int from = pos;
                int colon = -1;
                int depth = 0;
                while (true)
                {
                    var t = Peek();
                    if (t.Kind == Asn1TokenKind.EndOfText)
                    {
                        return null;
                    }
                    if (depth == 0 && (t.Is(",") || t.Is("}")))
                    {
                        break;
                    }
                    if (t.Is("{") || t.Is("(")) depth++;
                    else if (t.Is("}") || t.Is(")")) depth--;
                    else if (depth == 0 && t.Is(":") && colon < 0) colon = pos;
                    pos++;
                }
                int nameAt = pos - 1;
                if (nameAt < from || tokens[nameAt].Kind != Asn1TokenKind.Identifier || list.Any(p => p.Name == tokens[nameAt].Text))
                {
                    return null;
                }
                string name = tokens[nameAt].Text;
                if (colon < 0)
                {
                    if (nameAt != from)
                    {
                        return null;
                    }
                    list.Add(new Asn1Parameter(name, hasGovernor: false, null, null));
                }
                else
                {
                    if (colon != nameAt - 1 || colon == from)
                    {
                        return null;
                    }
                    string? governor = null;
                    string? governorModule = null;
                    if (colon - from == 1 && tokens[from].IsTypeReference)
                    {
                        governor = tokens[from].Text;
                    }
                    else if (colon - from == 3 && tokens[from].IsTypeReference && tokens[from + 1].Is(".") && tokens[from + 2].IsTypeReference)
                    {
                        governorModule = tokens[from].Text;
                        governor = tokens[from + 2].Text;
                    }
                    list.Add(new Asn1Parameter(name, hasGovernor: true, governor, governorModule));
                }
            }
            while (Accept(","));
            return Accept("}") ? list : null;
        }

        /// <summary>
        /// "{" what is given for each parameter "}", where a parameterized type is used.
        /// </summary>
        internal static List<Asn1Argument> ParseArgumentsAt(
            Asn1Module module, int start, List<Asn1Parameter> parameters, List<Asn1ParameterKind> kinds, List<Asn1Class?> classes,
            Dictionary<string, Asn1Argument>? environment, Func<string, string?, Asn1Class?> classOf, List<Asn1Diagnostic> diagnostics)
        {
            var parser = new Asn1Parser(module.tokens!, diagnostics);
            parser.module = module;
            parser.pos = start;
            parser.environment = environment;
            return parser.ParseArguments(parameters, kinds, classes, classOf);
        }

        internal static Asn1Type ParseTypeAt(Asn1Module module, int start, Dictionary<string, Asn1Argument> environment, List<Asn1Diagnostic> diagnostics)
        {
            var parser = new Asn1Parser(module.tokens!, diagnostics);
            parser.module = module;
            parser.pos = start;
            parser.environment = environment;
            return parser.ParseType();
        }

        private List<Asn1Argument> ParseArguments(
            List<Asn1Parameter> parameters, List<Asn1ParameterKind> kinds, List<Asn1Class?> classes, Func<string, string?, Asn1Class?> classOf)
        {
            var open = Expect("{");
            var list = new List<Asn1Argument>();
            for (int i = 0; i < parameters.Count; i++)
            {
                if (i > 0)
                {
                    Expect(",");
                }
                int from = pos;
                var t = Peek();
                var argument = new Asn1Argument();
                string? valueSet = null;
                var kind = kinds[i];
                var objectClass = classes[i];

                // Name{CLASS, CLASS:Set}: the parameter is governed by an earlier one, which stands
                // for a class. The class is the one given for it.
                int governor = parameters[i].Governor != null && parameters[i].GovernorModule == null
                    ? parameters.FindIndex(p => p.Name == parameters[i].Governor)
                    : -1;
                if (governor >= 0 && governor < i && list[governor].Class != null)
                {
                    objectClass = list[governor].Class;
                    kind = char.IsLower(parameters[i].Name[0]) ? Asn1ParameterKind.Object : Asn1ParameterKind.ObjectSet;
                }
                else if (kind == Asn1ParameterKind.Type && t.IsTypeReference)
                {
                    // A name in capital letters alone stands for a type or for a class: here a class is given.
                    bool qualified = Peek(1).Is(".") && Peek(2).IsTypeReference;
                    var after = Peek(qualified ? 3 : 1);
                    if ((after.Is(",") || after.Is("}")) &&
                        classOf(qualified ? Peek(2).Text : t.Text, qualified ? t.Text : null) is Asn1Class given)
                    {
                        pos += qualified ? 3 : 1;
                        argument.Class = given;
                        kind = Asn1ParameterKind.Class;
                    }
                }

                switch (kind)
                {
                    case Asn1ParameterKind.Class:
                        break;
                    case Asn1ParameterKind.Type:
                        argument.Type = ParseType();
                        break;
                    case Asn1ParameterKind.Value:
                        argument.Value = ParseValueOrUse();
                        break;
                    case Asn1ParameterKind.Object:
                        if (t.Is("{"))
                        {
                            argument.Object = ParseObjectDefinition(null, objectClass!);
                        }
                        else if (environment != null && environment.TryGetValue(t.Text, out var known) && known.Object != null)
                        {
                            pos++;
                            argument.Object = known.Object;
                        }
                        else
                        {
                            argument.Reference = ParseObjectReference(lower: true);
                        }
                        break;
                    case Asn1ParameterKind.ObjectSet:
                        if (!t.Is("{"))
                        {
                            throw Error($"Expected an object set in braces for {parameters[i].Name}, found {t}.", t);
                        }
                        argument.ObjectSet = ParseObjectSetDefinition(null, objectClass!);
                        break;
                    case Asn1ParameterKind.ValueSet:
                        if (!t.Is("{"))
                        {
                            throw Error($"Expected a set of values in braces for {parameters[i].Name}, found {t}.", t);
                        }
                        valueSet = ParseConstraintText("{", "}");
                        break;
                    default:
                        throw Error($"The kind of the parameter {parameters[i].Name} is not supported.", open);
                }

                // An object set, without its braces: where the parameter is written, it is in braces.
                int inner = kind == Asn1ParameterKind.ObjectSet ? 1 : 0;
                argument.Text = string.Join(" ", Enumerable.Range(from + inner, pos - from - 2 * inner).Select(k => TokenText(tokens[k])));
                if (valueSet != null)
                {
                    // A set of values: where the parameter is written, in a constraint, it is the set
                    // in parentheses.
                    argument.Text = "(" + valueSet.Substring(1, valueSet.Length - 2).Trim() + ")";
                }
                list.Add(argument);
            }
            if (!Peek().Is("}"))
            {
                throw Error($"Expected {parameters.Count} parameter(s), found more.", Peek());
            }
            return list;
        }

        private void AddType(Asn1Token name, Asn1Type type)
        {
            if (module!.types.ContainsKey(name.Text) || module.classes.ContainsKey(name.Text) ||
                module.parameterized.ContainsKey(name.Text) || module.pendingSetNames.Contains(name.Text))
            {
                throw Error($"Type {name.Text} is defined twice.", name);
            }
            module.types[name.Text] = type;
        }

        private void SkipMacro(Asn1Token name)
        {
            Warn($"MACRO {name.Text} is not supported: skipped.", name);
            module!.unsupportedNames.Add(name.Text);
            pos += 2;
            Expect("::=");
            Expect("BEGIN");
            while (!Peek().Is("END"))
            {
                if (Peek().Kind == Asn1TokenKind.EndOfText)
                {
                    throw Error($"MACRO {name.Text} has no END.", name);
                }
                Next();
            }
            Next();
        }

        /// <summary>
        /// Moves to the next assignment after the one starting at <paramref name="start"/>: the first
        /// token of the line holding the next "::=" at nesting level 0, or the END of the module.
        /// </summary>
        private void SkipToNextAssignment(int start)
        {
            var open = new List<Asn1Token>(); // the brackets that are open
            Asn1Token? notClosed = null;
            int ownAssignment = -1;
            for (int i = start; i < tokens.Count; i++)
            {
                var t = tokens[i];
                int depth = open.Count;
                if (t.Kind == Asn1TokenKind.EndOfText)
                {
                    if (depth > 0)
                    {
                        // The module would seem to have no END: what is wrong is the bracket.
                        var culprit = notClosed ?? open[0];
                        throw Error($"{culprit} is not closed.", culprit);
                    }
                    pos = i;
                    return;
                }
                if (t.Is("{") || t.Is("(") || t.Is("[")) open.Add(t);
                else if (t.Is("}") || t.Is(")") || t.Is("]"))
                {
                    if (depth > 0)
                    {
                        if (notClosed == null && !Closes(open[depth - 1], t)) notClosed = open[depth - 1];
                        open.RemoveAt(depth - 1);
                    }
                }
                else if (depth == 0 && t.Is("END") && ownAssignment >= 0)
                {
                    pos = i;
                    return;
                }
                else if (depth == 0 && t.Is("::="))
                {
                    if (ownAssignment < 0)
                    {
                        ownAssignment = i;
                        continue;
                    }
                    // Back to the start of the left side: over a parameter list, then to the line start,
                    // never before the end of the assignment being skipped.
                    int k = i - 1;
                    if (tokens[k].Is("}"))
                    {
                        int braces = 0;
                        for (; k > ownAssignment; k--)
                        {
                            if (tokens[k].Is("}")) braces++;
                            else if (tokens[k].Is("{") && --braces == 0) break;
                        }
                        k--;
                    }
                    int lineStart = k;
                    while (lineStart > ownAssignment + 1 && !tokens[lineStart].FirstOnLine) lineStart--;
                    if (tokens[lineStart].FirstOnLine && lineStart > ownAssignment)
                    {
                        pos = lineStart;
                    }
                    else
                    {
                        // Same line as the skipped assignment: "name Type ::=" or "Name ::=".
                        pos = k > ownAssignment + 1 && tokens[k].IsTypeReference && IsLeftSideName(k - 1, i) ? k - 1 : k;
                    }
                    // Never back into the skipped assignment, or it would be read again without end:
                    // a "}" before "::=" with no "{" of its own takes k there.
                    if (pos <= ownAssignment) pos = Math.Max(i - 1, ownAssignment + 1);
                    return;
                }
            }
        }

        /// <summary>True if the closing bracket is the one of the opening bracket.</summary>
        private static bool Closes(Asn1Token opening, Asn1Token closing) =>
            closing.Is(opening.Text == "{" ? "}" : opening.Text == "(" ? ")" : "]");

        /// <summary>
        /// True if the word at <paramref name="k"/>, before the type or the class that comes before the
        /// "::=" at <paramref name="assignment"/>, is the name of that assignment and not the end of the
        /// one passed over: a value reference, or the name of a set, which has "{" after its "::=".
        /// </summary>
        private bool IsLeftSideName(int k, int assignment)
        {
            var name = tokens[k];
            if (name.IsValueReference) return true;
            return name.IsTypeReference && assignment + 1 < tokens.Count && tokens[assignment + 1].Is("{");
        }

        // ---------------------------------------------------------------
        // Types.
        // ---------------------------------------------------------------

        private Asn1Type NewType(Asn1TypeKind kind, Asn1Token at, UniversalTypes? universal = null) =>
            new(kind, module!, at.Line, at.Column) { UniversalType = universal, environment = environment };

        /// <summary>
        /// Maximum nesting of types and of values: the parser is recursive, and deeper text would
        /// exhaust the stack. Real modules nest a few levels.
        /// </summary>
        internal const int MaxNesting = 100;

        private int nesting;

        private void Enter(Asn1Token at)
        {
            if (++nesting > MaxNesting)
            {
                throw Error($"Types or values nested more than {MaxNesting} levels.", at);
            }
        }

        private Asn1Type ParseType()
        {
            Enter(Peek());
            try
            {
                return ParseTypeCore();
            }
            finally
            {
                nesting--;
            }
        }

        private Asn1Type ParseTypeCore()
        {
            var start = Peek();
            if (start.Is("["))
            {
                var tag = ParseTag();
                Asn1TagMode? mode = null;
                if (Accept("IMPLICIT")) mode = Asn1TagMode.Implicit;
                else if (Accept("EXPLICIT")) mode = Asn1TagMode.Explicit;

                var inner = ParseType();
                if (inner.Tag != null)
                {
                    // [1] [2] T: our model keeps one tag per type, so wrap the inner type in a reference.
                    var wrapper = NewType(Asn1TypeKind.Reference, start);
                    wrapper.ReferenceName = inner.ToString();
                    wrapper.Target = inner;
                    inner = wrapper;
                }
                inner.Tag = tag;
                inner.WrittenTagMode = mode;
                return inner;
            }

            var type = ParseUntaggedType();
            while (Peek().Is("("))
            {
                NoteConstraint(type);
                var constraint = ParseConstraintText();
                type.Constraint = type.Constraint == null ? constraint : $"{type.Constraint} {constraint}";
            }
            return type;
        }

        /// <summary>
        /// Before a constraint is taken as text: what the decoder uses of it. A table constraint,
        /// ({ObjectSet}) or ({ObjectSet}{@component}), and a contents constraint, (CONTAINING Type).
        /// </summary>
        private void NoteConstraint(Asn1Type type)
        {
            int saved = pos;
            int depth = nesting;
            try
            {
                if (Peek(1).Is("{"))
                {
                    pos++;
                    int start = pos;
                    SkipBalanced("{", "}");
                    List<Asn1AtReference>? components = null;
                    if (Accept("{"))
                    {
                        // {@component, ...}: the components that identify the object (X.682 10.7).
                        components = [];
                        do
                        {
                            Expect("@");
                            int levels = 0;
                            while (Peek().Text.Length > 0 && Peek().Text.All(c => c == '.') && Peek().Kind == Asn1TokenKind.Symbol)
                            {
                                levels += Next().Text.Length;
                            }
                            var path = new List<string> { ExpectIdentifier("a component name").Text };
                            while (Accept("."))
                            {
                                path.Add(ExpectIdentifier("a component name").Text);
                            }
                            components.Add(new Asn1AtReference(levels, path.ToArray()));
                        }
                        while (Accept(","));
                        Expect("}");
                    }
                    if (Peek().Is(")"))
                    {
                        type.tableStart = start;
                        type.atComponents = components;
                        // The component, when it is one alone and of the same SEQUENCE or SET.
                        type.DefinedBy = components is { Count: 1 } && components[0].Levels <= 1 && components[0].Path.Length == 1
                            ? components[0].Path[0]
                            : null;
                    }
                }
                else if (Peek(1).Is("CONTAINING"))
                {
                    pos += 2;
                    var contained = ParseType();
                    if (Peek().Is(")"))
                    {
                        type.Contained = contained; // not with ENCODED BY: another encoding
                    }
                }
            }
            catch (Asn1SchemaException)
            {
                // Kept as text only.
                nesting = depth;
            }
            finally
            {
                pos = saved;
            }
        }

        private Tag ParseTag()
        {
            Expect("[");
            var tagClass = Classes.ContextSpecific;
            if (Accept("UNIVERSAL")) tagClass = Classes.Universal;
            else if (Accept("APPLICATION")) tagClass = Classes.Application;
            else if (Accept("PRIVATE")) tagClass = Classes.Private;

            var number = Peek();
            int value;
            if (number.Kind == Asn1TokenKind.Number &&
                int.TryParse(number.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value))
            {
                Next();
            }
            else if (number.IsValueReference)
            {
                Next();
                if (!(module!.values.TryGetValue(number.Text, out var assignment) &&
                      assignment.Value.Kind == Asn1ValueKind.Integer &&
                      assignment.Value.Number is BigInteger n && n >= 0 && n <= int.MaxValue))
                {
                    throw Error($"Tag number {number.Text} must be an INTEGER value defined before it.", number);
                }
                value = (int)n;
            }
            else
            {
                throw Error($"Expected a tag number, found {number}.", number);
            }
            Expect("]");
            return new Tag(tagClass, value);
        }

        private Asn1Type ParseUntaggedType()
        {
            var t = Peek();
            if (t.Kind != Asn1TokenKind.Identifier)
            {
                throw Error($"Expected a type, found {t}.", t);
            }

            switch (t.Text)
            {
                case "BOOLEAN": Next(); return NewType(Asn1TypeKind.Boolean, t, UniversalTypes.Boolean);
                case "NULL": Next(); return NewType(Asn1TypeKind.Null, t, UniversalTypes.Null);
                case "REAL": Next(); return NewType(Asn1TypeKind.Real, t, UniversalTypes.Real);
                case "EXTERNAL": Next(); return NewType(Asn1TypeKind.Other, t, UniversalTypes.External);
                case "RELATIVE-OID": Next(); return NewType(Asn1TypeKind.RelativeOid, t, UniversalTypes.RelativeOid);
                case "OID-IRI": Next(); return NewType(Asn1TypeKind.Other, t, UniversalTypes.OidIri);
                case "RELATIVE-OID-IRI": Next(); return NewType(Asn1TypeKind.Other, t, UniversalTypes.RelativeOidIri);

                case "INTEGER":
                {
                    Next();
                    var type = NewType(Asn1TypeKind.Integer, t, UniversalTypes.Integer);
                    if (Peek().Is("{")) type.NamedNumbers = ParseNamedNumbers(enumerated: false, type);
                    return type;
                }
                case "ENUMERATED":
                {
                    Next();
                    var type = NewType(Asn1TypeKind.Enumerated, t, UniversalTypes.Enumerated);
                    type.NamedNumbers = ParseNamedNumbers(enumerated: true, type);
                    return type;
                }
                case "BIT":
                {
                    Next();
                    Expect("STRING");
                    var type = NewType(Asn1TypeKind.BitString, t, UniversalTypes.BitString);
                    if (Peek().Is("{")) type.NamedNumbers = ParseNamedNumbers(enumerated: false, type);
                    return type;
                }
                case "OCTET":
                    Next();
                    Expect("STRING");
                    return NewType(Asn1TypeKind.OctetString, t, UniversalTypes.OctetString);
                case "OBJECT":
                    Next();
                    Expect("IDENTIFIER");
                    return NewType(Asn1TypeKind.ObjectIdentifier, t, UniversalTypes.ObjectIdentifier);
                case "EMBEDDED":
                    Next();
                    Expect("PDV");
                    return NewType(Asn1TypeKind.Other, t, UniversalTypes.EmbeddedPdv);
                case "CHARACTER":
                    Next();
                    Expect("STRING");
                    return NewType(Asn1TypeKind.Other, t, UniversalTypes.CharacterString);

                case "SEQUENCE":
                case "SET":
                {
                    Next();
                    bool sequence = t.Text == "SEQUENCE";
                    if (Peek().Is("{"))
                    {
                        var type = NewType(sequence ? Asn1TypeKind.Sequence : Asn1TypeKind.Set, t,
                            sequence ? UniversalTypes.Sequence : UniversalTypes.Set);
                        ParseComponents(type, choice: false);
                        return type;
                    }

                    // SEQUENCE OF, SEQUENCE SIZE (...) OF, SEQUENCE (SIZE (...)) OF.
                    string? constraint = null;
                    if (Accept("SIZE")) constraint = "SIZE " + ParseConstraintText();
                    else if (Peek().Is("(")) constraint = ParseConstraintText();
                    Expect("OF");
                    var of = NewType(sequence ? Asn1TypeKind.SequenceOf : Asn1TypeKind.SetOf, t,
                        sequence ? UniversalTypes.Sequence : UniversalTypes.Set);
                    of.Constraint = constraint;
                    if (Peek().IsValueReference)
                    {
                        of.ElementName = Next().Text;
                    }
                    of.ElementType = ParseType();
                    return of;
                }

                case "CHOICE":
                {
                    Next();
                    var type = NewType(Asn1TypeKind.Choice, t);
                    ParseComponents(type, choice: true);
                    return type;
                }

                case "ANY":
                {
                    Next();
                    var type = NewType(Asn1TypeKind.Any, t);
                    if (Accept("DEFINED"))
                    {
                        Expect("BY");
                        type.DefinedBy = ExpectIdentifier("a component name").Text;
                    }
                    return type;
                }

                case "INSTANCE":
                {
                    Next();
                    Expect("OF");
                    // The class, written as a type would be. INSTANCE OF INSTANCE OF ... is a level each time.
                    Enter(t);
                    Asn1Type named;
                    try
                    {
                        named = ParseUntaggedType();
                    }
                    finally
                    {
                        nesting--;
                    }
                    if (named.Kind != Asn1TypeKind.Reference || named.Target != null || named.classReference != null)
                    {
                        // INSTANCE OF INTEGER, INSTANCE OF SEQUENCE { ... }: X.681 annex C wants a class.
                        throw Error($"INSTANCE OF needs an information object class: {named} is a type.", t);
                    }

                    // X.681 annex C: INSTANCE OF CLASS is
                    // [UNIVERSAL 8] IMPLICIT SEQUENCE { type-id CLASS.&id, value [0] EXPLICIT CLASS.&Type },
                    // and a table constraint on it is on both components, the value identified by type-id.
                    Asn1Type Field(string field)
                    {
                        var type = NewType(Asn1TypeKind.OpenType, t);
                        type.classReference = named.ReferenceName;
                        type.classModule = named.ReferenceModule;
                        type.classFieldPath = field;
                        type.classArgumentsStart = named.argumentsStart; // INSTANCE OF CLASS{...}
                        type.instanceOf = named.ToString();
                        return type;
                    }
                    var id = Field("&id");
                    var value = Field("&Type");
                    value.Tag = Tag.Context(0);
                    value.WrittenTagMode = Asn1TagMode.Explicit;
                    if (Peek().Is("(") && Peek(1).Is("{"))
                    {
                        id.tableStart = value.tableStart = pos + 1;
                        value.DefinedBy = "type-id";
                        value.atComponents = [new Asn1AtReference(1, ["type-id"])];
                    }
                    var instance = NewType(Asn1TypeKind.Sequence, t, UniversalTypes.Sequence);
                    instance.ParsedComponents.Add(new Asn1Component("type-id", id, false, null, false, t.Line, t.Column));
                    instance.ParsedComponents.Add(new Asn1Component("value", value, false, null, false, t.Line, t.Column));
                    instance.Tag = Tag.Universal(UniversalTypes.External);
                    instance.WrittenTagMode = Asn1TagMode.Implicit;
                    return instance;
                }

                case "CLASS":
                    throw new UnsupportedAssignment("Information object classes are not supported: skipped.", module?.Name, t.Line, t.Column);
            }

            if (t.IsValueReference && Peek(1).Is("<"))
            {
                // Selection type: identifier < Type (X.680 30). The type of that alternative of the
                // CHOICE, known when the modules are resolved.
                Next();
                Next();
                var choice = ParseType();
                var selected = NewType(Asn1TypeKind.Reference, t);
                selected.ReferenceName = $"{t.Text} < {choice}";
                selected.selection = t.Text;
                selected.selectionOf = choice;
                return selected;
            }

            if (!t.IsTypeReference)
            {
                throw Error($"Expected a type, found {t}.", t);
            }
            Next();

            // CLASS.&field, CLASS.&field.&field...
            if (Peek().Is(".") && Peek(1).Is("&"))
            {
                var field = new System.Text.StringBuilder(t.Text);
                while (Peek().Is(".") && Peek(1).Is("&"))
                {
                    pos += 2;
                    field.Append(".&").Append(ExpectIdentifier("a field name").Text);
                }
                // What it is, is known when the modules are resolved: the type of the field, or an open type.
                var fieldType = NewType(Asn1TypeKind.OpenType, t);
                fieldType.classReference = t.Text;
                fieldType.classFieldPath = field.ToString().Substring(t.Text.Length + 1);
                return fieldType;
            }

            var reference = NewType(Asn1TypeKind.Reference, t);
            reference.ReferenceName = t.Text;
            if (environment != null && environment.TryGetValue(t.Text, out var given) && given.Type != null && !Peek().Is("."))
            {
                // A parameter: the type given for it.
                reference.ReferenceName = given.Text;
                reference.Target = given.Type;
                return reference;
            }
            if (Peek().Is(".") && Peek(1).IsTypeReference)
            {
                // Module.Type
                Next();
                reference.ReferenceModule = t.Text;
                reference.ReferenceName = Next().Text;
            }
            if (Peek().Is("{"))
            {
                // Name{...}: read when the modules are resolved, and the parameterized type is known.
                reference.argumentsStart = pos;
                SkipBalanced("{", "}");
                if (Peek().Is(".") && Peek(1).Is("&"))
                {
                    // CLASS{...}.&field: a field of a parameterized class, with what is given for its
                    // parameters.
                    var path = new System.Text.StringBuilder();
                    while (Peek().Is(".") && Peek(1).Is("&"))
                    {
                        pos += 2;
                        path.Append(path.Length > 0 ? ".&" : "&").Append(ExpectIdentifier("a field name").Text);
                    }
                    var ofInstance = NewType(Asn1TypeKind.OpenType, t);
                    ofInstance.classReference = reference.ReferenceName;
                    ofInstance.classModule = reference.ReferenceModule;
                    ofInstance.classFieldPath = path.ToString();
                    ofInstance.classArgumentsStart = reference.argumentsStart;
                    return ofInstance;
                }
            }
            return reference;
        }

        private void ParseComponents(Asn1Type type, bool choice)
        {
            Expect("{");
            if (Accept("}"))
            {
                return;
            }

            int markers = 0;
            while (true)
            {
                var t = Peek();
                if (t.Is("..."))
                {
                    Next();
                    markers++;
                    type.IsExtensible = true;
                    if (Accept("!")) SkipExceptionSpec();
                }
                else if (t.Is("[["))
                {
                    Next();
                    if (Peek().Kind == Asn1TokenKind.Number && Peek(1).Is(":")) pos += 2; // version
                    while (true)
                    {
                        type.ParsedComponents.Add(ParseComponent(choice, isExtension: true));
                        if (!Accept(",")) break;
                    }
                    Expect("]]");
                }
                else
                {
                    type.ParsedComponents.Add(ParseComponent(choice, isExtension: markers == 1));
                }

                if (Accept(",")) continue;
                Expect("}");
                NameUnnamed(type.ParsedComponents);
                return;
            }
        }

        private Asn1Component ParseComponent(bool choice, bool isExtension)
        {
            var t = Peek();
            if (!choice && t.Is("COMPONENTS"))
            {
                Next();
                Expect("OF");
                var of = ParseType();
                return new Asn1Component("", of, false, null, isExtension, t.Line, t.Column) { ComponentsOf = of };
            }

            // 1988 syntax allowed components without a name: SEQUENCE { INTEGER, BOOLEAN }.
            string name = "";
            if (t.IsValueReference && !Peek(1).Is("<"))
            {
                name = Next().Text;
            }
            var type = ParseType();

            bool optional = false;
            Asn1Value? defaultValue = null;
            if (!choice)
            {
                if (Accept("OPTIONAL")) optional = true;
                else if (Accept("DEFAULT")) defaultValue = ParseValueOrUse();
            }
            return new Asn1Component(name, type, optional, defaultValue, isExtension, t.Line, t.Column);
        }

        /// <summary>
        /// A type can have one component without a name, which is told apart by having none. The others
        /// take the name of their type with a small initial (Time: time; INTEGER: integer), and a number
        /// if another component has that name: so every component can be given, and found.
        /// </summary>
        internal static void NameUnnamed(List<Asn1Component> components)
        {
            bool first = true;
            // The names taken, and for each name given here the next number to try: found once, not
            // looked for again among all the components for each one.
            HashSet<string>? names = null;
            Dictionary<string, int>? next = null;
            foreach (var c in components)
            {
                if (c.Name.Length > 0 || c.ComponentsOf != null) continue;
                if (first)
                {
                    first = false;
                    continue;
                }
                names ??= new HashSet<string>(components.Select(x => x.Name), StringComparer.Ordinal);
                next ??= new Dictionary<string, int>(StringComparer.Ordinal);
                string typeName = c.Type.ReferenceName ?? c.Type.Kind.ToString();
                typeName = typeName.Substring(typeName.LastIndexOf('.') + 1);
                string baseName = char.ToLowerInvariant(typeName[0]) + typeName.Substring(1);
                string name = baseName;
                if (!next.TryGetValue(baseName, out int n)) n = 2;
                for (; names.Contains(name); n++)
                {
                    name = baseName + n.ToString(CultureInfo.InvariantCulture);
                }
                next[baseName] = n;
                c.Name = name;
                names.Add(name);
            }
        }

        private List<Asn1NamedNumber> ParseNamedNumbers(bool enumerated, Asn1Type type)
        {
            var list = new List<Asn1NamedNumber>();
            Expect("{");
            int markers = 0;
            while (true)
            {
                var t = Peek();
                if (enumerated && t.Is("..."))
                {
                    Next();
                    markers++;
                    type.IsExtensible = true;
                    if (Accept("!")) SkipExceptionSpec();
                }
                else
                {
                    var name = ExpectIdentifier("a name");
                    Asn1Value? value = null;
                    if (Accept("("))
                    {
                        value = ParseSignedNumberOrReference();
                        Expect(")");
                    }
                    else if (!enumerated)
                    {
                        throw Error($"Expected \"(\" and a number after {name}.", Peek());
                    }
                    list.Add(new Asn1NamedNumber(name.Text, value, isExtension: markers == 1));
                }
                if (Accept(",")) continue;
                Expect("}");
                return list;
            }
        }

        /// <summary>
        /// X.680 12.9: after a number, a fraction and an exponent written right after it (3.14, 1.5E3,
        /// 2E-3) make a real number. A "." or a name that is apart from the number is something else.
        /// </summary>
        private Asn1Value ParseRealNumber(Asn1Value integer)
        {
            var text = new StringBuilder(integer.Text);
            int line = integer.Line;
            int column = integer.Column + integer.Text.Length;
            if (Peek().Kind == Asn1TokenKind.Symbol && Peek().Text == "." && Follows(Peek()) &&
                Peek(1).Kind == Asn1TokenKind.Number && Peek(1).Line == line && Peek(1).Column == column + 1)
            {
                Next();
                var fraction = Next();
                text.Append('.').Append(fraction.Text);
                column += 1 + fraction.Text.Length;
            }
            if (Peek().Kind == Asn1TokenKind.Identifier && Follows(Peek()) && IsExponent(Peek().Text))
            {
                text.Append(Next().Text);
            }
            return text.Length == integer.Text.Length
                ? integer
                : new Asn1Value(Asn1ValueKind.Real, text.ToString(), integer.Line, integer.Column);

            bool Follows(Asn1Token token) => token.Line == line && token.Column == column;

            static bool IsExponent(string word)
            {
                if (word.Length < 2 || (word[0] != 'e' && word[0] != 'E')) return false;
                int digits = word[1] == '-' ? 2 : 1;
                return digits < word.Length && word.Skip(digits).All(c => c >= '0' && c <= '9');
            }
        }

        private Asn1Value ParseSignedNumberOrReference()
        {
            var t = Peek();
            if (t.Is("-") && Peek(1).Kind == Asn1TokenKind.Number)
            {
                Next();
                var n = Next();
                return new Asn1Value(Asn1ValueKind.Integer, "-" + n.Text, t.Line, t.Column)
                {
                    Number = -BigInteger.Parse(n.Text, CultureInfo.InvariantCulture)
                };
            }
            if (t.Kind == Asn1TokenKind.Number)
            {
                Next();
                return new Asn1Value(Asn1ValueKind.Integer, t.Text, t.Line, t.Column)
                {
                    Number = BigInteger.Parse(t.Text, CultureInfo.InvariantCulture)
                };
            }
            if (t.IsValueReference)
            {
                Next();
                return new Asn1Value(Asn1ValueKind.Identifier, t.Text, t.Line, t.Column);
            }
            throw Error($"Expected a number, found {t}.", t);
        }

        /// <summary>
        /// "(" ... ")" with nested parentheses, returned as text (tokens separated by spaces).
        /// </summary>
        /// <summary>
        /// Type "::=" "{" values "}" (X.680 16.6): the type whose values are those of the set, which
        /// is the type with the set as a constraint.
        /// </summary>
        private Asn1Type ParseValueSetType()
        {
            var type = ParseType();
            Expect("::=");
            string set = ParseConstraintText("{", "}");
            string constraint = "(" + set.Substring(1, set.Length - 2).Trim() + ")";
            if (type.Name != null || type.Constraint != null || type.Kind == Asn1TypeKind.Reference && type.Target != null)
            {
                // Already a type with a name, or with a constraint of its own: the set is on a reference to it.
                var wrapper = NewType(Asn1TypeKind.Reference, Peek());
                wrapper.ReferenceName = type.ToString();
                wrapper.Target = type;
                type = wrapper;
            }
            type.Constraint = constraint;
            return type;
        }

        internal static Asn1Type ParseValueSetTypeAt(
            Asn1Module module, int start, List<Asn1Diagnostic> diagnostics, Dictionary<string, Asn1Argument>? environment = null)
        {
            var parser = new Asn1Parser(module.tokens!, diagnostics);
            parser.module = module;
            parser.pos = start;
            parser.environment = environment;
            return parser.ParseValueSetType();
        }

        private string ParseConstraintText() => ParseConstraintText("(", ")");

        private string ParseConstraintText(string opening, string closing)
        {
            var open = Expect(opening);
            var sb = new StringBuilder(opening);
            int depth = 1;
            var previous = open;
            while (depth > 0)
            {
                var t = Next();
                if (t.Kind == Asn1TokenKind.EndOfText)
                {
                    throw Error("Constraint not closed.", open);
                }
                if (t.Is(opening)) depth++;
                else if (t.Is(closing)) depth--;

                // Spaces between tokens, except: after "(", before ")" and ",", around "..",
                // after a unary minus.
                bool unaryMinus = previous.Is("-") && sb.Length >= 2 &&
                    (sb[sb.Length - 2] == '(' || sb[sb.Length - 2] == '.' || sb[sb.Length - 2] == ' ');
                bool space = !previous.Is("(") && !t.Is(")") && !t.Is(",") &&
                             !t.Is("..") && !previous.Is("..") && !unaryMinus;
                if (space) sb.Append(' ');
                sb.Append(TokenText(t));
                previous = t;
            }
            return sb.ToString();
        }

        /// <summary>
        /// A token as it is written; for a parameter, what was given for it.
        /// </summary>
        private string TokenText(Asn1Token t) => t.Kind switch
        {
            Asn1TokenKind.CString => $"\"{t.Text}\"",
            Asn1TokenKind.BString => $"'{t.Text}'B",
            Asn1TokenKind.HString => $"'{t.Text}'H",
            Asn1TokenKind.Identifier when environment != null && environment.TryGetValue(t.Text, out var given) => given.Text,
            _ => t.Text,
        };

        private void SkipBalanced(string open, string close)
        {
            var start = Expect(open);
            int depth = 1;
            while (depth > 0)
            {
                var t = Next();
                if (t.Kind == Asn1TokenKind.EndOfText) throw Error($"\"{open}\" not closed.", start);
                if (t.Is(open)) depth++;
                else if (t.Is(close)) depth--;
            }
        }

        /// <summary>
        /// Exception specification after "!": skipped up to the next "," or "}" at the same level.
        /// </summary>
        private void SkipExceptionSpec()
        {
            int depth = 0;
            while (true)
            {
                var t = Peek();
                if (t.Kind == Asn1TokenKind.EndOfText) return;
                if (depth == 0 && (t.Is(",") || t.Is("}"))) return;
                if (t.Is("{") || t.Is("(")) depth++;
                else if (t.Is("}") || t.Is(")")) depth--;
                Next();
            }
        }

        // ---------------------------------------------------------------
        // Values.
        // ---------------------------------------------------------------

        private Asn1Value ParseValue()
        {
            Enter(Peek());
            try
            {
                return ParseValueCore();
            }
            finally
            {
                nesting--;
            }
        }

        private Asn1Value ParseValueCore()
        {
            var t = Peek();
            switch (t.Kind)
            {
                case Asn1TokenKind.Number:
                case Asn1TokenKind.Symbol when t.Is("-") && Peek(1).Kind == Asn1TokenKind.Number:
                    return ParseRealNumber(ParseSignedNumberOrReference());
                case Asn1TokenKind.CString:
                    Next();
                    return new Asn1Value(Asn1ValueKind.String, t.Text, t.Line, t.Column);
                case Asn1TokenKind.BString:
                    Next();
                    return new Asn1Value(Asn1ValueKind.BinaryString, t.Text, t.Line, t.Column);
                case Asn1TokenKind.HString:
                    Next();
                    return new Asn1Value(Asn1ValueKind.HexString, t.Text, t.Line, t.Column);
                case Asn1TokenKind.Symbol when t.Is("{"):
                    return ParseBraces();
                case Asn1TokenKind.Identifier:
                    Next();
                    if (environment != null && environment.TryGetValue(t.Text, out var given) && given.Value != null)
                    {
                        return given.Value; // a parameter: the value given for it
                    }
                    switch (t.Text)
                    {
                        case "TRUE":
                        case "FALSE":
                            return new Asn1Value(Asn1ValueKind.Boolean, t.Text, t.Line, t.Column);
                        case "NULL":
                            return new Asn1Value(Asn1ValueKind.Null, t.Text, t.Line, t.Column);
                        case "MIN":
                        case "MAX":
                        case "PLUS-INFINITY":
                        case "MINUS-INFINITY":
                            return new Asn1Value(Asn1ValueKind.Special, t.Text, t.Line, t.Column);
                    }
                    if (Peek().Is(":"))
                    {
                        Next();
                        var chosen = ParseValue();
                        return new Asn1Value(Asn1ValueKind.Choice, t.Text, t.Line, t.Column) { Elements = [chosen] };
                    }
                    if (t.IsTypeReference && Peek().Is(".") && Peek(1).IsValueReference)
                    {
                        Next();
                        var name = Next();
                        return new Asn1Value(Asn1ValueKind.Identifier, $"{t.Text}.{name.Text}", t.Line, t.Column);
                    }
                    return new Asn1Value(Asn1ValueKind.Identifier, t.Text, t.Line, t.Column);
            }
            throw Error($"Expected a value, found {t}.", t);
        }

        /// <summary>
        /// { ... }: OBJECT IDENTIFIER components (numbers, name(number), references), named values,
        /// bit names, nested braces. Unknown symbols (object sets) are kept as Special values.
        /// </summary>
        private Asn1Value ParseBraces()
        {
            int at = pos;
            var open = Expect("{");
            var elements = new List<Asn1Value>();
            while (!Accept("}"))
            {
                var t = Peek();
                if (t.Kind == Asn1TokenKind.EndOfText)
                {
                    throw Error("\"{\" not closed.", open);
                }
                if (Accept(",")) continue;

                if (t.Kind == Asn1TokenKind.Identifier && Peek(1).Is("(") &&
                    (Peek(2).Kind == Asn1TokenKind.Number || Peek(2).IsValueReference) && Peek(3).Is(")"))
                {
                    // name(number) in an OBJECT IDENTIFIER.
                    Next();
                    Next();
                    var n = Next();
                    Next();
                    var value = new Asn1Value(Asn1ValueKind.Identifier, t.Text, t.Line, t.Column);
                    if (n.Kind == Asn1TokenKind.Number)
                    {
                        value.WrittenNumber = BigInteger.Parse(n.Text, CultureInfo.InvariantCulture);
                        value.Number = value.WrittenNumber;
                    }
                    else
                    {
                        value.Elements = [new Asn1Value(Asn1ValueKind.Identifier, n.Text, n.Line, n.Column)];
                    }
                    elements.Add(value);
                    continue;
                }

                if (t.Kind == Asn1TokenKind.Symbol && !t.Is("{") && !(t.Is("-") && Peek(1).Kind == Asn1TokenKind.Number))
                {
                    Next();
                    elements.Add(new Asn1Value(Asn1ValueKind.Special, t.Text, t.Line, t.Column));
                    continue;
                }
                elements.Add(ParseValue());
            }
            return new Asn1Value(Asn1ValueKind.Braces, "", open.Line, open.Column)
            {
                Elements = elements,
                bracesStart = at,
                environment = environment,
            };
        }
    }
}
