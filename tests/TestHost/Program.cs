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
    public sealed class FolderSource : IReadinessSource
    {
        private readonly string folder, name;
        private readonly BookFiles files;
        public readonly List<string> GoTos = new List<string>();

        public FolderSource(string folder)
        {
            this.folder = Path.GetFullPath(folder).TrimEnd('\\');
            name = Path.GetFileName(this.folder);
            files = new BookFiles(this.folder);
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
            if (args.Length < 1) return Usage();
            try
            {
                switch (args[0])
                {
                    case "scan": return Scan(args);
                    case "hash": return Hash(args);
                    case "strings": return CheckStrings();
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
            var source = new FolderSource(args[1]);
            Stopwatch w = Stopwatch.StartNew();
            Report report = Scanner.Run(source, Strings.For(lang), null, ChoiceFor(source));
            Console.WriteLine("# " + report.ProjectName + "  books " + source.Books.Count + "  read " + report.BookCount + "  " + w.ElapsedMilliseconds + " ms");
            Console.WriteLine("# choice " + report.BookChoiceText + "  excluded [" + report.ExcludedBooks + "]");
            if (args.Contains("--history"))
            {
                Snapshot.CompareWithLast(report);
                Console.WriteLine("# compared with " + (report.PreviousWhen.HasValue ? report.PreviousWhen.Value.ToString("o") : "(none)"));
                Snapshot.Save(report);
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
            var source = new FolderSource(args[1]);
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
            var source = new FolderSource(args[1]);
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
                var source = new FolderSource(args[i]);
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
                entries.Add(new ProjectEntry { Id = Path.GetFileName(dir), ShortName = Path.GetFileName(dir), Open = () => new FolderSource(folder) });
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
            var source = new FolderSource(args[1]);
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
