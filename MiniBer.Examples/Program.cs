using MiniBer.Examples.Asn1.Shop;
using MiniBer.Schema;

namespace MiniBer.Examples
{
    /// <summary>
    /// One example per chapter of the guide in README.md. Run with: dotnet run -f net8.0
    /// </summary>
    internal class Program
    {
        // The module of chapters 11 to 14 (also in Schemas/Shop.asn, for the generated classes).
        private const string ShopModuleText = @"
            Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                Order ::= SEQUENCE {
                    id        INTEGER (0..4294967295),
                    customer  UTF8String,
                    express   BOOLEAN DEFAULT FALSE,
                    status    Status,
                    items     SEQUENCE OF Item,
                    payment   Payment OPTIONAL,
                    ...
                }
                Item ::= SEQUENCE { code PrintableString, quantity INTEGER (1..1000) }
                Status ::= ENUMERATED { received(0), shipped(1), delivered(2) }
                Payment ::= CHOICE { card OCTET STRING, cash NULL }
                id-shop OBJECT IDENTIFIER ::= { iso member-body 380 1 }
            END";

        private static void Title(string text)
        {
            Console.WriteLine();
            Console.WriteLine(text);
        }

        private static void Rejected(string what, Action action)
        {
            try
            {
                action();
                Console.WriteLine($"─ {what}: accepted");
            }
            catch (Exception e) when (e is MiniBer.Asn1ParseException or Asn1SchemaException or ArgumentException)
            {
                Console.WriteLine($"─ {what}: {e.GetType().Name}: {e.Message}");
            }
        }

        // Chapter 1.
        private static void Example01()
        {
            Title("Example 01: tags");

            Console.WriteLine($"─ {MiniBer.Tag.Context(0)} {MiniBer.Tag.Application(1)} {MiniBer.Tag.Private(2)} {MiniBer.Tag.Sequence}");
            Console.WriteLine($"─ Tag.Utf8String == Tag.Universal(Utf8String): {MiniBer.Tag.Utf8String == MiniBer.Tag.Universal(MiniBer.UniversalTypes.Utf8String)}");
        }

        // Chapter 2.
        private static MiniBer.Nodes Example02()
        {
            Title("Example 02: decoding");

            byte[] data = [
                0x01, 0x01, 0xFF,                        // ELEMENT #1
                0x9F, 0x1A, 0x02, 0x12, 0x34,            // ELEMENT #2
                0x5C, 0x00,                              // ELEMENT #3
                0xDF, 0x02, 0x81, 0x02, 0xAB, 0xCD,      // ELEMENT #4
                0xE1, 0x05, 0x30, 0x03, 0x02, 0x01, 0x01 // ELEMENT #5
            ];

            MiniBer.Nodes nodes = MiniBer.Decoder.Decode(data);
            nodes.NodesLog();
            return nodes;
        }

        // Chapter 3.
        private static void Example03(MiniBer.Nodes nodes)
        {
            Title("Example 03: navigating nodes");

            Console.WriteLine($"─ nodes[4].Nodes[0].Nodes[0]:     {nodes[4].Nodes![0].Nodes![0]}");
            Console.WriteLine($"─ SearchPath(4, 0, 0):            {nodes.SearchPath(4, 0, 0)}");
            Console.WriteLine($"─ Search(0x01):                   {nodes.Search(0x01).Count} nodes");
            Console.WriteLine($"─ nodes[0xDF, 0x02]:              {nodes[0xDF, 0x02][0]}");
            Console.WriteLine($"─ Search(Tag.Integer, recursive): {nodes.Search(MiniBer.Tag.Integer, recursive: true).Count} node");
            Console.WriteLine($"─ First(Tag.Context(26)):         {nodes.First(MiniBer.Tag.Context(26))}");
            Console.WriteLine($"─ Descendants():                  {nodes.Descendants().Count()} nodes");
        }

        // Chapter 4.
        private static void Example04()
        {
            Title("Example 04: an encoding inside an OCTET STRING");

            MiniBer.Node extnValue = MiniBer.Decoder.Decode([0x04, 0x05, 0x30, 0x03, 0x02, 0x01, 0x07])[0];
            Console.WriteLine($"─ TryParseSubNodes: {extnValue.TryParseSubNodes()}, value {extnValue.Nodes![0].Nodes![0].ReadInt32()}");

            MiniBer.Node changed = MiniBer.Node.OctetString(MiniBer.Encoder.Encode(MiniBer.Node.Sequence(MiniBer.Node.Integer(8))));
            Console.WriteLine($"─ rebuilt with 8:   {MiniBer.Encoder.Encode(changed).ToHexString(true)}");
        }

        // Chapter 5.
        private static void Example05()
        {
            Title("Example 05: reading values");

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

            MiniBer.BitString bits = MiniBer.Decoder.Decode([0x03, 0x02, 0x05, 0xA0])[0].ReadBitString();
            Console.WriteLine($"─ Bits:    {bits} ({bits.Length} bits, the first is {bits[0]})");
        }

        // Chapter 6.
        private static void Example06()
        {
            Title("Example 06: strict DER and CER");

            Rejected("BOOLEAN 01, BER", () => MiniBer.Decoder.Decode([0x01, 0x01, 0x01]));
            Rejected("BOOLEAN 01, DER", () => MiniBer.Decoder.Decode([0x01, 0x01, 0x01], MiniBer.DecodeOptions.RequireDer));
            Rejected("indefinite length, DER", () => MiniBer.Decoder.Decode([0x30, 0x80, 0x05, 0x00, 0x00, 0x00], MiniBer.DecodeOptions.RequireDer));
            Rejected("definite SEQUENCE, CER", () => MiniBer.Decoder.Decode([0x30, 0x02, 0x05, 0x00], MiniBer.DecodeOptions.RequireCer));
            Rejected("PrintableString \"a@b\", DER", () => MiniBer.Decoder.Decode([0x13, 0x03, 0x61, 0x40, 0x62], MiniBer.DecodeOptions.RequireDer));
        }

        // Chapter 7.
        private static void Example07()
        {
            Title("Example 07: data without contents (an EMV data object list)");

            MiniBer.Nodes dol = MiniBer.Decoder.Decode([0x9F, 0x02, 0x06, 0x9F, 0x1A, 0x02, 0x95, 0x05], MiniBer.DecodeOptions.NoData);
            foreach (MiniBer.Node n in dol)
            {
                Console.WriteLine($"─ tag {n.IdentifierOctets!.ToHexString(true)}, {n.Length} bytes");
            }
            Console.WriteLine($"─ written back: {MiniBer.Encoder.Encode(dol, MiniBer.EncodingRules.Ber).ToHexString(true)}");
        }

        // Chapter 8.
        private static void Example08()
        {
            Title("Example 08: untrusted data");

            Rejected("truncated", () => MiniBer.Decoder.Decode([0x30, 0x05, 0x02, 0x01]));
            Rejected("a length beyond the data", () => MiniBer.Decoder.Decode([0x04, 0x84, 0x7F, 0xFF, 0xFF, 0xFF, 0x00]));

            byte[] deep = Enumerable.Repeat(new byte[] { 0x30, 0x80 }, 100).SelectMany(b => b).Concat(new byte[200]).ToArray();
            Rejected("100 nested SEQUENCEs", () => MiniBer.Decoder.Decode(deep));
            Rejected("the same, maxDepth 128", () => MiniBer.Decoder.Decode(deep, MiniBer.DecodeOptions.None, maxDepth: 128));

            byte[] many = Enumerable.Repeat(new byte[] { 0x05, 0x00 }, 5000).SelectMany(b => b).ToArray();
            Rejected("5000 NULLs, maxNodes 1000", () => MiniBer.Decoder.Decode(many, MiniBer.DecodeOptions.None, MiniBer.Decoder.DefaultMaxDepth, maxNodes: 1000));
        }

        // Chapters 9 and 10.
        private static void Example09()
        {
            Title("Example 09: building and encoding");

            // AlgorithmIdentifier { rsaEncryption, NULL }, plus an implicitly tagged integer.
            MiniBer.Node node = MiniBer.Node.Sequence(
                MiniBer.Node.Sequence(
                    MiniBer.Node.ObjectIdentifier("1.2.840.113549.1.1.1"),
                    MiniBer.Node.Null()),
                MiniBer.Node.Integer(5).Implicit(MiniBer.Tag.Context(0)));

            Console.WriteLine($"─ DER: {MiniBer.Encoder.Encode(node).ToHexString(true)}");
            Console.WriteLine($"─ CER: {MiniBer.Encoder.Encode(node, MiniBer.EncodingRules.Cer).ToHexString(true)}");
            Console.WriteLine($"─ [1] EXPLICIT INTEGER 5: {MiniBer.Encoder.Encode(MiniBer.Node.Integer(5).Explicit(MiniBer.Tag.Context(1))).ToHexString(true)}");
            Console.WriteLine($"─ SET OF {{ 300, 2 }}:      {MiniBer.Encoder.Encode(MiniBer.Node.SetOf(MiniBer.Node.Integer(300), MiniBer.Node.Integer(2))).ToHexString(true)}");

            // BER data, encoded again.
            MiniBer.Nodes ber = MiniBer.Decoder.Decode([0x30, 0x80, 0x01, 0x01, 0x01, 0x04, 0x81, 0x01, 0xAA, 0x00, 0x00]);
            Console.WriteLine($"─ BER, unchanged:  {MiniBer.Encoder.Encode(ber, MiniBer.EncodingRules.Ber).ToHexString(true)}");
            Console.WriteLine($"─ the same as DER: {MiniBer.Encoder.Encode(ber, MiniBer.EncodingRules.Der).ToHexString(true)}");
        }

        // Chapter 11.
        private static Asn1Schema Example10()
        {
            Title("Example 10: an ASN.1 module");

            Asn1Schema shop = Asn1Schema.Parse(ShopModuleText);
            foreach (Asn1Component c in shop.GetType("Order").Components)
            {
                Console.WriteLine($"─ {c}");
            }
            Console.WriteLine($"─ Status: {string.Join(", ", shop.GetType("Status").NamedNumbers)}");
            Console.WriteLine($"─ id-shop: {shop.GetValue("id-shop").Value.ObjectIdentifier}");

            Rejected("an unknown type", () => Asn1Schema.Parse("M DEFINITIONS ::= BEGIN\n  T ::= SEQUENCE { a Unknown }\nEND"));
            return shop;
        }

        // Chapters 12 and 13.
        private static byte[] Example11(Asn1Schema shop)
        {
            Title("Example 11: encoding and decoding with the schema");

            byte[] der = shop.Encode("Order", new Dictionary<string, object?>
            {
                ["id"] = 42,
                ["customer"] = "Mario Rossi",
                ["status"] = "shipped",
                ["items"] = new[]
                {
                    new Dictionary<string, object?> { ["code"] = "A-100", ["quantity"] = 2 },
                    new Dictionary<string, object?> { ["code"] = "B-200", ["quantity"] = 1 },
                },
                ["payment"] = new Asn1Choice("cash", Asn1Null.Value),
            });
            Console.WriteLine($"─ DER: {der.ToHexString(true)}");

            Asn1Element order = shop.Decode(der, "Order", MiniBer.DecodeOptions.RequireDer);
            Console.WriteLine($"─ id {order["id"]!.Int64}, customer {order["customer"]!.Text}, status {order["status"]!.NamedValue}");
            Console.WriteLine($"─ express: {order["express"]!.Boolean} (from the DEFAULT: {order["express"]!.IsDefault})");
            foreach (Asn1Element item in order["items"]!.Items)
            {
                Console.WriteLine($"  └─ {item["code"]!.Text} x {item["quantity"]!.Int32}");
            }
            Console.WriteLine($"─ paid with: {order["payment"]!.Choice}");

            // A decoded value, with one component changed.
            byte[] changed = shop.Encode("Order", new Dictionary<string, object?>
            {
                ["id"] = order["id"],
                ["customer"] = "Anna Bianchi",
                ["status"] = order["status"],
                ["items"] = order["items"],
            });
            Console.WriteLine($"─ changed customer: {shop.Decode(changed, "Order")["customer"]!.Text}");

            // Strict decoding also checks the value ranges: quantity INTEGER (1..1000).
            Rejected("quantity 5000, DER", () => shop.Decode(
                shop.Encode("Item", new Dictionary<string, object?> { ["code"] = "A", ["quantity"] = 5000 }),
                "Item", MiniBer.DecodeOptions.RequireDer));
            return der;
        }

        // Chapter 14.
        private static void Example12(byte[] der)
        {
            Title("Example 12: C# classes generated from Schemas/Shop.asn");

            var order = new Order
            {
                Id = 42,
                Customer = "Mario Rossi",
                Status = Status.Shipped,
                Items = { new Item { Code = "A-100", Quantity = 2 }, new Item { Code = "B-200", Quantity = 1 } },
                Payment = new Payment { Cash = Asn1Null.Value },
            };

            byte[] encoded = order.Encode();
            Console.WriteLine($"─ the same bytes as with the schema: {encoded.AsSpan().SequenceEqual(der)}");

            Order back = Order.Decode(encoded, MiniBer.DecodeOptions.RequireDer);
            Console.WriteLine($"─ id {back.Id}, customer {back.Customer}, status {back.Status}, {back.Items.Count} items, paid with {back.Payment!.Choice}");
            Console.WriteLine($"─ ShopModule.IdShop: {ShopModule.IdShop}");

            // status = 77 is not an item of Status.
            Rejected("status 77", () => Order.Decode([0x30, 0x0B, 0x80, 0x01, 0x01, 0x81, 0x01, 0x58, 0x83, 0x01, 0x4D, 0xA4, 0x00]));
        }

        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            Example01();
            MiniBer.Nodes nodes = Example02();
            Example03(nodes);
            Example04();
            Example05();
            Example06();
            Example07();
            Example08();
            Example09();
            Asn1Schema shop = Example10();
            byte[] der = Example11(shop);
            Example12(der);
        }
    }
}
