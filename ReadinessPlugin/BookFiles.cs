using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PublicationReadiness
{
    /// <summary>
    /// The book files of a project folder, found as Paratext names them (Settings.xml
    /// FileNamePrePart/FileNamePostPart, a file starting with \id and its code in the name) and read
    /// in the project's &lt;Encoding&gt;. The text is exactly what Paratext stored, which the
    /// CheckingStatus.xml checksums are made from. Paratext-free; never writes.
    /// </summary>
    public sealed class BookFiles
    {
        private readonly Encoding encoding = new UTF8Encoding(false);
        private readonly Dictionary<int, string> files = new Dictionary<int, string>();

        public BookFiles(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            string pre = "", post = ".SFM";
            string settings = Path.Combine(folder, "Settings.xml");
            if (File.Exists(settings))
            {
                string xml = File.ReadAllText(settings);
                Match enc = Regex.Match(xml, @"<Encoding>(\d+)</Encoding>");
                if (enc.Success && enc.Groups[1].Value != "65001")
                {
                    try { encoding = Encoding.GetEncoding(int.Parse(enc.Groups[1].Value)); }
                    catch (Exception) { }
                }
                Match mp = Regex.Match(xml, @"<FileNamePrePart>([^<]*)</FileNamePrePart>");
                Match mq = Regex.Match(xml, @"<FileNamePostPart>([^<]*)</FileNamePostPart>");
                if (mp.Success) pre = mp.Groups[1].Value;
                if (mq.Success && mq.Groups[1].Value.Length > 0) post = mq.Groups[1].Value;
            }
            foreach (string path in Directory.GetFiles(folder))
            {
                string fn = Path.GetFileName(path);
                if (!fn.StartsWith(pre, StringComparison.OrdinalIgnoreCase) || !fn.EndsWith(post, StringComparison.OrdinalIgnoreCase)) continue;
                string first;
                try { first = File.ReadLines(path, encoding).FirstOrDefault() ?? ""; }
                catch (Exception) { continue; }
                Match m = Regex.Match(first, @"^\uFEFF?\\id\s+(\w{3})");
                if (!m.Success) continue;
                string code = m.Groups[1].Value.ToUpperInvariant();
                int number = Books.Number(code);
                if (number == 0) continue;
                // Skip strays such as a RegExBackup1.sfm that also starts with \id GEN.
                if (Path.GetFileNameWithoutExtension(path).ToUpperInvariant().IndexOf(code, StringComparison.Ordinal) < 0) continue;
                files[number] = path;
            }
        }

        public IList<int> Numbers
        {
            get { return files.Keys.OrderBy(n => n).ToList(); }
        }

        public bool Has(int bookNum)
        {
            return files.ContainsKey(bookNum);
        }

        /// <summary>The book's text, or null.</summary>
        public string Read(int bookNum)
        {
            string path;
            return files.TryGetValue(bookNum, out path) ? File.ReadAllText(path, encoding) : null;
        }
    }
}
