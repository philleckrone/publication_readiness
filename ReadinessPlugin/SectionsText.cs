using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using ProjectSettings;

namespace PublicationReadiness
{
    public static partial class Scanner
    {
        // ------------------------------------------------------------------ 1. Settings

        private static readonly string[] VersificationNames =
        {
            "Unknown", "Original", "Septuagint", "Vulgate", "English", "Russian Protestant", "Russian Orthodox",
        };

        private static readonly HashSet<string> MajorLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "en", "es", "fr", "pt", "id", "sw", "ru", "zh", "ar", "hi", "de", "nl", "tpi", "ha", "am",
        };

        private static int SettingsSection(ProjectData d, Strings s, Section sec)
        {
            // The books chosen for publication (1.3): the other steps count only these.
            sec.Add("books", Level.Info, d.ChoiceIsAll ? s.F("Set_BooksAll", d.Source.Books.Count) : s.F("Set_Books", d.ChoiceText)).Value = d.ChoiceText;
            // Paratext priorities (1.7): a remembered priority the team has since deleted, and partial books.
            if (d.Choice.MissingPriorities.Count > 0)
                sec.Add("prioritymissing", Level.Warn, s.F(d.Choice.UsesPriorities ? "Set_PriorityMissingSome" : "Set_PriorityMissingAll", d.Choice.MissingPriorities.Count)).Action = s["Act_PriorityMissing"];
            if (d.Choice.HasPartialBooks)
                sec.Add("partialbooks", Level.Info, s["Set_PartialBooks"]);
            string lacking = NotInProject(d);
            if (lacking.Length > 0)
                sec.Add("notinproject", Level.Info, s.F("Set_NotInProject", lacking)).Value = lacking;
            if (d.Settings.Count == 0)
            {
                sec.Add("nosettings", Level.Problem, s["Set_NoSettings"]);
                return 0;
            }
            string enc = d.Setting("Encoding") ?? "65001";
            if (enc.Trim() == "65001") sec.Add("encoding", Level.Ok, s.F("Set_Encoding", s["Set_Unicode"]));
            else sec.Add("encoding", Level.Problem, s.F("Set_EncodingNotUnicode", enc));

            string iso = d.Setting("LanguageIsoCode") ?? "";
            string[] parts = iso.Split(':').Where(p => p.Trim().Length > 0).ToArray();
            string code = string.Join("-", parts);
            if (code.Length == 0) sec.Add("language", Level.Problem, s["Set_NoLanguage"]);
            else
            {
                sec.Add("language", Level.Info, s.F("Set_Language", d.Setting("Language") ?? "", code));
                if (parts.Length == 1 && MajorLanguages.Contains(parts[0])) sec.Add("majorlanguage", Level.Warn, s.F("Set_MajorLanguage", code));
                if (d.Language == null) sec.Add("ldml", Level.Warn, s.F("Set_NoLdml", code));
            }

            string sty = (d.Setting("StyleSheet") ?? "usfm.sty").Trim();
            if (sty.Length == 0) sty = "usfm.sty";
            if (string.Equals(sty, "usfm.sty", StringComparison.OrdinalIgnoreCase)) sec.Add("stylesheet", Level.Ok, s.F("Set_Stylesheet", sty));
            else sec.Add("stylesheet", Level.Warn, s.F("Set_StylesheetNotUsfm", sty));
            if (d.HasFile("custom.sty")) sec.Add("customsty", Level.Info, s["Set_CustomSty"]);

            int vrs;
            string v = d.Setting("Versification") ?? "4";
            string vname = int.TryParse(v, out vrs) && vrs >= 0 && vrs < VersificationNames.Length ? VersificationNames[vrs] : v;
            sec.Add("versification", Level.Info, s.F("Set_Versification", vname));
            if (d.HasFile("custom.vrs"))
            {
                int lines = File.ReadAllLines(d.FilePath("custom.vrs")).Count(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith("#", StringComparison.Ordinal));
                sec.Add("customvrs", Level.Info, s.F("Set_CustomVrs", lines)).Value = "custom.vrs";
            }

            BookNamesCheck(d, s, sec);
            WhereToChange(s, sec);
            Val(sec, "encoding", enc.Trim() == "65001" ? s["Set_Unicode"] : enc);
            Val(sec, "language", code);
            Val(sec, "majorlanguage", code);
            Val(sec, "stylesheet", sty);
            Val(sec, "customsty", "custom.sty");
            Val(sec, "versification", vname);

            string quotes = (d.Setting("Quotes") ?? "").Trim();
            string inner = (d.Setting("InnerQuotes") ?? "").Trim();
            if (quotes.Length == 0) sec.Add("quotes", Level.Warn, s["Set_NoQuotes"]);
            else sec.Add("quotes", Level.Info, s.F("Set_Quotes", inner.Length > 0 ? quotes + "  /  " + inner : quotes)).Value = inner.Length > 0 ? quotes + "  /  " + inner : quotes;

            string cv = d.Setting("ChapterVerseSeparator"), range = d.Setting("RangeIndicator"), seq = d.Setting("SequenceIndicator");
            if (cv != null || range != null || seq != null)
                sec.Add("refsettings", Level.Info, s.F("Set_RefSettings", cv ?? ":", range ?? "-", seq ?? ",")).Value = (cv ?? ":") + "  " + (range ?? "-") + "  " + (seq ?? ",");
            return 0;
        }

        /// <summary>Where in Paratext each setting is changed (Paratext's own menu labels), as the line's
        /// "what to do", so a line never sends the user to the wrong window.</summary>
        private static void WhereToChange(Strings s, Section sec)
        {
            foreach (Finding f in sec.Findings)
            {
                if (!string.IsNullOrEmpty(f.Action)) continue;
                string where = null;
                switch (f.Id)
                {
                    case "encoding": where = s.F("Wh_PropsAdvanced", s["Wh_Encoding"]); break;
                    case "stylesheet": where = s.F("Wh_PropsAdvanced", s["Wh_Stylesheet"]); break;
                    case "language": where = s.F("Wh_PropsGeneral", s["Wh_LanguageName"]); break;
                    case "majorlanguage":
                    case "ldml": where = s["Wh_Language"]; break;
                    case "versification": where = s.F("Wh_PropsGeneral", s["Wh_Versification"]); break;
                    case "customsty": where = s["Wh_CustomSty"]; break;
                    case "customvrs": where = s["Wh_CustomVrs"]; break;
                    case "quotes": where = s["Wh_Quotes"]; break;
                    case "refsettings": where = s["Wh_RefSettings"]; break;
                    case "booknames": where = s["Wh_BookNames"]; break;
                }
                if (where != null) f.Action = where;
            }
        }

        private static void BookNamesCheck(ProjectData d, Strings s, Section sec)
        {
            if (!d.HasFile("BookNames.xml"))
            {
                sec.Add("booknames", Level.Warn, s["Set_NoBookNames"]);
                return;
            }
            var names = new Dictionary<int, string[]>();
            using (XmlReader r = OpenXml(d.FilePath("BookNames.xml")))
                while (r.Read())
                    if (r.NodeType == XmlNodeType.Element && r.Name == "book")
                    {
                        int b = Books.Number(r.GetAttribute("code") ?? "");
                        if (b > 0) names[b] = new[] { r.GetAttribute("long") ?? "", r.GetAttribute("short") ?? "", r.GetAttribute("abbr") ?? "" };
                    }
            var missing = new List<Place>();
            foreach (int b in d.ScriptureBooks)
            {
                string[] n;
                if (!names.TryGetValue(b, out n)) n = new[] { "", "", "" };
                var lacks = new List<string>();
                if (n[0].Trim().Length == 0) lacks.Add("long");
                if (n[1].Trim().Length == 0) lacks.Add("short");
                if (n[2].Trim().Length == 0) lacks.Add("abbr");
                if (lacks.Count > 0) missing.Add(new Place(b, 0, 0, string.Join(", ", lacks.ToArray())));
            }
            if (missing.Count == 0) sec.Add("booknames", Level.Ok, s["Set_BookNamesOk"]);
            else AddPlaces(sec.Add("booknames", Level.Warn, s.F("Set_BookNamesMissing", missing.Count), missing.Count), missing);
        }

        // ------------------------------------------------------------------ 2. Basic checks

        private static readonly string[] CheckOrder =
        {
            "ChapterVerse", "Marker", "Character", "Punctuation", "Capitalization", "RepeatedWord", "MatchedPairs",
            "Quotation", "QuotationTypes", "QuotedText", "Reference", "Numbers",
        };

        private sealed class CheckRun
        {
            public string Md5;
            public DateTime Date;
            public int Errors, Denied;
        }

        private static int ChecksSection(ProjectData d, Strings s, Section sec)
        {
            var runs = new Dictionary<string, Dictionary<int, CheckRun>>(StringComparer.Ordinal);
            if (d.HasFile("CheckingStatus.xml"))
            {
                using (XmlReader r = OpenXml(d.FilePath("CheckingStatus.xml")))
                {
                    string book = null, check = null;
                    CheckRun run = null;
                    while (r.Read())
                    {
                        if (r.NodeType == XmlNodeType.Element)
                        {
                            switch (r.Name)
                            {
                                case "CheckingStatus": run = new CheckRun(); book = check = null; break;
                                case "BookName": book = r.ReadElementContentAsString(); break;
                                case "Check": check = r.ReadElementContentAsString(); break;
                                case "MD5": if (run != null) run.Md5 = r.ReadElementContentAsString(); break;
                                case "Date":
                                    if (run != null)
                                    {
                                        DateTime dt;
                                        if (DateTime.TryParse(r.ReadElementContentAsString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) run.Date = dt;
                                    }
                                    break;
                                case "Errors": if (run != null) run.Errors = SafeInt(r.ReadElementContentAsString()); break;
                                case "DeniedErrors": if (run != null) run.Denied = SafeInt(r.ReadElementContentAsString()); break;
                            }
                        }
                        if (r.NodeType == XmlNodeType.EndElement && r.Name == "CheckingStatus" && run != null && book != null && check != null)
                        {
                            int b = Books.Number(book);
                            if (b > 0)
                            {
                                Dictionary<int, CheckRun> byBook;
                                if (!runs.TryGetValue(check, out byBook)) runs[check] = byBook = new Dictionary<int, CheckRun>();
                                byBook[b] = run;
                            }
                            run = null;
                        }
                    }
                }
            }
            if (runs.Count == 0)
            {
                sec.Add("none", Level.Problem, s["Chk_None"]);
                return 0;
            }

            var hashes = new Dictionary<int, string>();
            foreach (var kv in d.BookHashes) hashes[kv.Key] = kv.Value;   // whole books, even when a priority cuts chapters
            // Bible books only: teams often leave front/back matter and extras out of the checks.
            List<int> books = d.ScriptureBooks.ToList();

            List<string> checks = CheckOrder.Where(c => runs.ContainsKey(c) || c == "ChapterVerse" || c == "Marker").ToList();
            checks.AddRange(runs.Keys.Where(k => !CheckOrder.Contains(k)).OrderBy(k => k));
            foreach (string check in checks)
            {
                string name = s["Check_" + check] == "Check_" + check ? check : s["Check_" + check];
                bool essential = check == "ChapterVerse" || check == "Marker";
                Dictionary<int, CheckRun> byBook;
                if (!runs.TryGetValue(check, out byBook))
                {
                    var f0 = sec.Add("check-" + check, essential ? Level.Problem : Level.Warn, s.F("Chk_NotRunAtAll", name), books.Count);
                    f0.Action = s["Act_NotRun"];
                    continue;
                }
                var places = new List<Place>();
                int clean = 0, errors = 0, stale = 0, never = 0;
                foreach (int b in books)
                {
                    CheckRun run;
                    if (!byBook.TryGetValue(b, out run)) { never++; places.Add(new Place(b, 0, 0, s["Chk_Never"])); continue; }
                    if (!string.Equals(run.Md5, hashes[b], StringComparison.OrdinalIgnoreCase)) { stale++; places.Add(new Place(b, 0, 0, s.F("Chk_Stale", run.Date))); continue; }
                    if (run.Errors - run.Denied > 0) { errors++; places.Add(new Place(b, 0, 0, s.F("Chk_Errors", run.Errors - run.Denied))); continue; }
                    clean++;
                }
                Level level = errors + stale + never == 0 ? Level.Ok : essential || errors > 0 ? Level.Problem : Level.Warn;
                Finding line = AddPlaces(sec.Add("check-" + check, level, s.F("Chk_Line", name, clean, errors, stale, never), errors + stale + never), places);
                var todo = new List<string>();
                if (stale > 0) todo.Add(s.F("Act_Stale", stale));
                if (never > 0) todo.Add(s.F("Act_Never", never));
                if (errors > 0) todo.Add(s.F("Act_Errors", errors));
                line.Action = string.Join(" ", todo.ToArray());
            }

            if (d.HasFile("ErrorDenials.xml"))
            {
                int denied = 0;
                using (XmlReader r = OpenXml(d.FilePath("ErrorDenials.xml")))
                    while (r.Read())
                        if (r.NodeType == XmlNodeType.Element && r.Name == "Denial") denied++;
                if (denied > 0) sec.Add("denied", Level.Info, s.F("Chk_Denied", denied), denied);
            }
            return 0;
        }

        private static int SafeInt(string text)
        {
            int n;
            return int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        // ------------------------------------------------------------------ 3. Inventories

        private static List<string> ListItems(string value)
        {
            return (value ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(i => i.Normalize(NormalizationForm.FormC)).Distinct().ToList();
        }

        private static int InventoriesSection(ProjectData d, Strings s, Section sec)
        {
            var valid = new HashSet<string>(ListItems(d.Setting("ValidCharacters")), StringComparer.Ordinal);
            var invalid = new HashSet<string>(ListItems(d.Setting("InvalidCharacters")), StringComparer.Ordinal);

            // Text elements (a letter with its marks) as the Characters inventory lists them, with a first place.
            var used = new Dictionary<string, int>(StringComparer.Ordinal);
            var first = new Dictionary<string, Place>(StringComparer.Ordinal);
            var tokenBooks = new List<List<TextTok>>();
            foreach (int b in d.Texts.Keys.OrderBy(x => x))
            {
                tokenBooks.Add(UsfmTextTokens.Tokenize(d.Usfm[b], d.Styles));
                foreach (Segment seg in d.Texts[b].Segments)
                {
                    TextElementEnumerator e = StringInfo.GetTextElementEnumerator(seg.Text.Normalize(NormalizationForm.FormC));
                    while (e.MoveNext())
                    {
                        string el = e.GetTextElement();
                        if (el.Trim().Length == 0) continue;
                        int n;
                        used.TryGetValue(el, out n);
                        used[el] = n + 1;
                        if (n == 0) first[el] = new Place(b, seg.Chapter, seg.Verse, el);
                    }
                }
            }

            d.CharsFirst = first;
            d.TokenBooks = tokenBooks;
            if (valid.Count == 0) sec.Add("novalid", Level.Warn, s["Inv_NoValidChars"]);
            List<string> undecided = used.Keys.Where(c => !valid.Contains(c) && !invalid.Contains(c)).OrderByDescending(c => used[c]).ToList();
            if (undecided.Count == 0) sec.Add("chars", Level.Ok, s["Inv_CharsDecided"], 0);
            else AddPlaces(sec.Add("chars", Level.Warn, s.F("Inv_CharsUndecided", undecided.Count), undecided.Count),
                undecided.Select(c => Labeled(first[c], s.F("Inv_Times", Show(c), used[c]))));
            List<string> badChars = used.Keys.Where(invalid.Contains).OrderByDescending(c => used[c]).ToList();
            if (badChars.Count > 0)
                AddPlaces(sec.Add("charsinvalid", Level.Problem, s.F("Inv_CharsInvalid", badChars.Count), badChars.Count),
                    badChars.Select(c => Labeled(first[c], s.F("Inv_Times", Show(c), used[c]))));

            // Punctuation patterns, as the Punctuation inventory finds them (Project Settings' port).
            PunctuationUsage punct = new PunctuationUsage(tokenBooks, PunctuationRules.From(d.Settings, d.Language));
            var pvalid = new HashSet<string>(ListItems(d.Setting("ValidPunctuation")), StringComparer.Ordinal);
            var pinvalid = new HashSet<string>(ListItems(d.Setting("InvalidPunctuation")), StringComparer.Ordinal);
            List<string> pundecided = punct.Items.Keys.Where(p => !pvalid.Contains(p) && !pinvalid.Contains(p)).OrderByDescending(p => punct.Items[p]).ToList();
            if (pundecided.Count == 0) sec.Add("punct", Level.Ok, s["Inv_PunctDecided"], 0);
            else
            {
                Finding f = sec.Add("punct", Level.Warn, s.F("Inv_PunctUndecided", pundecided.Count), pundecided.Count);
                foreach (string p in pundecided.Take(MaxPlaces))
                    f.Places.Add(new Place(0, 0, 0, s.F("Inv_Times", p, punct.Items[p])));
            }
            List<string> pbad = punct.Items.Keys.Where(pinvalid.Contains).OrderByDescending(p => punct.Items[p]).ToList();
            if (pbad.Count > 0)
            {
                Finding f = sec.Add("punctinvalid", Level.Problem, s.F("Inv_PunctInvalid", pbad.Count), pbad.Count);
                foreach (string p in pbad) f.Places.Add(new Place(0, 0, 0, s.F("Inv_Times", p, punct.Items[p])));
            }
            if (invalid.Count == 0 && pinvalid.Count == 0) sec.Add("nothinginvalid", Level.Info, s["Inv_NothingInvalid"]);
            Act(sec, "charsinvalid", s["Act_CharsInvalid"]);
            Act(sec, "punctinvalid", s["Act_PunctInvalid"]);
            Act(sec, "novalid", s["Act_NoValid"]);
            return 0;
        }

        private static Place Labeled(Place p, string text)
        {
            return new Place(p.Book, p.Chapter, p.Verse, text);
        }

        /// <summary>A character as shown in a list: invisible ones get their code.</summary>
        internal static string Show(string c)
        {
            bool visible = c.Any(ch => !char.IsControl(ch) && !char.IsWhiteSpace(ch)
                && CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.Format);
            var codes = string.Join(" ", c.Select(ch => "U+" + ((int)ch).ToString("X4", CultureInfo.InvariantCulture)).ToArray());
            return visible && c.All(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.Format) ? c + "  " + codes : codes;
        }

        // ------------------------------------------------------------------ 4. Markers

        private static readonly Regex HeadingMarker = new Regex(@"^(s\d*|ms\d*|mr|sr)$", RegexOptions.CultureInvariant);
        private static readonly Regex BlankBeforeHeading = new Regex(@"^(p|m|b|nb|q\d*|pi\d*|mi|li\d*)$", RegexOptions.CultureInvariant);
        /// <summary>Markers that occur once per book or chapter by nature: never "rare".</summary>
        private static readonly HashSet<string> NotRare = new HashSet<string>(StringComparer.Ordinal) { "id", "c", "v", "ide", "h", "toc1", "toc2", "toc3", "mt", "mt1", "usfm" };

        private static int MarkersSection(ProjectData d, Strings s, Section sec)
        {
            var unknown = new Dictionary<string, List<Place>>(StringComparer.Ordinal);
            var all = new Dictionary<string, List<Place>>(StringComparer.Ordinal);
            var pairs = new Dictionary<string, List<Place>>(StringComparer.Ordinal);
            var blank = new List<Place>();
            var midLine = new List<Place>();
            foreach (int b in d.Texts.Keys.OrderBy(x => x))
            {
                BookText t = d.Texts[b];
                foreach (var kv in t.Unknown) Merge(unknown, kv.Key, kv.Value);
                foreach (var kv in t.Markers) Merge(all, kv.Key, kv.Value);
                for (int i = 1; i < t.Paragraphs.Count; i++)
                {
                    ParaUse prev = t.Paragraphs[i - 1], cur = t.Paragraphs[i];
                    string key = "\\" + prev.Marker + " > \\" + cur.Marker;
                    Merge(pairs, key, new[] { new Place(b, cur.Chapter, cur.Verse, key) });
                    if (!prev.HasContent && HeadingMarker.IsMatch(cur.Marker) && BlankBeforeHeading.IsMatch(prev.Marker))
                        blank.Add(new Place(b, cur.Chapter, cur.Verse, key));
                }
                if (Books.IsScripture(b)) midLine.AddRange(t.MidLineVerses);
            }

            bool any = false;
            if (unknown.Count > 0)
            {
                any = true;
                List<string> names = unknown.Keys.OrderBy(k => k).ToList();
                AddPlaces(sec.Add("unknown", Level.Problem, s.F("Mk_Unknown", names.Count, ListText(s, names.Select(n => "\\" + n + " (" + unknown[n].Count + ")").ToList())), unknown.Values.Sum(l => l.Count)),
                    names.SelectMany(n => unknown[n]));
            }
            List<string> rare = all.Keys.Where(k => all[k].Count <= 2 && !NotRare.Contains(k) && !unknown.ContainsKey(k)).OrderBy(k => k).ToList();
            if (rare.Count > 0 && d.Texts.Count > 1)
            {
                any = true;
                AddPlaces(sec.Add("rare", Level.Info, s.F("Mk_Rare", ListText(s, rare.Select(k => "\\" + k).ToList())), rare.Count), rare.SelectMany(k => all[k]));
            }
            List<string> rarePairs = pairs.Keys.Where(k => pairs[k].Count <= 2).OrderBy(k => k).ToList();
            if (rarePairs.Count > 0 && d.Texts.Count > 1)
            {
                any = true;
                AddPlaces(sec.Add("rarepairs", Level.Info, s.F("Mk_RarePairs", rarePairs.Count), rarePairs.Count), rarePairs.SelectMany(k => pairs[k]));
            }
            if (blank.Count > 0)
            {
                any = true;
                AddPlaces(sec.Add("blankheading", Level.Warn, s.F("Mk_BlankBeforeHeading", blank.Count), blank.Count), blank);
            }
            if (midLine.Count > 0)
            {
                any = true;
                AddPlaces(sec.Add("midline", Level.Info, s.F("Mk_MidLine", midLine.Count), midLine.Count), midLine);
            }
            if (!any) sec.Add("none", Level.Ok, s["Mk_None"]);
            Act(sec, "unknown", s["Act_Unknown"]);
            Act(sec, "blankheading", s["Act_BlankHeading"]);
            return 0;
        }

        private static void Merge(Dictionary<string, List<Place>> into, string key, IEnumerable<Place> places)
        {
            List<Place> list;
            if (!into.TryGetValue(key, out list)) into[key] = list = new List<Place>();
            list.AddRange(places);
        }
    }
}
