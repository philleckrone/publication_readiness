using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using PublicationReadiness;

namespace PublicationReadinessTests
{
    /// <summary>
    /// The project's versification for the test host (1.12; the plugin uses the plugin API's IVersification):
    /// Settings.xml Versification 1-6 = org/lxx/vul/eng/rsc/rso .vrs from the repo's Versifications folder
    /// (PR_VRSDIR overrides), then the project's custom.vrs over it. A book line sets the last verse of each
    /// chapter it lists ("GEN 1:31 2:25"); "-MAT 17:21" excludes a verse; mappings (=) and segments (*) are skipped.
    /// </summary>
    public sealed class VrsFile
    {
        private static readonly string[] Names = { "", "org", "lxx", "vul", "eng", "rsc", "rso" };
        private static readonly Regex ChapterVerse = new Regex(@"^([0-9]+):([0-9]+)$", RegexOptions.CultureInvariant);
        private static readonly Regex Excluded = new Regex(@"^-\s*([0-9A-Z]{3})\s+([0-9]+):([0-9]+)", RegexOptions.CultureInvariant);

        private readonly Dictionary<int, List<int>> lastVerses = new Dictionary<int, List<int>>();
        private readonly HashSet<long> excluded = new HashSet<long>();

        /// <summary>The project's versification, or null when its .vrs file is not found.</summary>
        public static VrsFile ForProject(string projectDir, string versificationSetting)
        {
            int n;
            if (!int.TryParse((versificationSetting ?? "4").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < 1 || n > 6) n = 4;
            string dir = Folder();
            if (dir == null) return null;
            string path = Path.Combine(dir, Names[n] + ".vrs");
            if (!File.Exists(path)) return null;
            var v = new VrsFile();
            v.Read(path);
            string custom = Path.Combine(projectDir, "custom.vrs");
            if (File.Exists(custom)) v.Read(custom);
            return v;
        }

        private static string Folder()
        {
            string env = Environment.GetEnvironmentVariable("PR_VRSDIR");
            if (!string.IsNullOrEmpty(env)) return env;
            for (string d = AppDomain.CurrentDomain.BaseDirectory; d != null; d = Path.GetDirectoryName(d))
            {
                string candidate = Path.Combine(d, "Versifications");
                if (File.Exists(Path.Combine(candidate, "eng.vrs"))) return candidate;
                if (Path.GetDirectoryName(d) == d) break;
            }
            return null;
        }

        private void Read(string path)
        {
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw;
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0 || line.Contains("=") || line.StartsWith("*", StringComparison.Ordinal)) continue;
                Match ex = Excluded.Match(line);
                if (ex.Success)
                {
                    int b = Books.Number(ex.Groups[1].Value);
                    if (b > 0) excluded.Add(Key(b, int.Parse(ex.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(ex.Groups[3].Value, CultureInfo.InvariantCulture)));
                    continue;
                }
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                int book = Books.Number(parts[0]);
                if (book <= 0) continue;
                List<int> list;
                if (!lastVerses.TryGetValue(book, out list)) lastVerses[book] = list = new List<int>();
                for (int i = 1; i < parts.Length; i++)
                {
                    Match m = ChapterVerse.Match(parts[i]);
                    if (!m.Success) continue;
                    int c = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int v = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                    while (list.Count < c) list.Add(0);
                    list[c - 1] = v;
                }
            }
        }

        private static long Key(int b, int c, int v)
        {
            return (long)b * 1000000 + c * 1000 + v;
        }

        public int LastChapter(int book)
        {
            List<int> list;
            return lastVerses.TryGetValue(book, out list) ? list.Count : 0;
        }

        public int LastVerse(int book, int chapter)
        {
            List<int> list;
            return lastVerses.TryGetValue(book, out list) && chapter >= 1 && chapter <= list.Count ? list[chapter - 1] : 0;
        }

        public bool IsExcluded(int book, int chapter, int verse)
        {
            return excluded.Contains(Key(book, chapter, verse));
        }
    }
}
