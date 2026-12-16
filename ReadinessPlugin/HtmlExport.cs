using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace PublicationReadiness
{
    /// <summary>The report as one self-contained HTML page, to send to a consultant or publisher.</summary>
    public static class HtmlExport
    {
        /// <summary>How many places each finding lists in the page (the count gives the total).</summary>
        public const int PlacesShown = 300;

        /// <summary>
        /// The level colours: a blue-to-red scale with no green (a colour-blind user's request, 1.4): strong blue
        /// = OK, grey-blue = note, salmon = check, red-orange = problem. Each level also has its own shape
        /// (LevelMark, and the tree icons), so the colour is never the only sign.
        /// </summary>
        public static string LevelColor(Level level)
        {
            switch (level)
            {
                case Level.Ok: return "#2f6fd0";
                case Level.Info: return "#8592a6";
                case Level.Warn: return "#e0876a";
                default: return "#b8401f";
            }
        }

        /// <summary>Text colour on a LevelColor background.</summary>
        public static string LevelTextColor(Level level)
        {
            return level == Level.Warn ? "#2a1a14" : "#ffffff";
        }

        /// <summary>The level's shape: check mark, ring, triangle, square.</summary>
        public static string LevelMark(Level level)
        {
            switch (level)
            {
                case Level.Ok: return "\u2713";
                case Level.Info: return "\u25CB";
                case Level.Warn: return "\u25B2";
                default: return "\u25A0";
            }
        }

        public static string Change(Finding f, Strings s)
        {
            if (f.Count < 0 || f.PreviousCount == -1) return "";
            if (f.PreviousCount == -2) return s["Hx_New"];
            int d = f.Count - f.PreviousCount;
            if (d == 0) return s["Hx_Same"];
            return s.F("Hx_Was", f.PreviousCount, (d > 0 ? "+" : "") + d.ToString(CultureInfo.InvariantCulture));
        }

        public static string Build(Report r, Strings s)
        {
            var h = new StringBuilder();
            h.Append("<!DOCTYPE html>\n<html lang=\"").Append(s.Language).Append("\"><head><meta charset=\"utf-8\">\n<title>")
             .Append(Enc(s["ToolName"] + " - " + r.ProjectName)).Append("</title>\n<style>\n")
             .Append("body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#222;background:#fff;max-width:1100px}\n")
             .Append("h1{font-size:1.6em;margin-bottom:4px}.meta{color:#555;margin:2px 0}\n")
             .Append("table.sum{border-collapse:collapse;margin:16px 0}table.sum td{padding:4px 10px;border-bottom:1px solid #ddd}\n")
             .Append(".lv{display:inline-block;min-width:70px;padding:1px 8px;border-radius:10px;color:#fff;font-size:.85em;text-align:center}\n")
             .Append("h2{font-size:1.25em;margin-top:28px;border-bottom:2px solid #ccc;padding-bottom:4px}\n")
             .Append(".adv{color:#444;background:#f4f6f8;padding:8px 12px;border-left:4px solid #9ab}\n")
             .Append(".f{margin:10px 0}.chg{color:#666;font-size:.9em;margin-left:6px}.act{font-weight:600;margin:3px 0 0 82px}\n")
             .Append("details{margin:4px 0 0 24px}summary{cursor:pointer;color:#2f6fd0}\n")
             .Append("ul.pl{columns:2;font-size:.92em;margin:6px 0}ul.pl li{break-inside:avoid}.ref{font-weight:600;margin-right:6px}\n")
             .Append("@media print{details{display:block}summary{display:none}}\n</style></head><body>\n");
            h.Append("<h1>").Append(Enc(s["ToolName"] + ": " + r.ProjectName)).Append("</h1>\n");
            h.Append("<p class=\"meta\">").Append(Enc(s.F("Hx_Made", r.When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), r.ToolVersion))).Append("</p>\n");
            if (r.BookChoiceText.Length > 0)
                h.Append("<p class=\"meta\">").Append(Enc(s.F("Hx_Books", r.BookChoiceText))).Append("</p>\n");
            if (r.PreviousWhen.HasValue)
                h.Append("<p class=\"meta\">").Append(Enc(s.F("Hx_Compared", r.PreviousWhen.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)))).Append("</p>\n");

            h.Append("<table class=\"sum\">\n");
            int n = 0;
            foreach (Section sec in r.Sections)
            {
                n++;
                h.Append("<tr><td>").Append(n).Append(".</td><td><a href=\"#").Append(sec.Id).Append("\">").Append(Enc(sec.Title))
                 .Append("</a></td><td>").Append(Badge(sec.Level, s)).Append("</td></tr>\n");
            }
            h.Append("</table>\n");

            n = 0;
            foreach (Section sec in r.Sections)
            {
                n++;
                h.Append("<h2 id=\"").Append(sec.Id).Append("\">").Append(n).Append(". ").Append(Enc(sec.Title)).Append(" ").Append(Badge(sec.Level, s)).Append("</h2>\n");
                h.Append("<p class=\"adv\">").Append(Enc(sec.Advice)).Append("</p>\n");
                if (sec.Error != null) h.Append("<p class=\"f\">").Append(Badge(Level.Warn, s)).Append(" ").Append(Enc(sec.Error)).Append("</p>\n");
                foreach (Finding f in sec.Findings)
                {
                    h.Append("<div class=\"f\">").Append(Badge(f.Level, s)).Append(" ").Append(Enc(f.Text));
                    string chg = Change(f, s);
                    if (chg.Length > 0) h.Append("<span class=\"chg\">(").Append(Enc(chg)).Append(")</span>");
                    if (f.Action.Length > 0) h.Append("<div class=\"act\">").Append(Enc(f.Action)).Append("</div>");
                    if (f.Places.Count > 0)
                    {
                        h.Append("\n<details><summary>").Append(Enc(s.F("Hx_Places", f.Places.Count))).Append("</summary><ul class=\"pl\">");
                        foreach (Place p in f.Places.Take(PlacesShown))
                        {
                            h.Append("<li>");
                            if (p.Book > 0) h.Append("<span class=\"ref\">").Append(Enc(p.Reference)).Append("</span>");
                            h.Append(Enc(p.Text)).Append("</li>");
                        }
                        if (f.Places.Count > PlacesShown) h.Append("<li>").Append(Enc(s.F("Truncated", f.Places.Count - PlacesShown))).Append("</li>");
                        h.Append("</ul></details>");
                    }
                    h.Append("</div>\n");
                }
            }
            h.Append("</body></html>\n");
            return h.ToString();
        }

        public static void Write(Report r, Strings s, string path)
        {
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            File.WriteAllText(path, Build(r, s), new UTF8Encoding(false));
        }

        /// <summary>
        /// The report's place: &lt;project&gt;\shared\Reports\ReadinessReport.html, which Send/Receive
        /// shares with the team (before 1.18 it was in local\PublicationReadiness, not shared).
        /// </summary>
        public static string DefaultPath(string projectDir)
        {
            return projectDir == null ? null
                : Path.Combine(Path.Combine(Path.Combine(projectDir, "shared"), "Reports"), "ReadinessReport.html");
        }

        public static string OldPath(string projectDir)
        {
            return projectDir == null ? null
                : Path.Combine(Path.Combine(Path.Combine(projectDir, "local"), "PublicationReadiness"), "ReadinessReport.html");
        }

        /// <summary>Writes the report to DefaultPath and deletes the copy left in the old place (failures ignored).</summary>
        public static void WriteDefault(Report r, Strings s)
        {
            string path = DefaultPath(r.ProjectDirectory);
            if (path == null) return;
            Write(r, s, path);
            try
            {
                string old = OldPath(r.ProjectDirectory);
                if (File.Exists(old)) File.Delete(old);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string Badge(Level level, Strings s)
        {
            return "<span class=\"lv\" style=\"background:" + LevelColor(level) + ";color:" + LevelTextColor(level) + "\">"
                + LevelMark(level) + " " + Enc(s["Level_" + level]) + "</span>";
        }

        private static string Enc(string text)
        {
            return WebUtility.HtmlEncode(text ?? "");
        }
    }
}
