using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace PublicationReadiness
{
    /// <summary>
    /// The books to be published, in &lt;project&gt;\local\PublicationReadiness\settings.xml (local\ is not shared by
    /// Send/Receive). Either:
    /// <list type="bullet">
    /// <item>&lt;ExcludedBooks&gt;: the codes left out, separated by spaces (1.3); nothing saved = every book; or</item>
    /// <item>&lt;Priorities&gt;&lt;Priority&gt;GUID&lt;/Priority&gt;...: Paratext priorities (1.7, the user's choices: the priority
    ///   itself is remembered, so the scan follows when the team changes it in Paratext; its chapters are followed).
    ///   They are resolved against the project's TranslationPriorities.xml when the choice is loaded.</item>
    /// </list>
    /// Books left out are not read; with priorities, chapters left out are cut from the text (Scanner.Load).
    /// </summary>
    public sealed class BookChoice
    {
        public const string FileName = "settings.xml";
        private readonly HashSet<int> excluded = new HashSet<int>();

        /// <summary>The chosen priorities' ids (empty = a book choice).</summary>
        public readonly List<string> PriorityIds = new List<string>();
        /// <summary>The chosen priorities found in the project (resolved), in the project's order.</summary>
        public readonly List<Priority> Priorities = new List<Priority>();
        /// <summary>Ids of chosen priorities the project no longer has (they are ignored).</summary>
        public readonly List<string> MissingPriorities = new List<string>();
        /// <summary>With priorities: book -> chapters (null = the whole book).</summary>
        private Dictionary<int, SortedSet<int>> selection;

        public static string Folder(string projectDir)
        {
            return projectDir == null ? null : Path.Combine(Path.Combine(projectDir, "local"), "PublicationReadiness");
        }

        public static string PathFor(string projectDir)
        {
            string f = Folder(projectDir);
            return f == null ? null : Path.Combine(f, FileName);
        }

        /// <summary>The codes left out, separated by spaces ("" = every book).</summary>
        public string ExcludedBooks
        {
            get { return string.Join(" ", excluded.OrderBy(b => b).Select(b => Books.Code(b)).ToArray()); }
            set
            {
                excluded.Clear();
                foreach (string code in (value ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                {
                    int n = Books.Number(code);
                    if (n > 0) excluded.Add(n);
                }
            }
        }

        /// <summary>The books of the saved book choice (kept while priorities are used, for when they are dropped).</summary>
        public ICollection<int> ExcludedBooksSet
        {
            get { return excluded; }
        }

        /// <summary>True when the choice is made of Paratext priorities that were found.</summary>
        public bool UsesPriorities
        {
            get { return selection != null; }
        }

        /// <summary>True when some chosen book is limited to some of its chapters.</summary>
        public bool HasPartialBooks
        {
            get { return selection != null && selection.Values.Any(v => v != null); }
        }

        public bool Includes(int book)
        {
            return selection != null ? selection.ContainsKey(book) : !excluded.Contains(book);
        }

        /// <summary>Whether the chapter is chosen (chapter 0, the book's header and introduction, goes with the book).</summary>
        public bool IncludesChapter(int book, int chapter)
        {
            if (!Includes(book)) return false;
            if (selection == null || chapter <= 0) return true;
            SortedSet<int> set = selection[book];
            return set == null || set.Contains(chapter);
        }

        /// <summary>With priorities: the chosen books and their chapters (null = the whole book); else null.</summary>
        public IDictionary<int, SortedSet<int>> Selection
        {
            get { return selection; }
        }

        /// <summary>The chosen chapters of a book, or null = all of them.</summary>
        public SortedSet<int> ChaptersOf(int book)
        {
            SortedSet<int> set;
            return selection != null && selection.TryGetValue(book, out set) ? set : null;
        }

        /// <summary>True when none of the given books is left out (and no chapters are).</summary>
        public bool IncludesAll(IEnumerable<int> books)
        {
            return !HasPartialBooks && books.All(Includes);
        }

        /// <summary>What the history compares runs by: the excluded codes, or with priorities the chosen
        /// books and chapters ("P GEN:1-11 MAT"), so an edited priority starts a fresh comparison.</summary>
        public string Key
        {
            get
            {
                if (selection == null) return ExcludedBooks;
                return "P " + string.Join(" ", selection.OrderBy(kv => kv.Key)
                    .Select(kv => Books.Code(kv.Key) + (kv.Value == null ? "" : ":" + TranslationPriorities.RangeText(kv.Value).Replace(" ", ""))).ToArray());
            }
        }

        /// <summary>Resolves the chosen priorities against the project's TranslationPriorities.xml.</summary>
        public void Resolve(string projectDir)
        {
            Priorities.Clear();
            MissingPriorities.Clear();
            selection = null;
            if (PriorityIds.Count == 0) return;
            List<Priority> all = TranslationPriorities.Read(projectDir);
            foreach (string id in PriorityIds)
            {
                Priority p = all.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
                if (p == null) MissingPriorities.Add(id);
            }
            Priorities.AddRange(all.Where(x => PriorityIds.Any(id => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))));
            if (Priorities.Count == 0) return;   // none left: every book (step 1 says so)
            BuildSelection();
        }

        /// <summary>
        /// The several-projects tool (1.7, the user's rule): the chosen priorities' books and chapters apply to every
        /// project as they are, whatever priorities the project has; what a project lacks is named in step 1.
        /// </summary>
        public void UseSelection(IEnumerable<Priority> chosen)
        {
            PriorityIds.Clear();
            Priorities.Clear();
            MissingPriorities.Clear();
            Priorities.AddRange(chosen);
            selection = null;
            if (Priorities.Count > 0) BuildSelection();
        }

        private void BuildSelection()
        {
            selection = new Dictionary<int, SortedSet<int>>();
            foreach (Priority p in Priorities)
                foreach (var kv in p.Books)
                {
                    SortedSet<int> have;
                    bool known = selection.TryGetValue(kv.Key, out have);
                    if (kv.Value == null) selection[kv.Key] = null;
                    else if (!known) selection[kv.Key] = new SortedSet<int>(kv.Value);
                    else if (have != null) foreach (int c in kv.Value) have.Add(c);
                }
        }

        /// <summary>The project's saved choice (every book when none is saved or the file is damaged).</summary>
        public static BookChoice Load(string projectDir)
        {
            var choice = new BookChoice();
            string path = PathFor(projectDir);
            if (path == null || !File.Exists(path)) return choice;
            try
            {
                var doc = new XmlDocument();
                doc.XmlResolver = null;
                doc.Load(path);
                XmlNode n = doc.DocumentElement.SelectSingleNode("ExcludedBooks");
                if (n != null) choice.ExcludedBooks = n.InnerText;
                foreach (XmlNode p in doc.DocumentElement.SelectNodes("Priorities/Priority"))
                    if (p.InnerText.Trim().Length > 0) choice.PriorityIds.Add(p.InnerText.Trim());
            }
            catch (Exception) { }
            choice.Resolve(projectDir);
            return choice;
        }

        public void Save(string projectDir)
        {
            string folder = Folder(projectDir);
            if (folder == null) return;
            Directory.CreateDirectory(folder);
            var settings = new XmlWriterSettings();
            settings.Indent = true;
            settings.Encoding = new UTF8Encoding(false);
            using (XmlWriter w = XmlWriter.Create(PathFor(projectDir), settings))
            {
                w.WriteStartElement("PublicationReadinessSettings");
                w.WriteElementString("ExcludedBooks", ExcludedBooks);
                if (PriorityIds.Count > 0)
                {
                    w.WriteStartElement("Priorities");
                    foreach (string id in PriorityIds) w.WriteElementString("Priority", id);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
        }

        /// <summary>Same choice (to skip a rescan when nothing changed).</summary>
        public bool SameAs(BookChoice other)
        {
            return other != null && ExcludedBooks == other.ExcludedBooks
                && PriorityIds.OrderBy(x => x).SequenceEqual(other.PriorityIds.OrderBy(x => x), StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsOT(int b) { return b >= 1 && b <= 39; }
        private static bool IsNT(int b) { return b >= 40 && b <= 66; }

        /// <summary>
        /// A short description of the choice among the books present: "All books (68)",
        /// "NT (27 of 68 books)", "NT + other books (30 of 68 books)", "Chosen books (5 of 68 books)",
        /// "Priority: Gospels (4 books)", "Priorities: Pentateuch, Gospels (9 books, some chapters)".
        /// </summary>
        public string Describe(IList<int> present, Strings s)
        {
            if (selection != null)
            {
                int n = present.Count(Includes);
                string names = string.Join(", ", Priorities.Select(p => p.Name(s.Language)).ToArray());
                return s.F(Priorities.Count == 1 ? "B_DescPriority" : "B_DescPriorities", names, n)
                    + (HasPartialBooks ? " " + s["B_DescSomeChapters"] : "");
            }
            List<int> chosen = present.Where(Includes).ToList();
            if (chosen.Count == present.Count) return s.F("B_DescAll", present.Count);
            var bible = new HashSet<int>(chosen.Where(Books.IsScripture));
            List<int> presentBible = present.Where(Books.IsScripture).ToList();
            bool others = chosen.Any(b => !Books.IsScripture(b));
            string label;
            if (bible.Count == 0) label = s["B_DescOther"];
            else if (bible.SetEquals(presentBible)) label = s["B_DescBible"];
            else if (bible.SetEquals(presentBible.Where(IsNT))) label = s["B_DescNT"];
            else if (bible.SetEquals(presentBible.Where(IsOT))) label = s["B_DescOT"];
            else if (bible.SetEquals(presentBible.Where(b => IsOT(b) || IsNT(b)))) label = s["B_DescOTNT"];
            else { label = s["B_DescChosen"]; others = false; }
            if (others && bible.Count > 0 && !bible.SetEquals(presentBible)) label += " " + s["B_DescPlusOther"];
            return s.F("B_DescSome", label, chosen.Count, present.Count);
        }
    }
}
