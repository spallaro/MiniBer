/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Text;

namespace MiniBer.Schema
{
    internal enum Asn1TokenKind
    {
        /// <summary>Type reference, value reference, keyword ("SEQUENCE", "id-pkix", "UTF8String").</summary>
        Identifier,
        /// <summary>Non-negative integer.</summary>
        Number,
        /// <summary>Character string: "...".</summary>
        CString,
        /// <summary>Binary string: '0101'B (Text has the digits only).</summary>
        BString,
        /// <summary>Hexadecimal string: '0AFF'H (Text has the digits only).</summary>
        HString,
        /// <summary>Symbols: ::= ... .. [[ ]] and single characters.</summary>
        Symbol,
        EndOfText
    }

    internal readonly struct Asn1Token(Asn1TokenKind kind, string text, int line, int column, bool firstOnLine)
    {
        public Asn1TokenKind Kind { get; } = kind;
        public string Text { get; } = text;
        public int Line { get; } = line;
        public int Column { get; } = column;

        /// <summary>True if no other token precedes it on its line.</summary>
        public bool FirstOnLine { get; } = firstOnLine;

        public bool Is(string symbolOrWord) =>
            (Kind == Asn1TokenKind.Symbol || Kind == Asn1TokenKind.Identifier) && Text == symbolOrWord;

        /// <summary>Type references start with an upper-case letter (X.680 12.2).</summary>
        public bool IsTypeReference => Kind == Asn1TokenKind.Identifier && char.IsUpper(Text[0]);

        /// <summary>Identifiers and value references start with a lower-case letter (X.680 12.3, 12.4).</summary>
        public bool IsValueReference => Kind == Asn1TokenKind.Identifier && char.IsLower(Text[0]);

        public override string ToString() => Kind switch
        {
            Asn1TokenKind.EndOfText => "end of text",
            Asn1TokenKind.CString => $"\"{Text}\"",
            Asn1TokenKind.BString => $"'{Text}'B",
            Asn1TokenKind.HString => $"'{Text}'H",
            _ => $"\"{Text}\"",
        };
    }

    /// <summary>
    /// Splits ASN.1 text into tokens (X.680 12), skipping comments and white space.
    /// </summary>
    internal static class Asn1Lexer
    {
        private static readonly string[] MultiCharSymbols = ["::=", "...", "..", "[[", "]]"];

        /// <summary>The digits a number can have in a module.</summary>
        internal const int MaxNumberDigits = 4096;

        // The digits of ASN.1 are 0 to 9 (X.680 12.8): not the digits of other scripts, which
        // char.IsDigit takes too.
        internal static bool IsDigit(char c) => c >= '0' && c <= '9';

        internal static List<Asn1Token> Tokenize(string text)
        {
            var tokens = new List<Asn1Token>();
            int pos = 0, line = 1, lineStart = 0, lastTokenLine = 0;

            void NewLine(int at)
            {
                line++;
                lineStart = at + 1;
            }

            Asn1SchemaException Error(string message, int errorLine, int errorColumn) =>
                new(message, null, errorLine, errorColumn);

            while (pos < text.Length)
            {
                char c = text[pos];

                // White space.
                if (c == '\n')
                {
                    NewLine(pos);
                    pos++;
                    continue;
                }
                if (char.IsWhiteSpace(c))
                {
                    pos++;
                    continue;
                }

                // Comments: "--" up to the next "--" or the end of the line (12.6.3), "/* */" nested (12.6.4).
                if (c == '-' && pos + 1 < text.Length && text[pos + 1] == '-')
                {
                    pos += 2;
                    while (pos < text.Length && text[pos] != '\n')
                    {
                        if (text[pos] == '-' && pos + 1 < text.Length && text[pos + 1] == '-')
                        {
                            pos += 2;
                            break;
                        }
                        pos++;
                    }
                    continue;
                }
                if (c == '/' && pos + 1 < text.Length && text[pos + 1] == '*')
                {
                    int depth = 0, startLine = line, startColumn = pos - lineStart + 1;
                    do
                    {
                        if (pos + 1 >= text.Length)
                        {
                            throw Error("Comment not closed.", startLine, startColumn);
                        }
                        if (text[pos] == '/' && text[pos + 1] == '*') { depth++; pos += 2; }
                        else if (text[pos] == '*' && text[pos + 1] == '/') { depth--; pos += 2; }
                        else
                        {
                            if (text[pos] == '\n') NewLine(pos);
                            pos++;
                        }
                    } while (depth > 0);
                    continue;
                }

                int tokenLine = line, tokenColumn = pos - lineStart + 1;
                bool first = tokenLine != lastTokenLine;
                lastTokenLine = tokenLine;
                void Add(Asn1TokenKind kind, string value) =>
                    tokens.Add(new Asn1Token(kind, value, tokenLine, tokenColumn, first));

                // Identifiers and references: letter, then letters, digits and single hyphens, not ending with a hyphen.
                if (char.IsLetter(c))
                {
                    int start = pos++;
                    while (pos < text.Length)
                    {
                        char d = text[pos];
                        if (char.IsLetter(d) || IsDigit(d))
                        {
                            pos++;
                        }
                        else if (d == '-' && pos + 1 < text.Length && text[pos + 1] != '-' &&
                                 (char.IsLetter(text[pos + 1]) || IsDigit(text[pos + 1])))
                        {
                            pos++;
                        }
                        else
                        {
                            break;
                        }
                    }
                    Add(Asn1TokenKind.Identifier, text.Substring(start, pos - start));
                    continue;
                }

                if (IsDigit(c))
                {
                    int start = pos;
                    while (pos < text.Length && IsDigit(text[pos])) pos++;
                    if (pos - start > MaxNumberDigits)
                    {
                        // Reading a number takes a time that grows with the square of its digits.
                        throw Error($"A number of more than {MaxNumberDigits} digits is not supported.", tokenLine, tokenColumn);
                    }
                    Add(Asn1TokenKind.Number, text.Substring(start, pos - start));
                    continue;
                }

                // "...", with "" for a quote; may span lines (12.14).
                if (c == '"')
                {
                    pos++;
                    var sb = new StringBuilder();
                    while (true)
                    {
                        if (pos >= text.Length)
                        {
                            throw Error("String not closed.", tokenLine, tokenColumn);
                        }
                        if (text[pos] == '"')
                        {
                            if (pos + 1 < text.Length && text[pos + 1] == '"')
                            {
                                sb.Append('"');
                                pos += 2;
                                continue;
                            }
                            pos++;
                            break;
                        }
                        if (text[pos] == '\n') NewLine(pos);
                        sb.Append(text[pos++]);
                    }
                    Add(Asn1TokenKind.CString, sb.ToString());
                    continue;
                }

                // 'bits'B and 'hex'H (12.10, 12.12), white space allowed inside.
                if (c == '\'')
                {
                    pos++;
                    var sb = new StringBuilder();
                    while (pos < text.Length && text[pos] != '\'')
                    {
                        if (text[pos] == '\n') NewLine(pos);
                        if (!char.IsWhiteSpace(text[pos])) sb.Append(text[pos]);
                        pos++;
                    }
                    if (pos + 1 >= text.Length)
                    {
                        throw Error("Binary or hexadecimal string not closed.", tokenLine, tokenColumn);
                    }
                    pos++;
                    char suffix = text[pos++];
                    string digits = sb.ToString();
                    if (suffix == 'B' && digits.All(d => d == '0' || d == '1'))
                    {
                        Add(Asn1TokenKind.BString, digits);
                    }
                    else if (suffix == 'H' && digits.All(Uri.IsHexDigit))
                    {
                        Add(Asn1TokenKind.HString, digits.ToUpperInvariant());
                    }
                    else
                    {
                        throw Error("Invalid binary or hexadecimal string.", tokenLine, tokenColumn);
                    }
                    continue;
                }

                string? symbol = null;
                foreach (var s in MultiCharSymbols)
                {
                    if (string.CompareOrdinal(text, pos, s, 0, s.Length) == 0)
                    {
                        symbol = s;
                        break;
                    }
                }
                if (symbol == null)
                {
                    if ("{}()[],;.|^<>@!:-*&=/".IndexOf(c) < 0)
                    {
                        throw Error($"Unexpected character '{c}'.", tokenLine, tokenColumn);
                    }
                    symbol = c.ToString();
                }
                pos += symbol.Length;
                Add(Asn1TokenKind.Symbol, symbol);
            }

            tokens.Add(new Asn1Token(Asn1TokenKind.EndOfText, "", line, pos - lineStart + 1, true));
            return tokens;
        }
    }
}
