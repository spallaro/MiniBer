/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer.Explorer
{
    /// <summary>The languages whose texts are shown with colors.</summary>
    public enum CodeLanguage
    {
        Json,
        Xml,
        CSharp,
    }

    /// <summary>What a part of a text is, for the color it is shown with.</summary>
    public enum CodeKind
    {
        /// <summary>A keyword of C#, a literal name of JSON (true, false, null), the name of an attribute of XML.</summary>
        Keyword,

        /// <summary>The name of a member of JSON, of an element of XML, of a type that C# declares.</summary>
        Name,

        String,
        Number,
        Comment,
    }

    /// <summary>A part of a text that has a color: the rest of the text has none.</summary>
    public readonly record struct CodePart(int Start, int Length, CodeKind Kind);

    /// <summary>
    /// Finds the parts of a text that are shown with a color: enough of each language for what
    /// the program writes, not a parser of it.
    /// </summary>
    public static class SyntaxColors
    {
        private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
            "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
            "false", "finally", "fixed", "float", "for", "foreach", "get", "global", "goto", "if", "implicit", "in", "init",
            "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "not", "null", "object", "operator",
            "or", "and", "out", "override", "params", "partial", "private", "protected", "public", "readonly", "record",
            "ref", "return", "sbyte", "sealed", "set", "short", "sizeof", "stackalloc", "static", "string", "struct",
            "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using",
            "value", "var", "virtual", "void", "volatile", "when", "where", "while", "yield",
        };

        // After these, a name is the name of a type that is declared.
        private static readonly HashSet<string> Declaring = new(StringComparer.Ordinal) { "class", "struct", "enum", "interface", "record" };

        /// <summary>
        /// The parts of a text that have a color, in the order they are in the text, none over another.
        /// </summary>
        public static IReadOnlyList<CodePart> Parts(string text, CodeLanguage language)
        {
            ArgumentNullException.ThrowIfNull(text);
            var parts = new List<CodePart>();
            switch (language)
            {
                case CodeLanguage.Json: Json(text, parts); break;
                case CodeLanguage.Xml: Xml(text, parts); break;
                default: CSharp(text, parts); break;
            }
            return parts;
        }

        private static bool IsNameStart(char c) => char.IsLetter(c) || c == '_';

        private static bool IsNamePart(char c) => char.IsLetterOrDigit(c) || c == '_';

        // The end of a string that starts at a quote: after the closing quote, or the end of the line or of the text.
        private static int QuotedEnd(string text, int start, char quote, bool escapes)
        {
            int i = start + 1;
            while (i < text.Length && text[i] != '\n')
            {
                if (escapes && text[i] == '\\' && i + 1 < text.Length) i += 2;
                else if (text[i] == quote) return i + 1;
                else i++;
            }
            return i;
        }

        // The end of a number: digits, and what is written inside numbers.
        private static int NumberEnd(string text, int start)
        {
            int i = start + 1;
            while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '.' || text[i] == '_' ||
                ((text[i] == '+' || text[i] == '-') && (text[i - 1] == 'e' || text[i - 1] == 'E'))))
            {
                i++;
            }
            return i;
        }

        private static void Json(string text, List<CodePart> parts)
        {
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                int end;
                if (c == '"')
                {
                    end = QuotedEnd(text, i, '"', escapes: true);
                    int after = end;
                    while (after < text.Length && char.IsWhiteSpace(text[after])) after++;
                    parts.Add(new CodePart(i, end - i, after < text.Length && text[after] == ':' ? CodeKind.Name : CodeKind.String));
                }
                else if (char.IsDigit(c) || (c == '-' && i + 1 < text.Length && char.IsDigit(text[i + 1])))
                {
                    end = NumberEnd(text, i);
                    parts.Add(new CodePart(i, end - i, CodeKind.Number));
                }
                else if (IsNameStart(c))
                {
                    end = i + 1;
                    while (end < text.Length && IsNamePart(text[end])) end++;
                    if (text.AsSpan(i, end - i) is "true" or "false" or "null") parts.Add(new CodePart(i, end - i, CodeKind.Keyword));
                }
                else
                {
                    end = i + 1;
                }
                i = end;
            }
        }

        private static void Xml(string text, List<CodePart> parts)
        {
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] != '<')
                {
                    i++;
                    continue;
                }
                if (string.CompareOrdinal(text, i, "<!--", 0, 4) == 0)
                {
                    int close = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    int end = close < 0 ? text.Length : close + 3;
                    parts.Add(new CodePart(i, end - i, CodeKind.Comment));
                    i = end;
                    continue;
                }

                // Inside a tag: the name of the element, then names of attributes and their values.
                i++;
                bool first = true;
                while (i < text.Length && text[i] != '>')
                {
                    char c = text[i];
                    if (c == '"' || c == '\'')
                    {
                        int close = text.IndexOf(c, i + 1);
                        int end = close < 0 ? text.Length : close + 1;
                        parts.Add(new CodePart(i, end - i, CodeKind.String));
                        i = end;
                    }
                    else if (IsNameStart(c))
                    {
                        int end = i + 1;
                        while (end < text.Length && (IsNamePart(text[end]) || text[end] == '-' || text[end] == '.' || text[end] == ':')) end++;
                        parts.Add(new CodePart(i, end - i, first ? CodeKind.Name : CodeKind.Keyword));
                        first = false;
                        i = end;
                    }
                    else
                    {
                        i++;
                    }
                }
                i++;
            }
        }

        private static void CSharp(string text, List<CodePart> parts)
        {
            int i = 0;
            bool declaring = false;
            while (i < text.Length)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';
                int end;
                if (c == '/' && next == '/')
                {
                    end = text.IndexOf('\n', i);
                    if (end < 0) end = text.Length;
                    parts.Add(new CodePart(i, end - i, CodeKind.Comment));
                }
                else if (c == '/' && next == '*')
                {
                    int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    end = close < 0 ? text.Length : close + 2;
                    parts.Add(new CodePart(i, end - i, CodeKind.Comment));
                }
                else if (c == '#' && OnlySpacesBefore(text, i))
                {
                    // #nullable, #pragma and the like: the whole line.
                    end = text.IndexOf('\n', i);
                    if (end < 0) end = text.Length;
                    parts.Add(new CodePart(i, end - i, CodeKind.Keyword));
                }
                else if (c == '@' && next == '"' || c == '$' && next == '@' && i + 2 < text.Length && text[i + 2] == '"')
                {
                    // A verbatim string: over the lines, with "" for a quote.
                    end = text.IndexOf('"', i) + 1;
                    while (end < text.Length)
                    {
                        if (text[end] != '"') end++;
                        else if (end + 1 < text.Length && text[end + 1] == '"') end += 2;
                        else { end++; break; }
                    }
                    parts.Add(new CodePart(i, end - i, CodeKind.String));
                }
                else if (c == '"' || (c == '$' && next == '"'))
                {
                    end = QuotedEnd(text, c == '$' ? i + 1 : i, '"', escapes: true);
                    parts.Add(new CodePart(i, end - i, CodeKind.String));
                }
                else if (c == '\'')
                {
                    end = QuotedEnd(text, i, '\'', escapes: true);
                    parts.Add(new CodePart(i, end - i, CodeKind.String));
                }
                else if (char.IsDigit(c))
                {
                    end = NumberEnd(text, i);
                    parts.Add(new CodePart(i, end - i, CodeKind.Number));
                }
                else if (IsNameStart(c) || (c == '@' && IsNameStart(next)))
                {
                    end = i + 1;
                    while (end < text.Length && IsNamePart(text[end])) end++;
                    string word = text.Substring(i, end - i);
                    if (CSharpKeywords.Contains(word))
                    {
                        parts.Add(new CodePart(i, end - i, CodeKind.Keyword));
                        declaring = Declaring.Contains(word);
                    }
                    else
                    {
                        if (declaring) parts.Add(new CodePart(i, end - i, CodeKind.Name));
                        declaring = false;
                    }
                }
                else
                {
                    if (!char.IsWhiteSpace(c)) declaring = false;
                    end = i + 1;
                }
                i = end;
            }
        }

        private static bool OnlySpacesBefore(string text, int index)
        {
            for (int i = index - 1; i >= 0 && text[i] != '\n'; i--)
            {
                if (text[i] != ' ' && text[i] != '\t') return false;
            }
            return true;
        }
    }
}
