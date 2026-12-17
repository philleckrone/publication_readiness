using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace PublicationReadiness
{
    /// <summary>
    /// Each run's levels and counts, saved in &lt;project&gt;\local\PublicationReadiness\History\
    /// (local\ is not shared by Send/Receive), so the next run can show what changed. Places are not
    /// saved. Only the newest file is kept (MaxKept = 1, the user's choice in 1.18: the next run
    /// compares with the last one only).
    /// </summary>
    public static class Snapshot
    {
        public const int MaxKept = 1;
        private const string Stamp = "yyyyMMdd-HHmmss";

        public static string Folder(string projectDir)
        {
            return projectDir == null ? null
                : Path.Combine(Path.Combine(Path.Combine(projectDir, "local"), "PublicationReadiness"), "History");
        }

        /// <summary>Fills each finding's PreviousCount from the newest saved run, if any.</summary>
        public static void CompareWithLast(Report report)
        {
            string folder = Folder(report.ProjectDirectory);
            if (folder == null || !Directory.Exists(folder)) return;
            // Only a run with the same book choice is compared (1.3): NT-only counts are not set beside
            // whole-Bible ones. A file of 1.2 or earlier has no "books" attribute: every book.
            XmlDocument doc = null;
            foreach (string file in Directory.GetFiles(folder, "*.xml").OrderByDescending(f => f, StringComparer.Ordinal))
            {
                try
                {
                    var candidate = new XmlDocument { XmlResolver = null };
                    candidate.Load(file);
                    if (candidate.DocumentElement.GetAttribute("books") == (report.ExcludedBooks ?? "")) { doc = candidate; break; }
                }
                catch (Exception) { }
            }
            if (doc == null) return;
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            DateTime when;
            try
            {
                if (!DateTime.TryParseExact(doc.DocumentElement.GetAttribute("when"), "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out when)) return;
                foreach (XmlElement s in doc.DocumentElement.SelectNodes("Section"))
                    foreach (XmlElement f in s.SelectNodes("Finding"))
                    {
                        int n;
                        if (int.TryParse(f.GetAttribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                            counts[s.GetAttribute("id") + "/" + f.GetAttribute("id")] = n;
                    }
            }
            catch (Exception)
            {
                return;
            }
            report.PreviousWhen = when;
            foreach (Section s in report.Sections)
                foreach (Finding f in s.Findings)
                {
                    if (f.Count < 0) continue;
                    int n;
                    f.PreviousCount = counts.TryGetValue(s.Id + "/" + f.Id, out n) ? n : -2;
                }
        }

        /// <summary>Saves the run (returns the file, or null when the project folder is unknown).</summary>
        public static string Save(Report report)
        {
            string folder = Folder(report.ProjectDirectory);
            if (folder == null) return null;
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, report.When.ToString(Stamp, CultureInfo.InvariantCulture) + ".xml");
            var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
            using (XmlWriter w = XmlWriter.Create(path, settings))
            {
                w.WriteStartElement("PublicationReadiness");
                w.WriteAttributeString("version", report.ToolVersion);
                w.WriteAttributeString("when", report.When.ToString("o", CultureInfo.InvariantCulture));
                w.WriteAttributeString("project", report.ProjectName);
                w.WriteAttributeString("books", report.ExcludedBooks ?? "");
                foreach (Section s in report.Sections)
                {
                    w.WriteStartElement("Section");
                    w.WriteAttributeString("id", s.Id);
                    w.WriteAttributeString("level", s.Level.ToString());
                    foreach (Finding f in s.Findings)
                    {
                        w.WriteStartElement("Finding");
                        w.WriteAttributeString("id", f.Id);
                        w.WriteAttributeString("level", f.Level.ToString());
                        if (f.Count >= 0) w.WriteAttributeString("count", f.Count.ToString(CultureInfo.InvariantCulture));
                        w.WriteString(f.Text);
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                }
                SettingsHistory.WriteRecord(w, report.SeenSettings);   // 1.26: the tool's own record of the check settings
                w.WriteEndElement();
            }
            foreach (string old in Directory.GetFiles(folder, "*.xml").OrderByDescending(f => f, StringComparer.Ordinal).Skip(MaxKept))
            {
                try { File.Delete(old); }
                catch (Exception) { }
            }
            return path;
        }
    }
}
