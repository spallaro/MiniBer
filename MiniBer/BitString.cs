/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// The value of a BIT STRING.
    /// </summary>
    /// <remarks>See X.690 8.6.</remarks>
    public sealed class BitString
    {
        public BitString(byte[] bytes, int unusedBits)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }
            if (unusedBits < 0 || unusedBits > 7 || (bytes.Length == 0 && unusedBits != 0))
            {
                throw new ArgumentOutOfRangeException(nameof(unusedBits));
            }
            Bytes = bytes;
            UnusedBits = unusedBits;
        }

        /// <summary>
        /// The bits, packed: the first bit is the most significant bit of Bytes[0].
        /// </summary>
        public byte[] Bytes { get; }

        /// <summary>
        /// Number of unused bits (0 to 7) at the end of the last byte.
        /// </summary>
        public int UnusedBits { get; }

        /// <summary>
        /// Number of bits.
        /// </summary>
        public int Length => Bytes.Length * 8 - UnusedBits;

        /// <summary>
        /// The bit at the given index (0 = first bit).
        /// </summary>
        public bool this[int index]
        {
            get
            {
                if (index < 0 || index >= Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }
                return (Bytes[index >> 3] & (0x80 >> (index & 7))) != 0;
            }
        }

        /// <summary>
        /// The bits as a string of '0' and '1'.
        /// </summary>
        public override string ToString()
        {
            var chars = new char[Length];
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = this[i] ? '1' : '0';
            }
            return new string(chars);
        }
    }
}
