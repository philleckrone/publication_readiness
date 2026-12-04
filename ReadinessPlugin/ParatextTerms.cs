using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace PublicationReadiness
{
    /// <summary>
    /// The places where a Biblical term's approved rendering is not found in the verse (1.12), counted by
    /// Paratext's own code, by reflection on ParatextData only (checked in 9.5.110), so the plugin and the test
    /// host (ParatextData set up on a scratch projects folder) use the same class:
    /// BiblicalTerms.GetBiblicalTerms(scrText.Settings) = the project's chosen list; TermRenderings.GetTermRenderings
    /// (scrText).GetRendering(term.Id NFC); a rendering with Guess or no RenderingsEntries is skipped (those terms
    /// are counted by the tool's own lines). TermRendering.GetMatcher().RecheckItem(scrText, null analyser, verses,
    /// null filter) gives RenderingCounts.Missing, exactly as the Biblical Terms window counts them when "Use
    /// morphology" is off (its default: BiblicalTermsGridControlLogic passes a null analyser then). RecheckItem
    /// maps each verse to the project's versification, skips books not present, joins PSA verse 0 and 1, and
    /// leaves out denied verses. A term is first checked on all its verses at once; only a term with missing
    /// places is checked verse by verse.
    /// Note: RecheckItem drops stale denials from Paratext's in-memory TermRendering, as Paratext's own counting does.
    /// </summary>
    public sealed class ParatextTerms
    {
        private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static bool loaded;
        private static MethodInfo getTerms, getRenderings, getRendering, getMatcher, recheck, verseRefs, changeVers;
        private static PropertyInfo settingsProp, versProp, termsProp, termId, termGloss, guessProp, entriesProp;
        private static PropertyInfo bookNum, chapterNum, verseNum;
        private static FieldInfo missingField;
        private static Type verseRefType;

        private readonly object scrText;
        public readonly string Problem;

        public ParatextTerms(object scrText)
        {
            Load();
            this.scrText = scrText;
            string missing = Missing();
            if (missing != null) Problem = missing;
            else if (scrText == null) Problem = "ScrText";
        }

        /// <summary>The places, in reference order; <paramref name="include"/>(book, chapter) in the project's
        /// versification decides which count.</summary>
        public IList<TermPlace> Find(Func<int, int, bool> include, Action<int, int> progress)
        {
            if (Problem != null) return null;
            object settings = settingsProp.GetValue(scrText, null);
            object vers = versProp.GetValue(settings, null);
            object list = getTerms.Invoke(null, new[] { settings });
            if (list == null) return null;
            var terms = ((IEnumerable)termsProp.GetValue(list, null)).Cast<object>().ToList();
            object renderings = getRenderings.Invoke(null, new[] { scrText });
            if (renderings == null) return null;
            Type listType = typeof(List<>).MakeGenericType(verseRefType);
            var places = new List<TermPlace>();
            for (int i = 0; i < terms.Count; i++)
            {
                if (progress != null && i % 200 == 0) progress(i, terms.Count);
                object term = terms[i];
                string id = termId.GetValue(term, null) as string ?? "";
                object rendering = getRendering.Invoke(renderings, new object[] { id.Normalize(NormalizationForm.FormC) });
                if (rendering == null || (bool)guessProp.GetValue(rendering, null)) continue;
                var entries = entriesProp.GetValue(rendering, null) as IEnumerable;
                if (entries == null || !entries.Cast<object>().Any()) continue;

                // The term's verses in the chosen chapters (mapped to the project's versification to decide).
                // A verse named twice counts once, as RecheckItem itself counts (its HashSet of BBBCCCVVV).
                var kept = new List<object>();
                var mapped = new List<object>();
                var seen = new HashSet<long>();
                foreach (object v in (IEnumerable)verseRefs.Invoke(term, null))
                {
                    object m = System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(v);   // a new boxed copy: changing it leaves v alone
                    try { changeVers.Invoke(m, new[] { vers }); }
                    catch (Exception) { continue; }
                    int b = (int)bookNum.GetValue(m, null), c = (int)chapterNum.GetValue(m, null);
                    if (!include(b, c)) continue;
                    if (!seen.Add((long)b * 1000000 + c * 1000 + (int)verseNum.GetValue(m, null))) continue;
                    kept.Add(v);
                    mapped.Add(m);
                }
                if (kept.Count == 0) continue;
                object matcher = getMatcher.Invoke(rendering, null);
                if (matcher == null) continue;
                if (Missing(matcher, listType, kept) == 0) continue;
                string gloss = termGloss != null ? termGloss.GetValue(term, null) as string ?? "" : "";
                for (int k = 0; k < kept.Count; k++)
                {
                    if (Missing(matcher, listType, new List<object> { kept[k] }) == 0) continue;
                    places.Add(new TermPlace
                    {
                        Book = (int)bookNum.GetValue(mapped[k], null),
                        Chapter = (int)chapterNum.GetValue(mapped[k], null),
                        Verse = (int)verseNum.GetValue(mapped[k], null),
                        TermId = id.Trim(),
                        Gloss = gloss.Trim()
                    });
                }
            }
            return places.OrderBy(p => p.Book).ThenBy(p => p.Chapter).ThenBy(p => p.Verse)
                .ThenBy(p => p.TermId, StringComparer.Ordinal).ToList();
        }

        private int Missing(object matcher, Type listType, List<object> verses)
        {
            var list = (IList)Activator.CreateInstance(listType);
            foreach (object v in verses) list.Add(v);
            object counts = recheck.Invoke(matcher, new object[] { scrText, null, list, null });
            return counts != null ? (int)missingField.GetValue(counts) : 0;
        }

        private static string Missing()
        {
            var names = new List<string>();
            if (getTerms == null) names.Add("BiblicalTerms.GetBiblicalTerms");
            if (termsProp == null) names.Add("BiblicalTerms.Terms");
            if (getRenderings == null) names.Add("TermRenderings.GetTermRenderings");
            if (getRendering == null) names.Add("TermRenderings.GetRendering");
            if (guessProp == null) names.Add("TermRendering.Guess");
            if (entriesProp == null) names.Add("TermRendering.RenderingsEntries");
            if (getMatcher == null) names.Add("TermRendering.GetMatcher");
            if (recheck == null) names.Add("TermRenderingMatcher.RecheckItem");
            if (missingField == null) names.Add("RenderingCounts.Missing");
            if (termId == null) names.Add("Term.Id");
            if (verseRefs == null) names.Add("Term.VerseRefs");
            if (settingsProp == null) names.Add("ScrText.Settings");
            if (versProp == null) names.Add("ProjectSettings.Versification");
            if (changeVers == null) names.Add("VerseRef.ChangeVersification");
            if (bookNum == null || chapterNum == null || verseNum == null) names.Add("VerseRef.BookNum/ChapterNum/VerseNum");
            return names.Count == 0 ? null : string.Join(", ", names);
        }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                Assembly data = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ParatextData");
                if (data == null) return;
                Type scr = data.GetType("Paratext.Data.ScrText");
                Type projectSettings = data.GetType("Paratext.Data.ProjectSettingsAccess.ProjectSettings");
                Type bt = data.GetType("Paratext.Data.Terms.BiblicalTerms");
                Type trs = data.GetType("Paratext.Data.Terms.TermRenderings");
                Type tr = data.GetType("Paratext.Data.Terms.TermRendering");
                Type matcher = data.GetType("Paratext.Data.Terms.TermRenderingMatcher");
                Type counts = data.GetType("Paratext.Data.Terms.RenderingCounts");
                Type term = data.GetType("Paratext.Data.Terms.Term");
                if (scr != null) settingsProp = scr.GetProperty("Settings", Inst);
                if (projectSettings != null)
                {
                    versProp = projectSettings.GetProperty("Versification", Inst);
                    if (bt != null) getTerms = bt.GetMethod("GetBiblicalTerms", Stat, null, new[] { projectSettings }, null);
                }
                if (bt != null) termsProp = bt.GetProperty("Terms", Inst);
                if (trs != null && scr != null)
                {
                    getRenderings = trs.GetMethod("GetTermRenderings", Stat, null, new[] { scr }, null);
                    getRendering = trs.GetMethod("GetRendering", Inst, null, new[] { typeof(string) }, null);
                }
                if (tr != null)
                {
                    guessProp = tr.GetProperty("Guess", Inst);
                    if (guessProp != null && guessProp.PropertyType != typeof(bool)) guessProp = null;
                    entriesProp = tr.GetProperty("RenderingsEntries", Inst);
                    getMatcher = tr.GetMethod("GetMatcher", Inst, null, Type.EmptyTypes, null);
                }
                if (matcher != null)
                {
                    recheck = matcher.GetMethods(Inst).FirstOrDefault(m => m.Name == "RecheckItem" && m.GetParameters().Length == 4);
                    if (recheck != null)
                    {
                        Type seq = recheck.GetParameters()[2].ParameterType;
                        verseRefType = seq.IsGenericType ? seq.GetGenericArguments()[0] : null;
                        if (verseRefType == null) recheck = null;
                    }
                }
                if (counts != null)
                {
                    missingField = counts.GetField("Missing", Inst);
                    if (missingField != null && missingField.FieldType != typeof(int)) missingField = null;
                }
                if (term != null)
                {
                    termId = term.GetProperty("Id", Inst);
                    termGloss = term.GetProperty("Gloss", Inst);
                    verseRefs = term.GetMethod("VerseRefs", Inst, null, Type.EmptyTypes, null);
                }
                if (verseRefType != null && versProp != null)
                {
                    changeVers = verseRefType.GetMethod("ChangeVersification", Inst, null, new[] { versProp.PropertyType }, null);
                    bookNum = verseRefType.GetProperty("BookNum", Inst);
                    chapterNum = verseRefType.GetProperty("ChapterNum", Inst);
                    verseNum = verseRefType.GetProperty("VerseNum", Inst);
                }
            }
            catch (Exception) { }
        }

        /// <summary>For tests\OpenCheck: every member looked up, ok / MISSING.</summary>
        public static string Describe()
        {
            Load();
            var lines = new List<string>();
            Action<string, object> add = (n, v) => lines.Add((v != null ? "ok      " : "MISSING ") + n);
            add("BiblicalTerms.GetBiblicalTerms(ProjectSettings)", getTerms);
            add("BiblicalTerms.Terms", termsProp);
            add("TermRenderings.GetTermRenderings(ScrText)", getRenderings);
            add("TermRenderings.GetRendering(string)", getRendering);
            add("TermRendering.Guess", guessProp);
            add("TermRendering.RenderingsEntries", entriesProp);
            add("TermRendering.GetMatcher()", getMatcher);
            add("TermRenderingMatcher.RecheckItem(4)", recheck);
            add("RenderingCounts.Missing", missingField);
            add("Term.Id", termId);
            add("Term.Gloss", termGloss);
            add("Term.VerseRefs()", verseRefs);
            add("ScrText.Settings", settingsProp);
            add("ProjectSettings.Versification", versProp);
            add("VerseRef.ChangeVersification(ScrVers)", changeVers);
            add("VerseRef.BookNum", bookNum);
            add("VerseRef.ChapterNum", chapterNum);
            add("VerseRef.VerseNum", verseNum);
            return string.Join("\n", lines);
        }
    }
}
