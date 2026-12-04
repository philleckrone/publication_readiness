using System;
using System.Collections.Generic;
using System.Linq;

namespace PublicationReadiness
{
    /// <summary>One project's run for the spreadsheet: its report, or why it could not be read.</summary>
    public sealed class ProjectResult
    {
        public string Name = "";
        public Report Report;
        public string Error;
    }

    /// <summary>
    /// Builds the several-projects spreadsheet: one column per project, one row per section (its level,
    /// coloured), and under each section its findings as grouped rows, collapsed, so the sheet opens at
    /// the base level and a click on + shows the detail. Paratext-free.
    /// </summary>
    public static class ReadinessSheet
    {
        public static XlsxWriter Build(IList<ProjectResult> results, Strings s, DateTime when)
        {
            var x = new XlsxWriter { SheetName = s["M_Sheet"], FreezeColumns = 1, FreezeRows = 4 };
            x.ColumnWidths.Add(46);
            foreach (ProjectResult r in results) x.ColumnWidths.Add(Math.Max(14, Math.Min(30, r.Name.Length + 4)));

            x.AddRow(XlsxCell.Of(s.F("M_SheetTitle", results.Count, when), CellStyle.Title));
            XlsxRow header = x.AddRow(XlsxCell.Of(s["M_Section"], CellStyle.Header));
            foreach (ProjectResult r in results) header.Cells.Add(XlsxCell.Of(r.Name, CellStyle.Header));
            XlsxRow chosen = x.AddRow(XlsxCell.Of(s["M_BooksChosen"], CellStyle.Bold));
            foreach (ProjectResult r in results)
                chosen.Cells.Add(r.Report != null ? XlsxCell.Of(r.Report.BookChoiceText) : XlsxCell.Of("", CellStyle.Muted));
            XlsxRow books = x.AddRow(XlsxCell.Of(s["M_Books"], CellStyle.Bold));
            foreach (ProjectResult r in results)
                books.Cells.Add(r.Report != null ? XlsxCell.Of(r.Report.BookCount) : XlsxCell.Of("", CellStyle.Muted));

            Report first = results.Select(r => r.Report).FirstOrDefault(r => r != null);
            if (first != null)
            {
                int n = 0;
                foreach (Section model in first.Sections)
                {
                    n++;
                    string id = model.Id;
                    XlsxRow row = x.AddRow(XlsxCell.Of(n + ". " + model.Title, CellStyle.Bold));
                    foreach (ProjectResult r in results)
                    {
                        Section sec = r.Report != null ? r.Report.Find(id) : null;
                        row.Cells.Add(sec != null ? XlsxCell.Of(HtmlExport.LevelMark(sec.Level) + " " + s["Level_" + sec.Level], BoldStyle(sec.Level)) : XlsxCell.Of("", CellStyle.Muted));
                    }

                    List<string> ids = FindingIds(results, id);
                    row.Collapsed = ids.Count > 0;
                    foreach (string fid in ids)
                    {
                        XlsxRow detail = x.AddRow(XlsxCell.Of("      " + Label(results, id, fid, s)));
                        detail.OutlineLevel = 1;
                        detail.Hidden = true;
                        foreach (ProjectResult r in results)
                        {
                            Section sec = r.Report != null ? r.Report.Find(id) : null;
                            Finding f = sec != null ? sec.Findings.FirstOrDefault(g => g.Id == fid) : null;
                            detail.Cells.Add(f == null ? XlsxCell.Of("", CellStyle.Muted) : Cell(f, s));
                        }
                    }
                }
            }

            if (results.Any(r => r.Report == null))
            {
                XlsxRow err = x.AddRow(XlsxCell.Of(s["M_Error"], CellStyle.Bold));
                foreach (ProjectResult r in results)
                    err.Cells.Add(r.Report == null ? XlsxCell.Of(r.Error ?? "", CellStyle.Problem) : XlsxCell.Of("", CellStyle.Muted));
            }
            return x;
        }

        /// <summary>The section's finding ids over all projects, in the order they first appear.</summary>
        private static List<string> FindingIds(IList<ProjectResult> results, string sectionId)
        {
            var ids = new List<string>();
            foreach (ProjectResult r in results)
            {
                Section sec = r.Report != null ? r.Report.Find(sectionId) : null;
                if (sec == null) continue;
                foreach (Finding f in sec.Findings)
                    if (f.Id != "note" && !ids.Contains(f.Id)) ids.Add(f.Id);   // "note" is the same text for every project
            }
            return ids;
        }

        /// <summary>The row's short name: F_section_id, a check's name, a book code, else the first project's text.</summary>
        private static string Label(IList<ProjectResult> results, string sectionId, string fid, Strings s)
        {
            string key = "F_" + sectionId + "_" + fid;
            if (s[key] != key) return s[key];
            if (fid.StartsWith("check-", StringComparison.Ordinal))
            {
                string check = fid.Substring(6);
                string name = s["Check_" + check] != "Check_" + check ? s["Check_" + check] : check;
                return s.F("F_checks_check", name);
            }
            if (fid.StartsWith("book-", StringComparison.Ordinal)) return fid.Substring(5);
            if (fid.StartsWith("stage-", StringComparison.Ordinal)) return s.F("F_plan_stage", fid.Substring(6));
            foreach (ProjectResult r in results)
            {
                Section sec = r.Report != null ? r.Report.Find(sectionId) : null;
                Finding f = sec != null ? sec.Findings.FirstOrDefault(g => g.Id == fid) : null;
                if (f != null) return f.Text.Length > 70 ? f.Text.Substring(0, 70) + "\u2026" : f.Text;
            }
            return fid;
        }

        private static XlsxCell Cell(Finding f, Strings s)
        {
            CellStyle style = PlainStyle(f.Level);
            // A plan stage (1.9): its name and books done ("Drafting: 25/27 books"); the count is for the history.
            if (f.Id.StartsWith("stage-", StringComparison.Ordinal) && f.Value.Length > 0) return XlsxCell.Of(f.Value, style);
            if (f.Count >= 0) return XlsxCell.Of(f.Count, style);
            if (f.Value.Length > 0) return XlsxCell.Of(f.Value, style);
            return XlsxCell.Of(HtmlExport.LevelMark(f.Level) + " " + s["Level_" + f.Level], style);
        }

        private static CellStyle PlainStyle(Level l)
        {
            switch (l)
            {
                case Level.Ok: return CellStyle.Ok;
                case Level.Info: return CellStyle.Info;
                case Level.Warn: return CellStyle.Warn;
                default: return CellStyle.Problem;
            }
        }

        private static CellStyle BoldStyle(Level l)
        {
            switch (l)
            {
                case Level.Ok: return CellStyle.OkBold;
                case Level.Info: return CellStyle.InfoBold;
                case Level.Warn: return CellStyle.WarnBold;
                default: return CellStyle.ProblemBold;
            }
        }
    }
}
