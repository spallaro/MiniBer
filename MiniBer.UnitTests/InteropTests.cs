using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// JSON and XML as another implementation writes them: the forms below are the ones the test suite
    /// of asn1tools (github.com/eerimoq/asn1tools) expects from its JER and XER codecs, for the same
    /// types and values. MiniBer must read them, and write the same thing up to white space.
    /// </summary>
    /// <remarks>
    /// Two differences are allowed by the standards and left as they are: a REAL is written here in the
    /// shortest form ("1.5", where asn1tools writes "1.5E0" in XML), and characters outside ASCII are
    /// written as they are, not as character references.
    /// </remarks>
    [TestClass]
    public sealed class InteropTests
    {
        private static readonly Lazy<Asn1Schema> Schema = new(() => Asn1Schema.Parse(@"
            I DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                Bits ::= BIT STRING
                Bits6 ::= BIT STRING (SIZE (6))
                Octets ::= OCTET STRING
                Real ::= REAL
                Oid ::= OBJECT IDENTIFIER
                Enum ::= ENUMERATED { a(1), b(3) }
                Utc ::= UTCTime
                Gen ::= GeneralizedTime
                Text ::= UTF8String
                Null ::= NULL
                Choice ::= CHOICE { a BOOLEAN, b INTEGER, c CHOICE { a INTEGER } }
                Ints ::= SEQUENCE OF INTEGER
                IntSet ::= SET OF INTEGER
                WithDefault ::= SEQUENCE { a INTEGER DEFAULT 5 }
                Nested ::= SEQUENCE { a SEQUENCE OF Nested OPTIONAL }
                Bools ::= SEQUENCE OF BOOLEAN
                Flag ::= BOOLEAN
                Flags ::= SEQUENCE OF Flag
                Nulls ::= SEQUENCE OF NULL
                NullField ::= SEQUENCE { a NULL }
                Enums ::= SEQUENCE OF ENUMERATED { one }
                Choices ::= SEQUENCE OF CHOICE { a BOOLEAN, b INTEGER }
                Records ::= SEQUENCE OF SEQUENCE { a INTEGER }
                Lists ::= SEQUENCE OF SEQUENCE OF NULL
                Sets ::= SEQUENCE OF SET OF NULL
                BitList ::= SEQUENCE OF BIT STRING
                OctetList ::= SEQUENCE OF OCTET STRING
                OidList ::= SEQUENCE OF OBJECT IDENTIFIER
                IntLists ::= SEQUENCE OF Ints
                Named ::= SEQUENCE OF a INTEGER
                NamedSet ::= SET OF a INTEGER
                Outer ::= SEQUENCE { a Inner }
                Inner ::= CHOICE { b Outer, c NULL }
            END"));

        private static string WithoutSpaces(string text) => text.Replace(" ", "");

        // ---------------------------------------------------------------
        // JSON Encoding Rules.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("Bits", "{\"value\": \"40\", \"length\": 4}")]
        [DataRow("Bits", "{\"value\": \"AB\", \"length\": 8}")]
        [DataRow("Bits6", "\"AC\"")]                       // a fixed size: the digits alone
        [DataRow("Octets", "\"0123456789ABCDEF\"")]        // upper case
        [DataRow("Real", "\"INF\"")]
        [DataRow("Real", "\"-INF\"")]
        [DataRow("Real", "\"NaN\"")]
        [DataRow("Oid", "\"1.2.3\"")]
        [DataRow("Enum", "\"a\"")]
        [DataRow("Enum", "\"b\"")]
        [DataRow("Utc", "\"121001230001Z\"")]
        [DataRow("Gen", "\"20001231235959.999\"")]
        [DataRow("Text", "\"\"")]
        [DataRow("Text", "\"bar\"")]
        [DataRow("Text", "\"aတc\"")]
        [DataRow("Null", "null")]
        [DataRow("Choice", "{\"a\": true}")]
        [DataRow("Choice", "{\"b\": 3}")]
        [DataRow("Ints", "[]")]
        [DataRow("Ints", "[1, 3]")]
        [DataRow("IntSet", "[1, 3]")]
        [DataRow("WithDefault", "{}")]                     // the DEFAULT is not written
        [DataRow("Nested", "{}")]
        [DataRow("Nested", "{\"a\": [{}]}")]
        [DataRow("Nested", "{\"a\": [{\"a\": []}]}")]
        public void Json_IsReadAndWrittenTheSame(string type, string theirs)
        {
            var schema = Schema.Value;

            var element = schema.FromJson(theirs, type);

            Assert.AreEqual(WithoutSpaces(theirs), schema.ToJson(element));
        }

        [TestMethod]
        public void Json_Values()
        {
            var schema = Schema.Value;

            Assert.AreEqual("0100", schema.FromJson("{\"value\": \"40\", \"length\": 4}", "Bits").Bits.ToString());
            Assert.AreEqual("101011", schema.FromJson("\"AC\"", "Bits6").Bits.ToString());
            Assert.AreEqual(5, schema.FromJson("{}", "WithDefault")["a"]!.Int32);
            Assert.AreEqual(1.0, schema.FromJson("1.0", "Real").Real);
            Assert.AreEqual(-2.0, schema.FromJson("-2.0", "Real").Real);
            Assert.IsTrue(double.IsNaN(schema.FromJson("\"NaN\"", "Real").Real));
            Assert.AreEqual(0.0, schema.FromJson("\"-0\"", "Real").Real);
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("\"c\"", "Enum"));
            Assert.ThrowsException<Asn1ParseException>(() => schema.FromJson("{\"c\": null}", "Ints"));
        }

        // ---------------------------------------------------------------
        // XML Encoding Rules.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("Bools", "<Bools><true /><false /></Bools>")]             // no element around a BOOLEAN
        [DataRow("Flags", "<Flags><true /></Flags>")]                      // nor around a type that is one
        [DataRow("Ints", "<Ints />")]
        [DataRow("Ints", "<Ints><INTEGER>1</INTEGER><INTEGER>4</INTEGER></Ints>")]
        [DataRow("IntLists", "<IntLists><Ints><INTEGER>5</INTEGER></Ints></IntLists>")] // named after the type
        [DataRow("Null", "<Null />")]
        [DataRow("Nulls", "<Nulls><NULL /><NULL /></Nulls>")]
        [DataRow("NullField", "<NullField><a /></NullField>")]
        [DataRow("Bits", "<Bits />")]
        [DataRow("Bits", "<Bits>00</Bits>")]
        [DataRow("Bits", "<Bits>0100</Bits>")]
        [DataRow("Bits", "<Bits>010000001</Bits>")]
        [DataRow("BitList", "<BitList><BIT_STRING>1</BIT_STRING></BitList>")]
        [DataRow("Octets", "<Octets />")]
        [DataRow("Octets", "<Octets>0123</Octets>")]
        [DataRow("OctetList", "<OctetList><OCTET_STRING>12</OCTET_STRING></OctetList>")]
        [DataRow("Oid", "<Oid>1.2.3</Oid>")]
        [DataRow("OidList", "<OidList><OBJECT_IDENTIFIER>1.2.30</OBJECT_IDENTIFIER></OidList>")]
        [DataRow("Enum", "<Enum><a /></Enum>")]
        [DataRow("Enums", "<Enums><one /></Enums>")]
        [DataRow("Choice", "<Choice><a><true /></a></Choice>")]
        [DataRow("Choice", "<Choice><b>1</b></Choice>")]
        [DataRow("Choice", "<Choice><c><a>534</a></c></Choice>")]
        [DataRow("Choices", "<Choices><a><true /></a><b>1</b></Choices>")]
        [DataRow("Records", "<Records><SEQUENCE><a>1</a></SEQUENCE></Records>")]
        [DataRow("Lists", "<Lists><SEQUENCE_OF><NULL /></SEQUENCE_OF><SEQUENCE_OF /></Lists>")]
        [DataRow("Sets", "<Sets><SET_OF><NULL /></SET_OF><SET_OF /></Sets>")]
        [DataRow("Named", "<Named><a>1</a><a>4</a></Named>")]               // named after the identifier
        [DataRow("NamedSet", "<NamedSet><a>1</a><a>4</a></NamedSet>")]
        [DataRow("Nested", "<Nested />")]
        [DataRow("Nested", "<Nested><a><Nested /></a></Nested>")]
        [DataRow("Nested", "<Nested><a><Nested><a /></Nested></a></Nested>")]
        [DataRow("WithDefault", "<WithDefault />")]
        [DataRow("Outer", "<Outer><a><b><a><c /></a></b></a></Outer>")]
        [DataRow("Text", "<Text />")]
        [DataRow("Text", "<Text>bar</Text>")]
        [DataRow("Utc", "<Utc>920622123421Z</Utc>")]
        [DataRow("Gen", "<Gen>199207221321.3Z</Gen>")]
        public void Xml_IsReadAndWrittenTheSame(string type, string theirs)
        {
            var schema = Schema.Value;

            var element = schema.FromXml(theirs, type);

            // The space before "/>" is theirs: the two forms are the same XML.
            Assert.AreEqual(theirs.Replace(" />", "/>"), schema.ToXml(element));
        }

        [TestMethod]
        [DataRow("<Real>1.0E0</Real>", 1.0)]
        [DataRow("<Real>1.0E1</Real>", 10.0)]
        [DataRow("<Real>-9.99E0</Real>", -9.99)]
        [DataRow("<Real>0.31E0</Real>", 0.31)]
        [DataRow("<Real>2.0E3</Real>", 2000.0)]
        public void Xml_RealNumbers_AreRead(string theirs, double expected)
        {
            Assert.AreEqual(expected, Schema.Value.FromXml(theirs, "Real").Real);
        }

        [TestMethod]
        public void Xml_Values()
        {
            var schema = Schema.Value;

            Assert.AreEqual("0100", schema.FromXml("<Bits>0100</Bits>", "Bits").Bits.ToString());
            Assert.AreEqual(5, schema.FromXml("<WithDefault />", "WithDefault")["a"]!.Int32);
            Assert.AreEqual("aတc", schema.FromXml("<Text>a&#4112;c</Text>", "Text").Text); // a character reference
            Assert.AreEqual("<Text>aတc</Text>", schema.ToXml("Text", "aတc"));          // written as it is
            Assert.AreEqual("c", schema.FromXml("<Outer><a><b><a><c /></a></b></a></Outer>", "Outer").Get("a.b.a")!.Choice);
        }
    }
}
