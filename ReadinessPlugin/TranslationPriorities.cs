using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace PublicationReadiness
{
    /// <summary>One of the project's Paratext priorities: a named set of books, each whole or some chapters.</summary>
    public sealed class Priority
    {
        public string Id = "";
        /// <summary>Names by language ("en", "es"...), from &lt;Names&gt; or the Name attribute (as "en").</summary>
        public readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Book -> its chapters, or null = the whole book.</summary>
        public readonly SortedDictionary<int, SortedSet<int>> Books = new SortedDictionary<int, SortedSet<int>>();

        /// <summary>The name in the language, else English, else any; a nameless one-book priority = "GEN 1-11".</summary>
        public string Name(string lang)
        {
            string n;
            if (Names.TryGetValue(lang ?? "en", out n) && n.Length > 0) return n;
            if (Names.TryGetValue("en", out n) && n.Length > 0) return n;
            n = Names.Values.FirstOrDefault(v => v.Length > 0);
            if (n != null) return n;
            return string.Join(", ", Books.Select(kv => PublicationReadiness.Books.Code(kv.Key) + (kv.Value == null ? "" : " " + TranslationPriorities.RangeText(kv.Value))).ToArray());
        }

        public bool HasPartialBooks
        {
            get { return Books.Values.Any(v => v != null); }
        }
    }

    /// <summary>
    /// Reads the project's Paratext priorities, &lt;project&gt;\TranslationPriorities.xml, as ParatextData writes it
    /// (Paratext.Data.ProjectProgress.TranslationPriorities, XmlSerializer of TranslationPrioritiesList, seen in 9.5.110):
    /// &lt;TranslationPriority Id= [Name=]&gt;&lt;Names&gt;&lt;item&gt;&lt;string&gt;en&lt;/string&gt;&lt;string&gt;Gospels&lt;/string&gt;&lt;/item&gt;&lt;/Names&gt;
    /// &lt;BookPriority BookId="GEN" SelectedChapters="1-11, 50"/&gt;... An empty SelectedChapters = the whole book (Paratext's
    /// GetChapterList); the same book may appear several times (union). Read-only; a missing or damaged file = none.
    /// </summary>
    public static class TranslationPriorities
    {
        public const string FileName = "TranslationPriorities.xml";

        public static List<Priority> Read(string projectDir)
        {
            var list = new List<Priority>();
            if (string.IsNullOrEmpty(projectDir)) return list;
            string path = Path.Combine(projectDir, FileName);
            if (!File.Exists(path)) return list;
            try
            {
                var doc = new XmlDocument();
                doc.XmlResolver = null;
                doc.Load(path);
                foreach (XmlElement p in doc.DocumentElement.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "TranslationPriority"))
                {
                    var pr = new Priority { Id = p.GetAttribute("Id") };
                    string attrName = p.GetAttribute("Name");
                    if (attrName.Length > 0) pr.Names["en"] = attrName;
                    foreach (XmlElement names in p.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "Names"))
                        foreach (XmlElement item in names.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "item"))
                        {
                            XmlElement[] strings = item.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "string").ToArray();
                            if (strings.Length >= 2 && strings[0].InnerText.Trim().Length > 0) pr.Names[strings[0].InnerText.Trim()] = strings[1].InnerText;
                        }
                    foreach (XmlElement bp in p.ChildNodes.OfType<XmlElement>().Where(e => e.Name == "BookPriority"))
                    {
                        int book = PublicationReadiness.Books.Number(bp.GetAttribute("BookId"));
                        if (book <= 0) continue;
                        string chapters = bp.GetAttribute("SelectedChapters").Trim();
                        SortedSet<int> set;
                        bool known = pr.Books.TryGetValue(book, out set);
                        if (chapters.Length == 0) { pr.Books[book] = null; continue; }   // the whole book wins
                        if (known && set == null) continue;
                        if (!known) { set = new SortedSet<int>(); pr.Books[book] = set; }
                        foreach (int c in ParseList(chapters)) set.Add(c);
                    }
                    if (pr.Id.Length > 0 && pr.Books.Count > 0) list.Add(pr);
                }
            }
            catch (Exception) { list.Clear(); }
            return list;
        }

        /// <summary>"1-11, 50" -> 1..11, 50 (as PtxUtils.ListUtils.ParseIntegerList).</summary>
        public static IEnumerable<int> ParseList(string text)
        {
            foreach (string part in (text ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = part.Trim();
                int dash = t.IndexOf('-');
                int a, b;
                if (dash > 0 && int.TryParse(t.Substring(0, dash).Trim(), out a) && int.TryParse(t.Substring(dash + 1).Trim(), out b))
                {
                    for (int c = a; c <= b && c - a < 1000; c++) yield return c;
                }
                else if (int.TryParse(t, out a)) yield return a;
            }
        }

        /// <summary>1,2,3,5 -> "1-3, 5".</summary>
        public static string RangeText(IEnumerable<int> chapters)
        {
            var parts = new List<string>();
            int[] c = chapters.OrderBy(x => x).ToArray();
            for (int i = 0; i < c.Length; )
            {
                int j = i;
                while (j + 1 < c.Length && c[j + 1] == c[j] + 1) j++;
                parts.Add(j > i ? c[i] + "-" + c[j] : c[i].ToString());
                i = j + 1;
            }
            return string.Join(", ", parts.ToArray());
        }
    }
}
