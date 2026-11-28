/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer
{
    [Serializable]
    public class UnexpectedEndOfStreamException : Asn1ParseException
    {
        public UnexpectedEndOfStreamException() : 
            base("Unexpected end of stream.") { }
    }
}
