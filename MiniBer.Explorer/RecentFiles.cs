/*
 * © 2026 Sebastiano Pallaro
 * Released under the terms of MIT license.
 * Please see LICENSE.md for more details.
 */
using System.IO;

namespace MiniBer.Explorer
{
    /// <summary>A file that was opened: as data, or as ASN.1 modules.</summary>
    public readonly record struct RecentFile(string Path, bool Module);

    /// <summary>
    /// The files opened last, the most recent first, kept in a text file from one run of the
    /// program to the next.
    /// </summary>
    public sealed class RecentFiles
    {
        /// <summary>No more files than these are kept.</summary>
        public const int Most = 10;

        private readonly string? store;
        private readonly List<RecentFile> files = [];

        /// <param name="store">The file the list is kept in; null to keep it in memory alone.</param>
        public RecentFiles(string? store)
        {
            this.store = store;
            Read();
        }

        /// <summary>The list of the user of this system.</summary>
        public static RecentFiles ForUser() => new(System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniBer.Explorer", "recent.txt"));

        public IReadOnlyList<RecentFile> Files => files;

        /// <summary>Puts a file first in the list. The same file is in the list once, whatever the case of its path.</summary>
        public void Add(string path, bool module)
        {
            ArgumentNullException.ThrowIfNull(path);
            Take(path);
            files.Insert(0, new RecentFile(path, module));
            if (files.Count > Most) files.RemoveRange(Most, files.Count - Most);
            Write();
        }

        /// <summary>Takes a file out of the list: one that is not there any more.</summary>
        public void Remove(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (Take(path)) Write();
        }

        public void Clear()
        {
            files.Clear();
            Write();
        }

        private bool Take(string path) =>
            files.RemoveAll(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase)) > 0;

        // A line for each file: M or D, a tab, the path. What can't be read is no list at all.
        private void Read()
        {
            if (store == null) return;
            try
            {
                foreach (string line in File.Exists(store) ? File.ReadAllLines(store) : [])
                {
                    if (line.Length > 2 && line[1] == '\t' && (line[0] == 'M' || line[0] == 'D') && files.Count < Most)
                    {
                        files.Add(new RecentFile(line.Substring(2), line[0] == 'M'));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                files.Clear();
            }
        }

        private void Write()
        {
            if (store == null) return;
            try
            {
                if (System.IO.Path.GetDirectoryName(store) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
                File.WriteAllLines(store, files.Select(f => (f.Module ? "M" : "D") + "\t" + f.Path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The list can't be kept: it lasts as long as the program runs.
            }
        }
    }
}
