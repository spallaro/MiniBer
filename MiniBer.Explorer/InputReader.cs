/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Text;

namespace MiniBer.Explorer
{
    /// <summary>
    /// Finds the encoded bytes in what is opened or pasted: the bytes themselves, or their text in
    /// hexadecimal, Base64 or PEM.
    /// </summary>
    public static class InputReader
    {
        /// <summary>
        /// The bytes of a file: read from its text if it is text in a known form, otherwise the file as it is.
        /// </summary>
        public static byte[] FromFile(byte[] file, out string format)
        {
            ArgumentNullException.ThrowIfNull(file);
            if (AsText(file) is string text && TryFromText(text, out var bytes, out format))
            {
                return bytes;
            }
            format = "binary";
            return file;
        }

        /// <summary>
        /// The bytes written in a text as PEM, hexadecimal or Base64. False if the text is none of them.
        /// </summary>
        public static bool TryFromText(string text, out byte[] bytes, out string format)
        {
            bytes = [];
            format = "";
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            if (TryFindPem(text, out string label, out string body) && TryBase64(body, out bytes))
            {
                label = label.Trim();
                format = $"PEM ({(label.Length > 64 ? label.Substring(0, 64) + "..." : label)})";
                return true;
            }
            if (TryHex(text, out bytes))
            {
                format = "hexadecimal";
                return true;
            }
            if (TryBase64(text, out bytes))
            {
                format = "Base64";
                return true;
            }
            return false;
        }

        private const string Dashes = "-----";
        private const string Begin = "-----BEGIN ";
        private const string End = "-----END ";

        /// <summary>
        /// The first "-----BEGIN label-----" that has its "-----END label-----" after it, and what is
        /// between the two. The text is read once: the end lines are found first, each with its label,
        /// so that a text made of many begin lines without an end takes no longer than any other.
        /// </summary>
        private static bool TryFindPem(string text, out string label, out string body)
        {
            label = "";
            body = "";
            Dictionary<string, List<int>>? ends = null;
            for (int begin = text.IndexOf(Begin, StringComparison.Ordinal); begin >= 0;
                 begin = text.IndexOf(Begin, begin + 1, StringComparison.Ordinal))
            {
                if (!TryLabel(text, begin + Begin.Length, out string found, out int after))
                {
                    continue;
                }
                ends ??= EndLines(text);
                if (!ends.TryGetValue(found, out var places))
                {
                    continue;
                }
                // The first end line of this label after the begin line.
                int index = places.BinarySearch(after);
                if (index < 0) index = ~index;
                if (index < places.Count)
                {
                    label = found;
                    body = text.Substring(after, places[index] - after);
                    return true;
                }
            }
            return false;
        }

        // The label that starts at a place: what comes before the next hyphen, which starts the five that close it.
        private static bool TryLabel(string text, int start, out string label, out int after)
        {
            int end = text.IndexOf('-', start);
            label = "";
            after = 0;
            if (end <= start || string.CompareOrdinal(text, end, Dashes, 0, Dashes.Length) != 0)
            {
                return false;
            }
            label = text.Substring(start, end - start);
            after = end + Dashes.Length;
            return true;
        }

        // Where the end lines are, by label, in the order of the text.
        private static Dictionary<string, List<int>> EndLines(string text)
        {
            var ends = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            for (int end = text.IndexOf(End, StringComparison.Ordinal); end >= 0;
                 end = text.IndexOf(End, end + 1, StringComparison.Ordinal))
            {
                if (!TryLabel(text, end + End.Length, out string label, out _))
                {
                    continue;
                }
                if (!ends.TryGetValue(label, out var places))
                {
                    ends[label] = places = [];
                }
                places.Add(end);
            }
            return ends;
        }

        // 30 0D 06, 30:0D:06, 300D06, 0x30, 0x0D: digits in pairs, with what usually separates them.
        private static bool TryHex(string text, out byte[] bytes)
        {
            bytes = [];
            var digits = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '0' && i + 1 < text.Length && (text[i + 1] == 'x' || text[i + 1] == 'X') &&
                    (i == 0 || !Uri.IsHexDigit(text[i - 1])))
                {
                    i++;
                }
                else if (Uri.IsHexDigit(c))
                {
                    digits.Append(c);
                }
                else if (!char.IsWhiteSpace(c) && c != ':' && c != ',' && c != '-')
                {
                    return false;
                }
            }
            if (digits.Length == 0 || digits.Length % 2 != 0)
            {
                return false;
            }
            bytes = Convert.FromHexString(digits.ToString());
            return true;
        }

        private static bool TryBase64(string text, out byte[] bytes)
        {
            bytes = [];
            string compact = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
            if (compact.Length < 4 || compact.Length % 4 != 0)
            {
                return false;
            }
            try
            {
                bytes = Convert.FromBase64String(compact);
                return bytes.Length > 0;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        // Text if every byte is a printable ASCII character or white space (after a UTF-8 mark, if any).
        private static string? AsText(byte[] file)
        {
            int start = file.Length >= 3 && file[0] == 0xEF && file[1] == 0xBB && file[2] == 0xBF ? 3 : 0;
            for (int i = start; i < file.Length; i++)
            {
                byte b = file[i];
                if (b != '\t' && b != '\r' && b != '\n' && (b < 0x20 || b > 0x7E))
                {
                    return null;
                }
            }
            return Encoding.ASCII.GetString(file, start, file.Length - start);
        }
    }
}
