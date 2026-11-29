using System.Numerics;
using Microsoft.CSharp.RuntimeBinder;
using MiniBer.Schema;

// The dynamic keyword is what these tests are about: it is not AOT or trimming safe, by design.
#pragma warning disable IL2026, IL3050

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Asn1Element.AsDynamic(): decoded values read with the C# dynamic keyword.
    /// </summary>
    [TestClass]
    public sealed class DynamicTests
    {
        private static byte[] Hex(string hex) =>
            hex.Split(' ').Where(h => h.Length > 0).Select(h => Convert.ToByte(h, 16)).ToArray();

        private static readonly Lazy<Asn1Schema> Shop = new(() => Asn1Schema.Parse(@"
            Shop DEFINITIONS AUTOMATIC TAGS ::= BEGIN
                Order ::= SEQUENCE {
                    id         INTEGER,
                    customer   UTF8String,
                    express    BOOLEAN DEFAULT FALSE,
                    status     Status,
                    items      SEQUENCE OF Item,
                    payment    Payment OPTIONAL,
                    ship-to    UTF8String OPTIONAL,
                    flags      BIT STRING { gift(0), fragile(1), heavy(2) } OPTIONAL,
                    placed     GeneralizedTime OPTIONAL,
                    shop       OBJECT IDENTIFIER OPTIONAL,
                    receipt    OCTET STRING OPTIONAL,
                    ...
                }
                Item ::= SEQUENCE { code PrintableString, quantity INTEGER }
                Status ::= ENUMERATED { received(0), shipped(1), delivered(2), ... }
                Payment ::= CHOICE { card OCTET STRING, cash NULL, transfer SEQUENCE { iban PrintableString } }
            END"));

        private static dynamic Decode(Dictionary<string, object?> order) =>
            Shop.Value.Decode(Shop.Value.Encode("Order", order), "Order").AsDynamic()!;

        private static Dictionary<string, object?> Order() => new()
        {
            ["id"] = 42,
            ["customer"] = "Mario Rossi",
            ["status"] = "shipped",
            ["items"] = new[]
            {
                new Dictionary<string, object?> { ["code"] = "A-100", ["quantity"] = 2 },
                new Dictionary<string, object?> { ["code"] = "B-200", ["quantity"] = 1 },
            },
        };

        [TestMethod]
        public void Members_GivePlainValues()
        {
            var values = Order();
            values["payment"] = new Asn1Choice("cash", Asn1Null.Value);
            values["ship-to"] = "Via Roma 1";
            values["flags"] = new[] { "gift", "heavy" };
            values["placed"] = new DateTimeOffset(2026, 11, 29, 10, 30, 0, TimeSpan.Zero);
            values["shop"] = "1.2.380.1";
            values["receipt"] = new byte[] { 0xAB, 0xCD };
            dynamic order = Decode(values);

            int id = order.id;
            string customer = order.customer;
            bool express = order.express; // absent: the DEFAULT
            string status = order.status;
            DateTimeOffset placed = order.placed;
            string shop = order.shop;
            byte[] receipt = order.receipt;

            Assert.AreEqual(42, id);
            Assert.AreEqual("Mario Rossi", customer);
            Assert.IsFalse(express);
            Assert.AreEqual("shipped", status);
            Assert.AreEqual(new DateTimeOffset(2026, 11, 29, 10, 30, 0, TimeSpan.Zero), placed);
            Assert.AreEqual("1.2.380.1", shop);
            CollectionAssert.AreEqual(new byte[] { 0xAB, 0xCD }, receipt);
            CollectionAssert.AreEqual(new List<string> { "gift", "heavy" }, (List<string>)order.flags);

            // Comparisons and arithmetic work on the plain values.
            Assert.IsTrue(order.id == 42);
            Assert.IsTrue(order.id + 1 == 43);
            Assert.IsTrue(order.status == "shipped");
        }

        [TestMethod]
        public void Lists_AndInnerSequences()
        {
            dynamic order = Decode(Order());

            Assert.AreEqual(2, order.items.Count);
            Assert.AreEqual("A-100", (string)order.items[0].code);
            Assert.AreEqual(1, (int)order.items[1].quantity);

            int total = 0;
            foreach (dynamic item in order.items)
            {
                total += item.quantity;
            }
            Assert.AreEqual(3, total);
        }

        [TestMethod]
        public void Names_WithHyphens_AndSpelledAsGeneratedClasses()
        {
            var values = Order();
            values["ship-to"] = "Via Roma 1";
            dynamic order = Decode(values);

            Assert.AreEqual("Via Roma 1", (string)order.ship_to);
            Assert.AreEqual("Via Roma 1", (string)order.shipTo);
            Assert.AreEqual("Via Roma 1", (string)order.ShipTo);
            Assert.AreEqual("Mario Rossi", (string)order.Customer);
        }

        [TestMethod]
        public void AbsentOptional_IsNull_UnknownName_Throws()
        {
            dynamic order = Decode(Order());

            Assert.IsNull(order.payment);
            Assert.IsNull(order.ship_to);
            Assert.IsNull(order.flags);

            // A typo is not an absent value.
            Assert.ThrowsException<RuntimeBinderException>(() => order.custmer);
            Assert.ThrowsException<RuntimeBinderException>(() => order.items[0].price);
        }

        [TestMethod]
        public void Choice_ChosenAlternativeHasTheValue_TheOthersAreNull()
        {
            var values = Order();
            values["payment"] = new Asn1Choice("transfer", new Dictionary<string, object?> { ["iban"] = "IT60X0542811101000000123456" });
            dynamic order = Decode(values);

            Assert.AreEqual("transfer", (string)order.payment.Choice);
            Assert.AreEqual("IT60X0542811101000000123456", (string)order.payment.transfer.iban);
            Assert.IsNull(order.payment.card);
            Assert.IsNull(order.payment.cash);
            Assert.ThrowsException<RuntimeBinderException>(() => order.payment.cheque);

            values["payment"] = new Asn1Choice("cash", Asn1Null.Value);
            order = Decode(values);
            Assert.AreEqual(Asn1Null.Value, (Asn1Null)order.payment.cash); // chosen, although NULL has no value
            Assert.IsNull(order.payment.card);

            // A SEQUENCE has no Choice.
            Assert.IsNull(order.Choice);
        }

        [TestMethod]
        public void Integers_AreTheSmallestTypeThatFits()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN T ::= SEQUENCE { a INTEGER, b INTEGER, c INTEGER, v INTEGER { one(1) } } END");
            dynamic t = schema.Decode(schema.Encode("T", new Dictionary<string, object?>
            {
                ["a"] = 5,
                ["b"] = 5000000000,
                ["c"] = BigInteger.Pow(2, 100),
                ["v"] = 1,
            }), "T").AsDynamic()!;

            Assert.IsInstanceOfType<int>((object)t.a);
            Assert.IsInstanceOfType<long>((object)t.b);
            Assert.IsInstanceOfType<BigInteger>((object)t.c);
            Assert.IsInstanceOfType<int>((object)t.v); // an INTEGER with named numbers stays a number

            // Wider variables take the smaller types.
            long a = t.a;
            BigInteger b = t.b;
            Assert.AreEqual(5L, a);
            Assert.AreEqual(new BigInteger(5000000000), b);
            // A value that doesn't fit the variable is an error at run time, not a wrong number.
            Assert.ThrowsException<RuntimeBinderException>(() => { int wrong = t.b; return wrong; });
        }

        [TestMethod]
        public void Enumerated_ItemOfALaterVersion_IsItsNumber()
        {
            var values = Order();
            values["status"] = 77; // Status is extensible
            dynamic order = Decode(values);

            Assert.AreEqual(77, (int)order.status);
        }

        [TestMethod]
        public void TopLevel_ListsAndSimpleValues()
        {
            var schema = Asn1Schema.Parse("M DEFINITIONS ::= BEGIN L ::= SEQUENCE OF INTEGER I ::= INTEGER B ::= BIT STRING END");

            dynamic list = schema.Decode(Hex("30 06 02 01 01 02 01 02"), "L").AsDynamic()!;
            Assert.AreEqual(2, list.Count);
            Assert.AreEqual(2, (int)list[1]);

            dynamic number = schema.Decode(Hex("02 01 07"), "I").AsDynamic()!;
            Assert.AreEqual(7, (int)number);

            dynamic bits = schema.Decode(Hex("03 02 05 A0"), "B").AsDynamic()!;
            Assert.AreEqual("101", ((BitString)bits).ToString());
        }

        [TestMethod]
        public void Element_ToString_AndMemberNames()
        {
            dynamic order = Decode(Order());
            Asn1Dynamic typed = order;

            Assert.AreEqual("Mario Rossi", typed.Element["customer"]!.Text);
            Assert.AreEqual(typed.Element.ToString(), order.ToString());
            CollectionAssert.Contains(typed.GetDynamicMemberNames().ToList(), "ship-to");

            // The element encodes back.
            var again = Shop.Value.Encode(typed.Element);
            Assert.AreEqual("Mario Rossi", (string)Shop.Value.Decode(again, "Order").AsDynamic()!.customer);
        }

        [TestMethod]
        public void AnyDefinedBy_GivesTheDecodedValue_OrTheNode()
        {
            var schema = Asn1Schema.Parse(@"A DEFINITIONS ::= BEGIN
                AlgorithmIdentifier ::= SEQUENCE { algorithm OBJECT IDENTIFIER, parameters ANY DEFINED BY algorithm OPTIONAL }
                Curve ::= OBJECT IDENTIFIER
            END");
            var data = schema.Encode("AlgorithmIdentifier", new Dictionary<string, object?>
            {
                ["algorithm"] = "1.2.840.10045.2.1",
                ["parameters"] = Node.ObjectIdentifier("1.2.840.10045.3.1.7"),
            });
            var table = new Dictionary<string, Asn1Type> { ["1.2.840.10045.2.1"] = schema.GetType("Curve") };

            dynamic known = schema.Decode(data, "AlgorithmIdentifier", definedBy: table).AsDynamic()!;
            Assert.AreEqual("1.2.840.10045.3.1.7", (string)known.parameters);

            dynamic plain = schema.Decode(data, "AlgorithmIdentifier").AsDynamic()!;
            Assert.AreEqual("1.2.840.10045.3.1.7", ((Node)plain.parameters).ReadObjectIdentifier());
        }
    }
}
