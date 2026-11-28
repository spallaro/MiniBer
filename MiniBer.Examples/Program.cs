namespace MiniBer.Examples
{
    internal class Program
    {
        static void Example01()
        {
            Console.WriteLine("Example 01");

            byte[] data = [
                0x30, 0x13,             // Sequence Root (19 bytes)
                0x02, 0x02, 0x03, 0xE8, // Integer 1000
                0x30, 0x0D,             // Sequence Nested (13 bytes)
                0x0C, 0x06,             // UTF8String (6 bytes)
                0x47, 0x65, 0x6D, 0x69, 0x6E, 0x69,
                0x04, 0x03,             // Octet String (3 bytes)
                0xAA, 0xBB, 0xCC
            ];

            MiniBer.Nodes nodes = MiniBer.Decoder.Decode(
                data: data);

            nodes.NodesLog();
        }

        private static void Example02()
        {
            Console.WriteLine("Example 02");

            byte[] data = [
                0x30, 0x2B, 0x0C, 0x0E, 0x43, 0x65, 0x6E,
                0x74, 0x72, 0x6F, 0x20, 0x53, 0x74, 0x6F,
                0x72, 0x69, 0x63, 0x6F, 0x30, 0x19, 0x0A,
                0x01, 0x01, 0x30, 0x14, 0x02, 0x01, 0x65,
                0x16, 0x06, 0x41, 0x43, 0x54, 0x49, 0x56,
                0x45, 0x30, 0x07, 0x18, 0x05, 0x32, 0x30,
                0x32, 0x36, 0x5A
            ];

            MiniBer.Nodes nodes = MiniBer.Decoder.Decode(
                data: data);

            nodes.NodesLog();
        }

        private static void Example03()
        {
            Console.WriteLine("Example 03: reading values");

            byte[] data = [
                0x30, 0x14,
                    0x06, 0x03, 0x55, 0x04, 0x03,                         // OBJECT IDENTIFIER 2.5.4.3
                    0x0C, 0x07, 0x4D, 0x69, 0x6E, 0x69, 0x42, 0x65, 0x72, // UTF8String "MiniBer"
                    0x80, 0x01, 0x05,                                     // [0] IMPLICIT INTEGER 5
                    0x01, 0x01, 0xFF                                      // BOOLEAN TRUE
            ];

            MiniBer.Nodes seq = MiniBer.Decoder.Decode(data)[0].Nodes!;

            Console.WriteLine($"─ OID:     {seq[0].ReadObjectIdentifier()}");
            Console.WriteLine($"─ String:  {seq[1].ReadString()}");
            Console.WriteLine($"─ Integer: {seq[2].ReadInt32()} (tag {seq[2].Tag})");
            Console.WriteLine($"─ Boolean: {seq[3].ReadBoolean()}");
        }

        private static void Example04()
        {
            Console.WriteLine("Example 04: building and encoding");

            // AlgorithmIdentifier { rsaEncryption, NULL }, plus an implicitly tagged integer.
            MiniBer.Node node = MiniBer.Node.Sequence(
                MiniBer.Node.Sequence(
                    MiniBer.Node.ObjectIdentifier("1.2.840.113549.1.1.1"),
                    MiniBer.Node.Null()),
                MiniBer.Node.Integer(5).Implicit(MiniBer.Tag.Context(0)));

            Console.WriteLine($"─ DER: {MiniBer.Encoder.Encode(node).ToHexString(true)}");
            Console.WriteLine($"─ CER: {MiniBer.Encoder.Encode(node, MiniBer.EncodingRules.Cer).ToHexString(true)}");
        }

        private static void Example05()
        {
            Console.WriteLine("Example 05: ASN.1 schema");

            var schema = MiniBer.Schema.Asn1Schema.Parse(@"
                Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                    Order ::= SEQUENCE {
                        id       INTEGER,
                        customer UTF8String,
                        express  BOOLEAN DEFAULT FALSE,
                        items    SEQUENCE OF Item
                    }
                    Item ::= SEQUENCE { code PrintableString, quantity INTEGER (1..99) }
                END");

            byte[] der = schema.Encode("Order", new Dictionary<string, object?>
            {
                ["id"] = 42,
                ["customer"] = "Mario Rossi",
                ["express"] = false, // equal to the DEFAULT: not encoded
                ["items"] = new[]
                {
                    new Dictionary<string, object?> { ["code"] = "A-1", ["quantity"] = 2 },
                    new Dictionary<string, object?> { ["code"] = "B-7", ["quantity"] = 1 },
                },
            });
            Console.WriteLine($"─ DER: {der.ToHexString(true)}");

            MiniBer.Schema.Asn1Element order = schema.Decode(der, "Order", MiniBer.DecodeOptions.RequireDer);
            Console.WriteLine($"─ customer: {order["customer"]!.Text}, express: {order["express"]!.Boolean} (default: {order["express"]!.IsDefault})");
            foreach (var item in order["items"]!.Items)
            {
                Console.WriteLine($"  └─ {item["code"]!.Text} x {item["quantity"]!.Int32}");
            }
        }

        static void Main(string[] args)
        {
            Example01();
            Example02();
            Example03();
            Example04();
            Example05();
        }
    }
}
