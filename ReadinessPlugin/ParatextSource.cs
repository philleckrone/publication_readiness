using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using Microsoft.Win32;
using Paratext.PluginInterfaces;

namespace PublicationReadiness
{
    /// <summary>
    /// Finds a project's folder, as the AutoCorrect plugin does: Settings_Directory under
    /// SOFTWARE\Paratext\8 (both registry views, then the current user), then the subfolder with the
    /// project's short name when its Settings.xml Guid matches, else the subfolder whose Guid matches.
    /// Shared by the one-project and the several-projects plugins.
    /// </summary>
    internal static class ProjectFolders
    {
        private const string DefaultProjectsDir = @"C:\My Paratext 9 Projects";


        internal static string ProjectsDirectory()
        {
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                string dir = ReadSettingsDirectory(RegistryHive.LocalMachine, view);
                if (dir != null) return dir;
            }
            string user = ReadSettingsDirectory(RegistryHive.CurrentUser, RegistryView.Default);
            return user ?? DefaultProjectsDir;
        }

        private static string ReadSettingsDirectory(RegistryHive hive, RegistryView view)
        {
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = root.OpenSubKey(@"SOFTWARE\Paratext\8"))
                {
                    if (key == null) return null;
                    string dir = key.GetValue("Settings_Directory") as string;
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                        return dir.TrimEnd('\\');
                }
            }
            catch (Exception) { }
            return null;
        }

        internal static string ResolveProjectDir(string projectsDir, string shortName, string projectId)
        {
            if (string.IsNullOrEmpty(projectsDir) || !Directory.Exists(projectsDir)) return null;
            string byName = null;
            if (!string.IsNullOrEmpty(shortName))
            {
                string candidate = Path.Combine(projectsDir, shortName);
                string settings = Path.Combine(candidate, "Settings.xml");
                if (File.Exists(settings))
                {
                    byName = candidate;
                    string guid = ReadProjectGuid(settings);
                    if (guid == null || string.IsNullOrEmpty(projectId) || SameId(guid, projectId))
                        return candidate;
                }
            }
            if (string.IsNullOrEmpty(projectId)) return byName;
            try
            {
                foreach (string dir in Directory.GetDirectories(projectsDir))
                {
                    string settings = Path.Combine(dir, "Settings.xml");
                    if (File.Exists(settings) && SameId(ReadProjectGuid(settings), projectId))
                        return dir;
                }
            }
            catch (Exception) { }
            return byName;
        }

        internal static bool SameId(string a, string b)
        {
            return a != null && b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static string ReadProjectGuid(string settingsPath)
        {
            try
            {
                var xmlSettings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
                using (XmlReader reader = XmlReader.Create(settingsPath, xmlSettings))
                {
                    if (reader.ReadToFollowing("Guid"))
                    {
                        string guid = reader.ReadElementContentAsString();
                        return string.IsNullOrEmpty(guid) ? null : guid.Trim();
                    }
                }
            }
            catch (Exception) { }
            return null;
        }
    }

    /// <summary>
    /// The project through the plugin API, for reading only. Books are read from their files when the
    /// project folder is found (their text is what Paratext's check checksums were made from), else
    /// through GetUSFM.
    /// </summary>
    internal sealed class ParatextSource : IReadinessSource, IStageIssues, IVersificationInfo, IMissingRenderings
    {
        private readonly IPluginHost host;
        private readonly IProject project;
        private readonly string dir;
        private readonly BookFiles files;
        private readonly List<int> books;

        public ParatextSource(IPluginHost host, IProject project)
        {
            this.host = host;
            this.project = project;
            dir = ProjectFolders.ResolveProjectDir(ProjectFolders.ProjectsDirectory(), project.ShortName, project.ID);
            files = new BookFiles(dir);
            books = project.AvailableBooks.Select(b => b.Number).OrderBy(n => n).ToList();
        }

        private ParatextProgress progress;

        /// <summary>Paratext's own Assignments and Progress counts (1.10; ParatextProgress), made on first use.</summary>
        private ParatextProgress Progress
        {
            get
            {
                if (progress == null) progress = new ParatextProgress(project);
                return progress;
            }
        }

        public string IssuesProblem { get { return Progress.Problem; } }

        private ParatextTerms terms;

        /// <summary>Paratext's own rendering matcher (1.12; ParatextTerms on ProjectWrapper.scrText), made on first use.</summary>
        private ParatextTerms Terms
        {
            get
            {
                if (terms == null)
                {
                    FieldInfo f = project.GetType().GetField("scrText", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    terms = new ParatextTerms(f != null ? f.GetValue(project) : null);
                }
                return terms;
            }
        }

        public string RenderingsProblem { get { return Terms.Problem; } }

        public IList<TermPlace> MissingRenderings(Func<int, int, bool> include, Action<int, int> progress)
        {
            return Terms.Find(include, progress);
        }

        // 1.12: the project's versification through the plugin API.
        public int LastChapter(int bookNum)
        {
            try { return project.Versification.GetLastChapter(bookNum); }
            catch (Exception) { return 0; }
        }

        public int LastVerse(int bookNum, int chapter)
        {
            try { return project.Versification.GetLastVerse(bookNum, chapter); }
            catch (Exception) { return 0; }
        }

        public bool IsExcluded(int bookNum, int chapter, int verse)
        {
            try { return project.Versification.IsExcluded(bookNum * 1000000 + chapter * 1000 + verse); }
            catch (Exception) { return false; }
        }

        public IList<CheckIssues> IssuesFor(int bookNum)
        {
            try { return Progress.For(bookNum); }
            catch (Exception) { return null; }
        }

        public string ProjectName { get { return project.ShortName; } }
        public string ProjectDirectory { get { return dir; } }
        public IList<int> Books { get { return books; } }

        public string GetBook(int bookNum)
        {
            if (files.Has(bookNum))
            {
                try { return files.Read(bookNum); }
                catch (Exception) { }
            }
            return project.GetUSFM(bookNum, 0);
        }

        public void GoTo(int bookNum, int chapter, int verse)
        {
            IVerseRef reference = project.Versification.CreateReference(bookNum, chapter, verse);
            host.OpenTextWindowFor(project, OpenWindowBehavior.UseExisting, reference);
        }

        public bool MapVerse(string versification, int bookNum, int chapter, int verse, out int newChapter, out int newVerse)
        {
            newChapter = chapter;
            newVerse = verse;
            if (host == null) return false;
            try
            {
                StandardScrVersType type = versification == "org" ? StandardScrVersType.Original : StandardScrVersType.English;
                IVersification from = host.GetStandardVersification(type);
                IVersification to = project.Versification;
                if (from == null || to == null) return false;
                IVerseRef mapped = from.CreateReference(bookNum, chapter, verse).ChangeVersification(to);
                if (mapped == null || mapped.ChapterNum <= 0) return false;
                newChapter = mapped.ChapterNum;
                newVerse = mapped.VerseNum > 0 ? mapped.VerseNum : verse;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
