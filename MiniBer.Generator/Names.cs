/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Text;

namespace MiniBer.Generator
{
    /// <summary>
    /// C# names from ASN.1 names.
    /// </summary>
    internal static class Names
    {
        /// <summary>
        /// "tbsCertificate" → "TbsCertificate", "KDC-REQ" → "KDCREQ", "msg-type" → "MsgType".
        /// </summary>
        public static string Pascal(string asn1Name)
        {
            var sb = new StringBuilder();
            bool upper = true;
            foreach (char c in asn1Name)
            {
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    sb.Append(upper ? char.ToUpperInvariant(c) : c);
                    upper = false;
                }
                else
                {
                    upper = true; // '-' and anything else start a new word
                }
            }
            if (sb.Length == 0) sb.Append("Unnamed");
            if (char.IsDigit(sb[0])) sb.Insert(0, '_');
            return sb.ToString();
        }

        /// <summary>
        /// A name not in <paramref name="used"/>, adding 2, 3... if needed; the result is added to the set.
        /// </summary>
        public static string Unique(string name, HashSet<string> used)
        {
            var candidate = name;
            for (int i = 2; !used.Add(candidate); i++)
            {
                candidate = name + i;
            }
            return candidate;
        }

        /// <summary>
        /// A C# verbatim string literal.
        /// </summary>
        public static string Verbatim(string text) => "@\"" + text.Replace("\"", "\"\"") + "\"";

        /// <summary>
        /// A C# regular string literal.
        /// </summary>
        public static string Literal(string text)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in text)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("X4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }
    }

    /// <summary>
    /// Indented C# text.
    /// </summary>
    internal sealed class CodeWriter
    {
        private readonly StringBuilder sb = new();
        private int indent;

        public CodeWriter Line(string text = "")
        {
            if (text.Length > 0) sb.Append(' ', indent * 4).Append(text);
            sb.Append('\n');
            return this;
        }

        public CodeWriter Open(string text)
        {
            Line(text);
            Line("{");
            indent++;
            return this;
        }

        public CodeWriter Close(string suffix = "")
        {
            indent--;
            return Line("}" + suffix);
        }

        public override string ToString() => sb.ToString();
    }
}
