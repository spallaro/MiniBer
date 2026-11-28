/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer.Schema
{
    /// <summary>
    /// An error in ASN.1 module text: syntax errors, unknown references, invalid values.
    /// </summary>
    [Serializable]
    public class Asn1SchemaException : Exception
    {
        public Asn1SchemaException(string message, string? moduleName, int line, int column) :
            base(Format(message, moduleName, line, column))
        {
            ModuleName = moduleName;
            Line = line;
            Column = column;
        }

        /// <summary>
        /// The module where the error is, if known.
        /// </summary>
        public string? ModuleName { get; }

        /// <summary>
        /// Line of the error (1 = first line of the text).
        /// </summary>
        public int Line { get; }

        /// <summary>
        /// Column of the error (1 = first character of the line).
        /// </summary>
        public int Column { get; }

        private static string Format(string message, string? moduleName, int line, int column) =>
            moduleName == null
                ? $"{message} (line {line}, column {column})"
                : $"{message} (module {moduleName}, line {line}, column {column})";
    }
}
