using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ProjectSettings;

namespace PublicationReadiness
{
    public enum SegmentKind
    {
        /// <summary>Verse text (and introduction paragraphs).</summary>
        Text,
        Heading,
        Note,
    }

    /// <summary>A run of publishable text at one place.</summary>
    public sealed class Segment
    {
        public SegmentKind Kind;
        public int Chapter, Verse;
        public string Text;
    }

    /// <summary>A paragraph-level marker where it occurs.</summary>
    public sealed class ParaUse
    {
        public string Marker;
        public int Chapter, Verse;
        /// <summary>The paragraph has text or a verse number before the next paragraph marker.</summary>
        public bool HasContent;
    }

    /// <summary>A \w or \k word, a figure: what it says and where.</summary>
    public sealed class Tagged
    {
        public string Value;
        public int Chapter, Verse;
        /// <summary>A figure's caption ("" = none; 1.12). Null for words.</summary>
        public string Caption;
    }

    /// <summary>
    /// One book's USFM read once for every section: chapter and verse of everything, the publishable
    /// text split into verse text, headings and notes, paragraph markers in order, marker counts,
    /// glossary words, figures and the header lines. Paratext-free; it never writes.
    /// Notes (\f \fe \x \ef \ex) and figure text are kept out of the verse text. Attributes
    /// (|... before a closing marker) are dropped, as Paratext's text tokens drop them.
    /// </summary>
    public sealed class BookText
    {
        public readonly int BookNum;
        public readonly List<Segment> Segments = new List<Segment>();
        public readonly List<ParaUse> Paragraphs = new List<ParaUse>();
        /// <summary>Each opening marker (without +) with its places.</summary>
        public readonly Dictionary<string, List<Place>> Markers = new Dictionary<string, List<Place>>(StringComparer.Ordinal);
        /// <summary>Markers the stylesheet does not know.</summary>
        public readonly Dictionary<string, List<Place>> Unknown = new Dictionary<string, List<Place>>(StringComparer.Ordinal);
        /// <summary>Verse text by chapter*1000+verse (no headings, notes or figures).</summary>
        public readonly Dictionary<int, StringBuilder> Verses = new Dictionary<int, StringBuilder>();
        public readonly List<Tagged> GlossaryWords = new List<Tagged>();
        public readonly List<Tagged> Keywords = new List<Tagged>();
        public readonly List<Tagged> Figures = new List<Tagged>();
        /// <summary>Verse bridges (1.12): chapter*1000+first verse -> last verse ("\v 3-5").</summary>
        public readonly Dictionary<int, int> BridgeEnds = new Dictionary<int, int>();
        /// <summary>Verse numbers that start in the middle of a poetic line.</summary>
        public readonly List<Place> MidLineVerses = new List<Place>();
        /// <summary>Header lines (\h, \toc1-3, \mt...): marker -> text, first occurrence.</summary>
        public readonly Dictionary<string, string> Header = new Dictionary<string, string>(StringComparer.Ordinal);

        private static readonly Regex MarkerRe = new Regex(@"\\(\+?)([A-Za-z0-9_-]*)(\*?)", RegexOptions.CultureInvariant);
        private static readonly Regex BridgeRe = new Regex(@"^[a-z]?[-\u2010\u2011\u2013]([0-9]+)", RegexOptions.CultureInvariant);
        private static readonly Regex NumberRe = new Regex(@"\G[ \t\r\n]*([0-9]+)([^ \t\r\n\\]*)[ \t]?", RegexOptions.CultureInvariant);
        private static readonly Regex HeadingRe = new Regex(
            @"^(s\d*|ms\d*|mr|sr|r|d|sp|mt\d*|mte\d*|imt\d*|imte\d*|is\d*|iot|cl|qa|cd|sd\d*|qd|lit|rem|cp|ca|va|vp)$", RegexOptions.CultureInvariant);
        private static readonly Regex PoetryRe = new Regex(@"^(q\d*|qm\d*|qr|qc)$", RegexOptions.CultureInvariant);
        private static readonly Regex HeaderRe = new Regex(@"^(h\d*|toc\d|toca\d|mt\d*)$", RegexOptions.CultureInvariant);
        private static readonly HashSet<string> NoteMarkers = new HashSet<string>(StringComparer.Ordinal) { "f", "fe", "x", "ef", "ex" };

        private int chapter, verse;
        private string para;
        private ParaUse paraUse;
        private bool paraNonpublishable, paraHeading, paraPoetry;
        private string note;
        private bool callerPending;
        private StringBuilder fig, word, keyword, header;
        private string headerMarker;
        private readonly StyleSheets styles;

        private BookText(int bookNum, StyleSheets styles)
        {
            BookNum = bookNum;
            this.styles = styles;
        }

        public static BookText Parse(int bookNum, string usfm, StyleSheets styles)
        {
            var b = new BookText(bookNum, styles);
            if (!string.IsNullOrEmpty(usfm)) b.Run(usfm.Replace("\r\n", "\n").Replace('\r', '\n'));
            return b;
        }

        public string VerseText(int c, int v)
        {
            StringBuilder sb;
            return Verses.TryGetValue(c * 1000 + v, out sb) ? sb.ToString() : null;
        }

        private void Run(string s)
        {
            int pos = 0;
            while (pos < s.Length)
            {
                int bs = s.IndexOf('\\', pos);
                if (bs < 0) bs = s.Length;
                if (bs > pos) Text(s.Substring(pos, bs - pos), NextIsClosing(s, bs));
                if (bs >= s.Length) break;
                Match m = MarkerRe.Match(s, bs);
                if (!m.Success || m.Index != bs) { pos = bs + 1; continue; }
                pos = bs + m.Length;
                string name = m.Groups[2].Value;
                bool closing = m.Groups[3].Value == "*";
                if (name.Length == 0) continue;   // a bare \* (milestone end)
                if (closing) Close(name);
                else pos = Open(name, s, pos);
            }
            EndHeader();
        }

        private static bool NextIsClosing(string s, int bs)
        {
            if (bs >= s.Length) return false;
            Match m = MarkerRe.Match(s, bs);
            return m.Success && m.Index == bs && m.Groups[3].Value == "*";
        }

        private void Close(string name)
        {
            if (fig != null && name == "fig")
            {
                AddFigure(fig.ToString());
                fig = null;
                return;
            }
            if (note != null && NoteMarkers.Contains(name)) { note = null; return; }
            if (word != null && name == "w")
            {
                GlossaryWords.Add(new Tagged { Value = WordValue(word.ToString()), Chapter = chapter, Verse = verse });
                word = null;
                return;
            }
            if (keyword != null && name == "k")
            {
                Keywords.Add(new Tagged { Value = keyword.ToString().Trim(), Chapter = chapter, Verse = verse });
                keyword = null;
            }
        }

        private int Open(string name, string s, int pos)
        {
            Count(Markers, name);
            if (name == "c" || name == "v")
            {
                Match n = NumberRe.Match(s, pos);
                if (n.Success)
                {
                    int value = int.Parse(n.Groups[1].Value, CultureInfo.InvariantCulture);
                    pos += n.Length;
                    if (name == "c") { chapter = value; verse = 0; }
                    else
                    {
                        if (paraPoetry && paraUse != null && paraUse.HasContent && note == null)
                            MidLineVerses.Add(new Place(BookNum, chapter, value, "\\" + para));
                        verse = value;
                        if (paraUse != null) paraUse.HasContent = true;
                        Match bridge = BridgeRe.Match(n.Groups[2].Value);
                        int end;
                        if (bridge.Success && int.TryParse(bridge.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out end) && end > value)
                            BridgeEnds[chapter * 1000 + value] = end;
                    }
                }
                return pos;
            }
            if (fig != null) return pos;
            if (NoteMarkers.Contains(name))
            {
                note = name;
                callerPending = true;
                return pos;
            }
            if (name == "fig") { fig = new StringBuilder(); return pos; }
            if (name == "w") { word = new StringBuilder(); return pos; }
            if (name == "k") { keyword = new StringBuilder(); return pos; }

            string type = styles != null ? styles.StyleType(name) : null;
            if (type == null && !IsBuiltIn(name)) Count(Unknown, name);
            if (note != null) return pos;            // character markers inside a note (\fr \ft...)
            if (type == "character" || type == "milestone" || type == "note") return pos;
            if (type == null && name.StartsWith("z", StringComparison.Ordinal)) return pos;
            NewParagraph(name);
            return pos;
        }

        private static bool IsBuiltIn(string name)
        {
            return name == "id" || name == "c" || name == "v" || name == "fig";
        }

        private void NewParagraph(string name)
        {
            EndHeader();
            para = name;
            paraNonpublishable = name == "id" || (styles != null && styles.IsNonpublishable(name));
            paraHeading = HeadingRe.IsMatch(name);
            paraPoetry = PoetryRe.IsMatch(name);
            paraUse = new ParaUse { Marker = name, Chapter = chapter, Verse = verse };
            Paragraphs.Add(paraUse);
            if (HeaderRe.IsMatch(name)) { headerMarker = name; header = new StringBuilder(); }
        }

        private void EndHeader()
        {
            if (header == null) return;
            string value = Regex.Replace(header.ToString(), @"\s+", " ").Trim();
            if (!Header.ContainsKey(headerMarker)) Header[headerMarker] = value;
            header = null;
            headerMarker = null;
        }

        private void Text(string text, bool beforeClosing)
        {
            if (word != null && fig == null) word.Append(text);   // with any |lemma
            // A figure keeps its |-separated fields (file, caption): before 1.12 they were cut off here first, so
            // no \fig was ever counted.
            if (fig != null) { fig.Append(text); return; }
            if (beforeClosing)
            {
                int bar = text.IndexOf('|');
                if (bar >= 0) text = text.Substring(0, bar);
            }
            if (note != null && callerPending)
            {
                // The caller is the first non-blank piece after \f, \x...
                string t = text.TrimStart();
                int sp = t.IndexOfAny(new[] { ' ', '\t', '\n' });
                text = sp < 0 ? "" : t.Substring(sp + 1);
                callerPending = sp < 0 && t.Length == 0;
            }
            if (keyword != null) keyword.Append(text);
            if (header != null) header.Append(text);
            if (text.Trim().Length == 0) return;

            SegmentKind kind;
            if (note != null) kind = SegmentKind.Note;
            else
            {
                if (paraUse != null) paraUse.HasContent = true;
                if (paraNonpublishable) return;
                kind = paraHeading ? SegmentKind.Heading : SegmentKind.Text;
                if (kind == SegmentKind.Text && verse > 0 && chapter > 0)
                {
                    StringBuilder sb;
                    int key = chapter * 1000 + verse;
                    if (!Verses.TryGetValue(key, out sb)) Verses[key] = sb = new StringBuilder();
                    sb.Append(text);
                }
            }
            Segments.Add(new Segment { Kind = kind, Chapter = chapter, Verse = verse, Text = text });
        }

        private void Count(Dictionary<string, List<Place>> counts, string name)
        {
            List<Place> list;
            if (!counts.TryGetValue(name, out list)) counts[name] = list = new List<Place>();
            list.Add(new Place(BookNum, chapter, verse, "\\" + name));
        }

        /// <summary>\w word|lemma\w*: the lemma when given (USFM 2 "word|lemma" or lemma="..."), else the word.</summary>
        private static string WordValue(string raw)
        {
            int bar = raw.IndexOf('|');
            if (bar < 0) return raw.Trim();
            string attrs = raw.Substring(bar + 1);
            Match lemma = Regex.Match(attrs, @"lemma\s*=\s*""([^""]*)""");
            if (lemma.Success && lemma.Groups[1].Value.Trim().Length > 0) return lemma.Groups[1].Value.Trim();
            if (attrs.IndexOf('=') < 0 && attrs.Trim().Length > 0) return attrs.Trim();
            return raw.Substring(0, bar).Trim();
        }

        /// <summary>The figure's file: USFM 3 src="...", else USFM 2's second |-separated field.</summary>
        private void AddFigure(string raw)
        {
            string file = null, caption = "";
            Match src = Regex.Match(raw, "src\\s*=\\s*\"([^\"]*)\"");
            string[] parts = raw.Split('|');
            if (src.Success)
            {
                // USFM 3: \fig caption|src="..." size="..." ref="..."\fig*
                file = src.Groups[1].Value;
                caption = parts[0];
            }
            else
            {
                // USFM 2: \fig DESC|FILE|SIZE|LOC|COPY|CAPTION|REF\fig*
                if (parts.Length >= 2) file = parts[1];
                if (parts.Length >= 6) caption = parts[5];
            }
            if (!string.IsNullOrEmpty(file) && file.Trim().Length > 0)
                Figures.Add(new Tagged { Value = file.Trim(), Chapter = chapter, Verse = verse, Caption = (caption ?? "").Trim() });
        }
    }
}
