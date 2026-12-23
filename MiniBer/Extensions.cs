/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */

using System.Text;

namespace MiniBer
{
    internal static class Extensions
    {
        /// <summary>
        /// Returns the status of a bit, on a byte.
        /// </summary>
        /// <param name="value">The byte to check.</param>
        /// <param name="bitNumber">The bit number (from 1 to 8). No checks on the value.</param>
        /// <returns>True if the bit is set to 1.</returns>
        /// <see href="https://stackoverflow.com/questions/4854207/get-a-specific-bit-from-byte"></see>
        internal static bool IsBitSet(this byte value, int bitNumber) =>
            (value & (1 << bitNumber - 1)) != 0;

        internal static string ToHexString(this IReadOnlyList<byte> value) => value.ToArray().ToHexString();

        /// <summary>
        /// Text taken from the data, for an error message: at most 40 characters, and only printable
        /// ASCII. The data is not trusted: it must not make a message of any size, nor put line
        /// breaks or control characters into a log.
        /// </summary>
        internal static string ForMessage(this string text)
        {
            const int Max = 40;
            var sb = new StringBuilder(Math.Min(text.Length, Max) + 32);
            sb.Append('"');
            for (int i = 0; i < text.Length && i < Max; i++)
            {
                char c = text[i];
                sb.Append(c >= 0x20 && c <= 0x7E && c != '"' ? c : '?');
            }
            sb.Append('"');
            if (text.Length > Max)
            {
                sb.Append("... (").Append(text.Length).Append(" characters)");
            }
            return sb.ToString();
        }

        /// <summary>
        /// A text that came from outside, as an error message holds it: its first 64 characters, then
        /// "..." if there are more (63, when the 64th is the first half of a surrogate pair). A message
        /// is never as long as the data that caused it.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="max">The characters kept: 64, or more for a message written by the framework.</param>
        internal static string Shortened(this string text, int max = 64)
        {
            if (text.Length <= max)
            {
                return text;
            }
            int length = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
            return text.Substring(0, length) + "...";
        }

        internal static string ToHexString(this byte[]? value)
        {
            if (value == null) return "NULL";
            var ret = new StringBuilder(value.Length * 3);

            foreach (var v in value)
            {
                if (ret.Length > 0) ret.Append(' ');
                ret.Append($"{v:X2}");
            }

            return $"{ret}";
        }
    }
}
