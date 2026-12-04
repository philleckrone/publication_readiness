using System;
using System.IO;
using System.Reflection;

namespace PublicationReadiness
{
    /// <summary>
    /// Checks "Open in Paratext" (ParatextOpen.cs, linked) against an installed Paratext 9 without starting it:
    /// loads its assemblies, then prints every member ParatextOpen looks up (ok / MISSING) and the enum values used.
    ///   OpenCheck.exe [PARATEXT_DIR] [--plugins DLL;DLL...]   (default C:\Program Files\Paratext 9); exit code = number missing.
    /// With --plugins the given plugin dlls are loaded first and each plugin key's External.Open is looked up as
    /// Publication Readiness does it (1.14, the double-click on a finding).
    /// The windows themselves can only be opened inside Paratext.
    /// </summary>
    public static class OpenCheckProgram
    {
        public static int Main(string[] args)
        {
            string dir = @"C:\Program Files\Paratext 9";
            string plugins = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--plugins" && i + 1 < args.Length) plugins = args[++i];
                else dir = args[i];
            }
            AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
            {
                string p = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
            foreach (string f in new[] { "ParatextData.dll", "ParatextBase.dll", "ParatextChecks.dll", "BiblicalTerms.dll", "Paratext.exe" })
                Assembly.LoadFrom(Path.Combine(dir, f));
            string report = ParatextOpen.Describe() + "\n" + ParatextProgress.Describe() + "\n" + ParatextTerms.Describe();
            if (plugins != null)
            {
                foreach (string f in plugins.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    Assembly.LoadFrom(f);
                foreach (string key in ParatextOpen.Plugins.Keys)
                    report += "\n" + (ParatextOpen.PluginOpen(key) != null ? "ok      " : "MISSING ") + "plugin:" + key + " External.Open";
            }
            Console.WriteLine(report);
            int missing = 0;
            foreach (string l in report.Split('\n')) if (l.StartsWith("MISSING")) missing++;
            Console.WriteLine(missing + " missing");
            return missing;
        }
    }
}
