using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PublicationReadiness
{
    /// <summary>Cuts a book into chapters as the other plugins' test hosts do (chapter 1 starts at \id).</summary>
    internal static class ChapterCutter
    {
        private static readonly Regex ChapterRe = new Regex(@"\\c[ \t]+(\d+)", RegexOptions.CultureInvariant);

        /// <summary>The text with only the given chapters (and what comes before the first \c: the header and
        /// introduction). A priority's chapters (1.7).</summary>
        public static string Keep(string text, ICollection<int> chapters)
        {
            if (text == null) return null;
            var starts = new List<Tuple<int, int>>();
            foreach (Match m in ChapterRe.Matches(text))
                starts.Add(Tuple.Create(int.Parse(m.Groups[1].Value), m.Index));
            if (starts.Count == 0) return chapters.Contains(1) ? text : "";
            var sb = new System.Text.StringBuilder(text.Substring(0, starts[0].Item2));
            for (int i = 0; i < starts.Count; i++)
            {
                if (!chapters.Contains(starts[i].Item1)) continue;
                int end = i + 1 < starts.Count ? starts[i + 1].Item2 : text.Length;
                sb.Append(text, starts[i].Item2, end - starts[i].Item2);
            }
            return sb.ToString();
        }

        public static string Chapter(string text, int chapter)
        {
            if (text == null) return null;
            var starts = new List<Tuple<int, int>>();
            foreach (Match m in ChapterRe.Matches(text))
                starts.Add(Tuple.Create(int.Parse(m.Groups[1].Value), m.Index));
            if (starts.Count == 0) return chapter == 1 ? text : null;
            for (int i = 0; i < starts.Count; i++)
            {
                if (starts[i].Item1 != chapter) continue;
                int start = i == 0 ? 0 : starts[i].Item2;
                int end = i + 1 < starts.Count ? starts[i + 1].Item2 : text.Length;
                return text.Substring(start, end - start);
            }
            return null;
        }
    }

    /// <summary>The project as Marker Spaces' scanner reads it (read-only: writes always fail).</summary>
    internal sealed class MarkerSpacesSource : MarkerSpaces.IBookSource
    {
        private readonly ProjectData d;
        private readonly List<MarkerSpaces.BookId> books;

        public MarkerSpacesSource(ProjectData d)
        {
            this.d = d;
            books = d.Texts.Keys.OrderBy(b => b).Select(b => new MarkerSpaces.BookId(b, PublicationReadiness.Books.Code(b))).ToList();
        }

        public string ProjectName { get { return d.Source.ProjectName; } }
        public string ProjectDirectory { get { return d.Dir; } }
        public IList<MarkerSpaces.BookId> Books { get { return books; } }
        public string GetBook(int bookNum) { string t; return d.Usfm.TryGetValue(bookNum, out t) ? t : null; }
        public string GetChapter(int bookNum, int chapter) { return ChapterCutter.Chapter(GetBook(bookNum), chapter); }
        public bool CanEdit(int bookNum, int chapter) { return false; }

        public MarkerSpaces.WriteOutcome WriteChapter(int bookNum, int chapter, string usfm, out string error)
        {
            error = "read-only";
            return MarkerSpaces.WriteOutcome.NoPermission;
        }

        public bool MakeHistoryPoint(string message, out string error)
        {
            error = "read-only";
            return false;
        }

        public string BackupDirectory { get { return null; } }
        public void GoTo(int bookNum, int chapter, int verse) { }
    }

    /// <summary>The project as Numbered Book Titles' scanner reads it (read-only).</summary>
    internal sealed class TitlesSource : NumberedBookTitles.IBookSource
    {
        private readonly ProjectData d;
        private readonly List<NumberedBookTitles.BookId> books;

        public TitlesSource(ProjectData d)
        {
            this.d = d;
            books = d.Texts.Keys.OrderBy(b => b).Select(b => new NumberedBookTitles.BookId(b, PublicationReadiness.Books.Code(b))).ToList();
        }

        public string ProjectName { get { return d.Source.ProjectName; } }
        public string ProjectDirectory { get { return d.Dir; } }
        public IList<NumberedBookTitles.BookId> Books { get { return books; } }
        public string GetBook(int bookNum) { string t; return d.Usfm.TryGetValue(bookNum, out t) ? t : null; }
        public string GetChapter(int bookNum, int chapter) { return ChapterCutter.Chapter(GetBook(bookNum), chapter); }
        public bool CanEdit(int bookNum, int chapter) { return false; }

        public NumberedBookTitles.WriteOutcome WriteChapter(int bookNum, int chapter, string usfm, out string error)
        {
            error = "read-only";
            return NumberedBookTitles.WriteOutcome.NoPermission;
        }

        public bool MakeHistoryPoint(string message, out string error)
        {
            error = "read-only";
            return false;
        }

        public string BackupDirectory { get { return null; } }
        public void GoTo(int bookNum, int chapter, int verse) { }
    }

    /// <summary>The project as Special Features reads it. Versification mapping comes from the plugin, when it can.</summary>
    internal sealed class FeaturesSource : SpecialFeatures.IBookSource
    {
        private readonly ProjectData d;
        private readonly List<SpecialFeatures.BookId> books;

        public FeaturesSource(ProjectData d)
        {
            this.d = d;
            books = d.Texts.Keys.OrderBy(b => b).Select(b => new SpecialFeatures.BookId(b, PublicationReadiness.Books.Code(b))).ToList();
        }

        public string ProjectName { get { return d.Source.ProjectName; } }
        public string ProjectDirectory { get { return d.Dir; } }
        public IList<SpecialFeatures.BookId> Books { get { return books; } }
        public string GetBook(int bookNum) { string t; return d.Usfm.TryGetValue(bookNum, out t) ? t : null; }

        public bool MapVerse(string versification, int bookNum, int chapter, int verse, out int newChapter, out int newVerse)
        {
            return d.Source.MapVerse(versification, bookNum, chapter, verse, out newChapter, out newVerse);
        }

        public void GoTo(int bookNum, int chapter, int verse) { }
    }
}
