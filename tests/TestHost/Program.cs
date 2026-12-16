using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PublicationReadiness;

namespace PublicationReadinessTests
{
    /// <summary>A project folder of SFM files (Settings.xml naming and encoding).</summary>
    public class FolderSource : IReadinessSource, IVersificationInfo, IMissingRenderings
    {
        // 1.12: the versification from the .vrs files (VrsFile), the missing renderings from ParatextData (PR_PTDATA=1).
        private VrsFile vrs;
        private bool vrsRead;
        private ParatextTerms terms;
        private string termsWhy;

        private VrsFile Vrs
        {
            get
            {
                if (!vrsRead)
                {
                    vrsRead = true;
                    string setting = null;
                    try
                    {
                        string xml = File.ReadAllText(Path.Combine(folder, "Settings.xml"));
                        Match m = Regex.Match(xml, "<Versification>\\s*([0-9]+)\\s*</Versification>");
                        if (m.Success) setting = m.Groups[1].Value;
                    }
                    catch (Exception) { }
                    vrs = VrsFile.ForProject(folder, setting);
                }
                return vrs;
            }
        }

        public int LastChapter(int bookNum) { return Vrs != null ? Vrs.LastChapter(bookNum) : 0; }
        public int LastVerse(int bookNum, int chapter) { return Vrs != null ? Vrs.LastVerse(bookNum, chapter) : 0; }
        public bool IsExcluded(int bookNum, int chapter, int verse) { return Vrs != null && Vrs.IsExcluded(bookNum, chapter, verse); }

        public string RenderingsProblem
        {
            get
            {
                if (!PtData.Wanted) return "";
                if (terms == null && termsWhy == null)
                {
                    object scr = PtData.ScrTextOf(folder, out termsWhy);
                    if (scr != null) terms = new ParatextTerms(scr);
                }
                return terms != null ? terms.Problem : termsWhy;
            }
        }

        public IList<TermPlace> MissingRenderings(Func<int, int, bool> include, Action<int, int> progress)
        {
            return RenderingsProblem == null ? terms.Find(include, progress) : null;
        }

        private readonly string folder, name;
        private readonly BookFiles files;
        public readonly List<string> GoTos = new List<string>();

        public FolderSource(string folder)
        {
            this.folder = Path.GetFullPath(folder).TrimEnd('\\');
            name = Path.GetFileName(this.folder);
            files = new BookFiles(this.folder);
        }

        /// <summary>A folder source; with PR_STAGEISSUES set, one that also gives fake stage issues (1.10).</summary>
        public static FolderSource Make(string folder)
        {
            string file = Environment.GetEnvironmentVariable("PR_STAGEISSUES");
            return string.IsNullOrEmpty(file) ? new FolderSource(folder) : new FolderSourceWithIssues(folder, file);
        }

        public string ProjectName { get { return name; } }
        public string ProjectDirectory { get { return folder; } }
        public IList<int> Books { get { return files.Numbers; } }

        public string GetBook(int bookNum)
        {
            return files.Read(bookNum);
        }

        public bool MapVerse(string versification, int bookNum, int chapter, int verse, out int newChapter, out int newVerse)
        {
            newChapter = chapter;
            newVerse = verse;
            return false;   // the test host does not map versifications
        }

        public void GoTo(int bookNum, int chapter, int verse)
        {
            GoTos.Add(PublicationReadiness.Books.Code(bookNum) + " " + chapter + ":" + verse);
            string log = Environment.GetEnvironmentVariable("PR_GOTOLOG");
            if (!string.IsNullOrEmpty(log)) File.AppendAllText(log, GoTos[GoTos.Count - 1] + Environment.NewLine);
        }
    }

    /// <summary>
    /// Fake Paratext issue counts of the plan's checks (1.10): PR_STAGEISSUES = a file of tab-separated lines
    /// "BOOK  checkId  count  description  [chapters, one per issue, comma separated]"; "BOOK  -" = the book
    /// could not be read; a first line "PROBLEM  text" = this Paratext cannot give them. Lines starting # are skipped.
    /// </summary>
    public sealed class FolderSourceWithIssues : FolderSource, IStageIssues
    {
        private readonly Dictionary<int, List<CheckIssues>> byBook = new Dictionary<int, List<CheckIssues>>();
        private readonly HashSet<int> unread = new HashSet<int>();
        private readonly string problem;

        public FolderSourceWithIssues(string folder, string file) : base(folder)
        {
            foreach (string line in File.ReadAllLines(file))
            {
                if (line.Trim().Length == 0 || line.StartsWith("#")) continue;
                string[] f = line.Split('\t');
                if (f[0] == "PROBLEM") { problem = f.Length > 1 ? f[1] : "?"; continue; }
                int book = PublicationReadiness.Books.Number(f[0]);
                if (book == 0) continue;
                if (f.Length < 3) { unread.Add(book); continue; }
                var ci = new CheckIssues { TaskId = f[1], Count = int.Parse(f[2]), Description = f.Length > 3 ? f[3] : "" };
                if (f.Length > 4 && f[4].Trim().Length > 0)
                    ci.Chapters = f[4].Split(',').Select(c => int.Parse(c.Trim())).ToList();
                List<CheckIssues> list;
                if (!byBook.TryGetValue(book, out list)) byBook[book] = list = new List<CheckIssues>();
                list.Add(ci);
            }
        }

        public string IssuesProblem { get { return problem; } }

        public IList<CheckIssues> IssuesFor(int bookNum)
        {
            if (unread.Contains(bookNum)) return null;
            List<CheckIssues> list;
            return byBook.TryGetValue(bookNum, out list) ? list : new List<CheckIssues>();
        }
    }

    /// <summary>"Open in Paratext" in the test host: logs "target BOOK chapter" to PR_OPENLOG (no log = no button).
    /// PR_OPENNOT = targets (kind prefixes) this fake cannot open, comma separated.</summary>
    public sealed class LogOpener : IOpenInParatext
    {
        private readonly string log;
        public LogOpener(string log) { this.log = log; }

        public bool CanOpen(string target)
        {
            string not = Environment.GetEnvironmentVariable("PR_OPENNOT") ?? "";
            foreach (string n in not.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (target.StartsWith(n.Trim(), StringComparison.Ordinal)) return false;
            return !string.IsNullOrEmpty(target);
        }

        public string Open(string target, int book, int chapter)
        {
            File.AppendAllText(log, target + " " + (book > 0 ? PublicationReadiness.Books.Code(book) : "-") + " " + chapter + Environment.NewLine);
            return null;
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            PtData.HookResolve();
            if (args.Length < 1) return Usage();
            try
            {
                switch (args[0])
                {
                    case "scan": return Scan(args);
                    case "hash": return Hash(args);
                    case "strings": return CheckStrings();
                    case "marks": return ListMarks(args);
                    case "form": return ShowForm(args);
                    case "multi": return Multi(args);
                    case "projects": return ShowProjects(args);
                    case "books": return SetBooks(args);
                    case "priorities": return ListPriorities(args);
                    default: return Usage();
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("ERROR: " + e);
                return 1;
            }
        }

        private static int Usage()
        {
            Console.Error.WriteLine("PublicationReadinessTestHost scan FOLDER [LANG] [--places N] [--timings]");
            Console.Error.WriteLine("PublicationReadinessTestHost books FOLDER \"EXCLUDED CODES\"   (saves the book choice; \"\" = every book)");
            Console.Error.WriteLine("    scan/multi use the folder's saved choice; PR_BOOKS=\"MAT MRK...\" (included codes) overrides it; scan --history compares and saves");
            Console.Error.WriteLine("PublicationReadinessTestHost hash FOLDER      (book MD5s vs CheckingStatus.xml)");
            Console.Error.WriteLine("PublicationReadinessTestHost marks [LANG]     (the advice box's highlighted words in every Act_/Wh_ text; exit 1 = a 'please' text without one)");
            Console.Error.WriteLine("PublicationReadinessTestHost strings          (keys missing in ES/FR)");
            Console.Error.WriteLine("PublicationReadinessTestHost multi OUT.xlsx LANG FOLDER...   (the several-projects spreadsheet)");
            Console.Error.WriteLine("PublicationReadinessTestHost projects ROOT [LANG]   (the several-projects window over ROOT's project folders;");
            Console.Error.WriteLine("    PR_SAVEAS = save there without asking, PR_PROJECTS_SETTINGS = the remembered-projects file)");
            return 2;
        }

        private static int Scan(string[] args)
        {
            if (args.Length < 2) return Usage();
            string lang = args.Length > 2 && !args[2].StartsWith("--") ? args[2] : "en";
            int maxPlaces = 3;
            int i = Array.IndexOf(args, "--places");
            if (i > 0 && i + 1 < args.Length) maxPlaces = int.Parse(args[i + 1]);
            bool timings = args.Contains("--timings");
            var source = FolderSource.Make(args[1]);
            Stopwatch w = Stopwatch.StartNew();
            Report report = Scanner.Run(source, Strings.For(lang), null, ChoiceFor(source));
            Console.WriteLine("# " + report.ProjectName + "  books " + source.Books.Count + "  read " + report.BookCount + "  " + w.ElapsedMilliseconds + " ms");
            Console.WriteLine("# choice " + report.BookChoiceText + "  excluded [" + report.ExcludedBooks + "]");
            if (args.Contains("--history"))
            {
                Snapshot.CompareWithLast(report);
                Console.WriteLine("# compared with " + (report.PreviousWhen.HasValue ? report.PreviousWhen.Value.ToString("o") : "(none)"));
                Snapshot.Save(report);
                HtmlExport.WriteDefault(report, Strings.For(lang));   // as the window does after a scan
            }
            foreach (Section s in report.Sections)
            {
                Console.WriteLine("== " + s.Id + " [" + s.Level + "] " + s.Title);
                if (s.Error != null) Console.WriteLine("  ERROR " + s.Error);
                foreach (Finding f in s.Findings)
                {
                    Console.WriteLine("  " + f.Level + " " + f.Id + (f.Count >= 0 ? " (" + f.Count + ")" : "") + ": " + f.Text);
                    foreach (Place p in f.Places.Take(maxPlaces))
                        Console.WriteLine("      " + (p.Book > 0 ? p.Reference + "  " : "") + p.Text);
                    if (f.Places.Count > maxPlaces) Console.WriteLine("      ... " + (f.Places.Count - maxPlaces) + " more");
                }
            }
            if (timings)
                foreach (var kv in report.Timings) Console.WriteLine("# time " + kv.Key + " " + (int)kv.Value.TotalMilliseconds + " ms");
            return report.Sections.Any(s => s.Error != null) ? 3 : 0;
        }

        /// <summary>PR_BOOKS (included codes) when set, else the folder's saved choice.</summary>
        private static BookChoice ChoiceFor(IReadinessSource source)
        {
            string inc = Environment.GetEnvironmentVariable("PR_BOOKS");
            if (string.IsNullOrEmpty(inc)) return BookChoice.Load(source.ProjectDirectory);
            var wanted = new HashSet<int>(inc.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(Books.Number));
            return new BookChoice { ExcludedBooks = string.Join(" ", source.Books.Where(b => !wanted.Contains(b)).Select(b => Books.Code(b)).ToArray()) };
        }

        /// <summary>priorities FOLDER: the project's Paratext priorities (1.7): id, name, books and chapters.</summary>
        private static int ListPriorities(string[] args)
        {
            if (args.Length < 2) return Usage();
            foreach (Priority p in TranslationPriorities.Read(args[1]))
                Console.WriteLine(p.Id + "\t" + p.Name("en") + "\t" + string.Join(" ", p.Books.Select(kv => Books.Code(kv.Key)
                    + (kv.Value == null ? "" : ":" + TranslationPriorities.RangeText(kv.Value).Replace(" ", ""))).ToArray()));
            return 0;
        }

        /// <summary>books FOLDER "EXCLUDED CODES" [--priority NAME|ID[,NAME|ID...]]</summary>
        private static int SetBooks(string[] args)
        {
            if (args.Length < 3) return Usage();
            var source = FolderSource.Make(args[1]);
            var c = new BookChoice { ExcludedBooks = args[2] };
            int pi = Array.IndexOf(args, "--priority");
            if (pi > 0 && pi + 1 < args.Length)
            {
                List<Priority> all = TranslationPriorities.Read(source.ProjectDirectory);
                foreach (string want in args[pi + 1].Split(','))
                {
                    Priority p = all.FirstOrDefault(x => string.Equals(x.Id, want, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Name("en"), want, StringComparison.OrdinalIgnoreCase));
                    c.PriorityIds.Add(p != null ? p.Id : want);   // an unknown id is kept: it tests a deleted priority
                }
                c.Resolve(source.ProjectDirectory);
            }
            c.Save(source.ProjectDirectory);
            Console.WriteLine("# saved " + BookChoice.PathFor(source.ProjectDirectory) + ": " + c.Describe(source.Books, Strings.For("en")));
            return 0;
        }

        private static int ShowForm(string[] args)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            var source = FolderSource.Make(args[1]);
            Strings s = Strings.For(args.Length > 2 ? args[2] : "en");
            var form = new ReadinessForm(source, s, null);
            string openLog = Environment.GetEnvironmentVariable("PR_OPENLOG");
            if (!string.IsNullOrEmpty(openLog)) form.Opener = new LogOpener(openLog);
            string pos = Environment.GetEnvironmentVariable("PR_LOCATION");
            if (!string.IsNullOrEmpty(pos))
            {
                string[] xy = pos.Split(',');
                form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(int.Parse(xy[0]), int.Parse(xy[1]));
            }
            System.Windows.Forms.Application.Run(form);
            return 0;
        }

        private static int Multi(string[] args)
        {
            if (args.Length < 4) return Usage();
            Strings s = Strings.For(args[2]);
            var results = new List<ProjectResult>();
            Stopwatch w = Stopwatch.StartNew();
            for (int i = 3; i < args.Length; i++)
            {
                var source = FolderSource.Make(args[i]);
                var r = new ProjectResult { Name = source.ProjectName };
                try { r.Report = Scanner.Run(source, s, null, ChoiceFor(source)); }
                catch (Exception e) { r.Error = e.Message; }
                Console.WriteLine("# " + r.Name + ": " + (r.Report != null ? string.Join(" ", r.Report.Sections.Select(x => x.Id + "=" + x.Level).ToArray()) : "ERROR " + r.Error));
                results.Add(r);
            }
            ReadinessSheet.Build(results, s, DateTime.Now).Save(args[1]);
            Console.WriteLine("# wrote " + args[1] + " (" + results.Count + " projects, " + w.ElapsedMilliseconds + " ms)");
            return 0;
        }

        /// <summary>Every folder under ROOT with a Settings.xml, as the plugin lists Paratext's projects.</summary>
        private static int ShowProjects(string[] args)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            Strings s = Strings.For(args.Length > 2 ? args[2] : "en");
            var entries = new List<ProjectEntry>();
            foreach (string dir in Directory.GetDirectories(args[1]).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(Path.Combine(dir, "Settings.xml"))) continue;
                string folder = dir;
                entries.Add(new ProjectEntry { Id = Path.GetFileName(dir), ShortName = Path.GetFileName(dir), Open = () => FolderSource.Make(folder) });
            }
            string settings = Environment.GetEnvironmentVariable("PR_PROJECTS_SETTINGS")
                ?? Path.Combine(Path.GetTempPath(), "PublicationReadiness_projects_test.txt");
            var form = new ProjectsForm(entries, null, s, settings, null);
            form.SaveAsOverride = Environment.GetEnvironmentVariable("PR_SAVEAS");
            string pos = Environment.GetEnvironmentVariable("PR_LOCATION");
            if (!string.IsNullOrEmpty(pos))
            {
                string[] xy = pos.Split(',');
                form.StartPosition = System.Windows.Forms.FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(int.Parse(xy[0]), int.Parse(xy[1]));
            }
            System.Windows.Forms.Application.Run(form);
            return 0;
        }

        private static int Hash(string[] args)
        {
            var source = FolderSource.Make(args[1]);
            string status = Path.Combine(source.ProjectDirectory, "CheckingStatus.xml");
            string xml = File.Exists(status) ? File.ReadAllText(status) : "";
            foreach (int b in source.Books)
            {
                string h = Scanner.BookHash(source.GetBook(b));
                bool known = xml.IndexOf("<MD5>" + h + "</MD5>", StringComparison.OrdinalIgnoreCase) >= 0;
                Console.WriteLine(Books.Code(b) + " " + h + " " + (known ? "matches" : "-"));
            }
            return 0;
        }

        /// <summary>The advice box's key words (1.11, AdviceMarks) in every what-to-do text, marked [like this]. A text
        /// that asks the user to act ("Please", "Por favor", "Veuillez") must have a marked verb; exit 1 if not.</summary>
        private static int ListMarks(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            int bad = 0;
            foreach (string lang in args.Length > 1 ? new[] { args[1] } : new[] { "en", "es", "fr" })
            {
                Strings s = Strings.For(lang);
                Console.WriteLine("== " + lang);
                foreach (string key in Strings.English.Keys.Where(k => k.StartsWith("Act_") || k.StartsWith("Wh_") || k.StartsWith("A_")).OrderBy(k => k))
                {
                    string text;
                    try { text = s.F(key, "2", "3", "MAT, MRK", "4", "5"); }
                    catch (FormatException) { text = s[key]; }
                    List<Mark> marks = AdviceMarks.Find(text, s, -1, 0);
                    var sb = new StringBuilder();
                    int at = 0;
                    foreach (Mark m in marks)
                    {
                        sb.Append(text, at, m.Start - at).Append('[').Append(text, m.Start, m.Length).Append(']');
                        at = m.Start + m.Length;
                    }
                    sb.Append(text.Substring(at));
                    bool asks = Regex.IsMatch(text, @"\b(Please|Por favor|Veuillez)\b");
                    bool missing = asks && marks.Count == 0;
                    if (missing) bad++;
                    Console.WriteLine((missing ? "NOVERB " : "       ") + key + ": " + sb);
                }
            }
            Console.WriteLine(bad + " text(s) asking to act without a marked verb");
            return bad == 0 ? 0 : 1;
        }

        private static int CheckStrings()
        {
            int missing = 0;
            foreach (string lang in new[] { "es", "fr" })
            {
                List<string> keys = Strings.Missing(lang);
                missing += keys.Count;
                Console.WriteLine(lang + ": " + keys.Count + " missing" + (keys.Count > 0 ? ": " + string.Join(", ", keys.Take(20).ToArray()) : ""));
            }
            return missing == 0 ? 0 : 4;
        }
    }
}
