using System;
using System.IO;
using System.Reflection;

namespace PublicationReadiness
{
    /// <summary>
    /// Checks "Open in Paratext" (ParatextOpen.cs, linked) against an installed Paratext 9 without starting it:
    /// loads its assemblies, then prints every member ParatextOpen looks up (ok / MISSING) and the enum values used.
    ///   OpenCheck.exe [PARATEXT_DIR]   (default C:\Program Files\Paratext 9); exit code = number missing.
    /// The windows themselves can only be opened inside Paratext.
    /// </summary>
    public static class OpenCheckProgram
    {
        public static int Main(string[] args)
        {
            string dir = args.Length > 0 ? args[0] : @"C:\Program Files\Paratext 9";
            AppDomain.CurrentDomain.AssemblyResolve += (o, e) =>
            {
                string p = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
                return File.Exists(p) ? Assembly.LoadFrom(p) : null;
            };
            foreach (string f in new[] { "ParatextData.dll", "ParatextBase.dll", "ParatextChecks.dll", "BiblicalTerms.dll", "Paratext.exe" })
                Assembly.LoadFrom(Path.Combine(dir, f));
            string report = ParatextOpen.Describe();
            Console.WriteLine(report);
            int missing = 0;
            foreach (string l in report.Split('\n')) if (l.StartsWith("MISSING")) missing++;
            Console.WriteLine(missing + " missing");
            return missing;
        }
    }
}
