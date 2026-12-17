using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace PublicationReadiness
{
    /// <summary>What the tool knows of one check setting: its value now and the latest time it may have changed.</summary>
    public sealed class SeenSetting
    {
        public string Value = "";
        /// <summary>The latest time the value can have changed (an upper bound); null = no change known.</summary>
        public DateTime? Changed;
        /// <summary>The earliest time that change can have been made (the scan before it); null = unknown.</summary>
        public DateTime? After;
    }

    /// <summary>
    /// The check settings' values at each revision of Settings.xml, in revision order (1.26). A check result is out
    /// of date when a value IN EFFECT WHEN IT RAN differs from today's: a setting changed and changed back since does
    /// not count (YUI's QuoteTypesCheckEnabled went off and on again between March and today).
    /// </summary>
    public enum Change { None, Maybe, Surely }

    public sealed class SettingsTimeline
    {
        private readonly List<KeyValuePair<DateTime, Dictionary<string, string>>> points = new List<KeyValuePair<DateTime, Dictionary<string, string>>>();
        public readonly Dictionary<string, string> Current;

        public SettingsTimeline(Dictionary<string, string> current)
        {
            Current = current;
        }

        /// <summary>Adds a revision's values (a point equal to the one before adds nothing).</summary>
        public void Add(DateTime when, Dictionary<string, string> values)
        {
            if (points.Count > 0 && Same(points[points.Count - 1].Value, values)) return;
            points.Add(new KeyValuePair<DateTime, Dictionary<string, string>>(when, values));
        }

        private static bool Same(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            foreach (var kv in a)
            {
                string v;
                if (!b.TryGetValue(kv.Key, out v) || v != kv.Value) return false;
            }
            return true;
        }

        /// <summary>
        /// True when the value in effect at <paramref name="when"/> surely differs from today's. A revision only dates a
        /// change to the Send/Receive that carried it: the change was made somewhere after the revision before. So a run
        /// between two revisions is flagged only when neither of their values is today's (a team that changes a setting
        /// and then runs the check before Send/Receive is not flagged: YUI's Quotation types runs of 26 March).
        /// </summary>
        public bool DiffersAt(string key, DateTime when)
        {
            DateTime from, to;
            return Compare(key, when, out from, out to) == Change.Surely;
        }

        /// <summary>
        /// Surely: the value in effect when the check ran differs from today's. Maybe: the run falls between the
        /// revision before the change and the one that carried it (<paramref name="from"/> to <paramref name="to"/>),
        /// so the change may have been made before or after it. None: the run used today's value.
        /// </summary>
        public Change Compare(string key, DateTime when, out DateTime from, out DateTime to)
        {
            from = to = DateTime.MinValue;
            string cur = Value(Current, key);
            if (points.Count == 0) return Change.None;
            int i = -1;
            for (int j = 0; j < points.Count; j++)
                if (points[j].Key <= when) i = j;
            if (i < 0) return Value(points[0].Value, key) != cur ? Change.Surely : Change.None;   // older than the history read
            if (Value(points[i].Value, key) == cur) return Change.None;
            if (i + 1 < points.Count && Value(points[i + 1].Value, key) == cur)
            {
                from = points[i].Key;
                to = points[i + 1].Key;
                return Change.Maybe;
            }
            return Change.Surely;
        }

        /// <summary>The date of the newest point where the value differs from the point before (null = no change read).</summary>
        public DateTime? LastChange(string key)
        {
            DateTime? at = null;
            for (int i = 1; i < points.Count; i++)
                if (Value(points[i].Value, key) != Value(points[i - 1].Value, key)) at = points[i].Key;
            return at;
        }

        /// <summary>The date of the point before the newest change (the change was made after it); null = none.</summary>
        public DateTime? LastChangeAfter(string key)
        {
            DateTime? at = null;
            for (int i = 1; i < points.Count; i++)
                if (Value(points[i].Value, key) != Value(points[i - 1].Value, key)) at = points[i - 1].Key;
            return at;
        }

        private static string Value(Dictionary<string, string> d, string key)
        {
            string v;
            return d.TryGetValue(key, out v) ? v : "";
        }
    }

    /// <summary>
    /// When did a basic check's own settings last change (1.26, the user's request)? Paratext keeps no record of
    /// the settings a check ran with, so a result older than a change to them may no longer hold (PDT15: MRK's 3
    /// Capitalization errors of 3 Dec were gone after ValidUncapitalizedStyles gained "wj add" on 10 Dec).
    /// Two sources (the user's choice "both"): the project's Send/Receive history, read with Paratext's own hg.exe
    /// (exact for projects that have one; a change is dated to the Send/Receive that carried it, or to Settings.xml's
    /// date when not sent yet), and otherwise the tool's own record of the values, kept in the newest history file
    /// (a change is dated to Settings.xml's date when the value differs from the last scan's).
    /// </summary>
    public static class SettingsHistory
    {
        /// <summary>The Settings.xml elements each basic check reads (display-only "AdvancedView" and "reviewed" flags left out).</summary>
        public static readonly Dictionary<string, string[]> CheckSettings = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "ChapterVerse", new[] { "Versification" } },
            { "Marker", new[] { "StyleSheet", "FlagDeprecatedMarkers", "platformScripture.validMarkers", "platformScripture.invalidMarkers" } },
            { "Character", new[] { "ValidCharacters", "InvalidCharacters", "CharacterCheckSetSeparately", "ValidCharacters_NonText",
                "InvalidCharacters_NonText", "AllowInvisibleChars" } },
            { "Punctuation", new[] { "ValidPunctuation", "InvalidPunctuation", "PunctuationCheckSetSeparately", "ValidPunctuation_NonText",
                "InvalidPunctuation_NonText", "SentenceFinalPunctuation", "CheckFinalPunctuationInFootnotes", "CheckFinalPunctuationInCrossRefs",
                "CheckFinalPunctuationInFigures", "ValidParagraphFinalPunctuationItems", "InvalidParagraphFinalPunctuationItems",
                "MarkersCheckedForFinalPunctuation", "MarkersStartingNewSentencesForFinalPunctuation", "MarkersSkippedForFinalPunctuation",
                "MarkersRequiringSentenceFinalPunctuation", "IgnoreWhenFollowedByFinalPunctuationParameter" } },
            { "Capitalization", new[] { "ValidMixedCapitalization", "InvalidMixedCapitalization", "ValidSentenceFinalPunctCapitalization",
                "InvalidSentenceFinalPunctCapitalization", "Abbreviations", "CapitalizedPrefixes", "UncapitalizedPrefixes", "CapitalizedSuffixes",
                "ValidUncapitalizedStyles", "InvalidUncapitalizedStyles", "SentenceFinalPunctuation" } },
            { "RepeatedWord", new[] { "RepeatableWords", "NonRepeatableWords" } },
            { "MatchedPairs", new[] { "Pairs", "ClosedByParagraph", "MatchedPairingCharacters", "UnmatchedPairingCharacters",
                "MatchedPairingCharacters_NonText", "UnmatchedPairingCharacters_NonText", "MatchedPairsCheckSetSeparately" } },
            { "Quotation", Quotes },
            { "QuotationTypes", Quotes },
            { "Reference", new[] { "SegmentOrder", "ChapterVerseSeparator", "RangeIndicator", "SequenceIndicator", "ChapterRangeSeparator",
                "ChapterNumberSeparator", "BookSequenceSeparator", "BookChapterSeparator", "NoSpaceBetweenBookAndChapter", "ReferenceFinalPunctuation",
                "ReferenceExtraMaterial", "BookSourceForMarkerXt", "BookSourceForMarkerR", "OriginRangeOption", "RefsMustMatchVerseSegments",
                "SegmentsMustHaveFinalPunctuation", "NoteReferenceSeparator" } },
            { "Numbers", new[] { "NumberDecimalPoint", "NumberThousandsSeparator", "NumberOrdinals", "NumberOrdinalType", "NumberInitialPunctuation",
                "NumberMedialPunctuation", "NumberFinalPunctuation", "HindiUrduNumberGrouping", "NumberSpacing" } },
        };

        private static string[] Quotes
        {
            get
            {
                return new[] { "Quotes", "InnerQuotes", "InnerInnerQuotes", "Continuer", "InnerContinuer", "InnerInnerContinuer", "ContinueQuotes",
                    "ContinueInnerQuotes", "QuoteClosesAllQuoteLevels", "ContinueAt", "QuotationTypesOption", "ExpectedQuoteTypes",
                    "UnexpectedQuoteTypes", "QuoteTypesCheckEnabled", "ReportMissingExpectedQuotes", "ReportUnexpectedQuotes",
                    "ApplyQuoteRulesInFootnoteCitations" };
            }
        }

        public static IEnumerable<string> AllKeys
        {
            get { return CheckSettings.Values.SelectMany(k => k).Distinct(StringComparer.Ordinal); }
        }

        /// <summary>Most Send/Receive revisions of Settings.xml read (newest kept).</summary>
        public const int MaxRevisions = 40;

        /// <summary>The values of the check settings in a Settings.xml (absent = ""; white space runs made one space).</summary>
        public static Dictionary<string, string> ReadValues(byte[] xml)
        {
            var keys = new HashSet<string>(AllKeys, StringComparer.Ordinal);
            var values = keys.ToDictionary(k => k, k => "", StringComparer.Ordinal);
            var doc = new XmlDocument { XmlResolver = null };
            using (var ms = new MemoryStream(xml))
            using (XmlReader r = XmlReader.Create(ms, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                doc.Load(r);
            foreach (XmlNode n in doc.DocumentElement.ChildNodes)
            {
                var e = n as XmlElement;
                if (e != null && keys.Contains(e.Name)) values[e.Name] = Normal(e.InnerText);
            }
            return values;
        }

        private static string Normal(string v)
        {
            return string.Join(" ", (v ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>
        /// The check settings' values through the project's Send/Receive history: one point per revision of
        /// Settings.xml after <paramref name="since"/> (plus the one before, as the starting point; at most
        /// MaxRevisions), and the working file at Settings.xml's date when it differs from the newest revision.
        /// Null with a problem when the history cannot be read.
        /// </summary>
        public static SettingsTimeline FromHistory(string dir, Dictionary<string, string> current, DateTime settingsTime,
            DateTime since, out string problem)
        {
            problem = null;
            if (dir == null || !Directory.Exists(Path.Combine(dir, ".hg"))) { problem = "no .hg"; return null; }
            string hg = HgPath();
            if (hg == null) { problem = "hg.exe not found"; return null; }
            try
            {
                string log = Encoding.UTF8.GetString(RunHg(hg, dir, "log", "-r", "file('Settings.xml')", "--template", "{rev}|{date|hgdate}\\n"));
                var revs = new List<KeyValuePair<int, DateTime>>();
                foreach (string line in log.Split('\n'))
                {
                    string[] p = line.Trim().Split('|');
                    int rev;
                    long secs;
                    if (p.Length != 2 || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out rev)) continue;
                    string[] t = p[1].Split(' ');
                    if (!long.TryParse(t[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out secs)) continue;
                    revs.Add(new KeyValuePair<int, DateTime>(rev, DateTimeOffset.FromUnixTimeSeconds(secs).LocalDateTime));
                }
                revs.Sort((a, b) => a.Key.CompareTo(b.Key));
                var timeline = new SettingsTimeline(current);
                if (revs.Count > 0)
                {
                    int first = revs.FindLastIndex(r => r.Value <= since);
                    if (first < 0) first = 0;
                    first = Math.Max(first, revs.Count - MaxRevisions);
                    // One hg call per revision, several at a time (40 one after another took 5 s on CHAM).
                    var texts = new byte[revs.Count][];
                    var opts = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 };
                    System.Threading.Tasks.Parallel.For(first, revs.Count, opts, i =>
                    {
                        texts[i] = RunHg(hg, dir, "cat", "-r", revs[i].Key.ToString(CultureInfo.InvariantCulture), "Settings.xml");
                    });
                    for (int i = first; i < revs.Count; i++) timeline.Add(revs[i].Value, ReadValues(texts[i]));
                }
                // A change not sent yet: the working file, dated by Settings.xml.
                timeline.Add(settingsTime, current);
                return timeline;
            }
            catch (AggregateException e)
            {
                problem = e.InnerException != null ? e.InnerException.Message : e.Message;
                return null;
            }
            catch (Exception e)
            {
                problem = e.Message;
                return null;
            }
        }

        /// <summary>Paratext's own Mercurial (PR_HG overrides it in the tests; "none" = not found).</summary>
        private static string HgPath()
        {
            string env = Environment.GetEnvironmentVariable("PR_HG");
            if (!string.IsNullOrEmpty(env)) return env == "none" || !File.Exists(env) ? null : env;
            string pt = Scanner.FindParatextFolder();
            if (pt == null) return null;
            string hg = Path.Combine(Path.Combine(Path.Combine(Path.Combine(pt, "Repository"), "HgResources"), "Mercurial"), "hg.exe");
            return File.Exists(hg) ? hg : null;
        }

        private static byte[] RunHg(string hg, string dir, params string[] args)
        {
            var psi = new ProcessStartInfo(hg)
            {
                Arguments = string.Join(" ", new[] { "-R", Quote(dir) }.Concat(args.Select(Quote)).ToArray()),
                WorkingDirectory = dir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.EnvironmentVariables["HGPLAIN"] = "1";
            psi.EnvironmentVariables["HGENCODING"] = "utf-8";
            using (Process p = Process.Start(psi))
            {
                var ms = new MemoryStream();
                p.ErrorDataReceived += delegate { };
                p.BeginErrorReadLine();
                p.StandardOutput.BaseStream.CopyTo(ms);
                if (!p.WaitForExit(30000)) { try { p.Kill(); } catch (Exception) { } throw new TimeoutException("hg " + args[0]); }
                if (p.ExitCode != 0) throw new InvalidOperationException("hg " + args[0] + " exit " + p.ExitCode);
                return ms.ToArray();
            }
        }

        private static string Quote(string a)
        {
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        /// <summary>
        /// The tool's own record: the newest history file's values (any book choice). A value that differs from it
        /// changed at Settings.xml's date at the latest; an equal one keeps the recorded date. No record = no dates.
        /// </summary>
        public static Dictionary<string, SeenSetting> FromRecord(string projectDir, Dictionary<string, string> current, DateTime settingsTime)
        {
            var result = current.ToDictionary(kv => kv.Key, kv => new SeenSetting { Value = kv.Value }, StringComparer.Ordinal);
            DateTime lastScan;
            Dictionary<string, SeenSetting> old = ReadRecord(projectDir, out lastScan);
            if (old == null) return result;
            foreach (var kv in result)
            {
                SeenSetting was;
                if (!old.TryGetValue(kv.Key, out was)) continue;
                if (was.Value != kv.Value.Value) { kv.Value.Changed = settingsTime; kv.Value.After = lastScan; }   // made between the two scans
                else { kv.Value.Changed = was.Changed; kv.Value.After = was.After; }
            }
            return result;
        }

        private static Dictionary<string, SeenSetting> ReadRecord(string projectDir, out DateTime lastScan)
        {
            lastScan = DateTime.MinValue;
            string folder = Snapshot.Folder(projectDir);
            if (folder == null || !Directory.Exists(folder)) return null;
            foreach (string file in Directory.GetFiles(folder, "*.xml").OrderByDescending(f => f, StringComparer.Ordinal))
            {
                try
                {
                    var doc = new XmlDocument { XmlResolver = null };
                    doc.Load(file);
                    XmlNodeList nodes = doc.DocumentElement.SelectNodes("Settings/Setting");
                    if (nodes.Count == 0) return null;   // a file of 1.25 or before: no record yet
                    DateTime.TryParseExact(doc.DocumentElement.GetAttribute("when"), "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out lastScan);
                    var rec = new Dictionary<string, SeenSetting>(StringComparer.Ordinal);
                    foreach (XmlElement e in nodes)
                    {
                        var seen = new SeenSetting { Value = e.GetAttribute("value") };
                        DateTime dt;
                        if (DateTime.TryParseExact(e.GetAttribute("changed"), "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                            seen.Changed = dt;
                        if (DateTime.TryParseExact(e.GetAttribute("after"), "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                            seen.After = dt;
                        rec[e.GetAttribute("name")] = seen;
                    }
                    return rec;
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>Writes the record into a history file (called by Snapshot.Save).</summary>
        internal static void WriteRecord(XmlWriter w, Dictionary<string, SeenSetting> seen)
        {
            if (seen == null || seen.Count == 0) return;
            w.WriteStartElement("Settings");
            foreach (var kv in seen.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                w.WriteStartElement("Setting");
                w.WriteAttributeString("name", kv.Key);
                w.WriteAttributeString("value", kv.Value.Value);
                if (kv.Value.Changed.HasValue) w.WriteAttributeString("changed", kv.Value.Changed.Value.ToString("o", CultureInfo.InvariantCulture));
                if (kv.Value.After.HasValue) w.WriteAttributeString("after", kv.Value.After.Value.ToString("o", CultureInfo.InvariantCulture));
                w.WriteEndElement();
            }
            w.WriteEndElement();
        }
    }
}
