/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.Globalization;
using System.Numerics;

namespace MiniBer
{
    /// <summary>
    /// REAL values (X.690 8.5).
    /// </summary>
    public partial class Node
    {
        /// <summary>
        /// Reads a REAL: the binary encodings in base 2, 8 and 16, the decimal ones (ISO 6093 NR1,
        /// NR2 and NR3) and the special values (infinities, NaN, minus zero).
        /// </summary>
        /// <remarks>
        /// The result is a double: values with more precision or range than a double are rounded,
        /// to zero or to infinity at the extremes.
        /// </remarks>
        public double ReadReal()
        {
            var c = PrimitiveContents("REAL");
            if (c.Length == 0)
            {
                return 0.0; // 8.5.2: plus zero
            }

            byte first = c[0];
            if ((first & 0x80) != 0)
            {
                return BinaryReal(c);
            }
            if ((first & 0x40) != 0)
            {
                // 8.5.9: special values, in one octet.
                if (c.Length != 1)
                {
                    throw Error("a special REAL value must have 1 content octet");
                }
                switch (first)
                {
                    case 0x40: return double.PositiveInfinity;
                    case 0x41: return double.NegativeInfinity;
                    case 0x42: return double.NaN;
                    case 0x43: return -0.0;
                    default: throw Error($"invalid special REAL value 0x{first:X2}");
                }
            }

            // 8.5.8: decimal, a character string after the first octet (1, 2 or 3: the ISO 6093 form).
            if (first < 1 || first > 3)
            {
                throw Error($"invalid decimal REAL form 0x{first:X2}");
            }
            var chars = new char[c.Length - 1];
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = (char)c[i + 1];
            }
            // ISO 6093 allows a comma as the decimal mark, and leading spaces.
            var text = new string(chars).TrimStart(' ').Replace(',', '.');
            const NumberStyles Style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
            if (text.Length > 400 || !IsIso6093(text) ||
                !double.TryParse(text, Style, CultureInfo.InvariantCulture, out double value))
            {
                throw Error("invalid decimal REAL value");
            }
            return value;
        }

        /// <summary>
        /// ISO 6093 NR1, NR2 and NR3, after the leading spaces and with "." as the decimal mark:
        /// [sign] digits [ "." [digits] ] or [sign] "." digits, then [ "E" [sign] digits ]. Nothing
        /// else is a number here: not the names of the infinities or of NaN, which the framework reads.
        /// </summary>
        private static bool IsIso6093(string text)
        {
            int pos = 0;
            if (pos < text.Length && text[pos] is '+' or '-') pos++;
            int whole = Digits(text, ref pos);
            int fraction = 0;
            if (pos < text.Length && text[pos] == '.')
            {
                pos++;
                fraction = Digits(text, ref pos);
            }
            if (whole + fraction == 0)
            {
                return false;
            }
            if (pos < text.Length && text[pos] is 'E' or 'e')
            {
                pos++;
                if (pos < text.Length && text[pos] is '+' or '-') pos++;
                if (Digits(text, ref pos) == 0)
                {
                    return false;
                }
            }
            return pos == text.Length;
        }

        private static int Digits(string text, ref int pos)
        {
            int start = pos;
            while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9') pos++;
            return pos - start;
        }

        /// <summary>
        /// 8.5.7: sign, base, scaling factor and exponent format in the first octet; then the
        /// exponent (two's complement) and the mantissa N (unsigned): S × N × 2^F × B^E.
        /// </summary>
        private double BinaryReal(byte[] c)
        {
            byte first = c[0];
            bool negative = (first & 0x40) != 0;
            int baseBits;
            switch ((first >> 4) & 0x03)
            {
                case 0: baseBits = 1; break; // base 2
                case 1: baseBits = 3; break; // base 8
                case 2: baseBits = 4; break; // base 16
                default: throw Error("reserved REAL base");
            }
            int scale = (first >> 2) & 0x03;

            int pos = 1;
            int exponentLength = (first & 0x03) + 1;
            if (exponentLength == 4)
            {
                if (c.Length < 2)
                {
                    throw Error("REAL ends before its exponent");
                }
                exponentLength = c[1];
                pos = 2;
                if (exponentLength == 0)
                {
                    throw Error("REAL exponent of no octets");
                }
            }
            if (c.Length < pos + exponentLength + 1)
            {
                throw Error("REAL ends before its mantissa");
            }

            // An exponent beyond these bounds gives zero or infinity whatever the mantissa
            // (which is limited by the size of the data): no need for more than a long.
            const long Limit = 1L << 40;
            long exponent = (c[pos] & 0x80) != 0 ? -1 : 0;
            for (int i = 0; i < exponentLength; i++)
            {
                exponent = (exponent << 8) | c[pos + i];
                if (exponent > Limit) exponent = Limit;
                if (exponent < -Limit) exponent = -Limit;
            }
            pos += exponentLength;

            // The mantissa, big-endian; only its 64 most significant bits matter for a double.
            int start = pos;
            while (start < c.Length - 1 && c[start] == 0) start++;
            ulong mantissa = 0;
            long dropped = 0;
            for (int i = start; i < c.Length; i++)
            {
                if (mantissa >> 56 == 0)
                {
                    mantissa = (mantissa << 8) | c[i];
                }
                else
                {
                    dropped += 8;
                }
            }
            if (mantissa == 0)
            {
                return negative ? -0.0 : 0.0;
            }

            long power = exponent * baseBits + scale + dropped;
            double value = ScaleByPowerOfTwo(mantissa, power);
            return negative ? -value : value;
        }

        private static double ScaleByPowerOfTwo(double value, long power)
        {
            // In steps, so that neither the intermediate value nor Math.Pow overflows early.
            if (power > 4000) return double.PositiveInfinity;
            if (power < -4000) return 0.0;
            while (power > 500)
            {
                value *= Math.Pow(2, 500);
                power -= 500;
            }
            while (power < -500)
            {
                value *= Math.Pow(2, -500);
                power += 500;
            }
            return value * Math.Pow(2, power);
        }

        /// <summary>
        /// REAL, in the form DER and CER require (X.690 11.3): base 2, with an odd mantissa and the
        /// exponent in the fewest octets; zero has no contents, infinities, NaN and minus zero have
        /// their special octet.
        /// </summary>
        public static Node Real(double value)
        {
            var tag = Tag.Universal(UniversalTypes.Real);
            if (double.IsNaN(value)) return Create(tag, [0x42]);
            if (double.IsPositiveInfinity(value)) return Create(tag, [0x40]);
            if (double.IsNegativeInfinity(value)) return Create(tag, [0x41]);

            long bits = BitConverter.DoubleToInt64Bits(value);
            bool negative = bits < 0;
            if (value == 0)
            {
                return Create(tag, negative ? [0x43] : []);
            }

            // IEEE 754: 1 sign bit, 11 exponent bits, 52 fraction bits.
            int biased = (int)((bits >> 52) & 0x7FF);
            ulong mantissa = (ulong)bits & 0xFFFFFFFFFFFFFUL;
            int exponent;
            if (biased == 0)
            {
                exponent = -1074; // subnormal
            }
            else
            {
                mantissa |= 1UL << 52;
                exponent = biased - 1075;
            }
            // 11.3.1: the mantissa is odd.
            while ((mantissa & 1) == 0)
            {
                mantissa >>= 1;
                exponent++;
            }

            byte[] exponentOctets = IntegerContents(new BigInteger(exponent)); // two's complement, minimal: 1 or 2 octets
            var contents = new List<byte>(12)
            {
                (byte)(0x80 | (negative ? 0x40 : 0) | (exponentOctets.Length - 1)),
            };
            contents.AddRange(exponentOctets);
            int mantissaOctets = 0;
            for (ulong m = mantissa; m != 0; m >>= 8) mantissaOctets++;
            for (int i = mantissaOctets - 1; i >= 0; i--)
            {
                contents.Add((byte)(mantissa >> (8 * i)));
            }
            return Create(tag, [.. contents]);
        }
    }
}
