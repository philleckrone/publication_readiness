using System;
using System.Collections.Generic;
using System.Linq;

namespace PublicationReadiness
{
    /// <summary>How a section or a finding stands. The order matters: the worst one wins.</summary>
    public enum Level
    {
        Ok = 0,
        Info = 1,
        Warn = 2,
        Problem = 3,
    }

    /// <summary>A place in the text: book number (Paratext's numbering), chapter, verse (0 = book or chapter start).</summary>
    public sealed class Place
    {
        public int Book;
        public int Chapter;
        public int Verse;
        /// <summary>What is at the place (a word, a marker, the term...).</summary>
        public string Text = "";

        public Place() { }

        public Place(int book, int chapter, int verse, string text)
        {
            Book = book;
            Chapter = chapter;
            Verse = verse;
            Text = text ?? "";
        }

        public string Reference
        {
            get
            {
                string code = Books.Code(Book);
                if (Chapter <= 0) return code;
                return Verse <= 0 ? code + " " + Chapter : code + " " + Chapter + ":" + Verse;
            }
        }
    }

    /// <summary>One line of a section: a statement, with its level and the places it is about.</summary>
    public sealed class Finding
    {
        /// <summary>Stable id inside the section (for snapshots and the tests).</summary>
        public string Id = "";
        public Level Level;
        public string Text = "";
        /// <summary>What to do about it, in plain words (empty = nothing to do).</summary>
        public string Action = "";
        /// <summary>A short value for a findings without a count (the spreadsheet cell), e.g. "Unicode (UTF-8)".</summary>
        public string Value = "";
        /// <summary>The Paratext tool that deals with it, for "Open in Paratext" (1.5): "wordlist:2", "terms:1",
        /// "parallel:2", "check:ChapterVerse", "inventory:chars:3"... (see ParatextOpen); empty = none.</summary>
        public string Open = "";
        /// <summary>What a double-click (or Enter) on the line opens when it differs from Open (1.14): a basic check's
        /// inventories or settings dialog ("inventory:punct+parfinal", "quoterules"...); empty = Open.</summary>
        public string Setup = "";
        /// <summary>A number the snapshots compare between runs (-1 = none).</summary>
        public int Count = -1;
        public readonly List<Place> Places = new List<Place>();
        /// <summary>The count of the same finding in the last saved run; -1 = not known, -2 = the finding was not there.</summary>
        public int PreviousCount = -1;

        public Finding() { }

        public Finding(string id, Level level, string text, int count = -1)
        {
            Id = id;
            Level = level;
            Text = text;
            Count = count;
        }
    }

    /// <summary>One step of the publication checklist.</summary>
    public sealed class Section
    {
        public string Id = "";
        public string Title = "";
        /// <summary>What to do, and with which tool.</summary>
        public string Advice = "";
        public readonly List<Finding> Findings = new List<Finding>();
        /// <summary>Set when the section could not be worked out (the message says why).</summary>
        public string Error;

        public Level Level
        {
            get
            {
                if (Error != null) return Level.Warn;
                return Findings.Count == 0 ? Level.Ok : Findings.Max(f => f.Level);
            }
        }

        public Finding Add(string id, Level level, string text, int count = -1)
        {
            var f = new Finding(id, level, text, count);
            Findings.Add(f);
            return f;
        }
    }

    public sealed class Report
    {
        public string ProjectName = "";
        public string ProjectDirectory = "";
        public DateTime When;
        public string ToolVersion = "";
        /// <summary>Books that had text (only the chosen ones are read).</summary>
        public int BookCount;
        /// <summary>Books present in the project, chosen or not.</summary>
        public int BooksPresent;
        /// <summary>The book choice in words ("NT (27 of 68 books)").</summary>
        public string BookChoiceText = "";
        /// <summary>What the chosen priorities name that the project lacks ("LUK; GEN 51-60"), or "" (1.7).</summary>
        public string NotInProject = "";
        /// <summary>The codes left out ("" = every book), saved with the history.</summary>
        public string ExcludedBooks = "";
        public readonly List<Section> Sections = new List<Section>();
        /// <summary>How long each section took (for the log and the tests).</summary>
        public readonly Dictionary<string, TimeSpan> Timings = new Dictionary<string, TimeSpan>();
        /// <summary>When the run it is compared with was made (null = none).</summary>
        public DateTime? PreviousWhen;
        /// <summary>The basic checks' settings with the latest time each may have changed (1.26), saved with the history.</summary>
        public Dictionary<string, SeenSetting> SeenSettings;

        public Section Find(string id)
        {
            return Sections.FirstOrDefault(s => s.Id == id);
        }
    }
}
