using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using PublicationReadiness;

namespace PublicationReadinessTests
{
    /// <summary>
    /// PR_PTDATA=1 (1.12): the test host sets up the installed ParatextData (PR_PTDATA_DIR, else C:\Program Files\
    /// Paratext 9) on the folder above the project, as BT Reapproval's test host does, so ParatextTerms counts the
    /// missing renderings with Paratext's own matcher, exactly as in the plugin. ParatextData may write into that
    /// folder: use it on scratch copies only. The factory term lists are found from the exe's folder
    /// (BiblicalTermsInfo.dataPath), so it is pointed at the Paratext folder.
    /// </summary>
    public static class PtData
    {
        private static string root;
        private static Assembly data;
        private static string problem;

        public static bool Wanted { get { return Environment.GetEnvironmentVariable("PR_PTDATA") == "1"; } }

        private static string ParatextDir
        {
            get
            {
                // Its own variable: PR_PARATEXT is the (fake) Paratext folder of step 13's plugins in the UI test.
                string env = Environment.GetEnvironmentVariable("PR_PTDATA_DIR");
                return !string.IsNullOrEmpty(env) ? env : @"C:\Program Files\Paratext 9";
            }
        }

        /// <summary>Called first thing in Main: Paratext's assemblies are found in its folder.</summary>
        public static void HookResolve()
        {
            if (!Wanted) return;
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string p = Path.Combine(ParatextDir, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
        }

        /// <summary>The ScrText of the project folder; null + why when it cannot be had.</summary>
        public static object ScrTextOf(string projectDir, out string why)
        {
            why = null;
            string parent = Path.GetDirectoryName(Path.GetFullPath(projectDir).TrimEnd('\\'));
            try
            {
                if (data == null && problem == null)
                {
                    root = parent;
                    data = Assembly.LoadFrom(Path.Combine(ParatextDir, "ParatextData.dll"));
                    data.GetType("Paratext.Data.ParatextInfo", true).GetProperty("BaseFolder").SetValue(null, ParatextDir, null);
                    Type info = data.GetType("Paratext.Data.Terms.BiblicalTermsInfo", true);
                    const BindingFlags sf = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                    info.GetField("dataPath", sf).SetValue(null, ParatextDir.TrimEnd('\\') + "\\");
                    info.GetField("factoryFullListPath", sf).SetValue(null, Path.Combine(Path.Combine(ParatextDir, "Terms"), "Lists"));
                    data.GetType("Paratext.Data.ParatextData", true)
                        .GetMethod("Initialize", new[] { typeof(string), typeof(bool) }).Invoke(null, new object[] { root, false });
                }
            }
            catch (Exception ex)
            {
                problem = "ParatextData: " + (ex.InnerException ?? ex).Message;
            }
            if (problem != null) { why = problem; return null; }
            if (!string.Equals(root, parent, StringComparison.OrdinalIgnoreCase))
            {
                why = "ParatextData is set up on " + root + ", not " + parent;
                return null;
            }
            Type coll = data.GetType("Paratext.Data.ScrTextCollection", true);
            object scr = coll.GetMethod("Find", new[] { typeof(string), typeof(bool), typeof(bool) })
                .Invoke(null, new object[] { Path.GetFileName(Path.GetFullPath(projectDir).TrimEnd('\\')), false, false });
            if (scr == null) why = "ScrTextCollection.Find";
            return scr;
        }
    }
}
