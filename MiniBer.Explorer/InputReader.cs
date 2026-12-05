/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Text;
using System.Text.RegularExpressions;

namespace MiniBer.Explorer
{
    /// <summary>
    /// Finds the encoded bytes in what is opened or pasted: the bytes themselves, or their text in
    /// hexadecimal, Base64 or PEM.
    /// </summary>
    public static class InputReader
    {
        private static readonly Regex Pem = new(
            "-----BEGIN ([^-]+)-----(.*?)-----END \\1-----", RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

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
            var pem = Pem.Match(text);
            if (pem.Success && TryBase64(pem.Groups[2].Value, out bytes))
            {
                format = $"PEM ({pem.Groups[1].Value.Trim()})";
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
