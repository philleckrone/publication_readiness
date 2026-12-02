using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using ProjectSettings;

namespace PublicationReadiness
{
    /// <summary>Everything read once from the project, shared by the sections.</summary>
    public sealed class ProjectData
    {
        public IReadinessSource Source;
        public string Dir;
        /// <summary>The books to be published; the others are not read.</summary>
        public BookChoice Choice = new BookChoice();
        public string ChoiceText = "";
        public bool ChoiceIsAll = true;
        public List<SettingItem> Settings = new List<SettingItem>();
        public List<SettingItem> Language;
        public StyleSheets Styles;
        public readonly Dictionary<int, string> Usfm = new Dictionary<int, string>();
        public readonly Dictionary<int, BookText> Texts = new Dictionary<int, BookText>();
        /// <summary>The MD5 of each chosen book's WHOLE text (CheckingStatus.xml is per whole book), taken before
        /// a priority's chapters are cut (1.7).</summary>
        public readonly Dictionary<int, string> BookHashes = new Dictionary<int, string>();
        /// <summary>The \c numbers of each chosen book's whole text (1.7: chapters a priority names but the book lacks).</summary>
        public readonly Dictionary<int, HashSet<int>> ChaptersPresent = new Dictionary<int, HashSet<int>>();
        /// <summary>The progress line (sections that take long say what they are doing).</summary>
        public Scanner.Progress Progress;
        /// <summary>Text elements used in the chosen books (NFC) with their first place, and the books' publishable
        /// text tokens (Project Settings' UsfmTextTokens); filled by step 3.</summary>
        public Dictionary<string, Place> CharsFirst;
        public List<List<TextTok>> TokenBooks;

        public string Setting(string name)
        {
            return SettingsFile.ValueOf(Settings, name);
        }

        public string FilePath(string name)
        {
            return Dir != null ? Path.Combine(Dir, name) : null;
        }

        public bool HasFile(string name)
        {
            string p = FilePath(name);
            return p != null && File.Exists(p);
        }

        public IEnumerable<int> ScriptureBooks
        {
            get { return Texts.Keys.Where(Books.IsScripture).OrderBy(b => b); }
        }
    }

    /// <summary>
    /// Works out every section of the publication checklist. Read-only: it reads the project folder
    /// and the books and writes nothing. Paratext-free, so the test host runs it on project folders.
    /// </summary>
    public static partial class Scanner
    {
        /// <summary>Paratext's program folder (Terms\Lists, ParallelPassages). The plugin sets it; else probed.</summary>
        public static string ParatextFolder;

        /// <summary>How many places a finding keeps (the count says how many there are).</summary>
        public const int MaxPlaces = 2000;

        public delegate void Progress(string message);

        public static Report Run(IReadinessSource source, Strings s, Progress progress, BookChoice choice = null)
        {
            if (progress == null) progress = delegate { };
            if (choice == null) choice = new BookChoice();
            var report = new Report
            {
                ProjectName = source.ProjectName,
                ProjectDirectory = source.ProjectDirectory,
                When = DateTime.Now,
                ToolVersion = Strings.ToolVersion,
            };
            ProjectData d = Load(source, s, progress, report, choice);
            d.Progress = progress;
            report.BookCount = d.Texts.Count;
            report.BooksPresent = source.Books.Count;
            report.BookChoiceText = d.ChoiceText;
            report.ExcludedBooks = choice.Key;
            report.NotInProject = NotInProject(d);

            var sections = new List<KeyValuePair<string, Func<ProjectData, Strings, Section, int>>>
            {
                Pair("settings", SettingsSection),
                Pair("checks", ChecksSection),
                Pair("inventories", InventoriesSection),
                Pair("markers", MarkersSection),
                Pair("wordlist", WordlistSection),
                Pair("terms", TermsSection),
                Pair("parallel", ParallelSection),
                Pair("special", SpecialSection),
                Pair("titles", TitlesSection),
                Pair("other", OtherSection),
                Pair("notes", NotesSection),
                Pair("phils", PhilsSection),
            };
            foreach (var kv in sections)
            {
                var section = new Section { Id = kv.Key, Title = s["S_" + kv.Key], Advice = s["A_" + kv.Key] };
                progress(s.F("Working", section.Title));
                Stopwatch w = Stopwatch.StartNew();
                try
                {
                    kv.Value(d, s, section);
                }
                catch (Exception e)
                {
                    section.Findings.Clear();
                    section.Error = s.F("SectionFailed", e.Message);
                }
                report.Timings[kv.Key] = w.Elapsed;
                report.Sections.Add(section);
            }
            foreach (Section sec in report.Sections)
                foreach (Finding f in sec.Findings)
                    f.Open = OpenTarget(sec.Id, f.Id);
            return report;
        }

        /// <summary>
        /// The books and chapters the chosen priorities name that the project does not have ("LUK, GEN 51-60"),
        /// or "" (1.7, the user's rule: the choice applies as it is, and what is missing is only named).
        /// </summary>
        internal static string NotInProject(ProjectData d)
        {
            IDictionary<int, SortedSet<int>> sel = d.Choice.Selection;
            if (sel == null) return "";
            var parts = new List<string>();
            foreach (var kv in sel.OrderBy(x => x.Key))
            {
                HashSet<int> present;
                if (!d.Texts.ContainsKey(kv.Key) || !d.ChaptersPresent.TryGetValue(kv.Key, out present)) { parts.Add(Books.Code(kv.Key)); continue; }
                if (kv.Value == null) continue;
                List<int> lacking = kv.Value.Where(c => !present.Contains(c)).ToList();
                if (lacking.Count > 0) parts.Add(Books.Code(kv.Key) + " " + TranslationPriorities.RangeText(lacking));
            }
            return string.Join("; ", parts.ToArray());
        }

        /// <summary>
        /// The Paratext tool that deals with a finding, already filtered ("Open in Paratext", 1.5; the user's
        /// list: wordlist, Biblical Terms, parallel passages, basic checks, inventories). See ParatextOpen.
        /// </summary>
        public static string OpenTarget(string section, string finding)
        {
            switch (section + "/" + finding)
            {
                case "wordlist/wrong": return "wordlist:2";        // incorrect spellings still in the text
                case "wordlist/summary": return "wordlist:3";      // undecided spellings
                case "terms/summary":
                case "terms/nonames":
                case "terms/noother": return "terms:1";            // missing renderings
                case "parallel/summary": return "parallel:1";      // not yet checked
                case "parallel/changed": return "parallel:2";      // text changed since
                case "inventories/chars": return "inventory:chars:3";        // undecided
                case "inventories/charsinvalid": return "inventory:chars:2"; // invalid
                case "inventories/punct": return "inventory:punct:3";
                case "inventories/punctinvalid": return "inventory:punct:2";
            }
            if (section == "checks" && finding.StartsWith("check-", StringComparison.Ordinal)) return "check:" + finding.Substring(6);
            return "";
        }

        private static KeyValuePair<string, Func<ProjectData, Strings, Section, int>> Pair(string id, Func<ProjectData, Strings, Section, int> f)
        {
            return new KeyValuePair<string, Func<ProjectData, Strings, Section, int>>(id, f);
        }

        private static ProjectData Load(IReadinessSource source, Strings s, Progress progress, Report report, BookChoice choice)
        {
            Stopwatch w = Stopwatch.StartNew();
            var d = new ProjectData { Source = source, Dir = source.ProjectDirectory, Choice = choice };
            d.ChoiceIsAll = choice.IncludesAll(source.Books);
            d.ChoiceText = choice.Describe(source.Books, s);
            if (d.HasFile("Settings.xml"))
            {
                try { d.Settings = SettingsFile.Read(d.FilePath("Settings.xml")); }
                catch (Exception) { }
                try { d.Language = LdmlFile.Read(d.Dir, d.Setting("LanguageIsoCode")); }
                catch (Exception) { d.Language = null; }
            }
            d.Styles = StyleSheets.Load(d.Dir, d.Setting("StyleSheet"));
            IList<int> books = source.Books.Where(choice.Includes).ToList();
            for (int i = 0; i < books.Count; i++)
            {
                progress(s.F("Reading", Books.Code(books[i]), i + 1, books.Count));
                string usfm = null;
                try { usfm = source.GetBook(books[i]); }
                catch (Exception) { }
                if (string.IsNullOrEmpty(usfm)) continue;
                d.BookHashes[books[i]] = BookHash(usfm);
                var present = new HashSet<int>();
                foreach (Match cm in Regex.Matches(usfm, @"\\c[ \t]+(\d+)")) present.Add(int.Parse(cm.Groups[1].Value, CultureInfo.InvariantCulture));
                d.ChaptersPresent[books[i]] = present;
                // A priority that names some chapters (1.7): the others are cut, so every step that reads the
                // text follows; the header and introduction stay with the book.
                SortedSet<int> chapters = choice.ChaptersOf(books[i]);
                if (chapters != null) usfm = ChapterCutter.Keep(usfm, chapters);
                d.Usfm[books[i]] = usfm;
                d.Texts[books[i]] = BookText.Parse(books[i], usfm, d.Styles);
            }
            report.Timings["read"] = w.Elapsed;
            return d;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Gives the finding with that id (if the section has it) its "what to do" line.</summary>
        private static void Act(Section sec, string id, string action)
        {
            foreach (Finding f in sec.Findings)
                if (f.Id == id) f.Action = action;
        }

        /// <summary>Gives the finding with that id (if the section has it) its short spreadsheet value.</summary>
        private static void Val(Section sec, string id, string value)
        {
            foreach (Finding f in sec.Findings)
                if (f.Id == id) f.Value = value ?? "";
        }

        private static Finding AddPlaces(Finding f, IEnumerable<Place> places)
        {
            foreach (Place p in places)
            {
                if (f.Places.Count >= MaxPlaces) break;
                f.Places.Add(p);
            }
            return f;
        }

        /// <summary>"a, b, c (and n more)".</summary>
        private static string ListText(Strings s, IList<string> items, int max = 12)
        {
            if (items.Count <= max) return string.Join(", ", items.ToArray());
            return string.Join(", ", items.Take(max).ToArray()) + " " + s.F("Truncated", items.Count - max);
        }

        private static XmlReader OpenXml(string path)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true };
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            settings.CloseInput = true;
            return XmlReader.Create(stream, settings);
        }

        /// <summary>"MAT 5:2-3" to book, chapter, first and last verse.</summary>
        internal static bool ParseRef(string text, out int book, out int chapter, out int v1, out int v2)
        {
            book = chapter = v1 = v2 = 0;
            Match m = Regex.Match(text ?? "", @"^\s*([0-9A-Z]{3})\s+(\d+)(?::(\d+)(?:-(\d+))?)?");
            if (!m.Success) return false;
            book = Books.Number(m.Groups[1].Value);
            chapter = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            v1 = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            v2 = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : v1;
            return book > 0;
        }

        internal static string FindParatextFolder()
        {
            if (ParatextFolder != null && Directory.Exists(ParatextFolder)) return ParatextFolder;
            string env = Environment.GetEnvironmentVariable("PR_PARATEXT");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return env;
            var roots = new[] { Environment.GetEnvironmentVariable("ProgramW6432"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
            foreach (string root in roots.Where(r => !string.IsNullOrEmpty(r)))
            {
                string dir = Path.Combine(root, "Paratext 9");
                if (Directory.Exists(Path.Combine(dir, "Terms"))) return dir;
            }
            return null;
        }

        /// <summary>Letters and digits only, lower case, NFC: for comparing a text with an older copy.</summary>
        internal static string Comparable(string text)
        {
            var sb = new StringBuilder();
            foreach (char c in (text ?? "").Normalize(NormalizationForm.FormC))
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        /// <summary>The checksum Paratext stores in CheckingStatus.xml: MD5 of the book text in UTF-16 LE, upper-case hex.</summary>
        public static string BookHash(string usfm)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] hash = md5.ComputeHash(Encoding.Unicode.GetBytes(usfm ?? ""));
                var sb = new StringBuilder();
                foreach (byte b in hash) sb.Append(b.ToString("X2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }
}
