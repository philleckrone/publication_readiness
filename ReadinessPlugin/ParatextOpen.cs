using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Paratext.PluginInterfaces;

namespace PublicationReadiness
{
    /// <summary>
    /// "Open in Paratext" (1.5, a user's request) and the double-click on a finding (1.14, a user's request): opens
    /// the Paratext tool, inventory, dialog or plugin that deals with a finding, through the calls Paratext's own
    /// menus and Assignments and Progress links make (read in the IL of 9.5.110):
    /// <list type="bullet">
    /// <item>wordlist:N   WordListForm.Display(scrText, null, ref, scroll, InitialFilterOption N, null): 0 = default, 2 = incorrect spelling, 3 = unknown.</item>
    /// <item>terms[:N]    BiblicalTermsAccess.CreateToolWindow(...) then (with N) UpdateFilter(TermsFactoryFilterType N, ref, null): 1 = missing renderings.</item>
    /// <item>parallel:N   ParallelPassagesTool.Display(scrText, scroll, ref) then SetFilter(PassageFilterType N, ref, null): 1 = unchecked, 2 = changed text.</item>
    /// <item>check:NAME   BasicChecks.GetCheck(CheckType.NAME), FindOrCreateTextWindow + FindOrCreateListWindow, ParatextRunBasicChecks.Run(...) on one book.</item>
    /// <item>inventory:KIND[:N]  WindowCollection.FindOrCreateInventoryForm(scrText, new XCheck()) for each inventory of KIND (chars, punct,
    ///   punct+parfinal, markers, repeated, pairs, caps = the three capitalization inventories), then for chars/punct with N
    ///   (once the form has set itself up) its filterAdapter's GetFactoryFilter(N) + SetCompoundFilter: 2 = invalid, 3 = undecided.</item>
    /// <item>notes:N      WindowCollection.FindOrCreateNotesWindow(scrText, VerseRef()) + CommentListForm.SetFilter(ThreadFactoryFilterType N): 4 = unresolved, 5 = unresolved conflicts.</item>
    /// <item>progress     AssignmentsAndProgressViewsForm.Display(scrText, ProgressViewType 2 = stages table, ref, scroll, null, null, null, null).</item>
    /// <item>projectplan  new ProgressPlanEditorForm(project with ProjectProgress.xml or its base, 0), modal.</item>
    /// <item>properties:N MainForm.ShowProjectProperties(scrText, tab N): 0 = General, 4 = Advanced (modal).</item>
    /// <item>language     MainForm.DisplayLanguageSettingsTool(scrText, null) (modal).</item>
    /// <item>quoterules   QuotationRulesForm.OpenQuotationRulesForProject(scrText, false, null).</item>
    /// <item>refsettings[:booknames]  ScriptureReferenceSettingsForm.DisplayForm(scrText.GetJoinedText(book), main), then its Book names tab.</item>
    /// <item>numbersettings  new NumberSettingsForm(scrText).ShowDialog(main).</item>
    /// <item>plugin:KEY[:ARG]  the other plugin's own static External.Open(host, project, locale, arg), found in its loaded assembly.</item>
    /// </list>
    /// All of it is Paratext's (or the plugin's) own code, reached by reflection; every member is looked up once, and a
    /// target whose members are missing (another Paratext version, a plugin not installed or too old) is not offered.
    /// </summary>
    internal sealed class ParatextOpen : IOpenInParatext
    {
        private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly object scrText;
        private readonly IPluginHost host;
        private readonly IProject project;
        private readonly string locale;

        private static bool loaded;
        private static MethodInfo wordlistDisplay, termsCreate, parallelDisplay, getCheck, runChecks;
        private static MethodInfo findTextWindow, findListWindow, findInventory, findNotesWindow, notesSetFilter;
        private static MethodInfo progressDisplay, showProperties, showLanguage, quoteRules, refDisplay, persistChanges, joinedText;
        private static ConstructorInfo planEditor, numberSettings;
        private static PropertyInfo mainFormCurrent, mainFormWindows, scrollGroup;
        private static Type verseRefType, bookSetType, checkTypeType;
        private static readonly Dictionary<string, Type> inventoryChecks = new Dictionary<string, Type>();
        private static ConstructorInfo verseRef4, verseRef3;

        /// <summary>Each plugin key: its assembly name and the namespace of its External class.</summary>
        internal static readonly Dictionary<string, string[]> Plugins = new Dictionary<string, string[]>
        {
            { "PhilsChecks", new[] { "PhilsChecksPlugin", "PhilsChecks" } },
            { "MarkerSpaces", new[] { "MarkerSpacesPlugin", "MarkerSpaces" } },
            { "NumberedBookTitles", new[] { "NumberedBookTitlesPlugin", "NumberedBookTitles" } },
            { "SpecialFeatures", new[] { "SpecialFeaturesPlugin", "SpecialFeatures" } },
            { "ProjectSettings", new[] { "ProjectSettingsPlugin", "ProjectSettings" } },
            { "CustomSty", new[] { "CustomStyEditorPlugin", "CustomStyPlugin" } },
            { "CustomVrs", new[] { "CustomVrsEditorPlugin", "CustomVrsPlugin" } },
        };

        /// <summary>Which inventories each KIND of "inventory:KIND" opens (ParatextChecks.dll, Paratext.Checks.Checks).</summary>
        private static readonly Dictionary<string, string[]> InventoryKinds = new Dictionary<string, string[]>
        {
            { "chars", new[] { "CharactersCheck" } },
            { "punct", new[] { "PunctuationCheck" } },
            { "punct+parfinal", new[] { "PunctuationCheck", "ParagraphFinalPunctuationCheck" } },
            { "markers", new[] { "MarkerCheck" } },
            { "repeated", new[] { "RepeatedWordsCheck" } },
            { "pairs", new[] { "MatchedPairsCheck" } },
            { "caps", new[] { "UncapitalizedStylesCheck", "SentenceFinalPunctCapitalizationCheck", "MixedCapitalizationCheck" } },
        };

        public ParatextOpen(IPluginHost host, IProject project, string locale)
        {
            Load();
            this.host = host;
            this.project = project;
            this.locale = locale;
            FieldInfo f = project != null ? project.GetType().GetField("scrText", Inst) : null;
            scrText = f != null ? f.GetValue(project) : null;
        }

        public bool CanOpen(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            string[] parts = target.Split(':');
            if (parts[0] == "plugin") return parts.Length > 1 && PluginOpen(parts[1]) != null && project != null;
            if (scrText == null || mainFormCurrent == null || mainFormWindows == null || verseRefType == null) return false;
            switch (parts[0])
            {
                case "wordlist": return wordlistDisplay != null && scrollGroup != null;
                case "terms": return termsCreate != null && scrollGroup != null;
                case "parallel": return parallelDisplay != null && scrollGroup != null;
                case "check": return getCheck != null && runChecks != null && findTextWindow != null && findListWindow != null && bookSetType != null && CheckValue(target.Substring(6)) != null;
                case "inventory":
                {
                    string[] kinds;
                    return findInventory != null && parts.Length > 1 && InventoryKinds.TryGetValue(parts[1], out kinds)
                        && kinds.All(k => inventoryChecks.ContainsKey(k));
                }
                case "notes": return findNotesWindow != null && notesSetFilter != null;
                case "progress": return progressDisplay != null && scrollGroup != null;
                case "projectplan": return planEditor != null;
                case "properties": return showProperties != null;
                case "language": return showLanguage != null;
                case "quoterules": return quoteRules != null;
                case "refsettings": return refDisplay != null && joinedText != null;
                case "numbersettings": return numberSettings != null;
            }
            return false;
        }

        /// <summary>Opens the tool for the book (and chapter, 0 = the whole book). Null = done, else the reason it could not.</summary>
        public string Open(string target, int book, int chapter)
        {
            if (!CanOpen(target)) return "not supported";
            try
            {
                string[] parts = target.Split(':');
                if (parts[0] == "plugin")
                {
                    object r = PluginOpen(parts[1]).Invoke(null, new object[] { host, project, locale, parts.Length > 2 ? parts[2] : null });
                    return r as string;
                }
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
            // As Paratext's menus do first: keep what is being typed in the project's windows.
            if (persistChanges != null)
            {
                try { if (Equals(persistChanges.Invoke(scrText, new object[] { false }), false)) return null; }
                catch (Exception) { }
            }
            // Only the tools that work on a book get a reference: Paratext's VerseRef refuses book 0
            // ("BookNum must be greater than zero...", seen live in 1.5), so book 0 = the first book.
            int refBook = book > 0 ? book : 1;
            switch (parts[0])
            {
                case "wordlist":
                {
                    Type option = wordlistDisplay.GetParameters()[4].ParameterType;
                    int filter = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                    Call(wordlistDisplay, null, scrText, null, VerseRef(refBook, chapter, 0), scroll, Enum.ToObject(option, filter), null);
                    return null;
                }
                case "terms":
                {
                    object vref = VerseRef(refBook, chapter, 0);
                    object empty = Activator.CreateInstance(verseRefType);
                    object window = Call(termsCreate, null, "", empty, empty, vref, scrText, scroll, null, false);
                    MethodInfo update = window != null && parts.Length > 1 ? FindMethod(window.GetType(), "UpdateFilter", 3) : null;
                    if (update != null)
                        Call(update, window, Enum.ToObject(update.GetParameters()[0].ParameterType, int.Parse(parts[1])), vref, null);
                    return null;
                }
                case "parallel":
                {
                    object vref = VerseRef(refBook, chapter, 0);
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
                    foreach (string k in InventoryKinds[parts[1]])
                    {
                        object form = Call(findInventory, windows, scrText, Activator.CreateInstance(inventoryChecks[k]));
                        if (parts.Length > 2 && form != null) FilterInventoryLater(form, int.Parse(parts[2]));
                    }
                    return null;
                }
                case "notes":
                {
                    object form = Call(findNotesWindow, windows, scrText, Activator.CreateInstance(verseRefType));
                    if (form != null && parts.Length > 1)
                        Call(notesSetFilter, form, Enum.ToObject(notesSetFilter.GetParameters()[0].ParameterType, int.Parse(parts[1])));
                    return null;
                }
                case "progress":
                {
                    ParameterInfo[] ps = progressDisplay.GetParameters();
                    Call(progressDisplay, null, scrText, Enum.ToObject(ps[1].ParameterType, 2), VerseRef(refBook, 1, 1), scroll, null, null, null, null);
                    return null;
                }
                case "projectplan":
                {
                    using (var form = (Form)planEditor.Invoke(new[] { PlanProject(), (object)0 }))
                        form.ShowDialog(main as IWin32Window);
                    return null;
                }
                case "properties":
                    Call(showProperties, main, scrText, parts.Length > 1 ? int.Parse(parts[1]) : 0);
                    return null;
                case "language":
                    Call(showLanguage, main, scrText, null);
                    return null;
                case "quoterules":
                    Call(quoteRules, null, scrText, false, null);
                    return null;
                case "refsettings":
                {
                    object joined = Call(joinedText, scrText, refBook);
                    object form = Call(refDisplay, null, joined ?? scrText, main);
                    if (form != null && parts.Length > 1 && parts[1] == "booknames") SelectTab(form, 1);
                    return null;
                }
                case "numbersettings":
                {
                    using (var form = (Form)numberSettings.Invoke(new[] { scrText }))
                        form.ShowDialog(main as IWin32Window);
                    return null;
                }
            }
            return "not supported";
        }

        /// <summary>The project whose plan the Project plan... window edits, as the menu chooses it: this one when it has
        /// its own ProjectProgress.xml, else its base project (a back translation, a daughter), else this one.</summary>
        private object PlanProject()
        {
            try
            {
                PropertyInfo dir = scrText.GetType().GetProperty("Directory", Inst);
                string d = dir != null ? dir.GetValue(scrText, null) as string : null;
                if (d != null && File.Exists(Path.Combine(d, "ProjectProgress.xml"))) return scrText;
                object settings = scrText.GetType().GetProperty("Settings", Inst).GetValue(scrText, null);
                object info = settings.GetType().GetProperty("TranslationInfo", Inst).GetValue(settings, null);
                object baseText = info.GetType().GetProperty("BaseScrText", Inst).GetValue(info, null);
                if (baseText != null) return baseText;
            }
            catch (Exception) { }
            return scrText;
        }

        /// <summary>Shows a tab of a Paratext settings form (its private tabControl1); nothing if Paratext changed it.</summary>
        private static void SelectTab(object form, int index)
        {
            try
            {
                FieldInfo f = form.GetType().GetField("tabControl1", Inst);
                var tabs = f != null ? f.GetValue(form) as TabControl : null;
                if (tabs != null && index < tabs.TabCount) tabs.SelectedIndex = index;
            }
            catch (Exception) { }
        }

        /// <summary>The other plugin's External.Open(IPluginHost, IProject, string locale, string arg), or null when it
        /// is not installed (not loaded) or is an older version without it. Looked up in its own loaded assembly:
        /// this plugin carries copies of some of their source files, so never by type name alone.</summary>
        internal static MethodInfo PluginOpen(string key)
        {
            string[] names;
            if (!Plugins.TryGetValue(key, out names)) return null;
            try
            {
                Assembly asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == names[0]);
                Type t = asm != null ? asm.GetType(names[1] + ".External") : null;
                MethodInfo m = t != null ? t.GetMethod("Open", BindingFlags.Public | BindingFlags.Static) : null;
                if (m == null) return null;
                ParameterInfo[] ps = m.GetParameters();
                bool ok = ps.Length == 4 && ps[0].ParameterType.Name == "IPluginHost" && ps[1].ParameterType.Name == "IProject"
                    && ps[2].ParameterType == typeof(string) && ps[3].ParameterType == typeof(string) && m.ReturnType == typeof(string);
                return ok ? m : null;
            }
            catch (Exception) { return null; }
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

        private static Type FindType(Assembly asm, string name)
        {
            Type t = asm.GetType(name);
            if (t != null) return t;
            Type[] all;
            try { all = asm.GetTypes(); }
            catch (ReflectionTypeLoadException e) { all = e.Types.Where(x => x != null).ToArray(); }
            string shortName = name.Substring(name.LastIndexOf('.') + 1);
            return all.FirstOrDefault(x => x.Name == shortName);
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
                findNotesWindow = Method(windowCollection, "FindOrCreateNotesWindow", 2, false);
                if (findNotesWindow != null)
                    notesSetFilter = findNotesWindow.ReturnType.GetMethods(Inst).FirstOrDefault(m => m.Name == "SetFilter"
                        && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsEnum
                        && m.GetParameters()[0].ParameterType.Name == "ThreadFactoryFilterType");
                showProperties = mainForm.GetMethods(Inst).FirstOrDefault(m => m.Name == "ShowProjectProperties" && m.GetParameters().Length == 2
                    && m.GetParameters()[1].ParameterType == typeof(int));
                showLanguage = mainForm.GetMethods(Inst).FirstOrDefault(m => m.Name == "DisplayLanguageSettingsTool" && m.GetParameters().Length == 2
                    && m.GetParameters()[1].ParameterType == typeof(string));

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

                Type progress = paratext.GetType("Paratext.ProjectProgress.AssignmentsAndProgressViewsForm");
                progressDisplay = progress != null ? progress.GetMethods(Stat).FirstOrDefault(m => m.Name == "Display" && m.GetParameters().Length == 8
                    && m.GetParameters()[1].ParameterType.IsEnum) : null;
                Type plan = FindType(paratext, "Paratext.ProjectProgress.ProgressPlanEditorForm");
                planEditor = plan != null && typeof(Form).IsAssignableFrom(plan) ? plan.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 2
                    && c.GetParameters()[0].ParameterType.Name == "ScrText" && c.GetParameters()[1].ParameterType == typeof(int)) : null;
                Type quotes = paratext.GetType("Paratext.Checking.QuotationRulesForm");
                quoteRules = quotes != null ? quotes.GetMethods(Stat).FirstOrDefault(m => m.Name == "OpenQuotationRulesForProject" && m.GetParameters().Length == 3
                    && m.GetParameters()[1].ParameterType == typeof(bool)) : null;
                Type refs = paratext.GetType("Paratext.Checking.Reference.ScriptureReferenceSettingsForm");
                refDisplay = refs != null ? refs.GetMethods(Stat).FirstOrDefault(m => m.Name == "DisplayForm" && m.GetParameters().Length == 2
                    && m.GetParameters()[1].ParameterType == typeof(IComponent)) : null;
                Type numbers = paratext.GetType("Paratext.Checking.NumberSettingsForm");
                numberSettings = numbers != null && typeof(Form).IsAssignableFrom(numbers) ? numbers.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 1
                    && c.GetParameters()[0].ParameterType.Name == "ScrText") : null;

                if (terms != null)
                {
                    Type access = terms.GetType("Paratext.Terms.BiblicalTermsAccess");
                    termsCreate = access != null ? Method(access, "CreateToolWindow", 8, true) : null;
                }
                if (checks != null)
                {
                    foreach (string name in InventoryKinds.Values.SelectMany(x => x).Distinct())
                    {
                        Type t = checks.GetType("Paratext.Checks.Checks." + name);
                        if (t != null && t.GetConstructor(Type.EmptyTypes) != null) inventoryChecks[name] = t;
                    }
                }

                if (verseRefType != null)
                {
                    verseRef3 = verseRefType.GetConstructor(new[] { typeof(int), typeof(int), typeof(int) });
                    verseRef4 = verseRefType.GetConstructors().FirstOrDefault(c => c.GetParameters().Length == 4
                        && c.GetParameters()[0].ParameterType == typeof(int) && c.GetParameters()[3].ParameterType.Name == "ScrVers");
                    if (verseRef3 == null) verseRefType = null;
                }
                Type scrTextType = findInventory != null ? findInventory.GetParameters()[0].ParameterType : null;
                if (scrTextType != null)
                {
                    persistChanges = scrTextType.GetMethods(Inst).FirstOrDefault(m => m.Name == "PersistChanges" && m.GetParameters().Length == 1
                        && m.GetParameters()[0].ParameterType == typeof(bool));
                    joinedText = scrTextType.GetMethods(Inst).FirstOrDefault(m => m.Name == "GetJoinedText" && m.GetParameters().Length == 1
                        && m.GetParameters()[0].ParameterType == typeof(int));
                }
            }
            catch (Exception) { }
        }

        /// <summary>For tests (tests\OpenCheck): which targets this Paratext supports, without a project.</summary>
        internal static string Describe()
        {
            Load();
            var lines = new List<string>();
            Action<string, object> add = (n, v) => lines.Add((v != null ? "ok      " : "MISSING ") + n);
            add("MainForm.Current", mainFormCurrent); add("MainForm.Windows", mainFormWindows); add("WindowCollection.GlobalScrollingGroup", scrollGroup);
            add("VerseRef(int,int,int)", verseRef3); add("VerseRef(int,int,int,ScrVers)", verseRef4);
            add("WordListForm.Display", wordlistDisplay); add("BiblicalTermsAccess.CreateToolWindow", termsCreate);
            add("ParallelPassagesTool.Display", parallelDisplay); add("BasicChecks.GetCheck", getCheck);
            add("ParatextRunBasicChecks.Run(BookSet)", runChecks); add("BookSet(int)", bookSetType);
            add("WindowCollection.FindOrCreateTextWindow", findTextWindow); add("WindowCollection.FindOrCreateListWindow", findListWindow);
            add("WindowCollection.FindOrCreateInventoryForm", findInventory);
            foreach (string name in InventoryKinds.Values.SelectMany(x => x).Distinct())
                add(name + "()", inventoryChecks.ContainsKey(name) ? inventoryChecks[name] : null);
            add("WindowCollection.FindOrCreateNotesWindow", findNotesWindow); add("CommentListForm.SetFilter(ThreadFactoryFilterType)", notesSetFilter);
            add("AssignmentsAndProgressViewsForm.Display", progressDisplay); add("ProgressPlanEditorForm(ScrText,int)", planEditor);
            add("MainForm.ShowProjectProperties(ScrText,int)", showProperties); add("MainForm.DisplayLanguageSettingsTool(ScrText,string)", showLanguage);
            add("QuotationRulesForm.OpenQuotationRulesForProject", quoteRules); add("ScriptureReferenceSettingsForm.DisplayForm", refDisplay);
            add("NumberSettingsForm(ScrText)", numberSettings); add("ScrText.PersistChanges(bool)", persistChanges); add("ScrText.GetJoinedText(int)", joinedText);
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
            if (refDisplay != null) add("ScriptureReferenceSettingsForm.tabControl1", refDisplay.DeclaringType.GetField("tabControl1", Inst));
            // The enum values used: their names, to check the numbers.
            Action<string, Type, int[]> names = (n, t, vals) => { if (t != null && t.IsEnum) lines.Add("        " + n + ": " + string.Join(", ", vals.Select(v => v + "=" + Enum.GetName(t, v)).ToArray())); };
            if (wordlistDisplay != null) names("InitialFilterOption", wordlistDisplay.GetParameters()[4].ParameterType, new[] { 0, 2, 3 });
            MethodInfo upd = termsCreate != null ? FindMethod(termsCreate.ReturnType, "UpdateFilter", 3) : null;
            if (upd != null) names("TermsFactoryFilterType", upd.GetParameters()[0].ParameterType, new[] { 1 });
            MethodInfo sf = parallelDisplay != null ? FindMethod(parallelDisplay.ReturnType, "SetFilter", 3) : null;
            if (sf != null) names("PassageFilterType", sf.GetParameters()[0].ParameterType, new[] { 1, 2 });
            FieldInfo fad = findInventory != null ? findInventory.ReturnType.GetField("filterAdapter", Inst) : null;
            MethodInfo gff = fad != null ? fad.FieldType.GetMethods(Inst).FirstOrDefault(m => m.Name == "GetFactoryFilter" && m.GetParameters().Length == 1) : null;
            if (gff != null) names("InventoryItemFactoryFilterType", gff.GetParameters()[0].ParameterType, new[] { 2, 3 });
            if (notesSetFilter != null) names("ThreadFactoryFilterType", notesSetFilter.GetParameters()[0].ParameterType, new[] { 4, 5 });
            if (progressDisplay != null) names("ProgressViewType", progressDisplay.GetParameters()[1].ParameterType, new[] { 2 });
            return string.Join(Environment.NewLine, lines.ToArray());
        }

        private static MethodInfo Method(Type t, string name, int args, bool isStatic)
        {
            return t.GetMethods(isStatic ? Stat : Inst).FirstOrDefault(m => m.Name == name && m.GetParameters().Length == args);
        }
    }
}
