#if NET
using System.Text;
using MiniBer.Explorer;

namespace MiniBer.UnitTests
{
    /// <summary>
    /// MiniBer.Explorer without its window: how it finds the bytes in what is opened, and what it
    /// shows of them. The sources are compiled here too, because the program itself is for Windows only.
    /// </summary>
    [TestClass]
    public sealed class ExplorerTests
    {
        private static readonly byte[] Sequence = [0x30, 0x03, 0x02, 0x01, 0x05];

        private static ExplorerDocument SampleDocument(string? hex = null)
        {
            var document = new ExplorerDocument();
            document.AddModule(Sample.ModuleName, Sample.Module);
            Assert.IsTrue(InputReader.TryFromText(hex ?? Sample.Hex, out byte[] bytes, out string format));
            document.SetData(bytes, format);
            return document;
        }

        private static IEnumerable<TreeItem> All(IEnumerable<TreeItem> items) =>
            items.SelectMany(i => new[] { i }.Concat(All(i.Children)));

        // ---------------------------------------------------------------
        // The bytes in what is opened or pasted.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("30 03 02 01 05", "hexadecimal")]
        [DataRow("3003020105", "hexadecimal")]
        [DataRow("30:03:02:01:05\r\n", "hexadecimal")]
        [DataRow("0x30, 0x03, 0x02, 0x01, 0x05", "hexadecimal")]
        [DataRow("30-03-02-01-05", "hexadecimal")]
        [DataRow("MAMCAQU=", "Base64")]
        [DataRow("MAMC\r\nAQU=\r\n", "Base64")]
        [DataRow("-----BEGIN THING-----\nMAMCAQU=\n-----END THING-----\n", "PEM (THING)")]
        [DataRow("Some text before\n-----BEGIN A B-----\nMAMC\nAQU=\n-----END A B-----", "PEM (A B)")]
        public void Text_InAKnownForm_GivesTheBytes(string text, string expected)
        {
            Assert.IsTrue(InputReader.TryFromText(text, out byte[] bytes, out string format));
            CollectionAssert.AreEqual(Sequence, bytes);
            Assert.AreEqual(expected, format);

            // The same text as a file.
            CollectionAssert.AreEqual(Sequence, InputReader.FromFile(Encoding.ASCII.GetBytes(text), out format));
            Assert.AreEqual(expected, format);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("   ")]
        [DataRow("not bytes at all!")]
        [DataRow("30 03 0")]
        [DataRow("abc")]
        [DataRow("-----BEGIN THING-----\n!!!!\n-----END THING-----")]
        public void Text_InNoKnownForm_IsRefused(string text)
        {
            Assert.IsFalse(InputReader.TryFromText(text, out _, out _));
        }

        [TestMethod]
        public void Text_WithManyPemLinesWithoutAnEnd_IsReadInATimeInProportion()
        {
            // 20,000 begin lines: each was matched against all the text after it, until a timeout that no one took.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.IsFalse(InputReader.TryFromText(string.Concat(Enumerable.Repeat("-----BEGIN A-----\n", 20000)), out _, out _));
            Assert.IsFalse(InputReader.TryFromText(string.Concat(Enumerable.Repeat("-----BEGIN A-----\n", 20000)) +
                string.Concat(Enumerable.Repeat("-----END B-----\n", 20000)), out _, out _));
            Assert.IsFalse(InputReader.TryFromText(new string('-', 200000), out _, out _));
            Assert.IsFalse(InputReader.TryFromText(string.Concat(Enumerable.Repeat("-----BEGIN -----END ", 20000)), out _, out _));

            // The block that has its end is found among those that don't.
            string text = string.Concat(Enumerable.Repeat("-----BEGIN A-----\n", 20000)) +
                "-----BEGIN B-----\nMAMCAQU=\n-----END B-----\n" + string.Concat(Enumerable.Repeat("-----END C-----\n", 20000));
            Assert.IsTrue(InputReader.TryFromText(text, out byte[] bytes, out string format));
            CollectionAssert.AreEqual(Sequence, bytes);
            Assert.AreEqual("PEM (B)", format);
            watch.Stop();
            Assert.IsTrue(watch.Elapsed.TotalSeconds < 30, $"{watch.Elapsed.TotalSeconds:F1} s");
        }

        [TestMethod]
        public void Text_Pem_TheFirstBlockThatHasItsEnd()
        {
            // The end of another label is not the end; the first end after the begin line is.
            Assert.IsTrue(InputReader.TryFromText(
                "-----END X-----\n-----BEGIN X-----\nMAMCAQU=\n-----END X-----\nAAAA\n-----END X-----", out byte[] bytes, out string format));
            Assert.AreEqual("PEM (X)", format);
            CollectionAssert.AreEqual(Sequence, bytes);
            // The line of Y is inside the block, which is no Base64 with it.
            Assert.IsFalse(InputReader.TryFromText(
                "-----BEGIN X-----\nMAMCAQU=\n-----END Y-----\n-----END X-----", out _, out _));

            Assert.IsTrue(InputReader.TryFromText(
                "-----BEGIN Q-----\nAAAA\n-----BEGIN X-----\nMAMCAQU=\n-----END X-----", out bytes, out format));
            Assert.AreEqual("PEM (X)", format);
            CollectionAssert.AreEqual(Sequence, bytes);

            // A label of any length is shown in part.
            Assert.IsTrue(InputReader.TryFromText(
                $"-----BEGIN {new string('L', 5000)}-----\nMAMCAQU=\n-----END {new string('L', 5000)}-----", out _, out format));
            Assert.AreEqual($"PEM ({new string('L', 64)}...)", format);
        }

        [TestMethod]
        public void Data_WithTooManyValues_IsNotShown()
        {
            var document = new ExplorerDocument();
            var data = new byte[4000000]; // two million NULLs
            for (int i = 0; i < data.Length; i += 2) data[i] = 0x05;
            document.SetData(data, "binary");

            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = document.Decode(null, EncodingRules.Ber);
            watch.Stop();

            Assert.AreEqual(0, result.Roots.Count);
            Assert.AreEqual("The data holds more than 200,000 values: too many to show.", result.Checks.Single().Text);
            Assert.IsFalse(result.Checks[0].Passed);
            Assert.IsTrue(watch.Elapsed.TotalSeconds < 30, $"{watch.Elapsed.TotalSeconds:F1} s");

            // Up to the limit, all of them.
            document.SetData(data.Take(2 * ExplorerDocument.MaxNodes).ToArray(), "binary");
            Assert.AreEqual(ExplorerDocument.MaxNodes, document.Decode(null, EncodingRules.Der).Roots.Count);

            // With a type, the same.
            document.AddModule("m.asn", "M DEFINITIONS ::= BEGIN L ::= SEQUENCE OF NULL END");
            document.SetData([0x30, 0x83, 0x3D, 0x09, 0x00, .. data], "binary");
            result = document.Decode("M.L", EncodingRules.Ber);
            Assert.AreEqual(0, result.Roots.Count);
            StringAssert.Contains(result.Checks[0].Text, "more than 200,000 values");

            // The contents of a value, read as nodes when asked: not read, if they are that many.
            document.SetData([0x04, 0x83, 0x3D, 0x09, 0x00, .. data], "binary");
            var item = document.Decode(null, EncodingRules.Ber).Roots.Single();
            Assert.IsFalse(document.ReadContents(item));
        }

        [TestMethod]
        public void File_ThatIsNotText_IsTakenAsItIs()
        {
            CollectionAssert.AreEqual(Sequence, InputReader.FromFile(Sequence, out string format));
            Assert.AreEqual("binary", format);

            // Text that is none of the known forms: the file as it is.
            byte[] text = Encoding.ASCII.GetBytes("hello, world");
            CollectionAssert.AreEqual(text, InputReader.FromFile(text, out format));
            Assert.AreEqual("binary", format);

            // After a UTF-8 mark.
            byte[] marked = [0xEF, 0xBB, 0xBF, .. Encoding.ASCII.GetBytes("30 03 02 01 05")];
            CollectionAssert.AreEqual(Sequence, InputReader.FromFile(marked, out format));
            Assert.AreEqual("hexadecimal", format);

            Assert.ThrowsException<ArgumentNullException>(() => InputReader.FromFile(null!, out _));
        }

        [TestMethod]
        public void TreeItem_ShowsWhereItsBytesAreOnlyIfItHasBytes()
        {
            var inData = new TreeItem { Offset = 1234, Length = 0 };
            Assert.AreEqual("1234", inData.OffsetText);
            Assert.AreEqual("0", inData.LengthText);

            var notInData = new TreeItem { Length = 5 };    // a default value, say: it is not written in the data
            Assert.AreEqual("", notInData.OffsetText);
            Assert.AreEqual("", notInData.LengthText);
        }

        // ---------------------------------------------------------------
        // The C# program that uses the classes.
        // ---------------------------------------------------------------

        private const string ExampleModule =
            "Things DEFINITIONS ::= BEGIN " +
            "Rec ::= SEQUENCE { a INTEGER, inner SEQUENCE { b BOOLEAN }, list SEQUENCE OF INTEGER, o OCTET STRING OPTIONAL, r Small, s Small OPTIONAL } " +
            "Small ::= SEQUENCE { x INTEGER } " +
            "Wrapped ::= [APPLICATION 1] EXPLICIT Small " +
            "Numbers ::= SEQUENCE OF INTEGER " +
            "Smalls ::= SEQUENCE OF Small " +
            "Count ::= INTEGER " +
            "Wide ::= SEQUENCE { m1 INTEGER, m2 INTEGER, m3 INTEGER, m4 INTEGER, m5 INTEGER, m6 INTEGER, m7 INTEGER, " +
            "m8 INTEGER, m9 INTEGER, m10 INTEGER, m11 INTEGER, m12 INTEGER, m13 INTEGER, m14 INTEGER } END";

        private static ExplorerDocument ExampleDocument(string format = "binary")
        {
            var document = new ExplorerDocument();
            document.AddModule("Things.asn", ExampleModule);
            document.SetData(Sequence, format);
            return document;
        }

        [TestMethod]
        public void Example_OfAClass_DecodesShowsThePropertiesAndEncodes()
        {
            string example = ExampleDocument().Example("Things.Rec", "rec.der", EncodingRules.Ber, "9.8.7")!;
            StringAssert.StartsWith(example, "// A program that reads rec.der as Things.Rec, with the classes of the C# tab.");
            StringAssert.Contains(example, "//     <MiniBerNamespace>MiniBer.Generated</MiniBerNamespace>");
            StringAssert.Contains(example, "//     <PackageReference Include=\"MiniBer\" Version=\"9.8.7\" />");
            StringAssert.Contains(example, "//     <AdditionalFiles Include=\"Things.asn\" />");
            StringAssert.Contains(example, "using MiniBer;");
            StringAssert.Contains(example, "using MiniBer.Generated.Things;");
            StringAssert.Contains(example, "byte[] data = File.ReadAllBytes(\"rec.der\");");
            StringAssert.Contains(example, "Rec value = Rec.Decode(data);");
            StringAssert.Contains(example, "Console.WriteLine($\"A: {value.A}\");");
            StringAssert.Contains(example, "// value.Inner is an object with properties of its own: Rec.InnerValue.");
            StringAssert.Contains(example, "Console.WriteLine($\"List: {value.List.Count}\");");
            StringAssert.Contains(example, "Console.WriteLine($\"O: {(value.O is null ? null : Convert.ToHexString(value.O))}\");");
            StringAssert.Contains(example, "Console.WriteLine($\"R: {value.R.ToJson()}\");");
            StringAssert.Contains(example, "Console.WriteLine($\"S: {value.S?.ToJson()}\");");
            StringAssert.Contains(example, "Console.WriteLine(value.ToJson(indented: true));");
            StringAssert.Contains(example, "byte[] encoded = value.Encode();");
            Assert.IsFalse(example.Contains("more."), "all the members are written");

            // More members than are written one by one.
            string wide = ExampleDocument().Example("Things.Wide", "w.der", EncodingRules.Ber, "1")!;
            StringAssert.Contains(wide, "Console.WriteLine($\"M12: {value.M12}\");");
            Assert.IsFalse(wide.Contains("value.M13"));
            StringAssert.Contains(wide, "// ... and 2 more.");
        }

        [TestMethod]
        public void Example_OfATypeWithoutAClassOfItsOwn_UsesTheModule()
        {
            // Another type with a tag: the class of that type, decoded by the module.
            string wrapped = ExampleDocument().Example("Things.Wrapped", "w.der", EncodingRules.Ber, "1")!;
            StringAssert.Contains(wrapped, "Small value = ThingsModule.DecodeWrapped(data);");
            StringAssert.Contains(wrapped, "Console.WriteLine($\"X: {value.X}\");");
            StringAssert.Contains(wrapped, "byte[] encoded = ThingsModule.EncodeWrapped(value);");

            string numbers = ExampleDocument().Example("Things.Numbers", "n.der", EncodingRules.Ber, "1")!;
            StringAssert.Contains(numbers, "var value = ThingsModule.DecodeNumbers(data);");
            StringAssert.Contains(numbers, "    Console.WriteLine(item);");
            StringAssert.Contains(numbers, "byte[] encoded = ThingsModule.EncodeNumbers(value);");

            string smalls = ExampleDocument().Example("Things.Smalls", "s.der", EncodingRules.Ber, "1")!;
            StringAssert.Contains(smalls, "// Decode: the value of the data as List<Small>.");
            StringAssert.Contains(smalls, "    Console.WriteLine(item.ToJson());");

            string count = ExampleDocument().Example("Things.Count", "c.der", EncodingRules.Ber, "1")!;
            StringAssert.Contains(count, "var value = ThingsModule.DecodeCount(data);");
            StringAssert.Contains(count, "Console.WriteLine(value);");
            Assert.IsFalse(count.Contains("ToJson"));
        }

        [TestMethod]
        public void Example_ReadsTheDataAsItIsWrittenAndWithTheRulesChosen()
        {
            StringAssert.Contains(ExampleDocument("PEM (CERTIFICATE)").Example("Things.Small", "c.pem", EncodingRules.Ber, "1")!,
                "byte[] data = Convert.FromBase64String(pem[System.Security.Cryptography.PemEncoding.Find(pem).Base64Data]);");
            StringAssert.Contains(ExampleDocument("Base64").Example("Things.Small", "c.txt", EncodingRules.Ber, "1")!,
                "byte[] data = Convert.FromBase64String(File.ReadAllText(\"c.txt\"));");
            StringAssert.Contains(ExampleDocument("hexadecimal").Example("Things.Small", "c.txt", EncodingRules.Ber, "1")!,
                "byte[] data = Convert.FromHexString(string.Concat(File.ReadAllText(\"c.txt\").Where(Uri.IsHexDigit)));");
            StringAssert.Contains(ExampleDocument().Example("Things.Small", @"a\b ""c"".der", EncodingRules.Ber, "1")!,
                @"File.ReadAllBytes(""a\\b \""c\"".der"");");

            // Data that is not from a file: written in the program if it is short.
            var pasted = ExampleDocument("hexadecimal");
            StringAssert.Contains(pasted.Example("Things.Small", null, EncodingRules.Ber, "1")!, "byte[] data = Convert.FromHexString(\"3003020105\");");
            StringAssert.StartsWith(pasted.Example("Things.Small", null, EncodingRules.Ber, "1")!, "// A program that reads this data as Things.Small");
            pasted.SetData(new byte[100], "hexadecimal");
            StringAssert.Contains(pasted.Example("Things.Small", null, EncodingRules.Ber, "1")!, "byte[] data = File.ReadAllBytes(\"data.bin\");");

            StringAssert.Contains(ExampleDocument().Example("Things.Small", "s.der", EncodingRules.Der, "1")!, "Small value = Small.Decode(data, DecodeOptions.RequireDer);");
            StringAssert.Contains(ExampleDocument().Example("Things.Small", "s.der", EncodingRules.Der, "1")!, "and refuses data that is not DER.");
            StringAssert.Contains(ExampleDocument().Example("Things.Small", "s.der", EncodingRules.Cer, "1")!, "Small value = Small.Decode(data, DecodeOptions.RequireCer);");
        }

        [TestMethod]
        public void Example_WithoutClassesToUse_IsNotWritten()
        {
            Assert.IsNull(new ExplorerDocument().Example("Things.Small", "s.der", EncodingRules.Ber, "1"));    // no modules
            Assert.IsNull(ExampleDocument().Example("Things.Missing", "s.der", EncodingRules.Ber, "1"));      // not a type of the module
            Assert.IsNull(ExampleCode.Write("not what the generator writes", "A.B", null, [], "binary", [], EncodingRules.Ber, "1"));
        }

        // ---------------------------------------------------------------
        // The type the data is a value of.
        // ---------------------------------------------------------------

        [TestMethod]
        public void MatchingType_IsAWholeValueBeforeAPartOfOne()
        {
            // The data is a value of Loose too, and Loose comes first by name: but Loose is a part of Whole.
            var document = new ExplorerDocument();
            document.SetData([0x30, 0x08, 0x06, 0x01, 0x2A, 0x30, 0x03, 0x02, 0x01, 0x05], "binary");
            document.AddModule("Parts.asn",
                "Parts DEFINITIONS ::= BEGIN\n" +
                "-- The file holds a Whole.\n" +
                "Loose ::= SEQUENCE { id OBJECT IDENTIFIER, rest ANY OPTIONAL }\n" +
                "Whole ::= SEQUENCE { id OBJECT IDENTIFIER, inner SEQUENCE { n INTEGER }, more Loose OPTIONAL }\n" +
                "END");
            Assert.AreEqual("Parts.Whole", document.MatchingType());

            // Data that is only a value of a type that is a part of others: that type.
            document.SetData([0x30, 0x03, 0x06, 0x01, 0x2A], "binary");
            Assert.AreEqual("Parts.Loose", document.MatchingType());
        }

        [TestMethod]
        public void MatchingType_IsTheFirstTypeTheDataIsAValueOf()
        {
            var document = new ExplorerDocument();
            Assert.IsNull(document.MatchingType());               // no data, no modules

            document.SetData(Sequence, "binary");
            Assert.IsNull(document.MatchingType());               // no modules

            // Types are tried in the order of their names: Alpha is not it, Number is not it, Record is.
            document.AddModule("Types.asn",
                "Types DEFINITIONS ::= BEGIN Alpha ::= SEQUENCE { a BOOLEAN } Number ::= INTEGER " +
                "Record ::= SEQUENCE { n INTEGER } Wider ::= SEQUENCE { n INTEGER, m INTEGER OPTIONAL } END");
            Assert.AreEqual("Types.Record", document.MatchingType());

            document.SetData([0x01, 0x01, 0xFF], "binary");       // a BOOLEAN: none of the types
            Assert.IsNull(document.MatchingType());

            document.SetData([], "binary");
            Assert.IsNull(document.MatchingType());

            var sample = SampleDocument();
            Assert.AreEqual(Sample.TypeName, sample.MatchingType());
        }

        // ---------------------------------------------------------------
        // The files opened last.
        // ---------------------------------------------------------------

        private static string Listed(RecentFiles recent) =>
            string.Join(" | ", recent.Files.Select(f => (f.Module ? "M " : "D ") + f.Path));

        [TestMethod]
        public void RecentFiles_AreKeptTheLastFirstFromOneRunToTheNext()
        {
            string folder = Path.Combine(Path.GetTempPath(), "MiniBer.Explorer.Tests." + Guid.NewGuid().ToString("N"));
            string store = Path.Combine(folder, "inner", "recent.txt");
            try
            {
                var recent = new RecentFiles(store);                  // no file yet, nor its folder
                Assert.AreEqual(0, recent.Files.Count);

                recent.Add(@"C:\data\a.der", module: false);
                recent.Add(@"C:\data\m.asn", module: true);
                recent.Add(@"C:\data\b.der", module: false);
                recent.Add(@"c:\DATA\A.der", module: false);           // the same file: once, first, as written last
                Assert.AreEqual(@"D c:\DATA\A.der | D C:\data\b.der | M C:\data\m.asn", Listed(recent));

                Assert.AreEqual(Listed(recent), Listed(new RecentFiles(store)));   // another run

                recent.Remove(@"C:\DATA\B.DER");
                recent.Remove(@"C:\data\never.der");
                Assert.AreEqual(@"D c:\DATA\A.der | M C:\data\m.asn", Listed(new RecentFiles(store)));

                for (int i = 0; i < RecentFiles.Most + 3; i++) recent.Add($@"C:\data\{i}.der", module: false);
                Assert.AreEqual(RecentFiles.Most, recent.Files.Count);
                Assert.AreEqual($@"C:\data\{RecentFiles.Most + 2}.der", recent.Files[0].Path);
                Assert.AreEqual(RecentFiles.Most, new RecentFiles(store).Files.Count);

                recent.Clear();
                Assert.AreEqual(0, new RecentFiles(store).Files.Count);

                // Lines that are not of the list are passed over, and no more than the most are read.
                var lines = new List<string> { "", "x", "D\t", "X\tC:\\no", "D C:\\no", "M\tC:\\m.asn", "D\tC:\\d.der" };
                lines.AddRange(Enumerable.Range(0, 20).Select(i => $"D\tC:\\{i}"));
                File.WriteAllLines(store, lines);
                var read = new RecentFiles(store);
                Assert.AreEqual(RecentFiles.Most, read.Files.Count);
                Assert.AreEqual(@"M C:\m.asn", Listed(read).Split(" | ")[0]);
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
        }

        [TestMethod]
        public void RecentFiles_WithNowhereToKeepThem_LastAsLongAsTheProgram()
        {
            var recent = new RecentFiles(null);
            recent.Add("a", module: false);
            recent.Remove("a");
            recent.Add("b", module: true);
            Assert.AreEqual("M b", Listed(recent));
            recent.Clear();
            Assert.AreEqual(0, recent.Files.Count);

            // A place that can't be written or read: a folder where the file should be.
            string folder = Path.Combine(Path.GetTempPath(), "MiniBer.Explorer.Tests." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var blocked = new RecentFiles(folder);
                Assert.AreEqual(0, blocked.Files.Count);
                blocked.Add("a", module: false);
                Assert.AreEqual("D a", Listed(blocked));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        // ---------------------------------------------------------------
        // The colors of JSON, XML and C#.
        // ---------------------------------------------------------------

        // Each part with a color as kind:text, in the order of the text.
        private static string Colors(string text, CodeLanguage language)
        {
            var parts = SyntaxColors.Parts(text, language);
            int end = 0;
            foreach (var part in parts)
            {
                Assert.IsTrue(part.Start >= end && part.Length > 0 && part.Start + part.Length <= text.Length, "parts in order, none over another");
                end = part.Start + part.Length;
            }
            return string.Join(" ", parts.Select(p => $"{p.Kind}:{text.Substring(p.Start, p.Length)}"));
        }

        [TestMethod]
        public void Colors_OfJson()
        {
            Assert.AreEqual(
                "Name:\"id\" Number:-12.5e+3 Name:\"name\" String:\"a \\\"b\\\": c\" Name:\"on\" Keyword:true Name:\"off\" Keyword:false Name:\"none\" Keyword:null Name:\"list\" Number:1 String:\"x\"",
                Colors("{ \"id\": -12.5e+3, \"name\" : \"a \\\"b\\\": c\", \"on\": true, \"off\": false, \"none\": null, \"list\": [1, \"x\"] }", CodeLanguage.Json));

            // What is not JSON has no color, and nothing fails: a word, a string that is not closed.
            Assert.AreEqual("String:\"open", Colors("word - \"open", CodeLanguage.Json));
            Assert.AreEqual("", Colors("", CodeLanguage.Json));
        }

        [TestMethod]
        public void Colors_OfXml()
        {
            Assert.AreEqual(
                "Name:xml Keyword:version String:\"1.0\" Comment:<!-- a <b> --> Name:Order Keyword:id String:\"7\" Keyword:xml:lang String:'en' Name:item-1 Name:item-1 Name:empty Name:Order",
                Colors("<?xml version=\"1.0\"?><!-- a <b> --><Order id=\"7\" xml:lang='en'><item-1>text 12 \"q\"</item-1><empty/></Order>", CodeLanguage.Xml));

            // Not closed: to the end of the text.
            Assert.AreEqual("Comment:<!-- open", Colors("<!-- open", CodeLanguage.Xml));
            Assert.AreEqual("Name:a Keyword:b String:\"open", Colors("<a b=\"open", CodeLanguage.Xml));
        }

        [TestMethod]
        public void Colors_OfCSharp()
        {
            string text =
                "#nullable enable\n" +
                "// a \"comment\"\n" +
                "namespace A.B\n" +
                "{\n" +
                "    /* over\n       lines */\n" +
                "    public sealed partial class Signed\n" +
                "    {\n" +
                "        public const string Oid = \"1.2 \\\" // not a comment\";\n" +
                "        public const long Big = 0x1FL; char c = '\\''; var v = @\"a \"\"b\"\"\nc\";\n" +
                "        public @class Other => $\"{Oid}\";\n" +
                "    }\n" +
                "    enum Color { Red = 1 }\n" +
                "}\n";
            Assert.AreEqual(
                "Keyword:#nullable enable Comment:// a \"comment\" Keyword:namespace " +
                "Comment:/* over\n       lines */ " +
                "Keyword:public Keyword:sealed Keyword:partial Keyword:class Name:Signed " +
                "Keyword:public Keyword:const Keyword:string String:\"1.2 \\\" // not a comment\" " +
                "Keyword:public Keyword:const Keyword:long Number:0x1FL Keyword:char String:'\\'' Keyword:var String:@\"a \"\"b\"\"\nc\" " +
                "Keyword:public String:$\"{Oid}\" " +
                "Keyword:enum Name:Color Number:1",
                Colors(text, CodeLanguage.CSharp));

            // Not closed: to the end of the line or of the text.
            Assert.AreEqual("String:\"open Keyword:int", Colors("\"open\nint x", CodeLanguage.CSharp));
            Assert.AreEqual("Comment:/* open", Colors("/* open", CodeLanguage.CSharp));
            Assert.AreEqual("String:@\"open", Colors("@\"open", CodeLanguage.CSharp));
            Assert.AreEqual("Comment:// last", Colors("// last", CodeLanguage.CSharp));
            Assert.AreEqual("Keyword:#pragma x", Colors("  #pragma x", CodeLanguage.CSharp));
            Assert.AreEqual("", Colors("a # b", CodeLanguage.CSharp));
        }

        [TestMethod]
        public void Colors_OfWhatTheProgramWrites()
        {
            var document = SampleDocument();
            var result = document.Decode(Sample.TypeName, EncodingRules.Der);
            StringAssert.Contains(Colors(result.Json!, CodeLanguage.Json), "Name:\"version\"");
            StringAssert.Contains(Colors(result.Xml!, CodeLanguage.Xml), "Name:Signed");
            StringAssert.Contains(Colors(document.CSharp(Sample.TypeName)!, CodeLanguage.CSharp), "Keyword:class Name:Signed");
        }

        // ---------------------------------------------------------------
        // The C# classes of the modules.
        // ---------------------------------------------------------------

        [TestMethod]
        public void CSharp_IsWhatTheGeneratorWritesForTheModules()
        {
            var document = new ExplorerDocument();
            Assert.IsNull(document.CSharp(null));                 // no modules

            document.AddModule("Broken.asn", "Broken DEFINITIONS ::= BEGIN A ::= END");
            Assert.IsNull(document.CSharp(null));                 // modules that can't be read

            document.ClearModules();
            document.AddModule(Sample.ModuleName, Sample.Module);
            document.AddModule("Other.asn", "Other DEFINITIONS ::= BEGIN Point ::= SEQUENCE { x INTEGER, y INTEGER } END");

            string demo = document.CSharp(Sample.TypeName)!;
            StringAssert.StartsWith(demo, "// Demo.g.cs: written by MiniBer.Generator at compile time.");
            StringAssert.Contains(demo, "namespace MiniBer.Generated.Demo");
            StringAssert.Contains(demo, "public sealed partial class Signed");
            Assert.IsFalse(demo.Contains("class Point"), "only the module of the type");

            string all = document.CSharp(null)!;
            StringAssert.Contains(all, "public sealed partial class Signed");
            StringAssert.Contains(all, "// Other.g.cs: written by MiniBer.Generator at compile time.");
            StringAssert.Contains(all, "public sealed partial class Point");
            Assert.IsFalse(all.Contains("MiniBerGeneratedSchema.g.cs"), "not the file with the texts of the modules");
        }

        // ---------------------------------------------------------------
        // Looking for rows.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Rows_AreFoundByOffsetByByteAndWithTheRowsTheyAreIn()
        {
            var roots = SampleDocument().Decode(Sample.TypeName, EncodingRules.Der).Roots;
            Assert.AreEqual(
                string.Join(" | ", All(roots).Select(i => i.Name)),
                string.Join(" | ", ExplorerDocument.All(roots).Select(i => i.Name)));

            // The value that starts at an offset: the innermost one.
            Assert.AreEqual("id", ExplorerDocument.Find(roots, 7)!.Name);
            Assert.AreEqual("version", ExplorerDocument.Find(roots, 2)!.Name);
            Assert.AreEqual("Signed", ExplorerDocument.Find(roots, 0)!.Name);
            Assert.IsNull(ExplorerDocument.Find(roots, 8));
            Assert.IsNull(ExplorerDocument.Find(roots, 1000));

            // The value a byte belongs to: header or contents, the innermost one.
            Assert.AreEqual("id", ExplorerDocument.FindAt(roots, 7)!.Name);
            Assert.AreEqual("id", ExplorerDocument.FindAt(roots, 17)!.Name);
            Assert.AreEqual("algorithm", ExplorerDocument.FindAt(roots, 6)!.Name);
            Assert.AreEqual("Signed", ExplorerDocument.FindAt(roots, 1)!.Name);
            Assert.AreEqual("subject", ExplorerDocument.FindAt(roots, 40)!.Name);
            Assert.IsNull(ExplorerDocument.FindAt(roots, 53));
            Assert.IsNull(ExplorerDocument.FindAt(roots, -1));

            // The rows a row is in.
            var id = ExplorerDocument.Find(roots, 7)!;
            Assert.AreEqual("Signed | algorithm", string.Join(" | ", ExplorerDocument.PathTo(roots, id).Select(i => i.Name)));
            Assert.AreEqual(0, ExplorerDocument.PathTo(roots, roots[0]).Count);
            Assert.AreEqual(0, ExplorerDocument.PathTo(roots, new TreeItem()).Count);
        }

        [TestMethod]
        public void Row_TellsWhenItIsOpenedOrSelected()
        {
            var item = new TreeItem();
            var changes = new List<string?>();
            item.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

            Assert.IsTrue(item.IsExpanded);
            Assert.IsFalse(item.IsSelected);
            item.IsExpanded = true;       // as it was: nothing to tell
            item.IsSelected = false;
            Assert.AreEqual(0, changes.Count);

            item.IsExpanded = false;
            item.IsSelected = true;
            Assert.AreEqual("IsExpanded | IsSelected", string.Join(" | ", changes));
            Assert.IsFalse(item.IsExpanded);
            Assert.IsTrue(item.IsSelected);
        }

        // ---------------------------------------------------------------
        // What is shown of the data.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Sample_WithItsType_ShowsNamesValuesAndBytes()
        {
            var document = SampleDocument();
            CollectionAssert.Contains(document.TypeNames.ToList(), Sample.TypeName);
            Assert.AreEqual(Sample.ModuleName, string.Join(" | ", document.ModuleNames));

            var result = document.Decode(Sample.TypeName, EncodingRules.Der);
            Assert.IsTrue(result.Checks.All(c => c.Passed), string.Join(" | ", result.Checks.Select(c => c.Text)));
            Assert.AreEqual("OK", result.Checks[0].Mark);

            var rows = All(result.Roots).ToDictionary(i => i.Name + "/" + i.TypeText, i => i);
            Assert.AreEqual("v3 (2)", rows["version/INTEGER"].ValueText);
            Assert.AreEqual("1.2.840.113549.1.1.11", rows["id/ALGORITHM.&id"].ValueText);
            Assert.AreEqual("NULL", rows["parameters/NULL"].ValueText);            // the open type, found from id
            Assert.AreEqual("", rows["parameters/ALGORITHM.&Type"].ValueText);
            Assert.AreEqual("\"MiniBer demo\"", rows["subject/UTF8String"].ValueText);
            Assert.AreEqual("digitalSignature, keyEncipherment", rows["flags/BIT STRING"].ValueText);
            StringAssert.StartsWith(rows["issued/UTCTime"].ValueText, "2026-12-06 12:00:00");

            // Where the bytes of a value are.
            var subject = rows["subject/UTF8String"];
            Assert.AreEqual(35, subject.Offset);
            Assert.AreEqual(2, subject.HeaderLength);
            Assert.AreEqual(12, subject.Length);
            CollectionAssert.Contains(subject.Details, new KeyValuePair<string, string>("Header", "0C 0C"));
            CollectionAssert.Contains(subject.Details, new KeyValuePair<string, string>("Length", "12 bytes"));

            Assert.AreEqual(1, result.Roots.Count);
            Assert.AreEqual(document.Data.Length, result.Roots[0].HeaderLength + result.Roots[0].Length);
            StringAssert.Contains(result.Json, "\"MiniBer demo\"");
            StringAssert.Contains(result.Xml, "<subject>MiniBer demo</subject>");
        }

        [TestMethod]
        public void Sample_WithoutAType_ShowsTheNodes()
        {
            var result = SampleDocument().Decode(null, EncodingRules.Ber);
            Assert.IsNull(result.Json);
            Assert.IsNull(result.Xml);
            Assert.AreEqual("Valid BER", string.Join(" | ", result.Checks.Select(c => c.Text)));

            Assert.AreEqual(
                "SEQUENCE | INTEGER | SEQUENCE | OBJECT IDENTIFIER | NULL | UTCTime | UTF8String | BIT STRING",
                string.Join(" | ", All(result.Roots).Select(i => i.Name)));
            Assert.AreEqual(
                "5 values | 2 | 2 values | 1.2.840.113549.1.1.11 | NULL | 2026-12-06 12:00:00 +00:00 | \"MiniBer demo\" | 3 bits: A0",
                string.Join(" | ", All(result.Roots).Select(i => i.ValueText)));
        }

        [TestMethod]
        public void Nodes_OfEveryKind_AreShown()
        {
            var document = new ExplorerDocument();
            // [0] primitive, [1] constructed with one value, BOOLEAN, ENUMERATED, RELATIVE-OID, GeneralizedTime,
            // PrintableString, an INTEGER that is not one (no contents), a universal type without a name.
            Assert.IsTrue(InputReader.TryFromText(
                "80 02 AB CD  A1 03 01 01 FF  0A 01 02  0D 01 05  18 0F 32 30 32 36 31 32 30 36 31 32 30 30 30 30 5A  13 02 68 69  02 00  1F 7F 00",
                out byte[] bytes, out _));
            document.SetData(bytes, "hexadecimal");
            var rows = All(document.Decode(null, EncodingRules.Ber).Roots).ToList();
            Assert.AreEqual(
                "[0] | [1] | BOOLEAN | ENUMERATED | RELATIVE-OID | GeneralizedTime | PrintableString | INTEGER | [UNIVERSAL 127]",
                string.Join(" | ", rows.Select(i => i.Name)));
            Assert.AreEqual("AB CD", rows[0].ValueText);
            Assert.AreEqual("primitive", rows[0].TypeText);
            Assert.AreEqual("1 value", rows[1].ValueText);
            Assert.AreEqual("constructed", rows[1].TypeText);
            Assert.AreEqual("TRUE", rows[2].ValueText);
            Assert.AreEqual("2", rows[3].ValueText);
            Assert.AreEqual("5", rows[4].ValueText);
            StringAssert.StartsWith(rows[5].ValueText, "2026-12-06 12:00:00");
            Assert.AreEqual("\"hi\"", rows[6].ValueText);
            Assert.AreEqual("", rows[7].ValueText); // not an INTEGER: its bytes, and there are none
        }

        [TestMethod]
        public void LongValues_AreShortenedInTheRow()
        {
            var document = new ExplorerDocument();
            document.AddModule("L.asn", "L DEFINITIONS ::= BEGIN Big ::= SEQUENCE { n INTEGER, o OCTET STRING, t UTF8String, b BIT STRING, l SEQUENCE OF BOOLEAN, c CHOICE { x NULL }, d BOOLEAN DEFAULT TRUE } END");
            var hex = new StringBuilder("30 82 01 20");
            hex.Append(" 02 46 01").Append(string.Concat(Enumerable.Repeat(" 00", 69)));             // 70 bytes
            hex.Append(" 04 64").Append(string.Concat(Enumerable.Repeat(" AA", 100)));
            hex.Append(" 0C 64").Append(string.Concat(Enumerable.Repeat(" 61", 100)));
            hex.Append(" 03 03 00 FF 00");
            hex.Append(" 30 03 01 01 FF");
            hex.Append(" 05 00");
            Assert.IsTrue(InputReader.TryFromText(hex.ToString(), out byte[] bytes, out _));
            document.SetData(bytes, "hexadecimal");

            var result = document.Decode("L.Big", EncodingRules.Der);
            Assert.IsTrue(result.Checks.All(c => c.Passed), string.Join(" | ", result.Checks.Select(c => c.Text)));
            var rows = All(result.Roots).ToDictionary(i => i.Name, i => i);
            Assert.AreEqual("70 bytes", rows["n"].ValueText);
            StringAssert.EndsWith(rows["o"].ValueText, "... (100 bytes)");
            StringAssert.EndsWith(rows["t"].ValueText, "...\"");
            Assert.AreEqual("16 bits: FF 00", rows["b"].ValueText);
            Assert.AreEqual("1 item", rows["l"].ValueText);
            Assert.AreEqual("x", rows["c"].ValueText);
            Assert.AreEqual(-1, rows["d"].Offset);
            CollectionAssert.Contains(rows["d"].Details, new KeyValuePair<string, string>("In the data", "No: the default value"));
            Assert.IsTrue(rows["n"].IsExpanded);
        }

        // ---------------------------------------------------------------
        // What is wrong, and how it is said.
        // ---------------------------------------------------------------

        [TestMethod]
        public void Data_ThatBreaksTheRules_SaysWhich()
        {
            var document = new ExplorerDocument();
            Assert.IsTrue(InputReader.TryFromText("30 80 02 01 05 00 00", out byte[] bytes, out _));
            document.SetData(bytes, "hexadecimal");

            var der = document.Decode(null, EncodingRules.Der);
            Assert.IsFalse(der.Checks[0].Passed);
            Assert.AreEqual("Failed", der.Checks[0].Mark);
            StringAssert.Contains(der.Checks[0].Text, "definite form");
            Assert.AreEqual(1, der.Roots.Count); // still shown
            CollectionAssert.Contains(der.Roots[0].Details, new KeyValuePair<string, string>("Length", "3 bytes, indefinite form"));

            Assert.IsTrue(document.Decode(null, EncodingRules.Ber).Checks[0].Passed);
            Assert.AreEqual(1, document.Decode(null, EncodingRules.Cer).Checks.Count);

            // Not BER at all.
            document.SetData([0x30, 0x05, 0x02], "binary");
            var broken = document.Decode(null, EncodingRules.Der);
            Assert.AreEqual(0, broken.Roots.Count);
            StringAssert.StartsWith(broken.Checks[0].Text, "Not BER data:");

            // Nothing to decode.
            document.SetData([], "binary");
            Assert.AreEqual(0, document.Decode(null, EncodingRules.Der).Checks.Count);
        }

        [TestMethod]
        public void Value_ThatBreaksAConstraint_IsStillShown()
        {
            // subject is empty: SIZE (1..64) is not met.
            var document = SampleDocument(
                "30 27 02 01 02 30 0D 06 09 2A 86 48 86 F7 0D 01 01 0B 05 00 " +
                "17 0D 32 36 31 32 30 36 31 32 30 30 30 30 5A 0C 00 03 02 05 A0");
            var result = document.Decode(Sample.TypeName, EncodingRules.Der);
            var failed = result.Checks.Single(c => !c.Passed);
            StringAssert.StartsWith(failed.Text, "Constraint not met:");
            Assert.AreEqual("Signed", result.Roots[0].Name);
            Assert.IsNotNull(result.Json);
        }

        [TestMethod]
        public void Value_ThatCantBeWritten_IsStillShown()
        {
            // r has a base that is reserved: it is a REAL by its tag, but not a number.
            var document = new ExplorerDocument();
            document.AddModule("M.asn", "M DEFINITIONS AUTOMATIC TAGS ::= BEGIN B ::= SEQUENCE { e INTEGER, r REAL } END");
            document.SetData(new byte[] { 0x30, 0x07, 0x80, 0x01, 0x01, 0x81, 0x02, 0xFF, 0xFF }, "hexadecimal");
            var result = document.Decode("M.B", EncodingRules.Ber);
            StringAssert.StartsWith(result.Checks.Single(c => !c.Passed).Text, "JSON and XML can't be written:");
            Assert.AreEqual("B", result.Roots[0].Name);
            Assert.AreEqual(2, result.Roots[0].Children.Count);
            Assert.IsNull(result.Json);
            Assert.IsNull(result.Xml);
        }

        [TestMethod]
        public void Data_ThatIsNotOfTheType_IsShownAsNodes()
        {
            var document = SampleDocument("30 03 02 01 05");
            var result = document.Decode(Sample.TypeName, EncodingRules.Der);
            StringAssert.StartsWith(result.Checks.Single(c => !c.Passed).Text, "Not a value of Demo.Signed:");
            Assert.AreEqual("SEQUENCE", result.Roots[0].Name);
            Assert.IsNull(result.Json);

            StringAssert.Contains(document.Decode("Demo.Missing", EncodingRules.Der).Checks.Single(c => !c.Passed).Text, "is not a type of the modules");
        }

        [TestMethod]
        public void Modules_ThatCantBeRead_SayWhy()
        {
            var document = SampleDocument();
            document.AddModule("Broken.asn", "Broken DEFINITIONS ::= BEGIN X ::= END");
            Assert.IsNull(document.Schema);
            Assert.IsNotNull(document.SchemaError);
            Assert.AreEqual(0, document.TypeNames.Count);
            var result = document.Decode(null, EncodingRules.Der);
            StringAssert.StartsWith(result.Checks[0].Text, "Modules:");
            Assert.IsFalse(result.Checks[0].Passed);

            // The same name again takes the place of the module.
            document.AddModule("Broken.asn", "Fine DEFINITIONS ::= BEGIN IMPORTS Far FROM Missing; X ::= INTEGER END");
            Assert.IsNull(document.SchemaError);
            Assert.AreEqual(Sample.ModuleName + " | Broken.asn", string.Join(" | ", document.ModuleNames));
            CollectionAssert.Contains(document.TypeNames.ToList(), "Fine.X");
            // What the modules lack is said with the checks, and the data is decoded all the same.
            var reported = document.Decode("Fine.X", EncodingRules.Der);
            Assert.IsTrue(reported.Checks.Any(c => !c.Passed && c.Text.StartsWith("Modules:")));

            document.ClearModules();
            Assert.IsNull(document.Schema);
            Assert.AreEqual(0, document.ModuleNames.Count);
            Assert.ThrowsException<ArgumentNullException>(() => document.SetData(null!, ""));
        }

        // ---------------------------------------------------------------
        // Contents read as nodes, when asked.
        // ---------------------------------------------------------------

        // A SEQUENCE of: an OCTET STRING that holds a SEQUENCE with an INTEGER and an OCTET STRING
        // that holds an INTEGER; a BIT STRING that holds a SEQUENCE; an OCTET STRING of text; and
        // a BIT STRING under the tag [0], that holds a SEQUENCE.
        private const string Wrapped =
            "30 23 " +
            "04 0A 30 08 02 01 05 04 03 02 01 07 " +
            "03 06 00 30 03 02 01 01 " +
            "04 05 68 65 6C 6C 6F " +
            "80 06 00 30 03 02 01 02";

        // Where the values that hold an encoding are in it.
        private static readonly int[] WrappedOffsets = [2, 14, 29];

        private static TreeItem RowAt(DecodeResult result, int offset) => All(result.Roots).First(r => r.Offset == offset);

        [TestMethod]
        public void Contents_AreReadAsNodes_OnlyWhenAsked()
        {
            var document = new ExplorerDocument();
            Assert.IsTrue(InputReader.TryFromText(Wrapped, out byte[] bytes, out string format));
            document.SetData(bytes, format);

            var result = document.Decode(null, EncodingRules.Ber);
            Assert.AreEqual(5, All(result.Roots).Count());
            Assert.IsFalse(All(result.Roots).Any(r => r.ContentsRead));
            // A constructed value has its nodes already.
            Assert.IsFalse(result.Roots[0].CanReadContents);
            Assert.IsFalse(document.ReadContents(result.Roots[0]));

            var octets = RowAt(result, 2);
            Assert.IsTrue(octets.CanReadContents);
            Assert.IsTrue(document.ReadContents(octets));
            Assert.IsTrue(octets.ContentsRead);
            Assert.AreEqual(4, octets.Children.Single().Offset);

            // The rows given afterwards have the nodes too, with the offsets they have in the data.
            result = document.Decode(null, EncodingRules.Der);
            octets = RowAt(result, 2);
            Assert.IsTrue(octets.ContentsRead);
            Assert.IsFalse(octets.CanReadContents);
            Assert.AreEqual("contents as nodes", octets.TypeText);
            Assert.AreEqual("Read as nodes, as asked", octets.Details.Single(d => d.Key == "Contents").Value);
            var sequence = octets.Children.Single();
            Assert.AreEqual("SEQUENCE", sequence.Name);
            Assert.AreEqual("4 2 8", $"{sequence.Offset} {sequence.HeaderLength} {sequence.Length}");
            Assert.AreEqual("6 9", string.Join(" ", sequence.Children.Select(c => c.Offset)));
            Assert.AreEqual("6", sequence.Children[0].Details.Single(d => d.Key == "Offset").Value);

            // Also inside what was read this way.
            Assert.IsTrue(document.ReadContents(RowAt(result, 9)));
            result = document.Decode(null, EncodingRules.Ber);
            var integer = RowAt(result, 9).Children.Single();
            Assert.AreEqual("11 INTEGER 7", $"{integer.Offset} {integer.Name} {integer.ValueText}");
            Assert.AreSame(integer, ExplorerDocument.FindAt(result.Roots, 13));
            Assert.AreEqual(4, ExplorerDocument.PathTo(result.Roots, integer).Count);

            // A BIT STRING holds an encoding after the octet of the unused bits.
            Assert.IsTrue(document.ReadContents(RowAt(result, 14)));
            var bits = RowAt(result, 14);
            Assert.AreEqual(17, bits.Children.Single().Offset);
            StringAssert.Contains(bits.Details.Single(d => d.Key == "Contents").Value, "unused bits");
            // Under another tag it is not known to be one: the octet is passed over if it must be.
            var tagged = RowAt(result, 29);
            Assert.AreEqual("primitive", tagged.TypeText);
            Assert.IsTrue(document.ReadContents(tagged));
            Assert.AreEqual(32, tagged.Children.Single().Offset);
            Assert.AreEqual("primitive, contents as nodes", tagged.TypeText);

            // Contents that are not nodes: the row is left as it is, and nothing is kept.
            var text = RowAt(result, 22);
            Assert.IsTrue(text.CanReadContents);
            Assert.IsFalse(document.ReadContents(text));
            Assert.AreEqual(0, text.Children.Count);
            Assert.IsFalse(text.ContentsRead);
            Assert.IsFalse(RowAt(document.Decode(null, EncodingRules.Ber), 22).ContentsRead);

            // Taken back: the value with its bytes alone, and so what was read inside it.
            document.CloseContents(RowAt(result, 2));
            result = document.Decode(null, EncodingRules.Ber);
            Assert.AreEqual(0, RowAt(result, 2).Children.Count);
            Assert.IsFalse(All(result.Roots).Any(r => r.Offset == 9));
            Assert.IsTrue(RowAt(result, 14).ContentsRead);

            // Other data: nothing of what was asked for the data before.
            document.SetData(bytes, format);
            Assert.IsFalse(All(document.Decode(null, EncodingRules.Ber).Roots).Any(r => r.ContentsRead));
        }

        [TestMethod]
        public void Contents_AreReadAsNodes_AlsoWithAType()
        {
            var document = new ExplorerDocument();
            document.AddModule("Wrapped.asn",
                "Wrapped DEFINITIONS ::= BEGIN T ::= SEQUENCE { a OCTET STRING, b BIT STRING, c OCTET STRING, d [0] IMPLICIT BIT STRING } END");
            Assert.IsTrue(InputReader.TryFromText(Wrapped, out byte[] bytes, out string format));
            document.SetData(bytes, format);

            var result = document.Decode("Wrapped.T", EncodingRules.Der);
            Assert.IsTrue(result.Checks.All(c => c.Passed));
            foreach (int offset in WrappedOffsets) Assert.IsTrue(document.ReadContents(RowAt(result, offset)));
            Assert.IsFalse(document.ReadContents(RowAt(result, 22)));

            result = document.Decode("Wrapped.T", EncodingRules.Der);
            Assert.AreEqual("a b c d", string.Join(" ", result.Roots[0].Children.Select(c => c.Name)));
            Assert.AreEqual("OCTET STRING, contents as nodes", RowAt(result, 2).TypeText);
            Assert.AreEqual("4 17 32", string.Join(" ", WrappedOffsets.Select(o => RowAt(result, o).Children.Single().Offset)));
            Assert.AreEqual("SEQUENCE", RowAt(result, 32).Name);
            // The value is the one of the type all the same.
            Assert.IsNotNull(result.Json);

            // And without the type the same values are still read.
            result = document.Decode(null, EncodingRules.Der);
            Assert.AreEqual(3, All(result.Roots).Count(r => r.ContentsRead));
        }

        // ---------------------------------------------------------------
        // What writes the C# classes, given modules written to harm.
        // ---------------------------------------------------------------

        [TestMethod]
        [DataRow("\n")]
        [DataRow("\r")]
        [DataRow("\u0085")]
        [DataRow("\u2028")]
        [DataRow("\u2029")]
        public void Emitter_LineEndInAStringOfTheModule_StaysInTheComment(string lineEnd)
        {
            // The type is written in a comment of one line: what follows a line end would be C#.
            string module = "M DEFINITIONS ::= BEGIN T ::= SEQUENCE { a UTF8String DEFAULT \"x" + lineEnd +
                "} public static class Injected { } //\" } END";
            var schema = MiniBer.Schema.Asn1Schema.Parse(module);

            var files = new MiniBer.Generator.Emitter(schema, "Root").Emit([module]).ToList();

            foreach (var (_, source) in files.Skip(1)) // the first file holds the text of the modules, in a string
            {
                foreach (string line in source.Split('\n', '\r', '\u0085', '\u2028', '\u2029'))
                {
                    Assert.IsFalse(line.TrimStart().StartsWith("} public static class Injected", StringComparison.Ordinal), line);
                }
                StringAssert.Contains(source, "public static class Injected { } //"); // still there, in the comment
            }
        }

        [TestMethod]
        [DataRow("T ::= SEQUENCE OF T")]
        [DataRow("F ::= SET OF SEQUENCE OF F")]
        [DataRow("A ::= SEQUENCE OF B B ::= SET OF A")]
        public void Emitter_ListOfItself_ThrowsAsn1SchemaException(string body)
        {
            string module = "M DEFINITIONS ::= BEGIN " + body + " END";
            var schema = MiniBer.Schema.Asn1Schema.Parse(module);

            var ex = Assert.ThrowsException<MiniBer.Schema.Asn1SchemaException>(() =>
                new MiniBer.Generator.Emitter(schema, "Root").Emit([module]).ToList());

            StringAssert.Contains(ex.Message, "is a list of itself");
        }
    }
}
#endif
