using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Paratext.PluginInterfaces;

namespace PublicationReadiness
{
    /// <summary>
    /// The issue counts of the project plan's checks, from Paratext's own Assignments and Progress code (1.10), by
    /// reflection (checked in Paratext 9.5.110):
    /// TaskAndCheckProgressManager.Get(scrText).GetOrCreate(book) gives Paratext's cached TaskAndCheckProgress
    /// for the book (the one the Stages Table shows; it runs the checks the first time). Its private
    /// stageTaskIdToResultsMap (the stages' checks) and optionalTaskIdToResultsMap (ProjectProgressExt.xml's
    /// optional checks) are keyed by the check's id ALONE: Paratext's CacheResults only changes the stage a
    /// completed stage's issues are added to in the table, not the result. So each check's own result is read
    /// here, and the scanner puts it back under the stage the check belongs to. Postponed books have no result.
    /// Each result: TaskResultBase.IssueCount, IssueRefs (VerseRef.ChapterNum), Description, Task.Id; results
    /// with CheckResultBase.SetupNeeded are left out (their count says nothing).
    /// </summary>
    internal sealed class ParatextProgress
    {
        private const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags Stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static bool loaded;
        private static MethodInfo managerGet, getOrCreate;
        private static FieldInfo stageMap, optionalMap, syncLock;
        private static PropertyInfo issueCount, issueRefs, task, taskId;

        private readonly object scrText;
        public readonly string Problem;

        public ParatextProgress(IProject project)
        {
            Load();
            FieldInfo f = project != null ? project.GetType().GetField("scrText", Inst) : null;
            scrText = f != null ? f.GetValue(project) : null;
            string missing = Missing();
            if (missing != null) Problem = missing;
            else if (scrText == null) Problem = "ProjectWrapper.scrText";
        }

        /// <summary>Every check result Paratext has for the book; null = it could not be read.</summary>
        public IList<CheckIssues> For(int book)
        {
            if (Problem != null) return null;
            object manager = managerGet.Invoke(null, new[] { scrText });
            if (manager == null) return null;
            object progress = getOrCreate.Invoke(manager, new object[] { book });
            if (progress == null) return null;
            var results = new List<object>();
            object gate = syncLock != null ? syncLock.GetValue(progress) : null;
            if (gate != null) Monitor.Enter(gate);
            try
            {
                foreach (FieldInfo map in new[] { stageMap, optionalMap })
                {
                    var dict = map.GetValue(progress) as IDictionary;
                    if (dict == null) continue;
                    foreach (object v in dict.Values) if (v != null) results.Add(v);
                }
            }
            finally { if (gate != null) Monitor.Exit(gate); }

            var list = new List<CheckIssues>();
            foreach (object r in results)
            {
                if (BoolProperty(r, "SetupNeeded")) continue;
                object t = task.GetValue(r, null);
                string id = t != null ? taskId.GetValue(t, null) as string : null;
                if (string.IsNullOrEmpty(id)) continue;
                var ci = new CheckIssues { TaskId = id, Count = (int)issueCount.GetValue(r, null) };
                ci.Description = StringProperty(r, "Description") ?? "";
                var refs = issueRefs.GetValue(r, null) as IEnumerable;
                if (refs != null)
                {
                    ci.Chapters = new List<int>();
                    PropertyInfo chapterNum = null;
                    foreach (object vr in refs)
                    {
                        if (chapterNum == null) chapterNum = vr.GetType().GetProperty("ChapterNum", Inst);
                        if (chapterNum == null) { ci.Chapters = null; break; }
                        ci.Chapters.Add((int)chapterNum.GetValue(vr, null));
                    }
                    // A result that keeps no references but has a count: use the count.
                    if (ci.Chapters != null && ci.Chapters.Count == 0 && ci.Count > 0) ci.Chapters = null;
                }
                list.Add(ci);
            }
            return list;
        }

        /// <summary>The most derived declaration of a property (CheckResultBase hides some of TaskResultBase's).</summary>
        private static PropertyInfo Declared(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                PropertyInfo p = t.GetProperty(name, Inst | BindingFlags.DeclaredOnly);
                if (p != null && p.GetIndexParameters().Length == 0) return p;
            }
            return null;
        }

        private static string StringProperty(object o, string name)
        {
            try { PropertyInfo p = Declared(o, name); return p != null ? p.GetValue(o, null) as string : null; }
            catch (Exception) { return null; }
        }

        private static bool BoolProperty(object o, string name)
        {
            try { PropertyInfo p = Declared(o, name); return p != null && p.PropertyType == typeof(bool) && (bool)p.GetValue(o, null); }
            catch (Exception) { return false; }
        }

        private static string Missing()
        {
            var names = new List<string>();
            if (managerGet == null) names.Add("TaskAndCheckProgressManager.Get");
            if (getOrCreate == null) names.Add("TaskAndCheckProgressManager.GetOrCreate");
            if (stageMap == null) names.Add("TaskAndCheckProgress.stageTaskIdToResultsMap");
            if (optionalMap == null) names.Add("TaskAndCheckProgress.optionalTaskIdToResultsMap");
            if (issueCount == null) names.Add("TaskResultBase.IssueCount");
            if (issueRefs == null) names.Add("TaskResultBase.IssueRefs");
            if (task == null) names.Add("TaskResultBase.Task");
            if (taskId == null) names.Add("TaskBase.Id");
            return names.Count == 0 ? null : string.Join(", ", names);
        }

        private static void Load()
        {
            if (loaded) return;
            loaded = true;
            try
            {
                Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
                Assembly paratext = all.FirstOrDefault(a => a.GetName().Name == "Paratext");
                Assembly data = all.FirstOrDefault(a => a.GetName().Name == "ParatextData");
                if (paratext == null || data == null) return;
                Type manager = paratext.GetType("Paratext.ProjectProgress.TaskAndCheckProgressManager");
                Type progress = paratext.GetType("Paratext.ProjectProgress.TaskAndCheckProgress");
                Type result = data.GetType("Paratext.Data.ProjectProgress.TaskResultBase");
                Type taskBase = data.GetType("Paratext.Data.ProjectProgress.TaskBase");
                if (manager != null)
                {
                    managerGet = manager.GetMethods(Stat).FirstOrDefault(m => m.Name == "Get" && m.GetParameters().Length == 1);
                    getOrCreate = manager.GetMethods(Inst).FirstOrDefault(m => m.Name == "GetOrCreate" && m.GetParameters().Length == 1
                        && m.GetParameters()[0].ParameterType == typeof(int));
                }
                if (progress != null)
                {
                    stageMap = Dict(progress.GetField("stageTaskIdToResultsMap", Inst));
                    optionalMap = Dict(progress.GetField("optionalTaskIdToResultsMap", Inst));
                    syncLock = progress.GetField("syncLock", Inst);
                }
                if (result != null)
                {
                    issueCount = result.GetProperty("IssueCount", Inst);
                    if (issueCount != null && issueCount.PropertyType != typeof(int)) issueCount = null;
                    issueRefs = result.GetProperty("IssueRefs", Inst);
                    task = result.GetProperty("Task", Inst);
                }
                if (taskBase != null) taskId = taskBase.GetProperty("Id", Inst);
            }
            catch (Exception) { }
        }

        private static FieldInfo Dict(FieldInfo f)
        {
            return f != null && typeof(IDictionary).IsAssignableFrom(f.FieldType) ? f : null;
        }

        /// <summary>For tests\OpenCheck: every member looked up, ok / MISSING.</summary>
        internal static string Describe()
        {
            Load();
            var lines = new List<string>();
            Action<string, object> add = (n, v) => lines.Add((v != null ? "ok      " : "MISSING ") + n);
            add("TaskAndCheckProgressManager.Get(ScrText)", managerGet);
            add("TaskAndCheckProgressManager.GetOrCreate(int)", getOrCreate);
            add("TaskAndCheckProgress.stageTaskIdToResultsMap", stageMap);
            add("TaskAndCheckProgress.optionalTaskIdToResultsMap", optionalMap);
            add("TaskAndCheckProgress.syncLock", syncLock);
            add("TaskResultBase.IssueCount", issueCount);
            add("TaskResultBase.IssueRefs", issueRefs);
            add("TaskResultBase.Task", task);
            add("TaskBase.Id", taskId);
            return string.Join("\n", lines);
        }
    }
}
