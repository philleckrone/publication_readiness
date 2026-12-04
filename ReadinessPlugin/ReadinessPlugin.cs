using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using System.Xml;
using Paratext.PluginInterfaces;

namespace PublicationReadiness
{
    /// <summary>
    /// Paratext plugin that adds Tools > Publication Readiness...: one view of how ready the project
    /// is for publication, following the order of the workshop checklist. It only reads the project.
    /// </summary>
    public class ReadinessPlugin : IParatextStandalonePlugin
    {
        public const string PluginName = "Publication Readiness";
        public const string PublisherName = "Phil Leckrone (SIL)";

        private const string DefaultProjectsDir = @"C:\My Paratext 9 Projects";

        /// <summary>The open window of each project (by project ID): a second click brings it to the front.</summary>
        private static readonly Dictionary<string, ReadinessForm> OpenWindows = new Dictionary<string, ReadinessForm>();

        private IPluginHost host;

        public ReadinessPlugin()
        {
        }

        public ReadinessPlugin(IPluginHost host)
        {
            this.host = host;
        }

        public string Name { get { return PluginName; } }
        public Version Version { get { return new Version(Strings.ToolVersion); } }
        public string VersionString { get { return Strings.ToolVersion; } }
        public string Publisher { get { return PublisherName; } }

        public IEnumerable<PluginMenuEntry> PluginMenuEntries
        {
            get
            {
                var entry = new PluginMenuEntry(Strings.For("en")["MenuText"], OnMenuClicked, PluginMenuLocation.ScrTextTools);
                entry.LocalizedTextNeeded += LocalizeMenuText;
                yield return entry;
            }
        }

        internal static string LocalizeMenuText(string defaultText, string locale)
        {
            Strings s = Strings.For(locale);
            return s.Language != "en" ? s["MenuText"] : null;
        }

        public string GetDescription(string locale)
        {
            return Strings.For(locale)["Description"];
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
                IProject project = state != null ? state.Project : null;
                if (project == null || project.IsResource)
                {
                    MessageBox.Show(s["W_OpenProjectFirst"], s["ToolName"], MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (Scanner.ParatextFolder == null)
                {
                    // PluginInterfaces.dll lives in Paratext's own folder (Terms\Lists, ParallelPassages).
                    try { Scanner.ParatextFolder = Path.GetDirectoryName(typeof(IProject).Assembly.Location); }
                    catch (Exception) { }
                }
                string id = project.ID ?? project.ShortName;
                ReadinessForm open;
                if (OpenWindows.TryGetValue(id, out open) && !open.IsDisposed)
                {
                    if (open.WindowState == FormWindowState.Minimized) open.WindowState = FormWindowState.Normal;
                    open.Activate();
                    open.StartScan();   // opening the tool again shows the project as it is now
                    return;
                }
                var form = new ReadinessForm(new ParatextSource(host, project), s, GuideAction(s));
                try { form.Opener = new ParatextOpen(host, project, UiLocale(host)); }
                catch (Exception) { }   // "Open in Paratext" is optional: without it the window works as before
                OpenWindows[id] = form;
                form.FormClosed += delegate
                {
                    OpenWindows.Remove(id);
                    form.Dispose();
                };
                form.Show();
            }
            catch (Exception ex)
            {
                try { if (host != null) host.Log(this, ex.ToString()); }
                catch (Exception) { }
                MessageBox.Show(s.F("W_Error", ex.Message), s["ToolName"], MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>Shows the embedded user guide in the language of the window, or null when there is none.</summary>
        internal static Action GuideAction(Strings s)
        {
            string suffix = s.Language == "es" ? "_sp" : s.Language == "fr" ? "_fr" : "";
            string name = "PublicationReadiness.UserGuide" + suffix + ".rtf";
            Assembly asm = typeof(ReadinessPlugin).Assembly;
            if (asm.GetManifestResourceInfo(name) == null) name = "PublicationReadiness.UserGuide.rtf";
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
                    PhilsShared.RtfViewer.Open(Form.ActiveForm, path, s["W_Help"] + " - " + s["ToolName"],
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
