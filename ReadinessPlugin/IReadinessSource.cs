using System;
using System.Collections.Generic;

namespace PublicationReadiness
{
    /// <summary>
    /// What the tool needs from a project. The plugin wraps the plugin API's IProject; the tests use a
    /// folder of SFM files. The tool never writes to the project.
    /// </summary>
    public interface IReadinessSource
    {
        string ProjectName { get; }

        /// <summary>The project's folder (Settings.xml, status files, local\), or null.</summary>
        string ProjectDirectory { get; }

        /// <summary>The numbers of the books that have text, in canonical order.</summary>
        IList<int> Books { get; }

        /// <summary>The whole book as Paratext stores it, or null.</summary>
        string GetBook(int bookNum);

        /// <summary>Moves the project's text window to the place (does nothing when it cannot).</summary>
        void GoTo(int bookNum, int chapter, int verse);

        /// <summary>Maps a verse from a standard versification ("eng", "org") to the project's; false = unchanged.</summary>
        bool MapVerse(string versification, int bookNum, int chapter, int verse, out int newChapter, out int newVerse);
    }

    /// <summary>
    /// Opens a Paratext tool already filtered for a finding (1.5, "Open in Paratext"). The plugin gives
    /// ParatextOpen (Paratext's own calls, by reflection); the test host a fake that logs (PR_OPENLOG).
    /// </summary>
    public interface IOpenInParatext
    {
        /// <summary>Whether this Paratext can open the target (Finding.Open).</summary>
        bool CanOpen(string target);

        /// <summary>Opens it for the book (chapter 0 = the whole book). Null = done, else why it could not.</summary>
        string Open(string target, int book, int chapter);
    }

    /// <summary>One check's issues in one book, as Paratext's Assignments and Progress counts them.</summary>
    public sealed class CheckIssues
    {
        /// <summary>The check's id in ProjectProgress.xml / ProjectProgressExt.xml.</summary>
        public string TaskId = "";
        /// <summary>Paratext's own name for the check ("" = unknown).</summary>
        public string Description = "";
        public int Count;
        /// <summary>The chapter of each issue (one entry per issue); null = not known, use Count.</summary>
        public List<int> Chapters;
    }

    /// <summary>
    /// The issues of each project-plan check, per book (1.10, the user's request): Paratext moves the issues of a
    /// stage already marked done to the stage in progress, so the tool shows each stage's own. A source that can
    /// give them implements this too (ParatextSource through ParatextProgress; the test host from PR_STAGEISSUES).
    /// </summary>
    public interface IStageIssues
    {
        /// <summary>Null = the counts can be read; else why not (shown once).</summary>
        string IssuesProblem { get; }

        /// <summary>Every check result Paratext has for the book; null = the book could not be read.</summary>
        IList<CheckIssues> IssuesFor(int bookNum);
    }

    /// <summary>
    /// The project's versification (1.12): how many chapters and verses each book should have, for "how much is
    /// drafted". ParatextSource uses the plugin API's IVersification; the test host reads the .vrs files.
    /// </summary>
    public interface IVersificationInfo
    {
        /// <summary>The book's last chapter (0 = not known).</summary>
        int LastChapter(int bookNum);

        /// <summary>The chapter's last verse (0 = not known).</summary>
        int LastVerse(int bookNum, int chapter);

        /// <summary>A verse the versification leaves out ("-MAT 17:21" in a .vrs file).</summary>
        bool IsExcluded(int bookNum, int chapter, int verse);
    }

    /// <summary>A place where none of a term's approved renderings is found in the verse, and it is not denied.</summary>
    public sealed class TermPlace
    {
        public int Book, Chapter, Verse;
        public string TermId = "", Gloss = "";
    }

    /// <summary>
    /// The places where a Biblical term's rendering is missing (1.12, from a user's readiness spreadsheet), as
    /// Paratext's own Biblical Terms tool counts them (ParatextTerms: TermRenderingMatcher.RecheckItem by reflection).
    /// </summary>
    public interface IMissingRenderings
    {
        /// <summary>Null = they can be counted; "" = not inside Paratext (the test host without ParatextData); else why not.</summary>
        string RenderingsProblem { get; }

        /// <summary>The places in the chapters <paramref name="include"/> keeps (book, chapter in the project's
        /// versification), in reference order; null = they could not be read.</summary>
        IList<TermPlace> MissingRenderings(Func<int, int, bool> include, Action<int, int> progress);
    }

    /// <summary>Paratext's book numbering (GEN = 1, FRT = 100...).</summary>
    public static class Books
    {
        private static readonly string[] Codes =
        {
            "GEN", "EXO", "LEV", "NUM", "DEU", "JOS", "JDG", "RUT", "1SA", "2SA", "1KI", "2KI", "1CH", "2CH",
            "EZR", "NEH", "EST", "JOB", "PSA", "PRO", "ECC", "SNG", "ISA", "JER", "LAM", "EZK", "DAN", "HOS",
            "JOL", "AMO", "OBA", "JON", "MIC", "NAM", "HAB", "ZEP", "HAG", "ZEC", "MAL",
            "MAT", "MRK", "LUK", "JHN", "ACT", "ROM", "1CO", "2CO", "GAL", "EPH", "PHP", "COL", "1TH", "2TH",
            "1TI", "2TI", "TIT", "PHM", "HEB", "JAS", "1PE", "2PE", "1JN", "2JN", "3JN", "JUD", "REV",
            "TOB", "JDT", "ESG", "WIS", "SIR", "BAR", "LJE", "S3Y", "SUS", "BEL", "1MA", "2MA", "3MA", "4MA",
            "1ES", "2ES", "MAN", "PS2", "ODA", "PSS", "JSA", "JDB", "TBS", "SST", "DNT", "BLT",
            "XXA", "XXB", "XXC", "XXD", "XXE", "XXF", "XXG", "FRT", "BAK", "OTH", "3ES", "EZA", "5EZ", "6EZ",
            "INT", "CNC", "GLO", "TDX", "NDX", "DAG", "PS3", "2BA", "LBA", "JUB", "ENO", "1MQ", "2MQ", "3MQ",
            "REP", "4BA", "LAO",
        };

        /// <summary>Books that are not Bible text: extra material, front and back matter.</summary>
        private static readonly string[] NotScripture =
        {
            "XXA", "XXB", "XXC", "XXD", "XXE", "XXF", "XXG", "FRT", "BAK", "OTH", "INT", "CNC", "GLO", "TDX", "NDX",
        };

        public const int Count = 123;

        public static int Number(string code)
        {
            for (int i = 0; i < Codes.Length; i++)
                if (string.Equals(Codes[i], code, StringComparison.OrdinalIgnoreCase)) return i + 1;
            return 0;
        }

        public static string Code(int number)
        {
            return number >= 1 && number <= Codes.Length ? Codes[number - 1] : number.ToString();
        }

        public static bool IsScripture(int number)
        {
            return number >= 1 && number <= Codes.Length && Array.IndexOf(NotScripture, Codes[number - 1]) < 0;
        }
    }
}
