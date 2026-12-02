using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace PublicationReadiness
{
    /// <summary>A project the user can tick: its names, and how to open it for reading.</summary>
    public sealed class ProjectEntry
    {
        public string Id = "";
        public string ShortName = "";
        public string LongName = "";
        public Func<IReadinessSource> Open;
        /// <summary>The project's saved book choice in words, when it leaves books out ("" = every book).</summary>
        public string Choice = "";

        public override string ToString()
        {
            string name = string.IsNullOrEmpty(LongName) || LongName == ShortName ? ShortName : ShortName + "  -  " + LongName;
            return Choice.Length > 0 ? name + "  [" + Choice + "]" : name;
        }
    }

    /// <summary>
    /// The several-projects window: tick projects, then "Make spreadsheet..." scans them one after
    /// another in the background and writes one .xlsx (projects as columns, sections as rows). It
    /// writes nothing into the projects. The ticked projects are remembered in a small text file.
    /// </summary>
    public sealed class ProjectsForm : Form
    {
        private readonly List<ProjectEntry> entries;
        private readonly Strings s;
        private readonly string settingsPath;
        private readonly CheckedListBox list;
        private readonly Label lblCount, lblStatus;
        private readonly Button btnAll, btnNone, btnMake, btnCancel, btnClose, btnGuide, btnBooks;
        /// <summary>The books for this run, for every ticked project (1.3); remembered with the ticks.</summary>
        private RunChoice runChoice = new RunChoice();
        private readonly BackgroundWorker worker = new BackgroundWorker { WorkerReportsProgress = true, WorkerSupportsCancellation = true };
        private string savePath;
        private Stopwatch clock;

        /// <summary>The tests: save here without asking (and don't offer to open the file).</summary>
        public string SaveAsOverride;

        /// <summary>The tests: called when a run ends (saved, cancelled or failed).</summary>
        public event EventHandler RunFinished;

        public ProjectsForm(List<ProjectEntry> entries, string activeId, Strings strings, string settingsPath, Action showGuide)
        {
            this.entries = entries;
            s = strings;
            this.settingsPath = settingsPath;

            Text = s["M_Title"];
            Font = new Font(SystemFonts.MessageBoxFont.FontFamily, SystemFonts.MessageBoxFont.SizeInPoints + 1.5f);
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(640, 640);
            MinimumSize = new Size(480, 400);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(10) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            layout.Controls.Add(new Label { Text = s["M_Choose"], AutoSize = true, Margin = new Padding(0, 0, 0, 6) }, 0, 0);
            list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
            foreach (ProjectEntry e in entries)
            {
                // Each project's books to be published, as chosen in Publication Readiness (1.1).
                try
                {
                    IReadinessSource src = e.Open();
                    BookChoice c = BookChoice.Load(src.ProjectDirectory);
                    e.Choice = c.IncludesAll(src.Books) ? "" : c.Describe(src.Books, s);
                }
                catch (Exception) { }
                list.Items.Add(e);
            }
            layout.Controls.Add(list, 0, 1);

            var tickRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
            btnAll = Btn(s["M_All"]);
            btnNone = Btn(s["M_None"]);
            lblCount = new Label { AutoSize = true, Margin = new Padding(10, 8, 0, 0) };
            btnBooks = Btn("");
            btnBooks.Name = "Books";
            btnBooks.Margin = new Padding(12, 0, 6, 0);
            tickRow.Controls.AddRange(new Control[] { btnAll, btnNone, btnBooks, lblCount });
            layout.Controls.Add(tickRow, 0, 2);

            lblStatus = new Label { AutoSize = true, MaximumSize = new Size(600, 0), Margin = new Padding(0, 10, 0, 6) };
            layout.Controls.Add(lblStatus, 0, 3);

            var bottom = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
            btnClose = Btn(s["W_Close"]);
            btnCancel = Btn(s["M_Cancel"]);
            btnMake = Btn(s["M_Make"]);
            btnMake.Font = new Font(Font, FontStyle.Bold);
            btnGuide = Btn(s["W_Help"]);
            btnGuide.Visible = showGuide != null;
            btnCancel.Enabled = false;
            bottom.Controls.AddRange(new Control[] { btnClose, btnCancel, btnMake, btnGuide });
            layout.Controls.Add(bottom, 0, 4);

            // Tick what was ticked last time (still existing projects), plus the project the tool was started from.
            var remembered = new HashSet<string>(ReadSettings(), StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(activeId)) remembered.Add(activeId);
            for (int i = 0; i < entries.Count; i++)
                if (remembered.Contains(entries[i].Id)) list.SetItemChecked(i, true);
            int active = entries.FindIndex(e => string.Equals(e.Id, activeId, StringComparison.OrdinalIgnoreCase));
            if (active >= 0) list.TopIndex = Math.Max(0, active - 3);

            ReadRunChoice();
            btnBooks.Text = s.F("B_Books", runChoice.Describe(s, AllBookNumbers()));
            btnBooks.Click += delegate { ChooseBooks(); };
            btnAll.Click += delegate { SetAll(true); };
            btnNone.Click += delegate { SetAll(false); };
            btnMake.Click += delegate { Make(); };
            btnCancel.Click += delegate { if (worker.IsBusy) { worker.CancelAsync(); btnCancel.Enabled = false; } };
            btnClose.Click += delegate { Close(); };
            btnGuide.Click += delegate { if (showGuide != null) showGuide(); };
            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.F1 && showGuide != null) showGuide(); };
            list.ItemCheck += delegate { BeginInvoke(new Action(UpdateCount)); };
            FormClosing += delegate(object o, FormClosingEventArgs e) { if (worker.IsBusy) e.Cancel = true; };

            worker.DoWork += DoWork;
            worker.ProgressChanged += delegate(object o, ProgressChangedEventArgs e) { SetStatus(e.UserState as string, true); };
            worker.RunWorkerCompleted += OnCompleted;
            UpdateCount();
        }

        private Button Btn(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2), Margin = new Padding(0, 0, 6, 0) };
        }

        private void SetAll(bool value)
        {
            for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, value);
            UpdateCount();
        }

        private List<ProjectEntry> Ticked()
        {
            return list.CheckedItems.Cast<ProjectEntry>().ToList();
        }

        private void UpdateCount()
        {
            lblCount.Text = s.F("M_Count", list.CheckedItems.Count, list.Items.Count);
        }

        private void SetStatus(string text, bool busy)
        {
            lblStatus.Text = text ?? "";
            lblStatus.ForeColor = busy ? Color.FromArgb(178, 106, 0) : SystemColors.ControlText;
            lblStatus.Font = new Font(Font, busy ? FontStyle.Bold : FontStyle.Regular);
        }

        private void Make()
        {
            if (worker.IsBusy) return;
            List<ProjectEntry> ticked = Ticked();
            if (ticked.Count == 0)
            {
                MessageBox.Show(this, s["M_NoneTicked"], s["M_Title"], MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            savePath = SaveAsOverride;
            if (string.IsNullOrEmpty(savePath))
            {
                using (var dlg = new SaveFileDialog())
                {
                    dlg.Filter = s["M_SaveFilter"];
                    dlg.FileName = s.F("M_FileName", DateTime.Now);
                    dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    savePath = dlg.FileName;
                }
            }
            SaveSettings(ticked);
            btnMake.Enabled = btnAll.Enabled = btnNone.Enabled = btnBooks.Enabled = list.Enabled = false;
            btnCancel.Enabled = true;
            clock = Stopwatch.StartNew();
            worker.RunWorkerAsync(ticked);
        }

        private void DoWork(object sender, DoWorkEventArgs e)
        {
            var ticked = (List<ProjectEntry>)e.Argument;
            var results = new List<ProjectResult>();
            for (int i = 0; i < ticked.Count; i++)
            {
                if (worker.CancellationPending) { e.Cancel = true; return; }
                ProjectEntry p = ticked[i];
                int number = i + 1;
                worker.ReportProgress(0, s.F("M_Progress", number, ticked.Count, p.ShortName, "..."));
                var result = new ProjectResult { Name = p.ShortName };
                string note = "";
                try
                {
                    IReadinessSource source = p.Open();
                    if (source.ProjectDirectory == null) throw new InvalidOperationException(s["M_NotFound"]);
                    result.Report = Scanner.Run(source, s, delegate(string msg)
                    {
                        if (worker.CancellationPending) throw new OperationCanceledException();
                        worker.ReportProgress(0, s.F("M_Progress", number, ticked.Count, p.ShortName, msg));
                    }, runChoice.For(source, s, out note));
                    if (result.Report.NotInProject.Length > 0)
                        result.Report.BookChoiceText += " - " + s.F("M_NotInProject", result.Report.NotInProject);
                }
                catch (OperationCanceledException)
                {
                    e.Cancel = true;
                    return;
                }
                catch (Exception ex)
                {
                    result.Report = null;
                    result.Error = ex.Message;
                }
                results.Add(result);
            }
            ReadinessSheet.Build(results, s, DateTime.Now).Save(savePath);
            e.Result = results;
        }

        private void OnCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            btnMake.Enabled = btnAll.Enabled = btnNone.Enabled = btnBooks.Enabled = list.Enabled = true;
            btnCancel.Enabled = false;
            try
            {
                if (e.Cancelled) { SetStatus(s["M_Cancelled"], false); return; }
                if (e.Error != null) { SetStatus(s.F("M_SaveFailed", e.Error.Message), false); return; }
                var results = (List<ProjectResult>)e.Result;
                SetStatus(s.F("M_Done", results.Count, clock.Elapsed.TotalSeconds, savePath), false);
                if (string.IsNullOrEmpty(SaveAsOverride)
                    && MessageBox.Show(this, s.F("M_Open", savePath), s["M_Title"], MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    try { Process.Start(savePath); }
                    catch (Exception) { }
                }
            }
            finally
            {
                if (RunFinished != null) RunFinished(this, EventArgs.Empty);
            }
        }

        private IEnumerable<string> ReadSettings()
        {
            try
            {
                if (settingsPath != null && File.Exists(settingsPath))
                    return File.ReadAllLines(settingsPath, Encoding.UTF8).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("#")).ToList();
            }
            catch (Exception) { }
            return new string[0];
        }

        private void ReadRunChoice()
        {
            try
            {
                if (settingsPath == null || !File.Exists(settingsPath)) return;
                string line = File.ReadAllLines(settingsPath, Encoding.UTF8).FirstOrDefault(l => l.StartsWith("#books\t"));
                if (line == null) return;
                string[] f = line.Split('\t');
                var c = new RunChoice();
                c.Mode = (RunChoice.Kind)Enum.Parse(typeof(RunChoice.Kind), f[1]);
                string data = f.Length > 2 ? f[2] : "";
                if (c.Mode == RunChoice.Kind.Priorities)
                    foreach (string t in data.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        Priority p = RunChoice.FromText(t);
                        if (p != null) c.Chosen.Add(p);
                    }
                else c.ExcludedBooks = data;
                if (c.Mode == RunChoice.Kind.Priorities && c.Chosen.Count == 0) c.Mode = RunChoice.Kind.Own;
                runChoice = c;
            }
            catch (Exception) { }
        }

        /// <summary>Books with text in any listed project (the chooser's list): every book number Paratext has.</summary>
        private IList<int> AllBookNumbers()
        {
            return Enumerable.Range(1, Books.Count).ToList();
        }

        /// <summary>"Books: ..." (1.3, the user's choice): one choice for every ticked project, for this run.</summary>
        private void ChooseBooks()
        {
            if (worker.IsBusy) return;
            List<ProjectEntry> ticked = Ticked();
            if (ticked.Count == 0)
            {
                MessageBox.Show(this, s["M_NoneTicked"], s["M_Title"], MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var present = new SortedSet<int>();
            var perProject = new List<KeyValuePair<string, List<Priority>>>();
            Cursor = Cursors.WaitCursor;
            try
            {
                foreach (ProjectEntry p in ticked)
                {
                    try
                    {
                        IReadinessSource src = p.Open();
                        foreach (int b in src.Books) present.Add(b);
                        perProject.Add(new KeyValuePair<string, List<Priority>>(p.ShortName, TranslationPriorities.Read(src.ProjectDirectory)));
                    }
                    catch (Exception) { }
                }
            }
            finally { Cursor = Cursors.Default; }
            List<int> books = present.ToList();
            List<Priority> merged = RunChoice.Distinct(perProject, s.Language);
            // A remembered choice that no ticked project has any more is still offered, so it can be kept.
            foreach (Priority p in runChoice.Chosen)
                if (!merged.Any(m => m.Id == p.Id)) merged.Add(p);
            var excluded = new BookChoice { ExcludedBooks = runChoice.ExcludedBooks };
            using (var f = new BookChooserForm(books, b => excluded.Includes(b), s, Font, merged,
                runChoice.Mode == RunChoice.Kind.Priorities ? runChoice.Chosen.Select(p => p.Id).ToList() : null, s["M_BooksOwnChoice"], runChoice.Mode == RunChoice.Kind.Own))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                var next = new RunChoice();
                if (f.UseOwn) next.Mode = RunChoice.Kind.Own;
                else if (f.PriorityIds.Count > 0) { next.Mode = RunChoice.Kind.Priorities; next.Chosen.AddRange(merged.Where(m => f.PriorityIds.Contains(m.Id))); }
                else { next.Mode = RunChoice.Kind.Books; next.ExcludedBooks = f.ExcludedBooks; }
                runChoice = next;
            }
            btnBooks.Text = s.F("B_Books", runChoice.Describe(s, books));
        }

        private void SaveSettings(List<ProjectEntry> ticked)
        {
            try
            {
                if (settingsPath == null) return;
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                var lines = ticked.Select(p => p.Id).ToList();
                // The run's book choice (1.3): "#books<TAB>Own|Books|Priorities<TAB>excluded codes or names joined by '|'".
                lines.Add("#books\t" + runChoice.Mode + "\t" + (runChoice.Mode == RunChoice.Kind.Priorities
                    ? string.Join("|", runChoice.Chosen.Select(p => p.Name("en") + "=" + RunChoice.BooksText(p)).ToArray()) : runChoice.ExcludedBooks));
                File.WriteAllLines(settingsPath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }
}
