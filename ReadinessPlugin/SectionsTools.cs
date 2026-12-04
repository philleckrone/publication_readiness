using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PublicationReadiness
{
    public static partial class Scanner
    {
        // ------------------------------------------------------------------ 8. Special formatting

        private static int SpecialSection(ProjectData d, Strings s, Section sec)
        {
            var session = new SpecialFeatures.FeatureSession(new FeaturesSource(d));
            SpecialFeatures.Lang lang = s.Language == "es" ? SpecialFeatures.Lang.Spanish : s.Language == "fr" ? SpecialFeatures.Lang.French : SpecialFeatures.Lang.English;
            var plain = new List<Place>();
            var quotes = new List<Place>();
            foreach (SpecialFeatures.Feature f in session.Features)
            {
                // The user's own choices in Special Features: kinds, publications and hidden places.
                if (!d.Texts.ContainsKey(f.BookNum) || !d.Choice.IncludesChapter(f.BookNum, f.StartChapter) || !session.Options.Shows(f) || session.IsHidden(f)) continue;
                SpecialFeatures.FeatureResult r = session.Result(f);
                var p = new Place(f.BookNum, f.StartChapter, f.StartVerse, f.Reference + "  " + f.Category.Name(lang));
                if (r.Status == SpecialFeatures.FeatureStatus.Plain) plain.Add(p);
                else if (r.Status == SpecialFeatures.FeatureStatus.QuoteMarks) quotes.Add(p);
            }
            if (plain.Count > 0) AddPlaces(sec.Add("plain", Level.Warn, s.F("Sf_Plain", plain.Count), plain.Count), plain);
            if (quotes.Count > 0) AddPlaces(sec.Add("quotes", Level.Info, s.F("Sf_Quotes", quotes.Count), quotes.Count), quotes);
            if (plain.Count == 0) sec.Add("plain", Level.Ok, s["Sf_AllFormatted"], 0);
            return 0;
        }

        // ------------------------------------------------------------------ 9. Titles, headers and marker spaces

        private static readonly string[] HeaderLines = { "h", "toc1", "toc2", "toc3", "mt" };

        private static int TitlesSection(ProjectData d, Strings s, Section sec)
        {
            var missing = new List<Place>();
            var lacking = new HashSet<string>(StringComparer.Ordinal);
            foreach (int b in d.ScriptureBooks)
            {
                BookText t = d.Texts[b];
                var lacks = new List<string>();
                foreach (string m in HeaderLines)
                {
                    bool has = m == "mt" ? t.Header.Keys.Any(k => Regex.IsMatch(k, @"^mt\d*$")) : t.Header.ContainsKey(m);
                    if (!has || (m != "mt" && t.Header[m].Length == 0)) lacks.Add("\\" + m);
                }
                if (lacks.Count == 0) continue;
                foreach (string l in lacks) lacking.Add(l);
                missing.Add(new Place(b, 1, 0, s.F("Ti_MissingOne", string.Join(" ", lacks.ToArray()))));
            }
            if (missing.Count > 0)
                AddPlaces(sec.Add("headers", Level.Warn, s.F("Ti_Missing", missing.Count, string.Join(" ", HeaderLines.Select(h => "\\" + h).Where(lacking.Contains).ToArray())), missing.Count), missing);
            else sec.Add("headers", Level.Ok, s["Ti_AllOk"], 0);

            NumberedBookTitles.ScanResult titles = NumberedBookTitles.TitleScanner.Scan(new TitlesSource(d));
            if (titles.Issues.Count > 0)
                AddPlaces(sec.Add("numbered", Level.Warn, s.F("Ti_Numbered", titles.Issues.Count), titles.Issues.Count),
                    titles.Issues.Select(i => new Place(i.Book.Number, 1, 0, i.Field + ": " + i.Text)));

            var source = new MarkerSpacesSource(d);
            string local = d.Dir != null ? Path.Combine(Path.Combine(d.Dir, "local"), "MarkerSpaces") : null;
            MarkerSpaces.ScanOptions options = MarkerSpaces.ScanOptions.Load(MarkerSpaces.ScanOptions.SettingsPath(local));
            var scanner = new MarkerSpaces.MarkerSpaceScanner(options, MarkerSpaces.StyleSheets.Load(d.Dir));
            List<MarkerSpaces.SpaceIssue> spaces = MarkerSpaces.ProjectScan.Scan(source, scanner, book => !options.IsExcluded(book));
            if (spaces.Count > 0)
                AddPlaces(sec.Add("spaces", Level.Warn, s.F("Ti_Spaces", spaces.Count), spaces.Count),
                    spaces.Select(i => new Place(i.Book.Number, i.Chapter, i.VerseNumber, i.Shown ?? i.Marker ?? "")));
            return 0;
        }

        // ------------------------------------------------------------------ 10. Glossary, figures, front and back matter

        private static int OtherSection(ProjectData d, Strings s, Section sec)
        {
            foreach (string code in new[] { "FRT", "INT", "GLO", "BAK" })
            {
                int b = Books.Number(code);
                string state = d.Texts.ContainsKey(b) ? s["Ot_Present"]
                    : d.Source.Books.Contains(b) && !d.Choice.Includes(b) ? s["Ot_NotChosen"] : s["Ot_Absent"];
                sec.Add("book-" + code, Level.Info, s.F("Ot_Book", code, state)).Value = state;
            }

            int glo = Books.Number("GLO");
            var used = new Dictionary<string, Place>(StringComparer.Ordinal);
            foreach (int b in d.Texts.Keys.OrderBy(x => x))
            {
                if (b == glo) continue;
                foreach (Tagged w in d.Texts[b].GlossaryWords)
                {
                    string key = GlossKey(w.Value);
                    if (key.Length > 0 && !used.ContainsKey(key)) used[key] = new Place(b, w.Chapter, w.Verse, w.Value);
                }
            }
            if (used.Count > 0)
            {
                BookText gloText;
                if (!d.Texts.TryGetValue(glo, out gloText))
                    AddPlaces(sec.Add("noglossary", Level.Warn, s.F("Ot_NoGlossary", used.Count), used.Count), used.Values);
                else
                {
                    var entries = new Dictionary<string, Place>(StringComparer.Ordinal);
                    foreach (Tagged k in gloText.Keywords)
                    {
                        string key = GlossKey(k.Value);
                        if (key.Length > 0 && !entries.ContainsKey(key)) entries[key] = new Place(glo, k.Chapter, k.Verse, k.Value);
                    }
                    List<Place> missing = used.Where(kv => !entries.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();
                    List<Place> unused = entries.Where(kv => !used.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();
                    if (missing.Count > 0) AddPlaces(sec.Add("glossarymissing", Level.Warn, s.F("Ot_GlossaryMissing", missing.Count), missing.Count), missing);
                    else sec.Add("glossarymissing", Level.Ok, s["Ot_GlossaryOk"], 0);
                    if (unused.Count > 0) AddPlaces(sec.Add("glossaryunused", Level.Info, s.F("Ot_GlossaryUnused", unused.Count), unused.Count), unused);
                }
            }

            var figures = d.Texts.Keys.OrderBy(x => x).SelectMany(b => d.Texts[b].Figures.Select(f => new Place(b, f.Chapter, f.Verse, f.Value))).ToList();
            if (figures.Count > 0)
            {
                sec.Add("figures", Level.Info, s.F("Ot_Figures", figures.Count), figures.Count);
                var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (d.Dir != null)
                    foreach (string folder in new[] { Path.Combine(d.Dir, "figures"), Path.Combine(Path.Combine(d.Dir, "local"), "figures") })
                        if (Directory.Exists(folder))
                            foreach (string f in Directory.GetFiles(folder)) files.Add(Path.GetFileName(f));
                List<Place> missing = figures.Where(f => !files.Contains(Path.GetFileName(f.Text.Replace('/', '\\')))).ToList();
                if (missing.Count > 0) AddPlaces(sec.Add("figuresmissing", Level.Warn, s.F("Ot_FiguresMissing", missing.Count), missing.Count), missing).Action = s["Act_Figures"];

                // 1.12 (a user's readiness spreadsheet): figures whose caption is empty.
                List<Place> noCaption = d.Texts.Keys.OrderBy(x => x).SelectMany(b => d.Texts[b].Figures
                    .Where(f => string.IsNullOrEmpty(f.Caption)).Select(f => new Place(b, f.Chapter, f.Verse, f.Value))).ToList();
                if (noCaption.Count > 0)
                    AddPlaces(sec.Add("figuresnocaption", Level.Info, s.F("Ot_FiguresNoCaption", noCaption.Count), noCaption.Count), noCaption).Action = s["Act_FigCaption"];
            }

            if (d.HasFile("hyphenatedWords.txt"))
            {
                int words = 0, approved = 0;
                foreach (string line in File.ReadLines(d.FilePath("hyphenatedWords.txt")))
                {
                    string l = line.Trim();
                    // Header lines are HardHyphen = "-" and the like; in the words, "=" marks a break point.
                    if (l.Length == 0 || l.StartsWith("#", StringComparison.Ordinal) || l.StartsWith("-", StringComparison.Ordinal)
                        || Regex.IsMatch(l, @"^\w+\s*=\s*""")) continue;
                    words++;
                    if (l.StartsWith("*", StringComparison.Ordinal)) approved++;
                }
                sec.Add("hyphenation", Level.Info, s.F("Ot_Hyph", words, approved), approved);
            }
            else sec.Add("hyphenation", Level.Info, s["Ot_NoHyph"]);
            return 0;
        }

        private static string GlossKey(string value)
        {
            return Regex.Replace((value ?? "").Normalize(NormalizationForm.FormC), @"\s+", " ").Trim().ToLowerInvariant();
        }
    }
}
