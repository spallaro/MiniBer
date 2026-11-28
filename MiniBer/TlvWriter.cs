/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// Builds identifier and length octets (X.690 8.1.2 and 8.1.3).
    /// </summary>
    internal static class TlvWriter
    {
        /// <summary>
        /// Identifier octets of a tag, in the shortest form (8.1.2).
        /// </summary>
        internal static byte[] Identifier(Classes tagClass, int tagNumber, bool constructed)
        {
            byte first = (byte)(((int)tagClass << 6) | (constructed ? 0b00100000 : 0));
            if (tagNumber < 0b00011111)
            {
                return [(byte)(first | tagNumber)];
            }

            // 8.1.2.4: 0x1F, then the number in base 128, bit 8 set on all but the last octet.
            int groups = 1;
            for (int n = tagNumber >> 7; n > 0; n >>= 7) groups++;
            var ret = new byte[1 + groups];
            ret[0] = (byte)(first | 0b00011111);
            for (int i = groups; i >= 1; i--)
            {
                ret[i] = (byte)((tagNumber & 0x7F) | (i == groups ? 0 : 0x80));
                tagNumber >>= 7;
            }
            return ret;
        }

        /// <summary>
        /// Definite length octets, in the shortest form (8.1.3.4 and 8.1.3.5).
        /// </summary>
        internal static byte[] Length(int length)
        {
            if (length < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }
            if (length < 0x80)
            {
                return [(byte)length];
            }
            int count = 0;
            for (int n = length; n > 0; n >>= 8) count++;
            var ret = new byte[1 + count];
            ret[0] = (byte)(0x80 | count);
            for (int i = count; i >= 1; i--)
            {
                ret[i] = (byte)length;
                length >>= 8;
            }
            return ret;
        }

        /// <summary>
        /// The value of definite length octets, or -1 if they are not a valid definite length.
        /// </summary>
        internal static long DefiniteLengthValue(IReadOnlyList<byte>? octets)
        {
            if (octets == null || octets.Count == 0)
            {
                return -1;
            }
            byte first = octets[0];
            if (first < 0x80)
            {
                return octets.Count == 1 ? first : -1;
            }
            if (first == 0x80 || first == 0xFF || octets.Count != 1 + (first & 0x7F))
            {
                return -1;
            }
            long value = 0;
            for (int i = 1; i < octets.Count; i++)
            {
                value = (value << 8) | octets[i];
                if (value > int.MaxValue) return -1;
            }
            return value;
        }

        /// <summary>
        /// True if the identifier octets encode the given class, number and form.
        /// </summary>
        internal static bool IdentifierMatches(IReadOnlyList<byte>? octets, Classes tagClass, int tagNumber, bool constructed)
        {
            if (octets == null || octets.Count == 0)
            {
                return false;
            }
            byte first = octets[0];
            if ((Classes)(first >> 6) != tagClass ||
                ((first & 0b00100000) != 0) != constructed)
            {
                return false;
            }
            if ((first & 0b00011111) != 0b00011111)
            {
                return octets.Count == 1 && (first & 0b00011111) == tagNumber;
            }
            long number = 0;
            for (int i = 1; i < octets.Count; i++)
            {
                byte b = octets[i];
                number = (number << 7) | (uint)(b & 0x7F);
                if (number > int.MaxValue) return false;
                bool last = (b & 0x80) == 0;
                if (last != (i == octets.Count - 1)) return false;
            }
            return octets.Count > 1 && number == tagNumber;
        }
    }
}
