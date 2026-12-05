/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
namespace MiniBer.Explorer
{
    /// <summary>
    /// What the program shows when it starts: a small module and a value of it.
    /// </summary>
    public static class Sample
    {
        public const string ModuleName = "Demo.asn";

        public const string TypeName = "Demo.Signed";

        public const string Module = @"Demo DEFINITIONS ::= BEGIN

    ALGORITHM ::= CLASS {
        &id    OBJECT IDENTIFIER UNIQUE,
        &Type  OPTIONAL
    } WITH SYNTAX { [PARAMS &Type] ID &id }

    sha256WithRSAEncryption ALGORITHM ::= { PARAMS NULL ID { 1 2 840 113549 1 1 11 } }

    Algorithms ALGORITHM ::= { sha256WithRSAEncryption, ... }

    Signed ::= SEQUENCE {
        version    INTEGER { v1(0), v3(2) },
        algorithm  SEQUENCE {
            id          ALGORITHM.&id({Algorithms}),
            parameters  ALGORITHM.&Type({Algorithms}{@.id}) OPTIONAL
        },
        issued     UTCTime,
        subject    UTF8String (SIZE (1..64)),
        flags      BIT STRING { digitalSignature(0), keyEncipherment(2) }
    }

END";

        // DER: version v3, sha256WithRSAEncryption with NULL parameters, 2026-12-06 12:00:00Z,
        // "MiniBer demo", digitalSignature and keyEncipherment.
        public const string Hex =
            "30 33 02 01 02 30 0D 06 09 2A 86 48 86 F7 0D 01 01 0B 05 00 " +
            "17 0D 32 36 31 32 30 36 31 32 30 30 30 30 5A " +
            "0C 0C 4D 69 6E 69 42 65 72 20 64 65 6D 6F 03 02 05 A0";
    }
}
