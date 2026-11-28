/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    /// <summary>
    /// An ASN.1 tag: class and number.
    /// </summary>
    /// <remarks>
    /// The primitive/constructed bit is part of the encoding, not of the tag: see Node.ContentType.
    /// </remarks>
    public readonly struct Tag : IEquatable<Tag>
    {
        /// <summary>
        /// Class of the tag.
        /// </summary>
        public Classes Class { get; }

        /// <summary>
        /// Number of the tag.
        /// </summary>
        public int Number { get; }

        public Tag(Classes tagClass, int number)
        {
            if (number < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(number), "Tag number can't be negative.");
            }
            Class = tagClass;
            Number = number;
        }

        /// <summary>
        /// A tag of the universal class.
        /// </summary>
        public static Tag Universal(UniversalTypes type) => new(Classes.Universal, (int)type);

        /// <summary>
        /// A tag of the application class.
        /// </summary>
        public static Tag Application(int number) => new(Classes.Application, number);

        /// <summary>
        /// A tag of the context-specific class, written [number] in ASN.1.
        /// </summary>
        public static Tag Context(int number) => new(Classes.ContextSpecific, number);

        /// <summary>
        /// A tag of the private class.
        /// </summary>
        public static Tag Private(int number) => new(Classes.Private, number);

        public static readonly Tag Boolean = Universal(UniversalTypes.Boolean);
        public static readonly Tag Integer = Universal(UniversalTypes.Integer);
        public static readonly Tag BitString = Universal(UniversalTypes.BitString);
        public static readonly Tag OctetString = Universal(UniversalTypes.OctetString);
        public static readonly Tag Null = Universal(UniversalTypes.Null);
        public static readonly Tag ObjectIdentifier = Universal(UniversalTypes.ObjectIdentifier);
        public static readonly Tag Enumerated = Universal(UniversalTypes.Enumerated);
        public static readonly Tag Utf8String = Universal(UniversalTypes.Utf8String);
        public static readonly Tag Sequence = Universal(UniversalTypes.Sequence);
        public static readonly Tag Set = Universal(UniversalTypes.Set);
        public static readonly Tag PrintableString = Universal(UniversalTypes.PrintableString);
        public static readonly Tag IA5String = Universal(UniversalTypes.IA5String);
        public static readonly Tag UtcTime = Universal(UniversalTypes.UtcTime);
        public static readonly Tag GeneralizedTime = Universal(UniversalTypes.GeneralizedTime);
        public static readonly Tag BmpString = Universal(UniversalTypes.BmpString);

        public bool Equals(Tag other) => Class == other.Class && Number == other.Number;

        public override bool Equals(object? obj) => obj is Tag other && Equals(other);

        public override int GetHashCode() => ((int)Class << 29) ^ Number;

        public static bool operator ==(Tag left, Tag right) => left.Equals(right);

        public static bool operator !=(Tag left, Tag right) => !left.Equals(right);

        /// <summary>
        /// ASN.1 notation, e.g. "[UNIVERSAL 16]", "[APPLICATION 1]", "[3]", "[PRIVATE 2]".
        /// </summary>
        public override string ToString() => Class switch
        {
            Classes.Universal => $"[UNIVERSAL {Number}]",
            Classes.Application => $"[APPLICATION {Number}]",
            Classes.ContextSpecific => $"[{Number}]",
            _ => $"[PRIVATE {Number}]",
        };
    }
}
