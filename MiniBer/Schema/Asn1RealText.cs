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
    /// A REAL as text, for JSON and XML: the same on every framework. double.ToString("R") is not:
    /// .NET Framework writes other digits than .NET (Core) 3.0 and later, and for some numbers digits
    /// that don't give the number back.
    /// </summary>
    internal static class Asn1RealText
    {
        /// <summary>
        /// The shortest digits that give the number back, with an exponent ("1E+20", "1E-05") from
        /// 17 digits before the point and from 4 zeros after it.
        /// </summary>
        /// <param name="value">A finite number.</param>
        public static string Of(double value)
        {
            if (value == 0)
            {
                return "0";
            }
            string digits = ShortestDigits(value, out int exponent);
            var text = new StringBuilder();
            if (value < 0)
            {
                text.Append('-');
            }
            if (exponent >= 17 || exponent < -4)
            {
                text.Append(digits[0]);
                if (digits.Length > 1)
                {
                    text.Append('.').Append(digits, 1, digits.Length - 1);
                }
                text.Append(exponent < 0 ? "E-" : "E+").Append(Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture));
            }
            else if (exponent < 0)
            {
                text.Append("0.").Append('0', -exponent - 1).Append(digits);
            }
            else if (digits.Length <= exponent + 1)
            {
                text.Append(digits).Append('0', exponent + 1 - digits.Length);
            }
            else
            {
                text.Append(digits, 0, exponent + 1).Append('.').Append(digits, exponent + 1, digits.Length - exponent - 1);
            }
            return text.ToString();
        }

        /// <summary>
        /// The digits of the shortest decimal number that is nearer to the value than to any other
        /// double, as d.ddd × 10^exponent (Steele and White; Burger and Dybvig, "Printing Floating-Point
        /// Numbers Quickly and Accurately", 1996), with exact arithmetic.
        /// </summary>
        private static string ShortestDigits(double value, out int exponent)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            int biased = (int)((bits >> 52) & 0x7FF);
            long fraction = bits & 0xFFFFFFFFFFFFFL;
            // value = mantissa × 2^power
            long mantissa = biased == 0 ? fraction : fraction | (1L << 52);
            int power = biased == 0 ? -1074 : biased - 1075;
            // The doubles next to this one are at the same distance on both sides, unless this is the
            // first of its exponent: the one below is then at half the distance.
            bool nearerBelow = fraction == 0 && biased > 1;
            // A number halfway to the next double is read as this one if the mantissa is even.
            bool even = (mantissa & 1) == 0;

            // value = r / s; the numbers that are read as this double go from (r - below) / s to (r + above) / s.
            BigInteger r, s, above, below;
            int shift = nearerBelow ? 2 : 1;
            if (power >= 0)
            {
                below = BigInteger.One << power;
                above = nearerBelow ? below << 1 : below;
                r = new BigInteger(mantissa) << (power + shift);
                s = BigInteger.One << shift;
            }
            else
            {
                below = BigInteger.One;
                above = nearerBelow ? 2 : 1;
                r = new BigInteger(mantissa) << shift;
                s = BigInteger.One << (shift - power);
            }

            // The power of ten: 0.1 <= (r + above) / s < 1 (or <= 1, if that end is not of this double).
            int scale = 0;
            while (Reaches(r + above, s, even))
            {
                s *= 10;
                scale++;
            }
            while (!Reaches((r + above) * 10, s, even))
            {
                r *= 10;
                above *= 10;
                below *= 10;
                scale--;
            }
            exponent = scale - 1;

            var digits = new StringBuilder(17);
            while (true)
            {
                r *= 10;
                above *= 10;
                below *= 10;
                int digit = (int)BigInteger.DivRem(r, s, out r);
                bool low = even ? r <= below : r < below;
                bool high = Reaches(r + above, s, even);
                if (low || high)
                {
                    // The last digit: the nearer of the two, and the even one if they are as near.
                    int half = (r * 2).CompareTo(s);
                    bool up = high && (!low || half > 0 || (half == 0 && digit % 2 == 1));
                    digits.Append((char)('0' + digit + (up ? 1 : 0)));
                    return digits.ToString();
                }
                digits.Append((char)('0' + digit));
            }
        }

        private static bool Reaches(BigInteger number, BigInteger limit, bool inclusive) =>
            inclusive ? number >= limit : number > limit;

        /// <summary>A text longer than this is left to the framework.</summary>
        private const int MaxExactLength = 400;

        /// <summary>
        /// The double nearest to a decimal number, with exact arithmetic. double.Parse of .NET Framework
        /// gives the one next to it for some numbers; from .NET Core 3.0 it gives this one.
        /// </summary>
        /// <param name="text">A number that double.TryParse has read with NumberStyles.Float.</param>
        /// <param name="parsed">What it gave: returned when the text is not one to read here.</param>
        public static double Read(string text, double parsed)
        {
            text = text.Trim();
            if (text.Length > MaxExactLength || double.IsNaN(parsed) || double.IsInfinity(parsed))
            {
                return parsed;
            }
            int at = 0;
            bool negative = text[0] == '-';
            if (text[0] is '-' or '+')
            {
                at++;
            }
            var digits = new StringBuilder();
            int exponent = 0;
            bool afterPoint = false;
            for (; at < text.Length && text[at] is not ('E' or 'e'); at++)
            {
                if (text[at] == '.')
                {
                    afterPoint = true;
                }
                else if (text[at] is >= '0' and <= '9')
                {
                    digits.Append(text[at]);
                    if (afterPoint) exponent--;
                }
                else
                {
                    return parsed;
                }
            }
            if (at < text.Length)
            {
                // More digits than these are of a number too large or too small to be a double.
                string written = text.Substring(at + 1);
                if (written.Length > 6 || !int.TryParse(written, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int given))
                {
                    return parsed;
                }
                exponent += given;
            }
            var number = digits.Length == 0 ? BigInteger.Zero : BigInteger.Parse(digits.ToString(), CultureInfo.InvariantCulture);
            if (number.IsZero)
            {
                return negative ? -0.0 : 0.0;
            }
            if (exponent > MaxExactLength || exponent < -2 * MaxExactLength)
            {
                return parsed;
            }
            double value = Nearest(
                exponent > 0 ? number * BigInteger.Pow(10, exponent) : number,
                exponent < 0 ? BigInteger.Pow(10, -exponent) : BigInteger.One);
            return negative ? -value : value;
        }

        /// <summary>The double nearest to a fraction, the one with an even mantissa if two are as near.</summary>
        private static double Nearest(BigInteger numerator, BigInteger denominator)
        {
            // numerator / denominator = mantissa × 2^power, with a mantissa of 53 bits, or fewer at the least power.
            int power = Math.Max(BitLength(numerator) - BitLength(denominator) - 53, -1074);
            BigInteger mantissa, rest, unit;
            while (true)
            {
                unit = power > 0 ? denominator << power : denominator;
                mantissa = BigInteger.DivRem(power < 0 ? numerator << -power : numerator, unit, out rest);
                if (mantissa >> 53 != 0) power++;
                else if (mantissa >> 52 == 0 && power > -1074) power--;
                else break;
            }
            int half = (rest * 2).CompareTo(unit);
            long bits = (long)mantissa;
            if (half > 0 || (half == 0 && (bits & 1) == 1))
            {
                bits++;
                if (bits == 1L << 53)
                {
                    bits >>= 1;
                    power++;
                }
            }
            if (power > 971)
            {
                return double.PositiveInfinity;
            }
            // A mantissa of fewer than 53 bits is of a number without the hidden bit: its exponent field is zero.
            return BitConverter.Int64BitsToDouble(bits >> 52 == 0 ? bits : ((long)(power + 1075) << 52) | (bits & 0xFFFFFFFFFFFFFL));
        }

        private static int BitLength(BigInteger number)
        {
            byte[] bytes = number.ToByteArray();
            int top = bytes.Length - 1;
            while (top > 0 && bytes[top] == 0) top--;
            int bits = top * 8;
            for (int b = bytes[top]; b != 0; b >>= 1) bits++;
            return bits;
        }
    }
}
