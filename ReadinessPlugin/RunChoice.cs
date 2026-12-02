using System;
using System.Collections.Generic;
using System.Linq;

namespace PublicationReadiness
{
    /// <summary>
    /// The several-projects tool's book choice for one run (1.7, the user's choice "one for all ticked"):
    /// each project's own saved choice (the default), the same books for every project, or Paratext priorities:
    /// the books and chapters of the priorities chosen (from any ticked project) apply to every project as they are,
    /// whatever priorities the project has; what a project lacks is named ("not in this project"; the user's rule).
    /// Nothing is saved in the projects.
    /// </summary>
    public sealed class RunChoice
    {
        public enum Kind { Own, Books, Priorities }

        public Kind Mode = Kind.Own;
        /// <summary>Books mode: the codes left out, separated by spaces.</summary>
        public string ExcludedBooks = "";
        /// <summary>Priorities mode: the chosen priorities (name + books/chapters), as chosen.</summary>
        public readonly List<Priority> Chosen = new List<Priority>();

        public IEnumerable<string> PriorityNames
        {
            get { return Chosen.Select(p => p.Name("en")); }
        }

        /// <summary>The choice for one project.</summary>
        public BookChoice For(IReadinessSource source, Strings s, out string note)
        {
            note = "";
            if (Mode == Kind.Own) return BookChoice.Load(source.ProjectDirectory);
            if (Mode == Kind.Books) return new BookChoice { ExcludedBooks = ExcludedBooks };
            var c = new BookChoice();
            c.UseSelection(Chosen);
            return c;
        }

        /// <summary>The words on the window's Books button.</summary>
        public string Describe(Strings s, IList<int> allBooks)
        {
            switch (Mode)
            {
                case Kind.Books: return new BookChoice { ExcludedBooks = ExcludedBooks }.Describe(allBooks, s);
                case Kind.Priorities: return s.F(Chosen.Count == 1 ? "M_DescPriority" : "M_DescPriorities", string.Join(", ", PriorityNames.ToArray()));
                default: return s["M_BooksOwn"];
            }
        }

        /// <summary>A priority's books and chapters as text: "GEN:1-11 EXO MAT" (also how a run's choice is remembered).</summary>
        public static string BooksText(Priority p)
        {
            return string.Join(" ", p.Books.Select(kv => Books.Code(kv.Key)
                + (kv.Value == null ? "" : ":" + TranslationPriorities.RangeText(kv.Value).Replace(" ", ""))).ToArray());
        }

        /// <summary>A priority from a remembered "name=GEN:1-11 EXO".</summary>
        public static Priority FromText(string text)
        {
            int eq = text.LastIndexOf('=');
            if (eq <= 0) return null;
            var p = new Priority();
            p.Names["en"] = text.Substring(0, eq);
            foreach (string part in text.Substring(eq + 1).Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] bc = part.Split(':');
                int book = Books.Number(bc[0]);
                if (book <= 0) continue;
                p.Books[book] = bc.Length > 1 ? new SortedSet<int>(TranslationPriorities.ParseList(bc[1])) : null;
            }
            p.Id = p.Name("en") + "=" + BooksText(p);
            return p.Books.Count > 0 ? p : null;
        }

        /// <summary>
        /// The ticked projects' priorities for the chooser: one entry per distinct name + books/chapters (the same
        /// priority copied into several projects is listed once); when one name has different contents, each entry
        /// says the project it comes from: "Gospels (PDT15)". The entry's Id is "name=books", its name in "en".
        /// </summary>
        public static List<Priority> Distinct(IEnumerable<KeyValuePair<string, List<Priority>>> perProject, string lang)
        {
            var found = new List<KeyValuePair<string, Priority>>();   // project, priority
            foreach (var kv in perProject)
                foreach (Priority p in kv.Value)
                    found.Add(new KeyValuePair<string, Priority>(kv.Key, p));
            var result = new List<Priority>();
            foreach (var group in found.GroupBy(f => f.Value.Name(lang), StringComparer.OrdinalIgnoreCase))
            {
                var byContent = group.GroupBy(f => BooksText(f.Value)).ToList();
                foreach (var content in byContent)
                {
                    Priority src = content.First().Value;
                    string name = byContent.Count > 1 ? group.Key + " (" + content.First().Key + ")" : group.Key;
                    var m = new Priority();
                    m.Names["en"] = name;
                    foreach (var b in src.Books) m.Books[b.Key] = b.Value == null ? null : new SortedSet<int>(b.Value);
                    m.Id = name + "=" + BooksText(m);
                    result.Add(m);
                }
            }
            return result;
        }
    }
}
