/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;

namespace MiniBer.Schema
{
    /// <summary>
    /// A constraint of X.680 (clauses 49 to 51), parsed from the text kept in Asn1Type.Constraint, and
    /// tested against decoded values.
    /// </summary>
    /// <remarks>
    /// A test has three answers. "Unknown" is given by what can't be decided here: user-defined and
    /// contents constraints, patterns, values outside the root of an extensible constraint, anything
    /// the parser doesn't understand. Only a definite "no" rejects a value.
    /// </remarks>
    internal abstract class Asn1Constraint
    {
        internal enum Answer { No, Yes, Unknown }

        /// <summary>
        /// What a test needs besides the value: where to find referenced types, and what failed.
        /// </summary>
        internal sealed class Context(Func<string, Asn1Module, Asn1Type?> findType, Func<Asn1Type, object?, Context, Answer> testType)
        {
            public Func<string, Asn1Module, Asn1Type?> FindType { get; } = findType;
            public Func<Asn1Type, object?, Context, Answer> TestType { get; } = testType;

            /// <summary>What was not allowed, for the message: "the size 9", "the character 'a'"...</summary>
            public string? Reason { get; set; }

            public int Depth { get; set; }

            // The answers found in this test for the types included, by type and value, each with
            // what was not allowed.
            private Dictionary<Asn1Type, Dictionary<object, KeyValuePair<Answer, string?>>>? answers;

            private static readonly object NoValue = new();

            public bool Known(Asn1Type type, object? value, out Answer answer)
            {
                if (answers != null && answers.TryGetValue(type, out var ofType) && ofType.TryGetValue(value ?? NoValue, out var found))
                {
                    answer = found.Key;
                    if (answer == Answer.No) Reason = found.Value;
                    return true;
                }
                answer = Answer.Unknown;
                return false;
            }

            public void Remember(Asn1Type type, object? value, Answer answer)
            {
                answers ??= [];
                if (!answers.TryGetValue(type, out var ofType))
                {
                    answers[type] = ofType = [];
                }
                ofType[value ?? NoValue] = new KeyValuePair<Answer, string?>(answer, answer == Answer.No ? Reason : null);
            }
        }

        /// <param name="value">A BigInteger, a string, a bool, a byte[], a BitString, or the Asn1Element
        /// of a constructed value.</param>
        /// <param name="alphabet">Inside FROM: the value is one character, and a string stands for
        /// the set of its characters.</param>
        internal abstract Answer Test(object? value, bool alphabet, Context context);

        /// <summary>
        /// Adds the types this constraint includes for the value itself (contained subtypes), in the
        /// order they are written: not those for its size or for what is inside it.
        /// </summary>
        internal virtual void AddContained(List<Contained> found)
        {
        }

        // ---------------------------------------------------------------
        // Elements.
        // ---------------------------------------------------------------

        internal sealed class NotInterpreted : Asn1Constraint
        {
            internal static readonly NotInterpreted Instance = new();

            internal override Answer Test(object? value, bool alphabet, Context context) => Answer.Unknown;
        }

        internal sealed class SingleValue(object literal) : Asn1Constraint
        {
            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                switch (value)
                {
                    case BigInteger number when literal is BigInteger expected:
                        return number == expected ? Answer.Yes : Answer.No;
                    case bool flag when literal is bool expected:
                        return flag == expected ? Answer.Yes : Answer.No;
                    case string text when literal is string expected:
                        // In a permitted alphabet a string is the set of its characters (51.7.3).
                        bool allowed = alphabet ? expected.Contains(text) : text == expected;
                        return allowed ? Answer.Yes : Answer.No;
                    default:
                        return Answer.Unknown;
                }
            }
        }

        /// <summary>Bounds are BigIntegers or one-character strings; null is MIN or MAX.</summary>
        internal sealed class ValueRange(object? minimum, bool minimumOpen, object? maximum, bool maximumOpen) : Asn1Constraint
        {
            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                // Numbers are compared with numbers, characters with characters.
                bool characters = minimum is string || maximum is string;
                if ((value is string && !characters) || (value is BigInteger && characters))
                {
                    return Answer.Unknown;
                }
                BigInteger? point = value switch
                {
                    BigInteger number => number,
                    string character when alphabet || character.Length > 0 && IsOneCharacter(character) => char.ConvertToUtf32(character, 0),
                    _ => null,
                };
                if (point is not BigInteger p || !Bound(minimum, out var low) || !Bound(maximum, out var high))
                {
                    return Answer.Unknown;
                }
                bool above = low is not BigInteger l || (minimumOpen ? p > l : p >= l);
                bool below = high is not BigInteger h || (maximumOpen ? p < h : p <= h);
                return above && below ? Answer.Yes : Answer.No;
            }

            private static bool IsOneCharacter(string text) =>
                text.Length == 1 || (text.Length == 2 && char.IsSurrogatePair(text, 0));

            private static bool Bound(object? bound, out BigInteger? value)
            {
                value = null;
                switch (bound)
                {
                    case null: return true;
                    case BigInteger number: value = number; return true;
                    case string character when IsOneCharacter(character): value = char.ConvertToUtf32(character, 0); return true;
                    default: return false;
                }
            }
        }

        internal sealed class Size(Asn1Constraint inner) : Asn1Constraint
        {
            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                BigInteger? size = value switch
                {
                    // Characters, not UTF-16 units.
                    string text => text.Length - text.Count(char.IsLowSurrogate),
                    byte[] bytes => bytes.Length,
                    BitString bits => bits.Length,
                    Asn1Element { Kind: Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf } list => list.Items.Count,
                    _ => null,
                };
                if (size is not BigInteger count)
                {
                    return Answer.Unknown;
                }
                var answer = inner.Test(count, false, context);
                if (answer == Answer.No)
                {
                    context.Reason = $"the size {count}";
                }
                return answer;
            }
        }

        internal sealed class From(Asn1Constraint inner) : Asn1Constraint
        {
            // The characters of a string of one character are the string.
            internal override void AddContained(List<Contained> found) => inner.AddContained(found);

            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                if (value is not string text)
                {
                    return Answer.Unknown;
                }
                var result = Answer.Yes;
                for (int i = 0; i < text.Length; i++)
                {
                    string character = char.IsSurrogatePair(text, i) ? text.Substring(i++, 2) : text.Substring(i, 1);
                    var answer = inner.Test(character, true, context);
                    if (answer == Answer.No)
                    {
                        int code = char.ConvertToUtf32(character, 0);
                        context.Reason = code >= 0x20 && code <= 0x7E
                            ? $"the character '{character}'"
                            : $"the character U+{code:X4}";
                        return Answer.No;
                    }
                    if (answer == Answer.Unknown) result = Answer.Unknown;
                }
                return result;
            }
        }

        /// <summary>WITH COMPONENT: every element of a SEQUENCE OF or SET OF.</summary>
        internal sealed class WithComponent(Asn1Constraint inner) : Asn1Constraint
        {
            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                if (value is not Asn1Element { Kind: Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf } list)
                {
                    return Answer.Unknown;
                }
                var result = Answer.Yes;
                foreach (var item in list.Items)
                {
                    var answer = inner.Test(ValueOf(item), false, context);
                    if (answer == Answer.No) return Answer.No;
                    if (answer == Answer.Unknown) result = Answer.Unknown;
                }
                return result;
            }
        }

        internal enum Presence { Any, Present, Absent, Optional }

        internal sealed class Component(string name, Asn1Constraint? value, Presence presence)
        {
            public string Name { get; } = name;
            public Asn1Constraint? Value { get; } = value;
            public Presence Presence { get; } = presence;
        }

        /// <summary>WITH COMPONENTS: the components of a SEQUENCE, SET or CHOICE.</summary>
        internal sealed class WithComponents(List<Component> components, bool partial) : Asn1Constraint
        {
            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                if (value is not Asn1Element { Kind: Asn1TypeKind.Sequence or Asn1TypeKind.Set or Asn1TypeKind.Choice } element)
                {
                    return Answer.Unknown;
                }
                Asn1Element? Find(string name) => element.Kind == Asn1TypeKind.Choice
                    ? (element.Choice == name ? element.Chosen : null)
                    : element.Fields.FirstOrDefault(f => f.Name == name && !f.IsDefault);

                var result = Answer.Yes;
                foreach (var c in components)
                {
                    var field = Find(c.Name);
                    // 51.8.9: in a full specification, a component without PRESENT or ABSENT is PRESENT.
                    var presence = c.Presence == Presence.Any && !partial && c.Value == null ? Presence.Present : c.Presence;
                    if ((presence == Presence.Present && field == null) || (presence == Presence.Absent && field != null))
                    {
                        context.Reason = presence == Presence.Present ? $"the absence of {c.Name}" : $"the presence of {c.Name}";
                        return Answer.No;
                    }
                    if (field != null && c.Value != null)
                    {
                        var answer = c.Value.Test(ValueOf(field), false, context);
                        if (answer == Answer.No)
                        {
                            context.Reason = $"{context.Reason ?? "the value"} of {c.Name}";
                            return Answer.No;
                        }
                        if (answer == Answer.Unknown) result = Answer.Unknown;
                    }
                }
                if (!partial)
                {
                    // 51.8.9: components that are not listed must be absent.
                    var listed = new HashSet<string>(components.Select(c => c.Name), StringComparer.Ordinal);
                    var extra = element.Kind == Asn1TypeKind.Choice
                        ? (element.Choice != null && !listed.Contains(element.Choice) ? element.Choice : null)
                        : element.Fields.FirstOrDefault(f => !f.IsDefault && !listed.Contains(f.Name))?.Name;
                    if (extra != null)
                    {
                        context.Reason = $"the presence of {extra}";
                        return Answer.No;
                    }
                }
                return result;
            }
        }

        /// <summary>A contained subtype: the values of another type.</summary>
        internal sealed class Contained(string typeName, Asn1Module module) : Asn1Constraint
        {
            internal string TypeName => typeName;

            internal Asn1Module Module => module;

            internal override void AddContained(List<Contained> found) => found.Add(this);

            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                var type = context.FindType(typeName, module);
                return type == null ? Answer.Unknown : context.TestType(type, value, context);
            }
        }

        internal sealed class Union(List<Asn1Constraint> parts) : Asn1Constraint
        {
            internal override void AddContained(List<Contained> found) => parts.ForEach(part => part.AddContained(found));

            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                var result = Answer.No;
                string? reason = null;
                foreach (var part in parts)
                {
                    var answer = part.Test(value, alphabet, context);
                    if (answer == Answer.Yes)
                    {
                        context.Reason = null;
                        return Answer.Yes;
                    }
                    if (answer == Answer.Unknown) result = Answer.Unknown;
                    reason ??= context.Reason;
                }
                context.Reason = parts.Count == 1 ? reason : null;
                return result;
            }
        }

        internal sealed class Intersection(List<Asn1Constraint> parts) : Asn1Constraint
        {
            internal override void AddContained(List<Contained> found) => parts.ForEach(part => part.AddContained(found));

            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                var result = Answer.Yes;
                foreach (var part in parts)
                {
                    var answer = part.Test(value, alphabet, context);
                    if (answer == Answer.No) return Answer.No;
                    if (answer == Answer.Unknown) result = Answer.Unknown;
                }
                return result;
            }
        }

        /// <summary>"included EXCEPT excluded"; ALL EXCEPT has no included part.</summary>
        internal sealed class Except(Asn1Constraint? included, Asn1Constraint excluded) : Asn1Constraint
        {
            internal override void AddContained(List<Contained> found)
            {
                included?.AddContained(found);
                excluded.AddContained(found);
            }

            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                var inside = included?.Test(value, alphabet, context) ?? Answer.Yes;
                if (inside == Answer.No) return Answer.No;
                var outside = excluded.Test(value, alphabet, context);
                context.Reason = null;
                if (outside == Answer.Yes) return Answer.No;
                return inside == Answer.Yes && outside == Answer.No ? Answer.Yes : Answer.Unknown;
            }
        }

        /// <summary>
        /// "root, ...": values outside the root may come from a later version, so they are not
        /// rejected (X.680 50.4).
        /// </summary>
        internal sealed class Extensible(Asn1Constraint root) : Asn1Constraint
        {
            internal Asn1Constraint Root { get; } = root;

            internal override void AddContained(List<Contained> found) => Root.AddContained(found);

            internal override Answer Test(object? value, bool alphabet, Context context)
            {
                var answer = Root.Test(value, alphabet, context);
                context.Reason = null;
                return answer == Answer.Yes ? Answer.Yes : Answer.Unknown;
            }
        }

        /// <summary>
        /// The value a constraint is tested against: plain for the simple types, the element itself
        /// for the constructed ones.
        /// </summary>
        internal static object? ValueOf(Asn1Element element)
        {
            if (element.Kind == Asn1TypeKind.Choice && element.Choice != null && element.Chosen != null)
            {
                return element;
            }
            return element.Kind switch
            {
                Asn1TypeKind.Sequence or Asn1TypeKind.Set or Asn1TypeKind.SequenceOf or Asn1TypeKind.SetOf => element,
                Asn1TypeKind.Time => element.TimeText ?? element.Value,
                _ => element.Value,
            };
        }

        // ---------------------------------------------------------------
        // Parser.
        // ---------------------------------------------------------------

        private sealed class NotUnderstood : Exception;

        /// <summary>
        /// Parses the text of Asn1Type.Constraint: a series of "(...)" constraints, all of which
        /// apply, or "SIZE (...)" written before OF. Text that is not understood is not interpreted.
        /// </summary>
        internal static Asn1Constraint Parse(string text, Asn1Module module, Func<string, Asn1Module, object?> constantValue)
        {
            try
            {
                var parser = new Parser(Asn1Lexer.Tokenize(text), module, constantValue);
                return parser.ParseAll();
            }
            catch (NotUnderstood)
            {
                return NotInterpreted.Instance;
            }
            catch (Asn1SchemaException)
            {
                return NotInterpreted.Instance;
            }
        }

        private sealed class Parser(List<Asn1Token> tokens, Asn1Module module, Func<string, Asn1Module, object?> constantValue)
        {
            private const int MaxNesting = 50;
            private int pos;
            private int nesting;

            private Asn1Token Peek(int ahead = 0) => tokens[Math.Min(pos + ahead, tokens.Count - 1)];

            private Asn1Token Next() => tokens[Math.Min(pos++, tokens.Count - 1)];

            private bool Accept(string text)
            {
                if (!Peek().Is(text)) return false;
                pos++;
                return true;
            }

            private void Expect(string text)
            {
                if (!Accept(text)) throw new NotUnderstood();
            }

            public Asn1Constraint ParseAll()
            {
                var all = new List<Asn1Constraint>();
                while (Peek().Kind != Asn1TokenKind.EndOfText)
                {
                    all.Add(Accept("SIZE") ? new Size(Parenthesized()) : Parenthesized());
                }
                if (all.Count == 0) throw new NotUnderstood();
                return all.Count == 1 ? all[0] : new Intersection(all);
            }

            /// <summary>"(" ElementSetSpecs [ "," "..." [ "," additions ] ] [ "!" exception ] ")"</summary>
            private Asn1Constraint Parenthesized()
            {
                if (++nesting > MaxNesting) throw new NotUnderstood();
                Expect("(");
                Asn1Constraint result;
                if (Peek().Is("CONSTRAINED") || Peek().Is("CONTAINING") || Peek().Is("ENCODED") || Peek().Is("{"))
                {
                    // User-defined, contents and table constraints: nothing to test.
                    SkipToClosing();
                    result = NotInterpreted.Instance;
                }
                else
                {
                    result = ElementSet();
                    if (Accept(","))
                    {
                        Expect("...");
                        if (Accept(",")) ElementSet(); // additions: values of later versions
                        result = new Extensible(result);
                    }
                    if (Peek().Is("!")) SkipToClosing(); // exception specification
                }
                Expect(")");
                nesting--;
                return result;
            }

            private void SkipToClosing()
            {
                int depth = 0;
                while (true)
                {
                    var t = Peek();
                    if (t.Kind == Asn1TokenKind.EndOfText) throw new NotUnderstood();
                    if (t.Is("(") || t.Is("{") || t.Is("[")) depth++;
                    else if (t.Is(")") && depth == 0) return;
                    else if (t.Is(")") || t.Is("}") || t.Is("]")) depth--;
                    pos++;
                }
            }

            private Asn1Constraint ElementSet()
            {
                if (Accept("ALL"))
                {
                    Expect("EXCEPT");
                    return new Except(null, Elements());
                }
                var unions = new List<Asn1Constraint> { Intersections() };
                while (Accept("|") || Accept("UNION"))
                {
                    unions.Add(Intersections());
                }
                return unions.Count == 1 ? unions[0] : new Union(unions);
            }

            private Asn1Constraint Intersections()
            {
                var parts = new List<Asn1Constraint> { IntersectionElements() };
                while (Accept("^") || Accept("INTERSECTION"))
                {
                    parts.Add(IntersectionElements());
                }
                return parts.Count == 1 ? parts[0] : new Intersection(parts);
            }

            private Asn1Constraint IntersectionElements()
            {
                var elements = Elements();
                return Accept("EXCEPT") ? new Except(elements, Elements()) : elements;
            }

            private Asn1Constraint Elements()
            {
                var t = Peek();
                if (t.Is("("))
                {
                    if (++nesting > MaxNesting) throw new NotUnderstood();
                    pos++;
                    var inner = ElementSet();
                    Expect(")");
                    nesting--;
                    return inner;
                }
                if (Accept("SIZE")) return new Size(Parenthesized());
                if (Accept("FROM")) return new From(Parenthesized());
                if (Accept("PATTERN"))
                {
                    Next();
                    return NotInterpreted.Instance;
                }
                if (Accept("WITH"))
                {
                    if (Accept("COMPONENT")) return new WithComponent(Parenthesized());
                    Expect("COMPONENTS");
                    return Components();
                }
                if (Accept("INCLUDES")) return ContainedType();
                if (t.IsTypeReference && !t.Is("MIN") && !t.Is("MAX") && !t.Is("TRUE") && !t.Is("FALSE"))
                {
                    return ContainedType();
                }

                var low = Bound(out bool lowIsMinimum);
                bool lowOpen = Accept("<");
                if (!Accept(".."))
                {
                    if (lowOpen || lowIsMinimum || low == null) throw new NotUnderstood();
                    return new SingleValue(low);
                }
                bool highOpen = Accept("<");
                var high = Bound(out _);
                return new ValueRange(low, lowOpen, high, highOpen);
            }

            private Contained ContainedType()
            {
                var name = Next();
                if (!name.IsTypeReference) throw new NotUnderstood();
                string text = name.Text;
                if (Peek().Is(".") && Peek(1).IsTypeReference)
                {
                    pos++;
                    text += "." + Next().Text;
                }
                return new Contained(text, module);
            }

            /// <summary>"{" [ "..." "," ] name [ "(" constraint ")" ] [ PRESENT | ABSENT | OPTIONAL ] "," ... "}"</summary>
            private WithComponents Components()
            {
                Expect("{");
                bool partial = false;
                if (Accept("..."))
                {
                    partial = true;
                    Expect(",");
                }
                var components = new List<Component>();
                do
                {
                    var name = Next();
                    if (!name.IsValueReference) throw new NotUnderstood();
                    Asn1Constraint? value = Peek().Is("(") ? Parenthesized() : null;
                    var presence = Accept("PRESENT") ? Presence.Present
                        : Accept("ABSENT") ? Presence.Absent
                        : Accept("OPTIONAL") ? Presence.Optional
                        : Presence.Any;
                    components.Add(new Component(name.Text, value, presence));
                }
                while (Accept(","));
                Expect("}");
                return new WithComponents(components, partial);
            }

            /// <summary>A value: a number, a string, TRUE or FALSE, an INTEGER value reference; null for MIN and MAX.</summary>
            private object? Bound(out bool unbounded)
            {
                unbounded = false;
                var t = Next();
                if (t.Is("MIN") || t.Is("MAX"))
                {
                    unbounded = true;
                    return null;
                }
                if (t.Is("TRUE")) return true;
                if (t.Is("FALSE")) return false;
                if (t.Kind == Asn1TokenKind.CString) return t.Text;
                bool negative = false;
                if (t.Is("-"))
                {
                    negative = true;
                    t = Next();
                }
                if (t.Kind == Asn1TokenKind.Number &&
                    BigInteger.TryParse(t.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    return negative ? -number : number;
                }
                if (!negative && t.IsValueReference)
                {
                    string name = t.Text;
                    // An INTEGER value, or an OBJECT IDENTIFIER value (dotted, as the decoder gives it).
                    if (constantValue(name, module) is object value) return value;
                }
                throw new NotUnderstood();
            }
        }
    }
}
