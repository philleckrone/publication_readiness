using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Paratext.PluginInterfaces;

namespace PublicationReadiness
{
    /// <summary>
    /// "Open in Paratext" (1.5, a user's request): opens the Paratext tool that deals with a finding,
    /// already filtered, through the same calls Paratext's Assignments and Progress links make
    /// (TaskAndCheckProgress -> CheckX+*TaskResult.ShowRemainingWork, read in the IL of 9.5.110):
    /// <list type="bullet">
    /// <item>wordlist:N   WordListForm.Display(scrText, null, ref, scroll, InitialFilterOption N, null): 2 = incorrect spelling, 3 = unknown.</item>
    /// <item>terms:N      BiblicalTermsAccess.CreateToolWindow(...) then UpdateFilter(TermsFactoryFilterType N, ref, null): 1 = missing renderings.</item>
    /// <item>parallel:N   ParallelPassagesTool.Display(scrText, scroll, ref) then SetFilter(PassageFilterType N, ref, null): 1 = unchecked, 2 = changed text.</item>
    /// <item>check:NAME   BasicChecks.GetCheck(CheckType.NAME), FindOrCreateTextWindow + FindOrCreateListWindow, ParatextRunBasicChecks.Run(...) on one book.</item>
    /// <item>inventory:chars|punct:N  WindowCollection.FindOrCreateInventoryForm(scrText, new CharactersCheck|PunctuationCheck()), then
    ///   (once the form has set itself up) its filterAdapter's GetFactoryFilter(N) + SetCompoundFilter: 2 = invalid, 3 = undecided.</item>
    /// </list>
    /// All of it is Paratext's own code, reached by reflection; every member is looked up once, and a target
    /// whose members are missing (another Paratext version) is simply not offered.
    /// </summary>
    internal sealed class ParatextOpen : IOpenInParatext
    {
        private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly object scrText;
        private static bool loaded;
        private static MethodInfo wordlistDisplay, termsCreate, parallelDisplay, getCheck, runChecks;
        private static MethodInfo findTextWindow, findListWindow, findInventory;
        private static PropertyInfo mainFormCurrent, mainFormWindows, scrollGroup;
        private static Type verseRefType, bookSetType, checkTypeType, charactersCheck, punctuationCheck;
        private static ConstructorInfo verseRef4, verseRef3;

        public ParatextOpen(IProject project)
        {
            Load();
            FieldInfo f = project != null ? project.GetType().GetField("scrText", Inst) : null;
            scrText = f != null ? f.GetValue(project) : null;
        }

        public bool CanOpen(string target)
        {
            if (scrText == null || mainFormCurrent == null || mainFormWindows == null || verseRefType == null || string.IsNullOrEmpty(target)) return false;
            string kind = target.Split(':')[0];
            switch (kind)
            {
                case "wordlist": return wordlistDisplay != null && scrollGroup != null;
                case "terms": return termsCreate != null && scrollGroup != null;
                case "parallel": return parallelDisplay != null && scrollGroup != null;
                case "check": return getCheck != null && runChecks != null && findTextWindow != null && findListWindow != null && bookSetType != null && CheckValue(target.Substring(6)) != null;
                case "inventory": return findInventory != null && (target.StartsWith("inventory:chars") ? charactersCheck : punctuationCheck) != null;
            }
            return false;
        }

        /// <summary>Opens the tool for the book (and chapter, 0 = the whole book). Null = done, else the reason it could not.</summary>
        public string Open(string target, int book, int chapter)
        {
            if (!CanOpen(target)) return "not supported";
            try
            {
                var main = mainFormCurrent.GetValue(null, null) as Control;
                if (main == null) return "Paratext's main window was not found";
                string result = null;
                MethodInvoker run = delegate { result = OpenNow(target, book, chapter); };
                if (main.InvokeRequired) main.Invoke(run);
                else run();
                return result;
            }
            catch (Exception ex)
            {
                Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                return inner.Message;
            }
        }

        private string OpenNow(string target, int book, int chapter)
        {
            object main = mainFormCurrent.GetValue(null, null);
            object windows = mainFormWindows.GetValue(main, null);
            object scroll = scrollGroup != null ? scrollGroup.GetValue(windows, null) : null;
            string[] parts = target.Split(':');
            // Only the tools that work on a book get a reference: the inventories have none (book 0), and
            // Paratext's VerseRef refuses book 0 ("BookNum must be greater than zero...", seen live in 1.5).
            object vref = parts[0] == "inventory" ? null : VerseRef(book, chapter, 0);
            switch (parts[0])
            {
                case "wordlist":
                {
                    Type option = wordlistDisplay.GetParameters()[4].ParameterType;
                    Call(wordlistDisplay, null, scrText, null, vref, scroll, Enum.ToObject(option, int.Parse(parts[1])), null);
                    return null;
                }
                case "terms":
                {
                    object empty = Activator.CreateInstance(verseRefType);
                    object window = Call(termsCreate, null, "", empty, empty, vref, scrText, scroll, null, false);
                    MethodInfo update = window != null ? FindMethod(window.GetType(), "UpdateFilter", 3) : null;
                    if (update != null)
                        Call(update, window, Enum.ToObject(update.GetParameters()[0].ParameterType, int.Parse(parts[1])), vref, null);
                    return null;
                }
                case "parallel":
                {
                    object tool = Call(parallelDisplay, null, scrText, scroll, vref);
                    MethodInfo set = tool != null ? FindMethod(tool.GetType(), "SetFilter", 3) : null;
                    if (set != null)
                        Call(set, tool, Enum.ToObject(set.GetParameters()[0].ParameterType, int.Parse(parts[1])), vref, null);
                    return null;
                }
                case "check":
                {
                    object check = Call(getCheck, null, CheckValue(parts[1]));
                    object textWindow = Call(findTextWindow, windows, scrText, VerseRef(book, Math.Max(1, chapter), 1), false, true);
                    Call(findListWindow, windows, true);
                    var list = (IList)Activator.CreateInstance(runChecks.GetParameters()[0].ParameterType);
                    list.Add(check);
                    object books = Activator.CreateInstance(bookSetType, book);
                    Call(runChecks, null, list, scrText, books, textWindow, false);
                    return null;
                }
                case "inventory":
                {
                    Type kind = parts[1] == "chars" ? charactersCheck : punctuationCheck;
                    object form = Call(findInventory, windows, scrText, Activator.CreateInstance(kind));
                    if (parts.Length > 2 && form != null) FilterInventoryLater(form, int.Parse(parts[2]));
                    return null;
                }
            }
            return "not supported";
        }

        /// <summary>
        /// The inventory window builds its filter when Paratext is idle (InvokeLaterOnIdle -> SetupForm), so the filter
        /// (InventoryItemFactoryFilterType: 2 = unapproved/invalid, 3 = unknown/undecided) is set by a timer once
        /// filterAdapter exists, for up to 10 s. Private members: if they are missing, the window stays unfiltered.
        /// </summary>
        private static void FilterInventoryLater(object form, int filter)
        {
            FieldInfo adapterField = form.GetType().GetField("filterAdapter", Inst);
            if (adapterField == null) return;
            var timer = new Timer { Interval = 250 };
            int tries = 0;
            timer.Tick += delegate
            {
                tries++;
                object adapter = null;
                try { adapter = adapterField.GetValue(form); }
                catch (Exception) { }
                if (adapter == null && tries < 40) return;
                timer.Stop();
                timer.Dispose();
                if (adapter == null) return;
                try
                {
                    MethodInfo get = adapter.GetType().GetMethods(Inst).FirstOrDefault(m => m.Name == "GetFactoryFilter" && m.GetParameters().Length == 1);
                    MethodInfo set = adapter.GetType().GetMethods(Inst).FirstOrDefault(m => m.Name == "SetCompoundFilter" && m.GetParameters().Length == 2);
                    if (get == null || set == null) return;
                    object f = get.Invoke(adapter, new[] { Enum.ToObject(get.GetParameters()[0].ParameterType, filter) });
                    if (f != null) set.Invoke(adapter, new[] { f, (object)true });
                }
                catch (Exception) { }
            };
            timer.Start();
        }

        private object VerseRef(int book, int chapter, int verse)
        {
            object vers = null;
            try
            {
                PropertyInfo settings = scrText.GetType().GetProperty("Settings", Inst);
                object st = settings != null ? settings.GetValue(scrText, null) : null;
                PropertyInfo v = st != null ? st.GetType().GetProperty("Versification", Inst) : null;
                vers = v != null ? v.GetValue(st, null) : null;
            }
            catch (Exception) { }
            if (vers != null && verseRef4 != null && verseRef4.GetParameters()[3].ParameterType.IsInstanceOfType(vers))
                return verseRef4.Invoke(new object[] { book, chapter, verse, vers });
            return verseRef3.Invoke(new object[] { book, chapter, verse });
        }

        private static object CheckValue(string name)
        {
            if (checkTypeType == null || string.IsNullOrEmpty(name)) return null;
            FieldInfo f = checkTypeType.GetField(name, Stat);
            if (f == null) return null;
            object v = f.GetValue(null);
            return v != null && getCheck.GetParameters()[0].ParameterType.IsInstanceOfType(v) ? v : null;
        }

        private static object Call(MethodInfo m, object target, params object[] args)
        {
            return m.Invoke(target, args);
        }

        private static MethodInfo FindMethod(Type t, string name, int args)
        {
            foreach (Type x in new[] { t }.Concat(t.GetInterfaces()))
            {
                MethodInfo m = x.GetMethods(Inst).FirstOrDefault(mi => mi.Name == name && mi.GetParameters().Length == args);
                if (m != null) return m;
            }
            return null;
        }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
                Assembly paratext = all.FirstOrDefault(a => a.GetName().Name == "Paratext");
                if (paratext == null) return;
                Assembly terms = all.FirstOrDefault(a => a.GetName().Name == "BiblicalTerms");
                Assembly checks = all.FirstOrDefault(a => a.GetName().Name == "ParatextChecks");

                Type mainForm = paratext.GetType("Paratext.MainForm");
                Type windowCollection = paratext.GetType("Paratext.WindowCollection");
                if (mainForm == null || windowCollection == null) return;
                mainFormCurrent = mainForm.GetProperty("Current", Stat);
                mainFormWindows = mainForm.GetProperty("Windows", Inst);
                scrollGroup = windowCollection.GetProperty("GlobalScrollingGroup", Inst);
                findTextWindow = Method(windowCollection, "FindOrCreateTextWindow", 4, false);
                findListWindow = Method(windowCollection, "FindOrCreateListWindow", 1, false);
                findInventory = Method(windowCollection, "FindOrCreateInventoryForm", 2, false);

                Type wordList = paratext.GetType("Paratext.WordList.WordListForm");
                wordlistDisplay = wordList != null ? Method(wordList, "Display", 6, true) : null;
                if (wordlistDisplay != null) verseRefType = wordlistDisplay.GetParameters()[2].ParameterType;

                Type parallel = paratext.GetType("Paratext.ParallelPassages.ParallelPassagesTool");
                parallelDisplay = parallel != null ? Method(parallel, "Display", 3, true) : null;

                Type basic = paratext.GetType("Paratext.Checking.BasicChecks");
                getCheck = basic != null ? Method(basic, "GetCheck", 1, true) : null;
                if (getCheck != null && getCheck.GetParameters()[0].ParameterType.IsGenericType)
                    checkTypeType = getCheck.GetParameters()[0].ParameterType.GetGenericArguments()[0];
                Type runner = paratext.GetType("Paratext.Checking.ParatextRunBasicChecks");
                runChecks = runner != null ? runner.GetMethods(Stat).FirstOrDefault(m => m.Name == "Run" && m.GetParameters().Length == 5
                    && m.GetParameters()[2].ParameterType.Name == "BookSet") : null;
                if (runChecks != null) bookSetType = runChecks.GetParameters()[2].ParameterType;
                if (bookSetType != null && bookSetType.GetConstructor(new[] { typeof(int) }) == null) bookSetType = null;

                if (terms != null)
                {
                    Type access = terms.GetType("Paratext.Terms.BiblicalTermsAccess");
                    termsCreate = access != null ? Method(access, "CreateToolWindow", 8, true) : null;
                }
                if (checks != null)
                {
                    charactersCheck = checks.GetType("Paratext.Checks.Checks.CharactersCheck");
                    punctuationCheck = checks.GetType("Paratext.Checks.Checks.PunctuationCheck");
                    if (charactersCheck != null && charactersCheck.GetConstructor(Type.EmptyTypes) == null) charactersCheck = null;
                    if (punctuationCheck != null && punctuationCheck.GetConstructor(Type.EmptyTypes) == null) punctuationCheck = null;
                }

                if (verseRefType != null)
                {
                    verseRef3 = verseRefType.GetConstructor(new[] { typeof(int), typeof(int), typeof(int) });
                    verseRef4 = verseRefType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 4
                        && c.GetParameters()[0].ParameterType == typeof(int) && c.GetParameters()[3].ParameterType.Name == "ScrVers");
                    if (verseRef3 == null) verseRefType = null;
                }
            }
            catch (Exception) { }
        }

        /// <summary>For tests (tests\OpenCheck): which targets this Paratext supports, without a project.</summary>
        internal static string Describe()
        {
            Load();
            var lines = new System.Collections.Generic.List<string>();
            Action<string, object> add = (n, v) => lines.Add((v != null ? "ok      " : "MISSING ") + n);
            add("MainForm.Current", mainFormCurrent); add("MainForm.Windows", mainFormWindows); add("WindowCollection.GlobalScrollingGroup", scrollGroup);
            add("VerseRef(int,int,int)", verseRef3); add("VerseRef(int,int,int,ScrVers)", verseRef4);
            add("WordListForm.Display", wordlistDisplay); add("BiblicalTermsAccess.CreateToolWindow", termsCreate);
            add("ParallelPassagesTool.Display", parallelDisplay); add("BasicChecks.GetCheck", getCheck);
            add("ParatextRunBasicChecks.Run(BookSet)", runChecks); add("BookSet(int)", bookSetType);
            add("WindowCollection.FindOrCreateTextWindow", findTextWindow); add("WindowCollection.FindOrCreateListWindow", findListWindow);
            add("WindowCollection.FindOrCreateInventoryForm", findInventory);
            add("CharactersCheck()", charactersCheck); add("PunctuationCheck()", punctuationCheck);
            foreach (string c in new[] { "ChapterVerse", "Marker", "Character", "Punctuation", "Capitalization", "RepeatedWord",
                "MatchedPairs", "Quotation", "QuotationTypes", "QuotedText", "Reference", "Numbers" })
                add("CheckType." + c, getCheck != null ? CheckValue(c) : null);
            if (termsCreate != null)
                add("IBiblicalTermsWindow.UpdateFilter", FindMethod(termsCreate.ReturnType, "UpdateFilter", 3));
            if (parallelDisplay != null)
                add("ParallelPassagesTool.SetFilter", FindMethod(parallelDisplay.ReturnType, "SetFilter", 3));
            if (findInventory != null)
            {
                FieldInfo fa = findInventory.ReturnType.GetField("filterAdapter", Inst);
                add("InventoryForm.filterAdapter", fa);
                if (fa != null)
                {
                    add("filterAdapter.GetFactoryFilter", fa.FieldType.GetMethods(Inst).FirstOrDefault(m => m.Name == "GetFactoryFilter" && m.GetParameters().Length == 1));
                    add("filterAdapter.SetCompoundFilter", fa.FieldType.GetMethods(Inst).FirstOrDefault(m => m.Name == "SetCompoundFilter" && m.GetParameters().Length == 2));
                }
            }
            // The enum values used: their names, to check the numbers.
            Action<string, Type, int[]> names = (n, t, vals) => { if (t != null && t.IsEnum) lines.Add("        " + n + ": " + string.Join(", ", vals.Select(v => v + "=" + Enum.GetName(t, v)).ToArray())); };
            if (wordlistDisplay != null) names("InitialFilterOption", wordlistDisplay.GetParameters()[4].ParameterType, new[] { 2, 3 });
            MethodInfo upd = termsCreate != null ? FindMethod(termsCreate.ReturnType, "UpdateFilter", 3) : null;
            if (upd != null) names("TermsFactoryFilterType", upd.GetParameters()[0].ParameterType, new[] { 1 });
            MethodInfo sf = parallelDisplay != null ? FindMethod(parallelDisplay.ReturnType, "SetFilter", 3) : null;
            if (sf != null) names("PassageFilterType", sf.GetParameters()[0].ParameterType, new[] { 1, 2 });
            FieldInfo fad = findInventory != null ? findInventory.ReturnType.GetField("filterAdapter", Inst) : null;
            MethodInfo gff = fad != null ? fad.FieldType.GetMethods(Inst).FirstOrDefault(m => m.Name == "GetFactoryFilter" && m.GetParameters().Length == 1) : null;
            if (gff != null) names("InventoryItemFactoryFilterType", gff.GetParameters()[0].ParameterType, new[] { 2, 3 });
            return string.Join(Environment.NewLine, lines.ToArray());
        }

        private static MethodInfo Method(Type t, string name, int args, bool isStatic)
        {
            return t.GetMethods(isStatic ? Stat : Inst).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args);
        }
    }
}
