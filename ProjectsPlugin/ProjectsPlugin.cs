using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Paratext.PluginInterfaces;

namespace PublicationReadiness
{
    /// <summary>
    /// Paratext plugin that adds Tools > Publication Readiness (several projects)...: the checks of
    /// Publication Readiness run on several ticked projects, written to one spreadsheet with a column
    /// per project. It only reads the projects.
    /// </summary>
    public class ProjectsPlugin : IParatextStandalonePlugin
    {
        public const string PluginName = "Publication Readiness (several projects)";
        public const string PublisherName = "Phil Leckrone (SIL)";

        private static ProjectsForm openWindow;
        private IPluginHost host;

        public ProjectsPlugin()
        {
        }

        public ProjectsPlugin(IPluginHost host)
        {
            this.host = host;
        }

        public string Name { get { return PluginName; } }
        public Version Version { get { return new Version(Strings.ProjectsToolVersion); } }
        public string VersionString { get { return Strings.ProjectsToolVersion; } }
        public string Publisher { get { return PublisherName; } }

        public IEnumerable<PluginMenuEntry> PluginMenuEntries
        {
            get
            {
                var entry = new PluginMenuEntry(Strings.For("en")["M_MenuText"], OnMenuClicked, PluginMenuLocation.ScrTextTools);
                entry.LocalizedTextNeeded += delegate(string defaultText, string locale)
                {
                    Strings s = Strings.For(locale);
                    return s.Language != "en" ? s["M_MenuText"] : null;
                };
                yield return entry;
            }
        }

        public string GetDescription(string locale)
        {
            return Strings.For(locale)["M_Description"];
        }

        public IDataFileMerger GetMerger(IPluginHost pluginHost, string dataIdentifier)
        {
            return null;   // the plugin keeps no project data
        }

        private void OnMenuClicked(IPluginHost pluginHost, IParatextChildState state)
        {
            if (host == null) host = pluginHost;
            Strings s = Strings.For(UiLocale(host));
            try
            {
                if (openWindow != null && !openWindow.IsDisposed)
                {
                    if (openWindow.WindowState == FormWindowState.Minimized) openWindow.WindowState = FormWindowState.Normal;
                    openWindow.Activate();
                    return;
                }
                if (Scanner.ParatextFolder == null)
                {
                    try { Scanner.ParatextFolder = Path.GetDirectoryName(typeof(IProject).Assembly.Location); }
                    catch (Exception) { }
                }
                var entries = new List<ProjectEntry>();
                foreach (IProject p in host.GetAllProjects())
                {
                    if (p == null || p.IsResource) continue;
                    IProject project = p;
                    entries.Add(new ProjectEntry
                    {
                        Id = project.ID ?? project.ShortName,
                        ShortName = project.ShortName,
                        LongName = project.LongName,
                        Open = () => new ParatextSource(host, project),
                    });
                }
                entries = entries.OrderBy(e => e.ShortName, StringComparer.OrdinalIgnoreCase).ToList();
                string activeId = state != null && state.Project != null ? (state.Project.ID ?? state.Project.ShortName) : null;
                string settings = Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ParatextPublicationReadiness"), "projects.txt");
                openWindow = new ProjectsForm(entries, activeId, s, settings, GuideAction(s));
                openWindow.FormClosed += delegate
                {
                    openWindow.Dispose();
                    openWindow = null;
                };
                openWindow.Show();
            }
            catch (Exception ex)
            {
                try { if (host != null) host.Log(this, ex.ToString()); }
                catch (Exception) { }
                MessageBox.Show(s.F("W_Error", ex.Message), s["M_Title"], MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>Shows the embedded user guide in the window's language, or null when there is none.</summary>
        private static Action GuideAction(Strings s)
        {
            string suffix = s.Language == "es" ? "_sp" : s.Language == "fr" ? "_fr" : "";
            Assembly asm = typeof(ProjectsPlugin).Assembly;
            string name = "PublicationReadiness.ProjectsGuide" + suffix + ".rtf";
            if (asm.GetManifestResourceInfo(name) == null) name = "PublicationReadiness.ProjectsGuide.rtf";
            if (asm.GetManifestResourceInfo(name) == null) return null;
            string resource = name;
            return delegate
            {
                try
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PublicationReadiness");
                    Directory.CreateDirectory(folder);
                    string path = Path.Combine(folder, resource.Substring("PublicationReadiness.".Length));
                    byte[] bytes;
                    using (Stream st = asm.GetManifestResourceStream(resource))
                    using (var ms = new MemoryStream())
                    {
                        st.CopyTo(ms);
                        bytes = ms.ToArray();
                    }
                    if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(bytes)) File.WriteAllBytes(path, bytes);
                    PhilsShared.RtfViewer.Open(Form.ActiveForm, path, s["W_Help"] + " - " + s["M_Title"],
                        new PhilsShared.RtfViewer.Texts { OpenElsewhere = s["W_OpenElsewhere"], Close = s["W_Close"], CannotOpenElsewhere = s["W_CannotOpenElsewhere"] });
                }
                catch (Exception) { }
            };
        }

        private static string UiLocale(IPluginHost pluginHost)
        {
            try
            {
                if (pluginHost != null && pluginHost.UserSettings != null)
                    return pluginHost.UserSettings.UiLocale;
            }
            catch (Exception) { }
            return null;
        }
    }
}
