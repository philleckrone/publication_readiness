using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml;

namespace ProjectChecker
{
    /// <summary>
    /// Stands in for Project Checker's WPF App class, whose checks are linked into Publication Readiness
    /// (the "Phil's tools" section). Only the two members the checks use: the culture and GetStr, which
    /// reads Project Checker's own Strings.xx.xaml (embedded here as ProjectChecker.Strings.xx.xaml).
    /// English fills in what a language lacks; an unknown key gives the key itself, as in the app.
    /// </summary>
    public static class App
    {
        public static string CurrentCulture = "en";

        private static readonly Dictionary<string, Dictionary<string, string>> Tables = new Dictionary<string, Dictionary<string, string>>();

        public static string GetStr(string key)
        {
            string v;
            if (Table(CurrentCulture).TryGetValue(key, out v)) return v;
            if (Table("en").TryGetValue(key, out v)) return v;
            return key;
        }

        private static Dictionary<string, string> Table(string culture)
        {
            lock (Tables)
            {
                Dictionary<string, string> t;
                if (Tables.TryGetValue(culture ?? "en", out t)) return t;
                t = new Dictionary<string, string>(StringComparer.Ordinal);
                try
                {
                    Assembly a = typeof(App).Assembly;
                    using (Stream st = a.GetManifestResourceStream("ProjectChecker.Strings." + culture + ".xaml"))
                    {
                        if (st != null)
                        {
                            var doc = new XmlDocument();
                            doc.Load(st);
                            foreach (XmlNode n in doc.GetElementsByTagName("String", "clr-namespace:System;assembly=mscorlib"))
                            {
                                var e = n as XmlElement;
                                string k = e != null ? e.GetAttribute("Key", "http://schemas.microsoft.com/winfx/2006/xaml") : "";
                                if (k.Length > 0) t[k] = e.InnerText;
                            }
                        }
                    }
                }
                catch (Exception) { }
                Tables[culture ?? "en"] = t;
                return t;
            }
        }
    }
}
