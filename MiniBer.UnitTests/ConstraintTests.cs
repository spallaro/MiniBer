using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// DecodeOptions.CheckConstraints with the constraints of X.680 49 to 51: permitted alphabets, inner
    /// subtyping, contained subtypes, set arithmetic, extensibility; and the same check when encoding.
    /// </summary>
    [TestClass]
    public sealed class ConstraintTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static readonly Lazy<Asn1Schema> Schema = new(() => Asn1Schema.Parse(@"
            C DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                Upper ::= PrintableString (FROM (""A"" .. ""Z""))
                Code ::= PrintableString (FROM (""A"" .. ""Z"" | ""0"" .. ""9"" | ""-""))
                Vowels ::= IA5String (FROM (""AEIOU""))
                Plate ::= PrintableString (SIZE (2..4) ^ FROM (""A"" .. ""Z""))
                Either ::= IA5String (""yes"" | ""no"")
                NotZero ::= INTEGER (ALL EXCEPT 0)
                Teens ::= INTEGER (10..19 EXCEPT 13)
                Open ::= INTEGER (0 <.. 10)
                Nested ::= INTEGER ((1..5) | (20..25))
                Small ::= INTEGER (1..10)
                AlsoSmall ::= INTEGER (Small)
                SmallOrBig ::= INTEGER (INCLUDES Small | 100..MAX)
                Flag ::= BOOLEAN (TRUE)
                Shorts ::= SEQUENCE OF UTF8String (SIZE (1..3))
                Positives ::= SEQUENCE (SIZE (1..2)) OF INTEGER (1..MAX)
                Numbers ::= SEQUENCE OF INTEGER
                Limited ::= Numbers (WITH COMPONENT (0..9))
                Person ::= SEQUENCE { name UTF8String, age INTEGER OPTIONAL, email IA5String OPTIONAL }
                Adult ::= Person (WITH COMPONENTS { ..., age (18..MAX) PRESENT })
                Anonymous ::= Person (WITH COMPONENTS { name, age })
                NoEmail ::= Person (WITH COMPONENTS { ..., email ABSENT })
                Pay ::= CHOICE { card OCTET STRING, cash NULL }
                CashOnly ::= Pay (WITH COMPONENTS { cash PRESENT })
                Later ::= IA5String (FROM (""0"" .. ""9""), ...)
                Custom ::= OCTET STRING (CONSTRAINED BY { -- anything -- })
                Wrapped ::= OCTET STRING (CONTAINING Small)
                Matching ::= UTF8String (PATTERN ""[a-z]+"")
                top INTEGER ::= 7
                UpTo ::= INTEGER (MIN..top)
            END"));

        private static byte[] Encode(string type, object? value) => Schema.Value.Encode(type, value);

        private static Dictionary<string, object?> Person(string name, int? age = null, string? email = null)
        {
            var person = new Dictionary<string, object?> { ["name"] = name };
            if (age != null) person["age"] = age;
            if (email != null) person["email"] = email;
            return person;
        }

        private static void Accepted(string type, object? value) =>
            Assert.AreEqual(type, Schema.Value.Decode(Encode(type, value), type, DecodeOptions.CheckConstraints).Name);

        private static string Rejected(string type, object? value)
        {
            var data = Encode(type, value);
            Schema.Value.Decode(data, type); // only with the option
            var ex = Assert.ThrowsException<Asn1ParseException>(() => Schema.Value.Decode(data, type, DecodeOptions.CheckConstraints));
            StringAssert.Contains(ex.Message, "is not allowed by the constraint");
            return ex.Message;
        }

        [TestMethod]
        public void PermittedAlphabet()
        {
            Accepted("Upper", "ABC");
            Accepted("Upper", "");
            StringAssert.Contains(Rejected("Upper", "ABc"), "the character 'c'");

            Accepted("Code", "AB-12");
            StringAssert.Contains(Rejected("Code", "AB 12"), "the character ' '");

            // A string in FROM is the set of its characters.
            Accepted("Vowels", "AEIOUUA");
            Rejected("Vowels", "AEB");
        }

        [TestMethod]
        public void Intersection_SizeAndAlphabet()
        {
            Accepted("Plate", "AB");
            StringAssert.Contains(Rejected("Plate", "A"), "the size 1");
            StringAssert.Contains(Rejected("Plate", "ABCDE"), "the size 5");
            StringAssert.Contains(Rejected("Plate", "A1"), "the character '1'");
        }

        [TestMethod]
        public void SingleValues_OfStringsAndBooleans()
        {
            Accepted("Either", "yes");
            Accepted("Either", "no");
            Rejected("Either", "maybe");

            Accepted("Flag", true);
            Rejected("Flag", false);
        }

        [TestMethod]
        public void SetArithmetic_OpenBounds_Parentheses()
        {
            Accepted("NotZero", 5);
            Accepted("NotZero", -5);
            Rejected("NotZero", 0);

            Accepted("Teens", 12);
            Rejected("Teens", 13);
            Rejected("Teens", 20);

            Accepted("Open", 1);  // 0 <.. 10: above 0
            Accepted("Open", 10);
            Rejected("Open", 0);

            Accepted("Nested", 3);
            Accepted("Nested", 22);
            Rejected("Nested", 10);

            Accepted("UpTo", -1000);
            Accepted("UpTo", 7);
            Rejected("UpTo", 8);
        }

        [TestMethod]
        public void ContainedSubtypes()
        {
            Accepted("AlsoSmall", 10);
            Rejected("AlsoSmall", 11);

            Accepted("SmallOrBig", 5);
            Accepted("SmallOrBig", 500);
            Rejected("SmallOrBig", 50);
        }

        [TestMethod]
        public void Lists_SizeAndElements()
        {
            Accepted("Shorts", Arr.Of("a", "abc"));
            StringAssert.Contains(Rejected("Shorts", Arr.Of("a", "abcd")), "Shorts[1]");

            Accepted("Positives", Arr.Of(1, 2));
            StringAssert.Contains(Rejected("Positives", Arr.Of(1, 2, 3)), "the size 3");
            StringAssert.Contains(Rejected("Positives", Arr.Of(0)), "Positives[0]");

            Accepted("Limited", Arr.Of(0, 9));
            Rejected("Limited", Arr.Of(0, 10));
        }

        [TestMethod]
        public void InnerSubtyping_OfSequences()
        {
            // Partial ("..."): only what is listed is constrained.
            Accepted("Adult", Person("Anna", 30, "a@b.c"));
            StringAssert.Contains(Rejected("Adult", Person("Anna")), "the absence of age");
            StringAssert.Contains(Rejected("Adult", Person("Anna", 17)), "the value of age");

            // Full: what is listed is present, what is not listed is absent.
            Accepted("Anonymous", Person("Anna", 30));
            StringAssert.Contains(Rejected("Anonymous", Person("Anna", 30, "a@b.c")), "the presence of email");
            Rejected("Anonymous", Person("Anna"));

            Accepted("NoEmail", Person("Anna", 30));
            Rejected("NoEmail", Person("Anna", null, "a@b.c"));
        }

        [TestMethod]
        public void InnerSubtyping_OfChoices()
        {
            Accepted("CashOnly", new Asn1Choice("cash", Asn1Null.Value));
            Rejected("CashOnly", new Asn1Choice("card", new byte[] { 1 }));
        }

        [TestMethod]
        public void WhatCannotBeDecided_IsNeverAReasonToReject()
        {
            Accepted("Later", "12");
            Accepted("Later", "ab");        // extensible: may be a value of a later version
            Accepted("Custom", new byte[] { 1, 2, 3 });
            Accepted("Wrapped", new byte[] { 0x02, 0x01, 0x05 });
            Accepted("Matching", "ABC");    // patterns are not evaluated
        }

        [TestMethod]
        public void NamedNumbers_InConstraints()
        {
            var schema = Asn1Schema.Parse(@"M DEFINITIONS ::= BEGIN
                Level ::= INTEGER { low(0), mid(5), high(9) }
                Edges ::= Level (low | high)
                Middle ::= INTEGER { low(0), mid(5), high(9) } (low<..<high)
                Within ::= Level (low..mid)
                Above ::= Level (mid..MAX)
                Color ::= ENUMERATED { red(0), green(1), blue(2) }
                Warm ::= Color (red | green)
                NotRed ::= Color (ALL EXCEPT red)
                Sets Level ::= { low | mid }
                mid INTEGER ::= 7
                Shadow ::= Level (mid)
                Plain ::= INTEGER (mid)
                Person ::= SEQUENCE { level Level (low..mid), color Color (blue) OPTIONAL }
            END");

            void Accepted(string type, byte[] data) => schema.Decode(data, type, DecodeOptions.CheckConstraints);
            void Rejected(string type, byte[] data)
            {
                schema.Decode(data, type); // only with the option
                Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(data, type, DecodeOptions.CheckConstraints), type);
            }

            Accepted("Edges", Hex("02 01 00"));
            Accepted("Edges", Hex("02 01 09"));
            Rejected("Edges", Hex("02 01 05"));
            Accepted("Middle", Hex("02 01 05"));
            Rejected("Middle", Hex("02 01 00")); // the bounds are left out
            Rejected("Middle", Hex("02 01 09"));
            Accepted("Within", Hex("02 01 05"));
            Rejected("Within", Hex("02 01 06"));
            Accepted("Above", Hex("02 01 63"));
            Rejected("Above", Hex("02 01 04"));

            // The items of an ENUMERATED.
            Accepted("Warm", Hex("0A 01 01"));
            Rejected("Warm", Hex("0A 01 02"));
            Accepted("NotRed", Hex("0A 01 02"));
            Rejected("NotRed", Hex("0A 01 00"));

            // A set of values of a type with named numbers.
            Accepted("Sets", Hex("02 01 05"));
            Rejected("Sets", Hex("02 01 09"));

            // The named number of the type comes before a value of the module with the same name.
            Accepted("Shadow", Hex("02 01 05"));
            Rejected("Shadow", Hex("02 01 07"));
            Accepted("Plain", Hex("02 01 07"));
            Rejected("Plain", Hex("02 01 05"));

            // On the components of a SEQUENCE.
            Accepted("Person", Hex("30 06 02 01 05 0A 01 02"));
            Rejected("Person", Hex("30 03 02 01 09"));
            Rejected("Person", Hex("30 06 02 01 00 0A 01 00"));

            // The range is also what strict decoding checks (X.680 51.4).
            Assert.AreEqual(0, schema.GetType("Within").RangeMinimum);
            Assert.AreEqual(5, schema.GetType("Within").RangeMaximum);
            Assert.ThrowsException<Asn1ParseException>(() => schema.Decode(Hex("02 01 06"), "Within", DecodeOptions.RequireDer));
        }

        [TestMethod]
        public void MalformedOrUnknownConstraintText_IsNotInterpreted()
        {
            // Value references that are not INTEGERs, types that don't exist: accepted, not an error.
            var schema = Asn1Schema.Parse(@"M DEFINITIONS ::= BEGIN
                A ::= INTEGER (1..limit)
                B ::= INTEGER (Missing)
                limit OBJECT IDENTIFIER ::= { 1 2 }
            END");

            Assert.AreEqual(99, schema.Decode(Hex("02 01 63"), "A", DecodeOptions.CheckConstraints).Int32);
            Assert.AreEqual(99, schema.Decode(Hex("02 01 63"), "B", DecodeOptions.CheckConstraints).Int32);
        }

        [TestMethod]
        public void RealModules_DecodeWithConstraints()
        {
            // The RFC modules are full of constraints: a valid certificate satisfies them.
            var rfc = Asn1Schema.Parse(Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn")
                .OrderBy(f => f)
                .Select(File.ReadAllText));

            var certificate = rfc.Decode(TestCertificates.SelfSignedDer(), "PKIX1Explicit88.Certificate",
                DecodeOptions.RequireDer | DecodeOptions.CheckConstraints);
            Assert.AreEqual(2, certificate.Get("tbsCertificate.version")!.Int32);
        }

        // ---------------------------------------------------------------
        // The same check when encoding.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Encode_WithCheckConstraints()
        {
            var schema = Schema.Value;

            CollectionAssert.AreEqual(schema.Encode("Small", 5), schema.Encode("Small", 5, EncodingRules.Der, checkConstraints: true));
            CollectionAssert.AreEqual(schema.Encode("Small", 50), schema.Encode("Small", 50, EncodingRules.Der, checkConstraints: false));

            var value = Assert.ThrowsException<ArgumentException>(() => schema.Encode("Small", 50, EncodingRules.Der, checkConstraints: true));
            StringAssert.Contains(value.Message, "Small: the INTEGER is not allowed by the constraint (1..10).");

            var inner = Assert.ThrowsException<ArgumentException>(() =>
                schema.Encode(schema.GetType("Adult"), Person("Anna", 17), EncodingRules.Cer, checkConstraints: true));
            StringAssert.Contains(inner.Message, "Adult: the value of age is not allowed by the constraint");

            Assert.AreEqual(4, schema.Encode("Plate", "AB", EncodingRules.Der, checkConstraints: true).Length);
            Assert.ThrowsException<ArgumentException>(() => schema.Encode("Plate", "ab", EncodingRules.Der, checkConstraints: true));
        }
    }
}
