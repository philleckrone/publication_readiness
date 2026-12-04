using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace PublicationReadiness
{
    /// <summary>What kind of key word a mark is.</summary>
    public enum MarkKind
    {
        /// <summary>The level word of the level line ("Problem", "Check"...), drawn as a badge in the level's colour.</summary>
        Level,
        /// <summary>An action verb used as an instruction ("Please run...", "Fix them", "To change it").</summary>
        Verb,
    }

    public sealed class Mark
    {
        public int Start;
        public int Length;
        public MarkKind Kind;
    }

    /// <summary>
    /// The key words of the advice box to highlight (1.11, the user's request: "keywords only"). Paratext-free, so
    /// the test host checks the rules on every action text. A verb from the language's W_ActionVerbs counts only
    /// where it is an instruction: the first word of a sentence or line, or right after a word of W_ActionLeads
    /// ("Please run the check again" is marked; "since the check was last run" is not).
    /// </summary>
    public static class AdviceMarks
    {
        public static List<Mark> Find(string text, Strings s, int levelStart, int levelLength)
        {
            var marks = new List<Mark>();
            if (string.IsNullOrEmpty(text)) return marks;
            if (levelStart >= 0 && levelLength > 0 && levelStart + levelLength <= text.Length)
                marks.Add(new Mark { Start = levelStart, Length = levelLength, Kind = MarkKind.Level });

            HashSet<string> verbs = WordSet(s["W_ActionVerbs"]);
            HashSet<string> leads = WordSet(s["W_ActionLeads"]);
            string previous = null;   // the word before, lower case (null at the start)
            int previousEnd = 0;
            int i = 0;
            while (i < text.Length)
            {
                if (!IsWordChar(text, i)) { i++; continue; }
                int start = i;
                while (i < text.Length && IsWordChar(text, i)) i++;
                string word = Norm(text.Substring(start, i - start));
                if (verbs.Contains(word) && !Inside(marks, start))
                {
                    string gap = text.Substring(previousEnd, start - previousEnd);
                    bool sentenceStart = previous == null || gap.IndexOfAny(SentenceEnds) >= 0;
                    bool afterLead = previous != null && leads.Contains(previous) && gap.Trim(' ', ',', '\'', '\u2019', '\u00A0').Length == 0;
                    // A menu name is not an instruction: "View > Standard", "Run basic checks" in a menu path.
                    bool menu = NextNonSpace(text, i) == '>' || gap.TrimEnd(' ', '\u00A0').EndsWith(">", StringComparison.Ordinal);
                    if ((sentenceStart || afterLead) && !menu)
                        marks.Add(new Mark { Start = start, Length = i - start, Kind = MarkKind.Verb });
                }
                previous = word;
                previousEnd = i;
            }
            return marks.OrderBy(m => m.Start).ToList();
        }

        private static readonly char[] SentenceEnds = { '.', '!', '?', ':', ';', '\n', '\r', '(' };

        private static char NextNonSpace(string text, int i)
        {
            while (i < text.Length && (text[i] == ' ' || text[i] == '\u00A0')) i++;
            return i < text.Length ? text[i] : '\0';
        }

        private static bool Inside(List<Mark> marks, int pos)
        {
            return marks.Any(m => pos >= m.Start && pos < m.Start + m.Length);
        }

        private static bool IsWordChar(string text, int i)
        {
            UnicodeCategory c = CharUnicodeInfo.GetUnicodeCategory(text[i]);
            return char.IsLetter(text[i]) || c == UnicodeCategory.NonSpacingMark || c == UnicodeCategory.SpacingCombiningMark;
        }

        private static string Norm(string word)
        {
            return word.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        }

        private static HashSet<string> WordSet(string list)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string w in (list ?? "").Split(','))
                if (w.Trim().Length > 0) set.Add(Norm(w.Trim()));
            return set;
        }
    }
}
