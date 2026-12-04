using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace PublicationReadiness
{
    public static partial class Scanner
    {
        // ------------------------------------------------------------------ 5. Wordlist

        /// <summary>Characters that join two letters into one word (apostrophes, hyphen).</summary>
        private const string Medial = "'\u2019\u02BC\u02BB-\u00AD\u200C\u200D";

        /// <summary>The words of a text, as Paratext's wordlist lists them (approximately): lower case, NFC.</summary>
        internal static IEnumerable<string> Words(string text)
        {
            string t = text.Normalize(NormalizationForm.FormC);
            int i = 0;
            while (i < t.Length)
            {
                if (!IsWordChar(t, i)) { i++; continue; }
                int start = i;
                while (i < t.Length && (IsWordChar(t, i) || (Medial.IndexOf(t[i]) >= 0 && i + 1 < t.Length && IsWordChar(t, i + 1) && i > start))) i++;
                string w = t.Substring(start, i - start);
                if (w.Any(char.IsLetter)) yield return w.ToLowerInvariant();
            }
        }

        private static bool IsWordChar(string t, int i)
        {
            UnicodeCategory c = CharUnicodeInfo.GetUnicodeCategory(t, i);
            return char.IsLetterOrDigit(t, i) || c == UnicodeCategory.NonSpacingMark || c == UnicodeCategory.SpacingCombiningMark
                || char.IsSurrogate(t[i]);
        }

        private static int WordlistSection(ProjectData d, Strings s, Section sec)
        {
            var words = new Dictionary<string, Place>(StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int b in d.Texts.Keys.OrderBy(x => x))
                foreach (Segment seg in d.Texts[b].Segments)
                    foreach (string w in Words(seg.Text))
                    {
                        int n;
                        counts.TryGetValue(w, out n);
                        counts[w] = n + 1;
                        if (n == 0) words[w] = new Place(b, seg.Chapter, seg.Verse, w);
                    }

            var right = new HashSet<string>(StringComparer.Ordinal);
            var wrong = new Dictionary<string, string>(StringComparer.Ordinal);
            bool haveFile = d.HasFile("SpellingStatus.xml");
            if (haveFile)
            {
                using (XmlReader r = OpenXml(d.FilePath("SpellingStatus.xml")))
                {
                    string word = null;
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element) continue;
                        if (r.Name == "Status")
                        {
                            word = (r.GetAttribute("Word") ?? "").Normalize(NormalizationForm.FormC).ToLowerInvariant();
                            string state = r.GetAttribute("State");
                            if (state == "R") right.Add(word);
                            else if (state == "W") wrong[word] = "";
                            else word = null;
                        }
                        else if (r.Name == "Correction" && word != null && wrong.ContainsKey(word))
                            wrong[word] = r.ReadElementContentAsString();
                    }
                }
            }
            int nRight = words.Keys.Count(right.Contains);
            int nWrong = words.Keys.Count(wrong.ContainsKey);
            int total = words.Count;
            int undecided = total - nRight - nWrong;
            int pct = total == 0 ? 100 : (int)Math.Floor(100.0 * (nRight + nWrong) / total);
            Level level = undecided == 0 ? Level.Ok : pct >= 95 ? Level.Info : Level.Warn;
            sec.Add("summary", level, s.F("Wl_Summary", total, nRight, nWrong, undecided, pct), undecided);
            if (!haveFile) sec.Add("nostatus", Level.Warn, s["Wl_NoStatus"]);

            List<string> wrongFound = words.Keys.Where(wrong.ContainsKey).OrderByDescending(w => counts[w]).ToList();
            if (wrongFound.Count > 0)
            {
                Finding f = sec.Add("wrong", Level.Problem, s.F("Wl_WrongInText", wrongFound.Count), wrongFound.Count);
                f.Action = s["Act_Wrong"];
                foreach (string w in wrongFound.Take(MaxPlaces))
                {
                    Place p = words[w];
                    string text = wrong[w].Length > 0 ? s.F("Wl_Correction", w, wrong[w]) : w;
                    f.Places.Add(new Place(p.Book, p.Chapter, p.Verse, s.F("Inv_Times", text, counts[w])));
                }
            }
            return 0;
        }

        // ------------------------------------------------------------------ 6. Biblical Terms

        private sealed class TermInfo
        {
            public string Id = "", Gloss = "", Category = "";
            public readonly List<string> Verses = new List<string>();
        }

        /// <summary>The list file named by Settings.xml BiblicalTermsListSetting ("Major::BiblicalTerms.xml", "Project:NAME:file").</summary>
        internal static string TermsListPath(ProjectData d, out string label)
        {
            string setting = (d.Setting("BiblicalTermsListSetting") ?? "Major::BiblicalTerms.xml").Trim();
            if (setting.Length == 0) setting = "Major::BiblicalTerms.xml";
            string[] parts = setting.Split(':');
            string file = parts[parts.Length - 1];
            label = file;
            string kind = parts[0];
            if ((kind == "Project" || kind == "OtherProject") && parts.Length >= 3 && d.Dir != null)
            {
                string projects = Path.GetDirectoryName(d.Dir.TrimEnd('\\', '/'));
                label = parts[1] + ": " + file;
                return Path.Combine(Path.Combine(projects, parts[1]), file);
            }
            string pt = FindParatextFolder();
            return pt != null ? Path.Combine(Path.Combine(Path.Combine(pt, "Terms"), "Lists"), file) : null;
        }

        private static int TermsSection(ProjectData d, Strings s, Section sec)
        {
            string label;
            string path = TermsListPath(d, out label);
            if (path == null || !File.Exists(path))
            {
                sec.Add("nolist", Level.Warn, s.F("Bt_NoList", label));
                return 0;
            }
            var terms = new List<TermInfo>();
            using (XmlReader r = OpenXml(path))
            {
                TermInfo t = null;
                while (r.Read())
                {
                    if (r.NodeType != XmlNodeType.Element) continue;
                    switch (r.Name)
                    {
                        case "Term": t = new TermInfo { Id = r.GetAttribute("Id") ?? "" }; terms.Add(t); break;
                        case "Gloss": if (t != null) t.Gloss = r.ReadElementContentAsString().Trim(); break;
                        case "Category": if (t != null) t.Category = r.ReadElementContentAsString().Trim(); break;
                        case "Verse": if (t != null) t.Verses.Add(r.ReadElementContentAsString().Trim()); break;
                    }
                }
            }

            // Renderings: Id (NFC) -> (has renderings, guessed).
            var renderings = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (d.HasFile("TermRenderings.xml"))
            {
                using (XmlReader r = OpenXml(d.FilePath("TermRenderings.xml")))
                {
                    string id = null;
                    bool guess = false;
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element) continue;
                        if (r.Name == "TermRendering")
                        {
                            id = (r.GetAttribute("Id") ?? "").Normalize(NormalizationForm.FormC);
                            guess = string.Equals(r.GetAttribute("Guess"), "true", StringComparison.OrdinalIgnoreCase);
                        }
                        else if (r.Name == "Renderings" && id != null)
                        {
                            string value = r.IsEmptyElement ? "" : r.ReadElementContentAsString();
                            value = Regex.Replace(value, @"\(@[^)]*\)", "").Replace("||", "").Trim();
                            if (value.Length > 0) renderings[id] = guess;
                        }
                    }
                }
            }

            int approved = 0, guessed = 0;
            var noNames = new List<Place>();
            var noOther = new List<Place>();
            var guessedPlaces = new List<Place>();
            int inText = 0;
            foreach (TermInfo t in terms)
            {
                Place first = null;
                foreach (string v in t.Verses)
                {
                    int book, c, vs;
                    if (v.Length < 9 || !int.TryParse(v.Substring(0, 3), out book) || !int.TryParse(v.Substring(3, 3), out c) || !int.TryParse(v.Substring(6, 3), out vs)) continue;
                    if (!d.Texts.ContainsKey(book) || !d.Choice.IncludesChapter(book, c)) continue;
                    first = new Place(book, c, vs, "");
                    break;
                }
                if (first == null) continue;
                inText++;
                string name = t.Gloss.Length > 0 ? t.Id.Trim() + " (" + t.Gloss + ")" : t.Id.Trim();
                first.Text = name;
                bool g;
                if (renderings.TryGetValue(t.Id.Normalize(NormalizationForm.FormC), out g))
                {
                    if (g) { guessed++; guessedPlaces.Add(first); }
                    else approved++;
                }
                else if (t.Category == "PN") noNames.Add(first);
                else noOther.Add(first);
            }
            int none = noNames.Count + noOther.Count;
            Level level = none == 0 && guessed == 0 ? Level.Ok : none * 10 > inText ? Level.Warn : Level.Info;
            sec.Add("summary", level, s.F("Bt_Summary", inText, label, approved, guessed, none), none);
            if (noNames.Count > 0) AddPlaces(sec.Add("nonames", Level.Warn, s.F("Bt_NoneNames", noNames.Count), noNames.Count), noNames);
            if (noOther.Count > 0) AddPlaces(sec.Add("noother", Level.Info, s.F("Bt_NoneOther", noOther.Count), noOther.Count), noOther);
            if (guessed > 0) AddPlaces(sec.Add("guessed", Level.Info, s.F("Bt_Guessed", guessed), guessed), guessedPlaces);
            if (!MissingRenderings(d, s, sec)) sec.Add("note", Level.Info, s["Bt_Note"]);
            return 0;
        }

        /// <summary>
        /// The places where none of a term's approved renderings is found in the verse and it is not denied (1.12,
        /// from a user's readiness spreadsheet), from Paratext's own matcher (IMissingRenderings, ParatextTerms).
        /// False = not counted here (outside Paratext, or this Paratext cannot): an Info line says so.
        /// </summary>
        private static bool MissingRenderings(ProjectData d, Strings s, Section sec)
        {
            var source = d.Source as IMissingRenderings;
            string why = source == null ? "" : source.RenderingsProblem;
            string problem = why == null ? null : why.Length == 0 ? s["Bt_MissingOutside"] : s.F("Bt_MissingProblem", why);
            IList<TermPlace> places = null;
            if (problem == null)
            {
                try
                {
                    places = source.MissingRenderings((b, c) => d.Texts.ContainsKey(b) && d.Choice.IncludesChapter(b, c),
                        (i, n) => { if (d.Progress != null) d.Progress(s.F("Bt_Counting", i, n)); });
                }
                catch (Exception ex)
                {
                    Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                    problem = s.F("Bt_MissingProblem", inner.Message);
                }
                if (places == null && problem == null) problem = s.F("Bt_MissingProblem", "-");
            }
            if (problem != null)
            {
                sec.Add("missingnot", Level.Info, problem);
                return false;
            }
            int terms = places.Select(p => p.TermId).Distinct(StringComparer.Ordinal).Count();
            Finding f = sec.Add("missing", places.Count > 0 ? Level.Warn : Level.Ok,
                places.Count > 0 ? s.F("Bt_Missing", places.Count, terms) : s["Bt_MissingNone"], places.Count);
            if (places.Count > 0)
            {
                AddPlaces(f, places.Select(p => new Place(p.Book, p.Chapter, p.Verse,
                    p.Gloss.Length > 0 ? p.TermId + " (" + p.Gloss + ")" : p.TermId)));
                f.Action = s["Act_TermsMissing"];
            }
            return true;
        }

        // ------------------------------------------------------------------ 7. Parallel passages

        private static int ParallelSection(ProjectData d, Strings s, Section sec)
        {
            string pt = FindParatextFolder();
            string list = pt != null ? Path.Combine(Path.Combine(pt, "ParallelPassages"), "ParallelPassages.xml") : null;
            if (list == null || !File.Exists(list))
            {
                sec.Add("nolist", Level.Warn, s["Pp_NoList"]);
                return 0;
            }
            // Each passage entry in a book with text is one key: "REF;REF1;REF2..." (Paratext's passageKey).
            var entries = new List<KeyValuePair<string, string>>();   // key, own reference
            using (XmlReader r = OpenXml(list))
            {
                List<string> refs = null;
                while (r.Read())
                {
                    if (r.NodeType == XmlNodeType.Element && r.Name == "Passage") refs = new List<string>();
                    else if (r.NodeType == XmlNodeType.Element && r.Name == "Verse" && refs != null) refs.Add(r.ReadElementContentAsString().Trim());
                    else if (r.NodeType == XmlNodeType.EndElement && r.Name == "Passage" && refs != null)
                    {
                        string group = string.Join(";", refs.ToArray());
                        foreach (string own in refs)
                        {
                            int book, c, v1, v2;
                            if (ParseRef(own, out book, out c, out v1, out v2) && d.Texts.ContainsKey(book) && Books.IsScripture(book)
                                && d.Choice.IncludesChapter(book, c))   // a priority's chapters (1.7)
                                entries.Add(new KeyValuePair<string, string>(own + ";" + group, own));
                        }
                        refs = null;
                    }
                }
            }

            var status = new Dictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal);   // key -> (status, content)
            if (d.HasFile("ParallelPassageStatus.xml"))
            {
                using (XmlReader r = OpenXml(d.FilePath("ParallelPassageStatus.xml")))
                {
                    string key = null, st = null;
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element) continue;
                        if (r.Name == "Status")
                        {
                            key = r.GetAttribute("passageKey");
                            st = r.GetAttribute("status") ?? "";
                            if (key != null) status[key] = new KeyValuePair<string, string>(st, null);
                        }
                        else if (r.Name == "Content" && key != null && status.ContainsKey(key) && status[key].Value == null)
                            status[key] = new KeyValuePair<string, string>(st, r.ReadElementContentAsString());
                    }
                }
            }

            int finished = 0;
            var notFinished = new List<Place>();
            var changed = new List<Place>();
            foreach (var e in entries.Distinct())
            {
                int book, c, v1, v2;
                ParseRef(e.Value, out book, out c, out v1, out v2);
                var place = new Place(book, c, v1, e.Key.Substring(e.Key.IndexOf(';') + 1).Replace(";", "; "));
                KeyValuePair<string, string> st;
                if (status.TryGetValue(e.Key, out st) && st.Key == "F")
                {
                    finished++;
                    if (st.Value != null && Comparable(st.Value) != Comparable(PassageText(d.Texts[book], c, v1, v2)))
                        changed.Add(place);
                }
                else notFinished.Add(place);
            }
            int total = finished + notFinished.Count;
            Level level = notFinished.Count == 0 ? Level.Ok : finished == 0 ? Level.Warn : Level.Info;
            AddPlaces(sec.Add("summary", level, s.F("Pp_Summary", total, finished, notFinished.Count), notFinished.Count), notFinished);
            if (changed.Count > 0) AddPlaces(sec.Add("changed", Level.Warn, s.F("Pp_Changed", changed.Count), changed.Count), changed).Action = s["Act_Parallel"];
            return 0;
        }

        private static string PassageText(BookText t, int c, int v1, int v2)
        {
            var sb = new StringBuilder();
            for (int v = v1; v <= Math.Max(v1, v2); v++)
            {
                string text = t.VerseText(c, v);
                if (text != null) sb.Append(text).Append(' ');
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 11. Notes

        /// <summary>One comment of a note, as read from a Notes_*.xml file.</summary>
        private sealed class NoteComment
        {
            public DateTimeOffset Date;
            public bool HasDate, Deleted;
            public int Order;                       // reading order, to keep sorting stable
            public string Ref = "", Status = "", Type = "", Text;
        }

        /// <summary>A note worked out from its comments in DATE order: a note's comments are spread over
        /// one file per user, so file order is not time order (ZTG: a "todo" read after the later "deleted").</summary>
        private sealed class NoteThread
        {
            public string Ref = "", FirstType = "", LastStatus = "", Text;
            public bool Deleted;
        }

        private static NoteThread MakeThread(List<NoteComment> cs)
        {
            cs.Sort((a, b) =>
            {
                if (a.HasDate != b.HasDate) return a.HasDate ? 1 : -1;
                int c = a.HasDate ? a.Date.CompareTo(b.Date) : 0;
                return c != 0 ? c : a.Order.CompareTo(b.Order);
            });
            var t = new NoteThread { Ref = cs[0].Ref, FirstType = cs[0].Type, Text = cs[0].Text, Deleted = true };
            foreach (NoteComment c in cs)
            {
                if (c.Status.Length > 0) t.LastStatus = c.Status;
                if (!c.Deleted) t.Deleted = false;
                if (t.Text == null && c.Text != null) t.Text = c.Text;
            }
            return t;
        }

        private static int NotesSection(ProjectData d, Strings s, Section sec)
        {
            var comments = new Dictionary<string, List<NoteComment>>(StringComparer.Ordinal);
            int readOrder = 0;
            if (d.Dir != null)
            {
                foreach (string file in Directory.GetFiles(d.Dir, "Notes_*.xml"))
                {
                    using (XmlReader r = OpenXml(file))
                    {
                        NoteComment cm = null;
                        bool more = r.Read();
                        while (more)
                        {
                            if (r.NodeType != XmlNodeType.Element) { more = r.Read(); continue; }
                            if (r.Name == "Comment")
                            {
                                cm = null;
                                string id = r.GetAttribute("Thread");
                                if (!string.IsNullOrEmpty(id))
                                {
                                    cm = new NoteComment { Order = readOrder++, Ref = r.GetAttribute("VerseRef") ?? "" };
                                    cm.HasDate = DateTimeOffset.TryParse(r.GetAttribute("Date") ?? "", System.Globalization.CultureInfo.InvariantCulture,
                                        System.Globalization.DateTimeStyles.None, out cm.Date);
                                    cm.Deleted = string.Equals(r.GetAttribute("Deleted"), "true", StringComparison.OrdinalIgnoreCase);
                                    List<NoteComment> list;
                                    if (!comments.TryGetValue(id, out list)) comments[id] = list = new List<NoteComment>();
                                    list.Add(cm);
                                }
                                more = r.Read();
                            }
                            // ReadElementContentAsString / ReadInnerXml already move to the next node: don't Read again.
                            else if (cm != null && r.Name == "Status")
                            {
                                cm.Status = r.ReadElementContentAsString().Trim();
                                more = !r.EOF;
                            }
                            else if (cm != null && r.Name == "Type")
                            {
                                cm.Type = r.ReadElementContentAsString().Trim();
                                more = !r.EOF;
                            }
                            else if (cm != null && r.Name == "Contents" && cm.Text == null)
                            {
                                string c = Regex.Replace(r.ReadInnerXml(), "<[^>]*>", " ");
                                c = Regex.Replace(System.Net.WebUtility.HtmlDecode(c), @"\s+", " ").Trim();
                                cm.Text = c.Length > 100 ? c.Substring(0, 100) + "\u2026" : c;
                                more = !r.EOF;
                            }
                            else more = r.Read();
                        }
                    }
                }
            }
            var open = new List<Place>();
            var conflicts = new List<Place>();
            foreach (List<NoteComment> cs in comments.Values)
            {
                NoteThread t = MakeThread(cs);
                if (t.Deleted || t.LastStatus == "done" || t.LastStatus == "deleted") continue;
                int book, c, v1, v2;
                ParseRef(t.Ref, out book, out c, out v1, out v2);
                if (book > 0 && !d.Choice.IncludesChapter(book, c)) continue;   // a book or chapter not to be published
                var p = new Place(book, c, v1, string.IsNullOrEmpty(t.Text) ? t.Ref : t.Text);
                if (t.FirstType == "conflict") conflicts.Add(p);
                else open.Add(p);
            }
            Comparison<Place> order = (a, b) => a.Book != b.Book ? a.Book.CompareTo(b.Book) : a.Chapter != b.Chapter ? a.Chapter.CompareTo(b.Chapter) : a.Verse.CompareTo(b.Verse);
            open.Sort(order);
            conflicts.Sort(order);
            if (conflicts.Count > 0) AddPlaces(sec.Add("conflicts", Level.Problem, s.F("No_Conflicts", conflicts.Count), conflicts.Count), conflicts).Action = s["Act_Conflicts"];
            if (open.Count > 0) AddPlaces(sec.Add("open", Level.Warn, s.F("No_Open", open.Count), open.Count), open);
            if (open.Count + conflicts.Count == 0) sec.Add("none", Level.Ok, s["No_None"], 0);
            return 0;
        }
    }
}
