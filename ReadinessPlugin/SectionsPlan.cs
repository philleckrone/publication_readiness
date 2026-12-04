using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml;

namespace PublicationReadiness
{
    /// <summary>
    /// The project plan in ProjectProgress.xml (1.9, the user's request): its name and its stages with the
    /// chapters done at each. Format checked on 80 real files and against ParatextData 9.5.110
    /// (ReadOnlyProjectProgressInfo.IsCompleteAtStage: a chapter is done at a stage when its ChapRevId,
    /// the n-th of the book's CompletedChapters, is not empty). Stage names are in the project file.
    /// </summary>
    public sealed class ProjectPlan
    {
        /// <summary>None, StandardPlan or ProjectPlan ("" when the element is missing).</summary>
        public string Type = "";
        public string Name = "";
        public bool Modified;
        /// <summary>The planned books (Paratext's numbers); null = not given.</summary>
        public HashSet<int> PlannedBooks;
        public readonly List<PlanStage> Stages = new List<PlanStage>();

        public static ProjectPlan Read(string path)
        {
            var plan = new ProjectPlan();
            PlanStage stage = null;
            List<bool> chapters = null;
            PlanCheck check = null;   // the stage's check being read (1.10)
            int depth = -1;   // depth of the current Stage element
            string inside = null;   // "PlannedBooks" while inside it
            using (XmlReader r = Scanner.OpenXmlFile(path))
            {
                // ReadElementContentAsString already moves to the next node, so the loop then must not Read().
                bool moved = false;
                while (moved ? !r.EOF : r.Read())
                {
                    moved = false;
                    if (r.NodeType == XmlNodeType.EndElement)
                    {
                        if (r.Name == "Stage" && r.Depth == depth) { stage = null; depth = -1; check = null; }
                        else if (r.Name == "Check" && r.Depth == depth + 1) check = null;
                        else if (r.Name == "CompletedChapters") chapters = null;
                        else if (r.Name == "PlannedBooks") inside = null;
                        continue;
                    }
                    if (r.NodeType != XmlNodeType.Element) continue;
                    if (stage == null)
                    {
                        switch (r.Name)
                        {
                            case "Stage":
                                stage = new PlanStage { Id = r.GetAttribute("id") ?? "" };
                                plan.Stages.Add(stage);
                                depth = r.Depth;
                                if (r.IsEmptyElement) { stage = null; depth = -1; }
                                break;
                            case "BasePlanType": plan.Type = r.ReadElementContentAsString().Trim(); moved = true; break;
                            case "BasePlanName": plan.Name = CleanName(r.ReadElementContentAsString()); moved = true; break;
                            case "BasePlanModified": plan.Modified = r.ReadElementContentAsString().Trim() == "true"; moved = true; break;
                            case "PlannedBooks": inside = r.IsEmptyElement ? null : "PlannedBooks"; break;
                            case "Books":
                                if (inside == "PlannedBooks")
                                {
                                    string bits = r.ReadElementContentAsString().Trim();
                                    moved = true;
                                    plan.PlannedBooks = new HashSet<int>();
                                    for (int i = 0; i < bits.Length; i++)
                                        if (bits[i] == '1') plan.PlannedBooks.Add(i + 1);
                                }
                                break;
                        }
                        continue;
                    }
                    // Inside a Stage: only its own Names (one level down), not its tasks' names.
                    if (r.Name == "Names" && r.Depth == depth + 1 && !r.IsEmptyElement)
                        ReadNames(r, stage.Names);
                    else if (r.Name == "Check" && r.Depth == depth + 1)
                    {
                        // The stage's checks (Paratext counts their issues; the Task elements are manual tasks).
                        check = new PlanCheck { Id = r.GetAttribute("id") ?? "" };
                        stage.Checks.Add(check);
                        if (r.IsEmptyElement) check = null;
                    }
                    else if (check != null && r.Depth == depth + 2 && (r.Name == "Type" || r.Name == "BasicCheckType"))
                    {
                        bool isType = r.Name == "Type";
                        if (r.IsEmptyElement) continue;
                        string v = r.ReadElementContentAsString().Trim();
                        moved = true;
                        if (isType) check.Type = v; else check.BasicType = v;
                    }
                    else if (r.Name == "CompletedChapters")
                    {
                        int book;
                        if (!int.TryParse(r.GetAttribute("BookNum"), NumberStyles.Integer, CultureInfo.InvariantCulture, out book)) continue;
                        chapters = new List<bool>();
                        stage.Chapters[book] = chapters;
                        if (r.IsEmptyElement) chapters = null;
                    }
                    else if (r.Name == "ChapRevId" && chapters != null)
                    {
                        if (r.IsEmptyElement) chapters.Add(false);
                        else { chapters.Add(r.ReadElementContentAsString().Trim().Length > 0); moved = true; }
                    }
                }
            }
            return plan;
        }

        /// <summary>
        /// Adds the optional checks of ProjectProgressExt.xml (ExtendedStages/ExtendedStage[@Id]/OptionalChecks/Check)
        /// to their stages (1.10). Paratext runs them for the stage too (ProjectProgressInfoX.GetOptionalCheckResults).
        /// </summary>
        public void ReadOptional(string path)
        {
            PlanStage stage = null;
            PlanCheck check = null;
            int checkDepth = -1;
            using (XmlReader r = Scanner.OpenXmlFile(path))
            {
                bool moved = false;
                while (moved ? !r.EOF : r.Read())
                {
                    moved = false;
                    if (r.NodeType == XmlNodeType.EndElement)
                    {
                        if (r.Name == "ExtendedStage") stage = null;
                        else if (r.Name == "Check" && r.Depth == checkDepth) { check = null; checkDepth = -1; }
                        continue;
                    }
                    if (r.NodeType != XmlNodeType.Element) continue;
                    if (r.Name == "ExtendedStage")
                    {
                        string id = r.GetAttribute("Id") ?? r.GetAttribute("id") ?? "";
                        stage = Stages.FirstOrDefault(st => string.Equals(st.Id, id, StringComparison.OrdinalIgnoreCase));
                        if (r.IsEmptyElement) stage = null;
                    }
                    else if (r.Name == "Check" && stage != null && check == null)
                    {
                        check = new PlanCheck { Id = r.GetAttribute("id") ?? "", Optional = true };
                        stage.Checks.Add(check);
                        checkDepth = r.Depth;
                        if (r.IsEmptyElement) { check = null; checkDepth = -1; }
                    }
                    else if (check != null && r.Depth == checkDepth + 1 && (r.Name == "Type" || r.Name == "BasicCheckType"))
                    {
                        bool isType = r.Name == "Type";
                        if (r.IsEmptyElement) continue;
                        string v = r.ReadElementContentAsString().Trim();
                        moved = true;
                        if (isType) check.Type = v; else check.BasicType = v;
                    }
                }
            }
        }

        /// <summary>"SIL Compact Base Plan - Rev 2 (2.1) - " gives "SIL Compact Base Plan - Rev 2 (2.1)".</summary>
        private static string CleanName(string name)
        {
            string n = (name ?? "").Trim();
            while (n.EndsWith("-", StringComparison.Ordinal)) n = n.Substring(0, n.Length - 1).TrimEnd();
            return n;
        }

        /// <summary>Names/item/(string language, string name), read to the end of Names.</summary>
        private static void ReadNames(XmlReader r, Dictionary<string, string> names)
        {
            int depth = r.Depth;
            var strings = new List<string>();
            bool moved = false;
            while (moved ? !r.EOF : r.Read())
            {
                moved = false;
                if (r.NodeType == XmlNodeType.EndElement && r.Depth == depth) return;
                if (r.NodeType == XmlNodeType.Element && r.Name == "item") strings.Clear();
                else if (r.NodeType == XmlNodeType.Element && r.Name == "string")
                {
                    if (r.IsEmptyElement) strings.Add("");
                    else { strings.Add(r.ReadElementContentAsString()); moved = true; }
                    if (strings.Count == 2 && !names.ContainsKey(strings[0])) names[strings[0]] = strings[1].Trim();
                }
            }
        }
    }

    public sealed class PlanStage
    {
        public string Id = "";
        public readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>For each book, one entry per chapter (chapter n = index n-1): done at this stage or not.</summary>
        public readonly Dictionary<int, List<bool>> Chapters = new Dictionary<int, List<bool>>();
        /// <summary>The stage's checks, then its optional checks (ProjectProgressExt.xml).</summary>
        public readonly List<PlanCheck> Checks = new List<PlanCheck>();

        /// <summary>The stage's name in that language, else English, else the first one.</summary>
        public string NameIn(string language)
        {
            string n;
            if (Names.TryGetValue(language ?? "", out n) && n.Length > 0) return n;
            if (Names.TryGetValue("en", out n) && n.Length > 0) return n;
            return Names.Values.FirstOrDefault(v => v.Length > 0) ?? "";
        }

        public bool IsDone(int book, int chapter)
        {
            List<bool> list;
            return Chapters.TryGetValue(book, out list) && chapter >= 1 && chapter <= list.Count && list[chapter - 1];
        }
    }

    /// <summary>A check of a plan stage: BasicCheck (+ BasicCheckType), SpellCheckUnknown, NoteCheck...</summary>
    public sealed class PlanCheck
    {
        public string Id = "";
        public string Type = "";
        public string BasicType = "";
        public bool Optional;

        /// <summary>A name when Paratext gives none: "Chapter/Verse" style words from the type.</summary>
        public string FallbackName
        {
            get
            {
                string t = Type == "BasicCheck" && BasicType.Length > 0 ? BasicType : Type;
                return System.Text.RegularExpressions.Regex.Replace(t, "(?<=[a-z])(?=[A-Z])", " ");
            }
        }
    }

    public static partial class Scanner
    {
        // ------------------------------------------------------------------ 2. Project plan and progress

        internal static XmlReader OpenXmlFile(string path)
        {
            return OpenXml(path);
        }

        private static int PlanSection(ProjectData d, Strings s, Section sec)
        {
            Drafted(d, s, sec);
            ProjectPlan plan = d.HasFile("ProjectProgress.xml") ? ProjectPlan.Read(d.FilePath("ProjectProgress.xml")) : null;
            if (plan == null || plan.Stages.Count == 0)
            {
                sec.Add("noplan", Level.Info, s["Pl_None"]).Action = s["Act_PlanNone"];
                Val(sec, "noplan", s["Pl_NoneShort"]);
                return 0;
            }

            string kind = plan.Type == "StandardPlan" ? s["Pl_Standard"] : plan.Type == "ProjectPlan" ? s["Pl_FromProject"] : s["Pl_Own"];
            string name = plan.Type == "StandardPlan" || plan.Type == "ProjectPlan" ? plan.Name : "";
            string text = name.Length > 0 ? s.F("Pl_Plan", name, kind) : s.F("Pl_PlanNoName", kind);
            if (plan.Modified) text += " " + s["Pl_Modified"];
            Finding pf = sec.Add("plan", Level.Info, text + " " + s.F("Pl_Stages", plan.Stages.Count));
            pf.Value = name.Length > 0 ? name : s["Pl_OwnShort"];
            pf.Action = s["Act_PlanSee"];

            // The books counted: chosen books with text that the plan includes.
            List<int> books = d.Texts.Keys.OrderBy(b => b).ToList();
            if (plan.PlannedBooks != null)
            {
                // Front/back matter and extra books are normally left out of a plan: only Bible books are named.
                List<int> notPlanned = books.Where(b => !plan.PlannedBooks.Contains(b) && Books.IsScripture(b)).ToList();
                books = books.Where(b => plan.PlannedBooks.Contains(b)).ToList();
                if (notPlanned.Count > 0)
                {
                    Finding np = sec.Add("notplanned", Level.Info, s.F("Pl_NotPlanned", ListText(s, notPlanned.Select(Books.Code).ToList())), notPlanned.Count);
                    AddPlaces(np, notPlanned.Select(b => new Place(b, 0, 0, "")));
                }
            }
            if (books.Count == 0)
            {
                sec.Add("nobooks", Level.Info, s["Pl_NoBooks"]);
                return 0;
            }

            // The chapters of each book: the longest list Paratext keeps over the stages (it fills each to the
            // book's last chapter), else the \c numbers of the text; only those the book choice keeps.
            var chapters = new Dictionary<int, List<int>>();
            foreach (int b in books)
            {
                int last = 0;
                foreach (PlanStage st in plan.Stages)
                {
                    List<bool> list;
                    if (st.Chapters.TryGetValue(b, out list)) last = Math.Max(last, list.Count);
                }
                HashSet<int> present;
                if (last == 0 && d.ChaptersPresent.TryGetValue(b, out present) && present.Count > 0) last = present.Max();
                SortedSet<int> kept = d.Choice.ChaptersOf(b);
                chapters[b] = Enumerable.Range(1, last).Where(c => kept == null || kept.Contains(c)).ToList();
            }
            int totalChapters = chapters.Values.Sum(l => l.Count);
            Dictionary<int, Dictionary<string, CheckIssues>> issues = StageIssues(d, s, sec, plan, books);

            for (int i = 0; i < plan.Stages.Count; i++)
            {
                PlanStage st = plan.Stages[i];
                string stageName = st.NameIn(s.Language);
                if (stageName.Length == 0) stageName = s.F("F_plan_stage", i + 1);
                int booksDone = 0, chaptersDone = 0;
                var left = new List<Place>();
                foreach (int b in books)
                {
                    List<int> cs = chapters[b];
                    int done = cs.Count(c => st.IsDone(b, c));
                    chaptersDone += done;
                    if (cs.Count > 0 && done == cs.Count) booksDone++;
                    else left.Add(new Place(b, 0, 0, s.F("Pl_BookLeft", done, cs.Count)));
                }
                bool last = i == plan.Stages.Count - 1;
                Level level = left.Count == 0 ? Level.Ok : last ? Level.Warn : Level.Info;
                string line = s.F("Pl_Stage", i + 1, stageName, booksDone, books.Count, chaptersDone, totalChapters);
                if (last) line += " " + s["Pl_LastStage"];
                string value = s.F("Pl_StageValue", stageName, booksDone, books.Count);
                string action = left.Count > 0 ? (last ? s["Act_PlanLast"] : s["Act_PlanStage"]) : null;

                // 1.10: the issues of this stage's own checks (Paratext shows those of a stage marked done under
                // the stage in progress).
                var issuePlaces = new List<Place>();
                if (issues != null && st.Checks.Count > 0)
                {
                    int total = 0;
                    var booksWithIssues = new List<int>();
                    var doneWithIssues = new List<int>();
                    foreach (int b in books)
                    {
                        Dictionary<string, CheckIssues> byId;
                        if (!issues.TryGetValue(b, out byId)) continue;
                        int inBook = 0;
                        foreach (PlanCheck c in st.Checks)
                        {
                            CheckIssues ci;
                            if (!byId.TryGetValue(c.Id, out ci)) continue;
                            int n = IssuesInChoice(d, b, ci);
                            if (n == 0) continue;
                            string checkName = ci.Description.Length > 0 ? ci.Description : c.FallbackName;
                            issuePlaces.Add(new Place(b, 0, 0, s.F("Pl_IssuePlace", checkName, n)));
                            inBook += n;
                        }
                        if (inBook == 0) continue;
                        total += inBook;
                        booksWithIssues.Add(b);
                        List<int> cs = chapters[b];
                        if (cs.Count > 0 && cs.All(c => st.IsDone(b, c))) doneWithIssues.Add(b);
                    }
                    line += " " + (total > 0 ? s.F("Pl_Issues", total, booksWithIssues.Count) : s["Pl_NoIssues"]);
                    value = s.F("Pl_StageValueIssues", stageName, booksDone, books.Count, total);
                    if (doneWithIssues.Count > 0)
                    {
                        // Marked done, but its checks still find issues: to check, whatever stage it is.
                        level = Level.Warn;
                        string todo = s.F("Act_PlanIssuesDone", i + 1, stageName, ListText(s, doneWithIssues.Select(Books.Code).ToList()));
                        action = action == null ? todo : todo + " " + action;
                    }
                }
                Finding f = sec.Add("stage-" + (i + 1).ToString(CultureInfo.InvariantCulture), level, line, left.Count);
                f.Value = value;
                // The unfinished books first, then each book's checks with issues, in book order.
                AddPlaces(f, left.Concat(issuePlaces).OrderBy(p => p.Book).ToList());
                if (action != null) f.Action = action;
            }
            return 0;
        }

        /// <summary>
        /// How much of the chosen books has text (1.12, from a user's readiness spreadsheet): every verse the
        /// project's versification gives in the chosen chapters (excluded verses left out), against the verses with
        /// a letter or digit in their text (a bridge covers all its verses). Only books with text are counted; a
        /// chosen book that is missing is named by step 1. Places: one row per run of verses without text, or per
        /// chapter with no text at all.
        /// </summary>
        private static void Drafted(ProjectData d, Strings s, Section sec)
        {
            var vrs = d.Source as IVersificationInfo;
            List<int> books = d.Texts.Keys.Where(Books.IsScripture).OrderBy(b => b).ToList();
            if (books.Count == 0) return;
            if (vrs == null)
            {
                sec.Add("draftednot", Level.Info, s["Pl_DraftedUnknown"]);
                return;
            }
            int expected = 0, drafted = 0;
            var incomplete = new List<Place>();
            var empty = new List<Place>();
            foreach (int b in books)
            {
                BookText t = d.Texts[b];
                var covered = new HashSet<int>();
                foreach (KeyValuePair<int, StringBuilder> kv in t.Verses)
                {
                    if (!HasLetterOrDigit(kv.Value)) continue;
                    covered.Add(kv.Key);
                    int end;
                    if (t.BridgeEnds.TryGetValue(kv.Key, out end))
                        for (int v = kv.Key % 1000 + 1; v <= end; v++) covered.Add(kv.Key - kv.Key % 1000 + v);
                }
                int bookExpected = 0, bookDrafted = 0;
                int lastChapter = vrs.LastChapter(b);
                for (int c = 1; c <= lastChapter; c++)
                {
                    if (!d.Choice.IncludesChapter(b, c)) continue;
                    int lastVerse = vrs.LastVerse(b, c);
                    int inChapter = 0, withText = 0;
                    int runStart = 0, runLength = 0;
                    var runs = new List<Place>();
                    Action close = () =>
                    {
                        if (runLength == 0) return;
                        string text = runLength == 1 ? s["Pl_EmptyOne"] : s.F("Pl_EmptyRun", c, runStart + runLength - 1, runLength);
                        runs.Add(new Place(b, c, runStart, text));
                        runLength = 0;
                    };
                    for (int v = 1; v <= lastVerse; v++)
                    {
                        if (vrs.IsExcluded(b, c, v)) { close(); continue; }
                        inChapter++;
                        if (covered.Contains(c * 1000 + v)) { withText++; close(); continue; }
                        if (runLength == 0) runStart = v;
                        runLength++;
                    }
                    close();
                    bookExpected += inChapter;
                    bookDrafted += withText;
                    if (inChapter > 0 && withText == 0) empty.Add(new Place(b, c, 0, s.F("Pl_EmptyChapter", inChapter)));
                    else empty.AddRange(runs);
                }
                if (bookExpected == 0) continue;
                expected += bookExpected;
                drafted += bookDrafted;
                if (bookDrafted < bookExpected)
                    incomplete.Add(new Place(b, 0, 0, s.F("Pl_DraftedBook", bookDrafted, bookExpected, Percent(bookDrafted, bookExpected))));
            }
            if (expected == 0) return;
            int pct = Percent(drafted, expected);
            int missing = expected - drafted;
            string line = s.F("Pl_Drafted", drafted, expected, pct);
            if (missing > 0) line += " " + s.F("Pl_DraftedMissing", missing);
            Finding f = sec.Add("drafted", missing > 0 ? Level.Warn : Level.Ok, line, missing);
            f.Value = s.F("Pl_DraftedValue", pct);
            if (missing > 0)
            {
                // The books first (how much of each), then the verses without text, in book order.
                AddPlaces(f, incomplete.Concat(empty).OrderBy(p => p.Book).ThenBy(p => p.Chapter).ThenBy(p => p.Verse).ToList());
                f.Action = s["Act_Empty"];
            }
        }

        /// <summary>A whole percentage, rounded down, so only a complete count shows 100.</summary>
        private static int Percent(int part, int total)
        {
            return total == 0 ? 100 : (int)Math.Floor(100.0 * part / total);
        }

        private static bool HasLetterOrDigit(StringBuilder sb)
        {
            for (int i = 0; i < sb.Length; i++) if (char.IsLetterOrDigit(sb[i])) return true;
            return false;
        }

        /// <summary>A check's issues in the chapters chosen for publication (all of them when no chapters are left out,
        /// or when Paratext gave no references).</summary>
        private static int IssuesInChoice(ProjectData d, int book, CheckIssues ci)
        {
            SortedSet<int> kept = d.Choice.ChaptersOf(book);
            if (kept == null || ci.Chapters == null) return ci.Count;
            return ci.Chapters.Count(c => kept.Contains(c));
        }

        /// <summary>
        /// Paratext's issue counts for each chosen planned book (1.10), keyed by check id; null when there are none
        /// to show (no checks in the plan, or the source cannot give them; an Info line then says why).
        /// </summary>
        private static Dictionary<int, Dictionary<string, CheckIssues>> StageIssues(ProjectData d, Strings s, Section sec,
            ProjectPlan plan, List<int> books)
        {
            if (d.HasFile("ProjectProgressExt.xml"))
            {
                try { plan.ReadOptional(d.FilePath("ProjectProgressExt.xml")); }
                catch (Exception) { }   // the optional checks are then left out
            }
            if (!plan.Stages.Any(st => st.Checks.Count > 0)) return null;
            var provider = d.Source as IStageIssues;
            string problem = provider == null ? null : provider.IssuesProblem;
            if (provider == null)
            {
                sec.Add("issues", Level.Info, s["Pl_IssuesOutside"]);
                return null;
            }
            if (problem != null)
            {
                sec.Add("issues", Level.Info, s.F("Pl_IssuesProblem", problem));
                return null;
            }
            var result = new Dictionary<int, Dictionary<string, CheckIssues>>();
            var unread = new List<int>();
            for (int k = 0; k < books.Count; k++)
            {
                int b = books[k];
                if (d.Progress != null) d.Progress(s.F("Pl_Reading", Books.Code(b), k + 1, books.Count));
                IList<CheckIssues> list = null;
                try { list = provider.IssuesFor(b); }
                catch (Exception) { }
                if (list == null) { unread.Add(b); continue; }
                var byId = new Dictionary<string, CheckIssues>(StringComparer.OrdinalIgnoreCase);
                foreach (CheckIssues ci in list)
                    if (!byId.ContainsKey(ci.TaskId)) byId[ci.TaskId] = ci;
                result[b] = byId;
            }
            if (unread.Count > 0)
            {
                Finding u = sec.Add("issuesunread", Level.Info, s.F("Pl_IssuesUnread", ListText(s, unread.Select(Books.Code).ToList())), unread.Count);
                AddPlaces(u, unread.Select(b => new Place(b, 0, 0, "")));
            }
            return result;
        }
    }
}
