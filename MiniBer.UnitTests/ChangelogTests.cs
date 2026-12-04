namespace MiniBer.UnitTests
{
    /// <summary>
    /// The package carries CHANGELOG-NUGET.md as its release notes: the versions of the current major
    /// version, as they are in CHANGELOG.md, which has them all. The two are written by hand: here
    /// they are checked to say the same.
    /// </summary>
    [TestClass]
    public sealed class ChangelogTests
    {
        /// <summary>The longest release notes NuGet takes.</summary>
        private const int NuGetLimit = 35000;

        private static string Read(string name) =>
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Changelogs", name)).Replace("\r\n", "\n");

        /// <summary>The sections of a changelog, by their heading ("4.0.0", "Unreleased"), in order.</summary>
        private static List<KeyValuePair<string, string>> Sections(string text) =>
            text.Split(Arr.Of("\n## "), StringSplitOptions.None)
                .Skip(1)
                .Select(s => new KeyValuePair<string, string>(s.Split('\n')[0].Trim(), s.TrimEnd()))
                .ToList();

        [TestMethod]
        public void NuGetChangelog_IsTheCurrentMajorVersionOfTheFullOne()
        {
            string full = Read("CHANGELOG.md");
            string package = Read("CHANGELOG-NUGET.md");
            var all = Sections(full);
            var shown = Sections(package);

            Assert.AreEqual(full.Split('\n')[0], package.Split('\n')[0]); // the title
            Assert.IsTrue(shown.Count > 0);

            // What it has is the beginning of the full one, word for word.
            for (int i = 0; i < shown.Count; i++)
            {
                Assert.AreEqual(all[i].Key, shown[i].Key);
                Assert.AreEqual(all[i].Value, shown[i].Value, $"The section {shown[i].Key} is not the same in the two changelogs.");
            }

            // And it has every version of the current major version, and none of the others.
            string major = all.First(s => char.IsDigit(s.Key[0])).Key.Split('.')[0];
            var expected = all.Where(s => s.Key == "Unreleased" || s.Key.Split('.')[0] == major).Select(s => s.Key).ToList();
            CollectionAssert.AreEqual(expected, shown.Select(s => s.Key).ToList());
            StringAssert.Contains(package, $"Versions {major}.x.");
            StringAssert.Contains(package, "https://github.com/spallaro/MiniBer/blob/main/CHANGELOG.md");

            Assert.IsTrue(package.Length < NuGetLimit, $"{package.Length} characters: NuGet takes {NuGetLimit} at most.");
        }
    }
}
