using MiniBer.Schema;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// Valid data with bytes changed, removed or added at random (always the same, from a fixed seed):
    /// whatever the data, the library must answer with a value or with Asn1ParseException, never with
    /// another exception, and in a bounded time.
    /// </summary>
    [TestClass]
    public sealed class FuzzTests
    {
        private static readonly Lazy<Asn1Schema> Rfc = new(() =>
            Asn1Schema.Parse(Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn")
                .OrderBy(f => f)
                .Select(File.ReadAllText)));

        private static byte[] Mutate(byte[] source, Random random)
        {
            var data = new List<byte>(source);
            int changes = random.Next(1, 4);
            for (int i = 0; i < changes && data.Count > 0; i++)
            {
                int at = random.Next(data.Count);
                switch (random.Next(6))
                {
                    case 0: data[at] = (byte)random.Next(256); break;            // any byte
                    case 1: data[at] ^= (byte)(1 << random.Next(8)); break;      // one bit
                    case 2: data.RemoveAt(at); break;
                    case 3: data.Insert(at, (byte)random.Next(256)); break;
                    case 4: data.RemoveRange(at, data.Count - at); break;        // truncated
                    default: data[at] = new byte[] { 0x00, 0x80, 0xFF, 0x7F, 0x1F, 0x30 }[random.Next(6)]; break; // bytes with a meaning
                }
            }
            return [.. data];
        }

        /// <summary>
        /// Every reader on every node: a value, or Asn1ParseException.
        /// </summary>
        private static void ReadEverything(Nodes nodes)
        {
            foreach (var node in nodes.Descendants())
            {
                Try(() => node.ReadBoolean());
                Try(() => node.ReadInteger());
                Try(() => node.ReadInt32());
                Try(() => node.ReadInt64());
                Try(() => node.ReadEnumerated());
                Try(node.ReadNull);
                Try(() => node.ReadReal());
                Try(() => node.ReadBitString());
                Try(() => node.ReadOctetString());
                Try(() => node.ReadObjectIdentifier());
                Try(() => node.ReadRelativeObjectIdentifier());
                Try(() => node.ReadString());
                Try(() => node.ReadString(UniversalTypes.Utf8String));
                Try(() => node.ReadString(UniversalTypes.BmpString));
                Try(() => node.ReadString(UniversalTypes.UniversalString));
                Try(() => node.ReadUtcTime());
                Try(() => node.ReadGeneralizedTime());
                _ = node.ToString();
                _ = node.Contents;
                _ = node.IdentifierOctets;
                _ = node.LengthOctets;
                node.TryParseSubNodes(out _);
            }
        }

        private static void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Asn1ParseException)
            {
                // The only exception data may cause.
            }
        }

        private static void Try<T>(Func<T> read) => Try(() => { read(); });

        [TestMethod]
        public void Decoder_MutatedCertificate_ThrowsOnlyAsn1ParseException()
        {
            var certificate = TestCertificates.SelfSignedDer();
            var random = new Random(20261130);
            int decoded = 0;

            for (int i = 0; i < 1500; i++)
            {
                var data = Mutate(certificate, random);
                foreach (var options in new[] { DecodeOptions.None, DecodeOptions.RequireDer, DecodeOptions.RequireCer, DecodeOptions.NoData, DecodeOptions.NoCopy })
                {
                    try
                    {
                        var nodes = Decoder.Decode(data, options);
                        decoded++;
                        if (options is DecodeOptions.None or DecodeOptions.NoCopy)
                        {
                            ReadEverything(nodes);
                            // What was decoded can be encoded, with every rule.
                            Try(() => Encoder.Encode(nodes, EncodingRules.Ber));
                            Try(() => Encoder.Encode(nodes, EncodingRules.Der));
                            Try(() => Encoder.Encode(nodes, EncodingRules.Cer));
                        }
                    }
                    catch (Asn1ParseException)
                    {
                        // Rejected: fine.
                    }
                }
            }

            // The mutations are small: many still decode, so the readers and the encoder are exercised.
            Assert.IsTrue(decoded > 400, decoded.ToString());
        }

        [TestMethod]
        public void Decoder_RandomBytes_ThrowsOnlyAsn1ParseException()
        {
            var random = new Random(20261130);
            int accepted = 0, rejected = 0;
            for (int i = 0; i < 20000; i++)
            {
                var data = new byte[random.Next(0, 40)];
                random.NextBytes(data);
                // Bias towards bytes that start plausible values.
                if (data.Length > 1 && random.Next(2) == 0)
                {
                    data[0] = new byte[] { 0x30, 0x31, 0x02, 0x04, 0x03, 0x06, 0x09, 0x0C, 0x17, 0x18, 0xA0, 0x24 }[random.Next(12)];
                    data[1] = (byte)random.Next(0, data.Length);
                }
                try
                {
                    ReadEverything(Decoder.Decode(data));
                    accepted++;
                }
                catch (Asn1ParseException)
                {
                    rejected++;
                }
            }

            // Any other exception fails the test; some of the data is valid, most is not.
            Assert.AreEqual(20000, accepted + rejected);
            Assert.IsTrue(accepted > 100 && rejected > 100, $"{accepted} accepted, {rejected} rejected");
        }

        [TestMethod]
        public void SchemaDecode_MutatedCertificate_ThrowsOnlyAsn1ParseException()
        {
            var certificate = TestCertificates.SelfSignedDer();
            var schema = Rfc.Value;
            var type = schema.GetType("PKIX1Explicit88.Certificate");
            var random = new Random(20261130);
            int decoded = 0;

            for (int i = 0; i < 3000; i++)
            {
                var data = Mutate(certificate, random);
                foreach (var options in new[] { DecodeOptions.None, DecodeOptions.RequireDer, DecodeOptions.CheckConstraints })
                {
                    try
                    {
                        var element = schema.Decode(data, type, options);
                        decoded++;
                        _ = element.ToString();
                        // A decoded value encodes again: the values came from the data, so an invalid
                        // one (a character the type can't hold) is reported as an argument error.
                        try
                        {
                            schema.Encode(element);
                        }
                        catch (ArgumentException)
                        {
                        }
                    }
                    catch (Asn1ParseException)
                    {
                        // Rejected: fine.
                    }
                }
            }

            Assert.IsTrue(decoded > 300, decoded.ToString());
        }

        [TestMethod]
        public void FromJson_MutatedJson_ThrowsOnlyAsn1ParseException()
        {
            var schema = Rfc.Value;
            var type = schema.GetType("PKIX1Explicit88.Certificate");
            string json = schema.ToJson(schema.Decode(TestCertificates.SelfSignedDer(), type));
            var random = new Random(20261130);
            string[] pieces = ["{", "}", "[", "]", ",", ":", "\"", "\\", "null", "true", "1e999", "-", "0", "\\u12", " ", "\"INF\""];
            int read = 0;

            for (int i = 0; i < 1000; i++)
            {
                var text = new System.Text.StringBuilder(json);
                int changes = random.Next(1, 4);
                for (int c = 0; c < changes; c++)
                {
                    int at = random.Next(text.Length);
                    switch (random.Next(3))
                    {
                        case 0: text.Remove(at, Math.Min(random.Next(1, 20), text.Length - at)); break;
                        case 1: text.Insert(at, pieces[random.Next(pieces.Length)]); break;
                        default: text[at] = (char)random.Next(0x20, 0x7F); break;
                    }
                }
                try
                {
                    var element = schema.FromJson(text.ToString(), type, DecodeOptions.CheckConstraints);
                    read++;
                    _ = schema.ToJson(element);
                }
                catch (Asn1ParseException)
                {
                    // Rejected: fine.
                }
            }

            Assert.IsTrue(read > 15, read.ToString());
        }

        [TestMethod]
        public void FromXml_MutatedXml_ThrowsOnlyAsn1ParseException()
        {
            var schema = Rfc.Value;
            var type = schema.GetType("PKIX1Explicit88.Certificate");
            string xml = schema.ToXml(schema.Decode(TestCertificates.SelfSignedDer(), type));
            var random = new Random(20261130);
            string[] pieces = ["<", ">", "</", "/>", "&", "&amp;", "&#0;", "<true/>", "<x>", "</x>", "<!--", "]]>", "<![CDATA[", "<?p?>", "<!DOCTYPE a>", " ", "0", "-"];
            int read = 0;

            for (int i = 0; i < 1000; i++)
            {
                var text = new System.Text.StringBuilder(xml);
                int changes = random.Next(1, 4);
                for (int c = 0; c < changes; c++)
                {
                    int at = random.Next(text.Length);
                    switch (random.Next(3))
                    {
                        case 0: text.Remove(at, Math.Min(random.Next(1, 20), text.Length - at)); break;
                        case 1: text.Insert(at, pieces[random.Next(pieces.Length)]); break;
                        default: text[at] = (char)random.Next(0x20, 0x7F); break;
                    }
                }
                try
                {
                    var element = schema.FromXml(text.ToString(), type, DecodeOptions.CheckConstraints);
                    read++;
                    _ = schema.ToXml(element);
                }
                catch (Asn1ParseException)
                {
                    // Rejected: fine.
                }
            }

            Assert.IsTrue(read > 15, read.ToString());
        }

        [TestMethod]
        public void SchemaParse_MutatedModules_ThrowOnlyAsn1SchemaException()
        {
            var modules = Directory
                .GetFiles(Path.Combine(AppContext.BaseDirectory, "Asn1Modules"), "*.asn")
                .OrderBy(f => f)
                .Select(File.ReadAllText)
                .ToList();
            var random = new Random(20261130);
            string[] pieces = ["{", "}", "(", ")", "[", "]", "::=", "...", "..", ",", "|", "\"", "'", "--", "/*", "*/",
                " SEQUENCE ", " CHOICE ", " OF ", " OPTIONAL ", " DEFAULT ", " SIZE ", " IMPLICIT ", " END ", " BEGIN ", " 99999999999999999999 "];

            int accepted = 0, rejected = 0;
            for (int i = 0; i < 400; i++)
            {
                var text = new System.Text.StringBuilder(modules[random.Next(modules.Count)]);
                int changes = random.Next(1, 4);
                for (int c = 0; c < changes; c++)
                {
                    int at = random.Next(text.Length);
                    switch (random.Next(3))
                    {
                        case 0: text.Remove(at, Math.Min(random.Next(1, 30), text.Length - at)); break;
                        case 1: text.Insert(at, pieces[random.Next(pieces.Length)]); break;
                        default: text[at] = pieces[random.Next(pieces.Length)][0]; break;
                    }
                }
                try
                {
                    var schema = Asn1Schema.Parse(text.ToString());
                    foreach (var module in schema.Modules)
                    {
                        foreach (var type in module.Types.Values) _ = type.ToString();
                    }
                    accepted++;
                }
                catch (Asn1SchemaException)
                {
                    rejected++;
                }
            }

            // Any other exception fails the test; some changes leave a module that can be read.
            Assert.AreEqual(400, accepted + rejected);
            Assert.IsTrue(accepted > 10 && rejected > 10, $"{accepted} accepted, {rejected} rejected");
        }
    }
}
