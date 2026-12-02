using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ProjectSettings;
using PcChecks = ProjectChecker.Checks;
using PcModels = ProjectChecker.Models;

namespace PublicationReadiness
{
    /// <summary>One of Phil's Paratext plugins: its folder and file under Paratext's plugins folder.</summary>
    public sealed class PhilPlugin
    {
        public readonly string Folder, File, En, Es, Fr;

        public PhilPlugin(string folder, string file, string en, string es, string fr)
        {
            Folder = folder; File = file; En = en; Es = es; Fr = fr;
        }

        public string Name(string lang)
        {
            return lang == "es" ? Es : lang == "fr" ? Fr : En;
        }
    }

    public static partial class Scanner
    {
        // ------------------------------------------------------------------ 12. Phil's tools

        /// <summary>
        /// Phil's plugins, as Install_Phils_tools.exe (tools\plugin_installer\make_installers.py TOOLS) and
        /// Install_Style_Guides.exe install them: plugins\Folder\File. Names as in plugin_list_text.py.
        /// </summary>
        public static readonly PhilPlugin[] PhilPlugins =
        {
            new PhilPlugin("ParallelPassagesEditor", "ParallelPassagesEditorPlugin.ptxplg", "Parallel Passages Editor", "Editor de pasajes paralelos", "\u00C9diteur de passages parall\u00E8les"),
            new PhilPlugin("AutoCorrectEditor", "AutoCorrectEditorPlugin.ptxplg", "AutoCorrect Editor", "Editor de autocorrecci\u00F3n", "\u00C9diteur de correction automatique"),
            new PhilPlugin("CustomVrsEditor", "CustomVrsEditorPlugin.ptxplg", "Custom Versification Editor", "Editor de versificaci\u00F3n personalizada", "\u00C9diteur de versification personnalis\u00E9e"),
            new PhilPlugin("CustomStyEditor", "CustomStyEditorPlugin.ptxplg", "Custom Stylesheet Editor", "Editor de hoja de estilos personalizada", "\u00C9diteur de feuille de style personnalis\u00E9e"),
            new PhilPlugin("NumberedMarkers", "NumberedMarkersPlugin.ptxplg", "Numbered Markers", "Marcadores numerados", "Marqueurs num\u00E9rot\u00E9s"),
            new PhilPlugin("MarkerSpaces", "MarkerSpacesPlugin.ptxplg", "Marker Spaces", "Espacios de marcadores", "Espaces autour des marqueurs"),
            new PhilPlugin("NumberedBookTitles", "NumberedBookTitlesPlugin.ptxplg", "Numbered Book Titles", "T\u00EDtulos de libros numerados", "Titres des livres num\u00E9rot\u00E9s"),
            new PhilPlugin("SpecialFeatures", "SpecialFeaturesPlugin.ptxplg", "Special Features", "Rasgos especiales", "Mises en forme sp\u00E9ciales"),
            new PhilPlugin("ProjectSettings", "ProjectSettingsPlugin.ptxplg", "Project Settings Report", "Informe de la configuraci\u00F3n del proyecto", "Rapport des param\u00E8tres du projet"),
            new PhilPlugin("SendNotes", "SendNotesPlugin.ptxplg", "Send Notes to Project", "Enviar notas a un proyecto", "Envoyer des notes \u00E0 un projet"),
            new PhilPlugin("BulkNotes", "BulkNotesPlugin.ptxplg", "Bulk Note Editing (experimental)", "Edici\u00F3n de notas en lote (experimental)", "Modification de notes en lot (exp\u00E9rimental)"),
            new PhilPlugin("PhilsChecks", "PhilsChecksPlugin.ptxplg", "Phils Custom (cms) Checks", "Verificaciones personalizadas (cms) de Phil", "V\u00E9rifications personnalis\u00E9es (cms) de Phil"),
            new PhilPlugin("BTReapproval", "BTReapprovalPlugin.ptxplg", "Back Translation Reapproval", "Reaprobaci\u00F3n de la traducci\u00F3n inversa", "R\u00E9approbation de la traduction inverse"),
            new PhilPlugin("PublicationReadiness", "PublicationReadinessPlugin.ptxplg", "Publication Readiness", "Preparaci\u00F3n para la publicaci\u00F3n", "Pr\u00E9paration \u00E0 la publication"),
            new PhilPlugin("PublicationReadinessProjects", "PublicationReadinessProjectsPlugin.ptxplg", "Publication Readiness (several projects)", "Preparaci\u00F3n para la publicaci\u00F3n (varios proyectos)", "Pr\u00E9paration \u00E0 la publication (plusieurs projets)"),
            new PhilPlugin("StyleGuide", "StyleGuidePlugin.ptxplg", "Style Guide", "Style Guide (Gu\u00EDa de estilo)", "Style Guide (Guide de style)"),
        };

        /// <summary>The report checks of Phils Custom (cms) Checks that Project Checker has in C#, in its order.
        /// Marker spaces is left out (step 9 reports it with the Marker Spaces plugin's options); the colon
        /// check is not part of Phils Custom (cms) Checks.</summary>
        public static readonly string[] PhilsCheckIds =
            { "toc", "titles", "sections", "qerrors", "nested", "footnotes", "figures", "capverse", "midcap", "quotes", "shortv1", "refnomark" };

        /// <summary>Checks whose findings are a list to look through, not problems.</summary>
        private static readonly HashSet<string> ListChecks = new HashSet<string> { "footnotes", "figures" };

        /// <summary>Whether a plugin is installed in this Paratext (null folder = not known: none).</summary>
        public static bool IsInstalled(string paratextFolder, PhilPlugin p)
        {
            if (string.IsNullOrEmpty(paratextFolder)) return false;
            try { return File.Exists(Path.Combine(Path.Combine(Path.Combine(paratextFolder, "plugins"), p.Folder), p.File)); }
            catch (Exception) { return false; }
        }

        private static int PhilsSection(ProjectData d, Strings s, Section sec)
        {
            string pt = FindParatextFolder();
            List<PhilPlugin> installed = PhilPlugins.Where(p => IsInstalled(pt, p)).ToList();
            Finding inst = installed.Count > 0
                ? sec.Add("installed", Level.Info, s.F("Ph_Installed", installed.Count, string.Join(", ", installed.Select(p => p.Name(s.Language)).ToArray())))
                : sec.Add("installed", Level.Info, s["Ph_None"]);
            inst.Value = installed.Count + " / " + PhilPlugins.Length;

            if (installed.Any(p => p.Folder == "ProjectSettings")) SettingsReportProblems(d, s, sec);
            else Val(sec, sec.Add("psrmissing", Level.Info, s["Ph_PsrMissing"]).Id, s["Ph_NotInstalledValue"]);

            if (!installed.Any(p => p.Folder == "PhilsChecks"))
            {
                Val(sec, sec.Add("cmsmissing", Level.Info, s["Ph_CmsMissing"]).Id, s["Ph_NotInstalledValue"]);
                return 0;
            }
            RunPhilsChecks(d, s, sec);
            sec.Add("spaces", Level.Info, s["Ph_SpacesElsewhere"]);
            sec.Add("notrun", Level.Info, s["Ph_NotRun"]);
            return 0;
        }

        /// <summary>Runs Project Checker's C# versions of the checks on the chosen books, with the options saved in the project.</summary>
        internal static void RunPhilsChecks(ProjectData d, Strings s, Section sec)
        {
            ProjectChecker.App.CurrentCulture = s.Language;
            PcModels.ProjectData project = ProjectChecker.Services.ProjectLoader.Load(d.Dir);
            List<PcModels.BookFile> books = project.Books.Where(b => d.Texts.ContainsKey(b.BookNum)).OrderBy(b => b.BookNum).ToList();
            var text = new ProjectChecker.Services.ProjectTextCache(project);
            foreach (string id in PhilsCheckIds)
            {
                string name = ProjectChecker.App.GetStr("Check_" + id + "_Name");
                if (d.Progress != null) d.Progress(s.F("Ph_Running", name));
                string fid = "cms-" + id;
                try
                {
                    PcChecks.ICheck check = PcChecks.CheckRegistry.Create(id);
                    var options = PcModels.CheckOptions.Defaults(check.Options);
                    foreach (PcModels.OptionDef o in check.Options)
                    {
                        // Paratext keeps each check's options as project settings named after the option
                        // (what the CMS runner passes to the script); empty = the .cms default.
                        string v = d.Setting(o.Name);
                        if (!string.IsNullOrEmpty(v) && v != "NullValue") options[o.Name] = v;
                    }
                    var ctx = new PcChecks.CheckContext
                    {
                        Project = project, Books = books, Options = options,
                        Cancel = System.Threading.CancellationToken.None, Text = text,
                    };
                    PcModels.CheckResult r = check.Run(ctx);
                    if (!string.IsNullOrEmpty(r.Error)) throw new Exception(r.Error);
                    bool list = ListChecks.Contains(id);
                    List<PcModels.Finding> found = r.Findings.Where(f => (list || IsPhilsIssue(id, f))
                        && (!f.InResultsList || d.Choice.IncludesChapter(f.BookNum, f.Chapter))).ToList();
                    Finding fd;
                    if (list) fd = sec.Add(fid, Level.Info, s.F("Ph_Listed", name, found.Count), found.Count);
                    else if (found.Count > 0)
                    {
                        fd = sec.Add(fid, Level.Warn, s.F("Ph_Found", name, found.Count), found.Count);
                        fd.Action = s.F("Act_PhCheck", name);
                    }
                    else fd = sec.Add(fid, Level.Ok, s.F("Ph_Clean", name), 0);
                    AddPlaces(fd, found.Select(PlaceOf));
                }
                catch (Exception e)
                {
                    sec.Add(fid, Level.Warn, s.F("Ph_Failed", name, e.Message));
                }
            }
        }

        /// <summary>
        /// The Project Settings Report's problem rows that the other steps do not already give (step 3 has the
        /// disapproved characters and punctuation found): "Valid characters not in the language settings",
        /// the letters of ValidCharacters used in the text but missing from the language settings' list
        /// (sil:simple), as ProjectSettings.LdmlFile.LettersNotInList works them out.
        /// </summary>
        private static void SettingsReportProblems(ProjectData d, Strings s, Section sec)
        {
            if (d.Language == null) { sec.Add("psrletters", Level.Info, s["Ph_PsrNoLdml"]); return; }
            string simple = ProjectSettings.SettingsFile.ValueOf(d.Language, "sil:simple");
            // Like the report: no letter list in the language settings = no row.
            if (string.IsNullOrEmpty(simple)) { sec.Add("psrletters", Level.Info, s["Ph_PsrNoList"]); return; }
            List<string> missing = ProjectSettings.LdmlFile.LettersNotInList(d.Setting("ValidCharacters"), simple);
            // Counted exactly as the report counts them (Project Settings' CharacterUsage over the publishable
            // text: a combination only on character boundaries).
            var usage = new ProjectSettings.CharacterUsage(d.TokenBooks ?? new List<List<TextTok>>());
            var places = new List<Place>();
            int total = 0;
            foreach (string m in missing)
            {
                int n = usage.Count(m);
                if (n == 0) continue;
                total++;
                Place first;
                if (d.CharsFirst == null || !d.CharsFirst.TryGetValue(m, out first)) first = FirstPlace(d, m);
                places.Add(first == null ? new Place(0, 0, 0, s.F("Inv_Times", m, n)) : new Place(first.Book, first.Chapter, first.Verse, s.F("Inv_Times", m, n)));
            }
            if (total == 0) sec.Add("psrletters", Level.Ok, s["Ph_PsrLettersOk"], 0);
            else
            {
                Finding f = sec.Add("psrletters", Level.Warn, s.F("Ph_PsrLetters", total), total);
                f.Action = s["Ph_PsrLettersAct"];
                AddPlaces(f, places);
            }
        }

        /// <summary>A letter combination's first place in the chosen books (for go-to), or null.</summary>
        private static Place FirstPlace(ProjectData d, string item)
        {
            foreach (int b in d.Texts.Keys.OrderBy(x => x))
                foreach (Segment seg in d.Texts[b].Segments)
                    if (seg.Text.Normalize(NormalizationForm.FormC).IndexOf(item, StringComparison.Ordinal) >= 0)
                        return new Place(b, seg.Chapter, seg.Verse, item);
            return null;
        }

        /// <summary>Which findings of a check are things to look at (the rest are rows of its report).</summary>
        private static bool IsPhilsIssue(string id, PcModels.Finding f)
        {
            if (id == "titles") return f.Category == "missing";
            // Report of Section heads lists every heading; the ones to check carry a [tag].
            if (id == "sections") return f.Category == "heading" && (f.Message ?? "").Contains("  [");
            return true;
        }

        private static Place PlaceOf(PcModels.Finding f)
        {
            int verse = 0;
            Match m = Regex.Match(f.Verse ?? "", @"^\d+");
            if (m.Success) int.TryParse(m.Value, out verse);
            string msg = Collapse(f.DisplayMessage);
            string txt = Collapse(f.Text);
            string shown = msg.Length == 0 ? txt : txt.Length == 0 || msg.Contains(txt) ? msg : msg + "  \u00AB" + txt + "\u00BB";
            if (shown.Length > 160) shown = shown.Substring(0, 157) + "...";
            return new Place(f.BookNum, f.InResultsList ? f.Chapter : 1, f.InResultsList ? verse : 0, shown);
        }

        private static string Collapse(string t)
        {
            return Regex.Replace(t ?? "", @"\s+", " ").Trim();
        }
    }
}
