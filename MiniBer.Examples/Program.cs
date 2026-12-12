using MiniBer.Examples.Asn1.Shop;
using MiniBer.Schema;

namespace MiniBer.Examples
{
    /// <summary>
    /// One example per chapter of the guide in the wiki of the repository. Run with: dotnet run -f net8.0
    /// </summary>
    /// <remarks>
    /// With "--verify expected-output.txt" the output is compared with that file, and the exit code
    /// says whether it matches: run this way after publishing with Native AOT, it checks the native build.
    /// "--write expected-output.txt" writes the file again, after the examples change.
    /// </remarks>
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
            bool parsed = extnValue.TryParseSubNodes(out MiniBer.Nodes? inner);
            Console.WriteLine($"─ TryParseSubNodes: {parsed}, value {inner![0].Nodes![0].ReadInt32()}");

            // Nodes don't change: a new value is a new node, with the same tag.
            MiniBer.Node changed = extnValue.WithContents(MiniBer.Encoder.Encode(inner[0].WithNodes(MiniBer.Node.Integer(8))));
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

        // Chapters 5, 9 and 12: REAL values, and the constraints of the schema.
        private static void Example13()
        {
            Title("Example 13: REAL values and constraints");

            byte[] real = MiniBer.Encoder.Encode(MiniBer.Node.Real(1.5));
            double back = MiniBer.Decoder.Decode(real)[0].ReadReal();
            Console.WriteLine($"─ Node.Real(1.5): {real.ToHexString(true)}, read back: {back.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

            Asn1Schema lab = Asn1Schema.Parse(@"
                Lab DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                    Sample ::= SEQUENCE {
                        name   UTF8String (SIZE (1..8)),
                        weight REAL,
                        grade  INTEGER (1 | 3 | 5..7)
                    }
                END");
            byte[] Sample(string name, int grade) => lab.Encode("Sample", new Dictionary<string, object?>
            {
                ["name"] = name,
                ["weight"] = 0.25,
                ["grade"] = grade,
            });

            Asn1Element sample = lab.Decode(Sample("S-1", 5), "Sample", MiniBer.DecodeOptions.CheckConstraints);
            Console.WriteLine($"─ name {sample["name"]!.Text}, weight {sample["weight"]!.Real.ToString(System.Globalization.CultureInfo.InvariantCulture)}, grade {sample["grade"]!.Int32}");

            Rejected("grade 4, without the option", () => lab.Decode(Sample("S-1", 4), "Sample"));
            Rejected("grade 4, CheckConstraints", () => lab.Decode(Sample("S-1", 4), "Sample", MiniBer.DecodeOptions.CheckConstraints));
            Rejected("a name of 9 characters", () => lab.Decode(Sample("SAMPLE-01", 5), "Sample", MiniBer.DecodeOptions.CheckConstraints));
        }

        // Chapter 13: the JSON Encoding Rules.
        private static void Example14(Asn1Schema shop, byte[] der)
        {
            Title("Example 14: JSON");

            Asn1Element order = shop.Decode(der, "Order");
            string json = shop.ToJson(order);
            Console.WriteLine($"─ {json}");

            Asn1Element back = shop.FromJson(json, "Order");
            Console.WriteLine($"─ back to DER, the same bytes: {shop.Encode(back).AsSpan().SequenceEqual(der)}");

            Console.WriteLine(new Item { Code = "C-300", Quantity = 7 }.ToJson(indented: true));
            Console.WriteLine($"─ Item.FromJson: quantity {Item.FromJson("{\"code\":\"C-300\",\"quantity\":7}").Quantity}");
            Rejected("a string for a number", () => Item.FromJson("{\"code\":\"C-300\",\"quantity\":\"7\"}"));
        }

        // Chapter 13: the XML Encoding Rules.
        private static void Example15(Asn1Schema shop, byte[] der)
        {
            Title("Example 15: XML");

            Asn1Element order = shop.Decode(der, "Order");
            string xml = shop.ToXml(order);
            Console.WriteLine($"─ {xml}");
            Console.WriteLine($"─ back to DER, the same bytes: {shop.Encode(shop.FromXml(xml, "Order")).AsSpan().SequenceEqual(der)}");

            Console.WriteLine(new Item { Code = "C-300", Quantity = 7 }.ToXml(indented: true));
            Console.WriteLine($"─ Item.FromXml: quantity {Item.FromXml("<Item><code>C-300</code><quantity>7</quantity></Item>").Quantity}");
            Rejected("a word for a number", () => Item.FromXml("<Item><code>C-300</code><quantity>seven</quantity></Item>"));
        }

        private static void RunAll()
        {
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
            Example13();
            Example14(shop, der);
            Example15(shop, der);
        }

        static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            if (args.Length != 2 || (args[0] != "--verify" && args[0] != "--write"))
            {
                RunAll();
                return 0;
            }

            // The output is captured by the program itself, so that the comparison doesn't depend on
            // how a shell redirects and decodes it.
            var console = Console.Out;
            var captured = new StringWriter();
            Console.SetOut(captured);
            RunAll();
            Console.SetOut(console);
            string actual = captured.ToString().Replace("\r\n", "\n");

            if (args[0] == "--write")
            {
                File.WriteAllText(args[1], actual);
                Console.WriteLine($"Written: {args[1]}");
                return 0;
            }

            string[] expected = File.ReadAllText(args[1]).Replace("\r\n", "\n").Split('\n');
            string[] lines = actual.Split('\n');
            for (int i = 0; i < Math.Max(expected.Length, lines.Length); i++)
            {
                string want = i < expected.Length ? expected[i] : "<nothing>";
                string got = i < lines.Length ? lines[i] : "<nothing>";
                if (want != got)
                {
                    Console.WriteLine($"The output differs at line {i + 1}.");
                    Console.WriteLine($"  expected: {want}");
                    Console.WriteLine($"  found:    {got}");
                    return 1;
                }
            }
            Console.WriteLine($"The output is the expected one ({lines.Length} lines).");
            return 0;
        }
    }
}
