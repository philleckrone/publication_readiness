using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PublicationReadiness
{
    /// <summary>
    /// The readiness window: modeless, one per project. On the left the sections and their findings
    /// (coloured by level), on the right the advice and the places of the selected line; a
    /// double-click on a place goes there in Paratext. The scan runs in the background.
    /// </summary>
    public sealed class ReadinessForm : Form
    {
        private readonly IReadinessSource source;
        private readonly Strings s;
        private readonly Action showGuide;

        private readonly Button btnBooks, btnRescan, btnExport, btnGuide, btnClose;
        private BookChoice choice;
        private readonly Label lblStatus;
        private readonly TreeView tree;
        private readonly TextBox txtAdvice;
        private readonly DataGridView grid;
        private readonly ImageList icons;
        private readonly BackgroundWorker worker = new BackgroundWorker();

        private Report report;
        private List<Place> shown = new List<Place>();
        private Stopwatch clock;

        /// <summary>Set by the tests: called after each scan with the report.</summary>
        public event EventHandler ScanFinished;

        private Button btnOpen;
        private IOpenInParatext opener;
        private Finding current;

        public ReadinessForm(IReadinessSource source, Strings strings, Action showGuide)
        {
            this.source = source;
            s = strings;
            this.showGuide = showGuide;

            Text = s.F("W_Title", source.ProjectName);
            Font = new Font(SystemFonts.MessageBoxFont.FontFamily, SystemFonts.MessageBoxFont.SizeInPoints + 1.5f);
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1180, 760);
            MinimumSize = new Size(760, 480);
            ShowInTaskbar = true;

            icons = new ImageList { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };
            foreach (Level l in new[] { Level.Ok, Level.Info, Level.Warn, Level.Problem })
                icons.Images.Add(l.ToString(), Dot(l, ColorTranslator.FromHtml(HtmlExport.LevelColor(l))));

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(8) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
            choice = BookChoice.Load(source.ProjectDirectory);
            btnBooks = Btn(BooksLabel());
            btnBooks.Name = "Books";
            btnRescan = Btn(s["W_Rescan"]);
            btnExport = Btn(s["W_Export"]);
            btnGuide = Btn(s["W_Help"]);
            btnGuide.Visible = showGuide != null;
            lblStatus = new Label { AutoSize = true, Margin = new Padding(12, 8, 0, 0) };
            top.Controls.AddRange(new Control[] { btnBooks, btnRescan, btnExport, btnGuide, lblStatus });
            layout.Controls.Add(top, 0, 0);

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
            layout.Controls.Add(split, 0, 1);
            split.SplitterDistance = 640;

            tree = new TreeView
            {
                Dock = DockStyle.Fill, ImageList = icons, HideSelection = false, ShowLines = false,
                FullRowSelect = true, Indent = 22, ItemHeight = Font.Height + 8, ShowNodeToolTips = true,
            };
            split.Panel1.Controls.Add(tree);

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 260));   // about 1.25 in taller than 1.0 (the user's request)
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            split.Panel2.Controls.Add(right);
            txtAdvice = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = Color.FromArgb(244, 246, 248) };
            right.Controls.Add(txtAdvice, 0, 0);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, VirtualMode = true, ReadOnly = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.FixedSingle,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = s["W_Reference"], Width = 130, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = s["W_What"], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.RowTemplate.Height = Font.Height + 8;
            right.Controls.Add(grid, 0, 1);

            var bottom = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0, 6, 0, 0) };
            btnClose = Btn(s["W_Close"]);
            var btnGo = Btn(s["W_GoTo"]);
            btnOpen = Btn(s["W_Open"]);
            btnOpen.Name = "OpenInParatext";
            btnOpen.Enabled = false;
            btnOpen.Visible = false;
            bottom.Controls.AddRange(new Control[] { btnClose, btnGo, btnOpen });
            layout.Controls.Add(bottom, 0, 2);

            btnBooks.Click += delegate { ChooseBooks(); };
            btnRescan.Click += delegate { StartScan(); };
            btnExport.Click += delegate { Export(); };
            btnGuide.Click += delegate { if (showGuide != null) showGuide(); };
            btnClose.Click += delegate { Close(); };
            btnGo.Click += delegate { GoToSelected(); };
            btnOpen.Click += delegate { OpenSelected(); };
            grid.CurrentCellChanged += delegate { UpdateOpenButton(); };
            tree.AfterSelect += delegate { ShowSelection(); };
            grid.CellValueNeeded += OnCellValueNeeded;
            grid.CellDoubleClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) GoToSelected(); };
            grid.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { GoToSelected(); e.Handled = true; } };
            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.F1 && showGuide != null) showGuide(); };

            worker.WorkerReportsProgress = true;
            worker.DoWork += delegate(object o, DoWorkEventArgs e)
            {
                Report r = Scanner.Run(source, s, msg => worker.ReportProgress(0, msg), choice);
                Snapshot.CompareWithLast(r);
                try { Snapshot.Save(r); }
                catch (Exception) { }
                try { HtmlExport.Write(r, s, HtmlExport.DefaultPath(r.ProjectDirectory)); }
                catch (Exception) { }
                e.Result = r;
            };
            worker.ProgressChanged += delegate(object o, ProgressChangedEventArgs e) { SetStatus(e.UserState as string, true); };
            worker.RunWorkerCompleted += OnScanCompleted;
            Shown += delegate { StartScan(); };
            FormClosing += delegate(object o, FormClosingEventArgs e) { if (worker.IsBusy) e.Cancel = true; };
        }

        public Report CurrentReport
        {
            get { return report; }
        }

        /// <summary>"Books: NT (27 of 68 books)..."</summary>
        private string BooksLabel()
        {
            return s.F("B_Books", choice.Describe(source.Books, s));
        }

        /// <summary>The Books button (1.3): choose the books to be published, save, and scan again.</summary>
        public void ChooseBooks()
        {
            if (worker.IsBusy) return;
            // The project's Paratext priorities are read afresh each time (1.7): the team may have changed them.
            List<Priority> priorities = TranslationPriorities.Read(source.ProjectDirectory);
            Func<int, bool> ticked = b => choice.UsesPriorities ? !choice.ExcludedBooksSet.Contains(b) : choice.Includes(b);
            using (var f = new BookChooserForm(source.Books, ticked, s, Font, priorities, choice.PriorityIds))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                var next = new BookChoice { ExcludedBooks = f.ExcludedBooks };
                next.PriorityIds.AddRange(f.PriorityIds);
                next.Resolve(source.ProjectDirectory);
                if (next.SameAs(choice) && next.Key == choice.Key) return;
                choice = next;
                try { choice.Save(source.ProjectDirectory); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, s["B_Title"], MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            }
            btnBooks.Text = BooksLabel();
            StartScan();
        }

        private Button Btn(string text)
        {
            return new Button { Text = text, AutoSize = true, Padding = new Padding(6, 2, 6, 2), Margin = new Padding(0, 0, 6, 0) };
        }

        /// <summary>The level's icon: its colour AND its own shape (a colour-blind user's request, 1.4):
        /// OK = disc with a check mark, note = ring, check = triangle, problem = square.</summary>
        private static Bitmap Dot(Level level, Color c)
        {
            var bmp = new Bitmap(16, 16);
            using (Graphics g = Graphics.FromImage(bmp))
            using (var brush = new SolidBrush(c))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                switch (level)
                {
                    case Level.Ok:
                        g.FillEllipse(brush, 1, 1, 14, 14);
                        using (var pen = new Pen(Color.White, 2f))
                            g.DrawLines(pen, new[] { new PointF(4.5f, 8.2f), new PointF(7f, 10.8f), new PointF(11.5f, 5.2f) });
                        break;
                    case Level.Info:
                        using (var pen = new Pen(c, 2.4f)) g.DrawEllipse(pen, 3, 3, 10, 10);
                        break;
                    case Level.Warn:
                        g.FillPolygon(brush, new[] { new PointF(8, 1.5f), new PointF(15, 14), new PointF(1, 14) });
                        break;
                    default:
                        g.FillRectangle(brush, 2, 2, 12, 12);
                        break;
                }
            }
            return bmp;
        }

        private void SetStatus(string text, bool busy)
        {
            lblStatus.Text = text ?? "";
            lblStatus.ForeColor = busy ? Color.FromArgb(178, 106, 0) : SystemColors.ControlText;
            lblStatus.Font = new Font(Font, busy ? FontStyle.Bold : FontStyle.Regular);
        }

        public void StartScan()
        {
            if (worker.IsBusy) return;
            btnBooks.Enabled = btnRescan.Enabled = btnExport.Enabled = false;
            clock = Stopwatch.StartNew();
            SetStatus(s.F("Working", "..."), true);
            worker.RunWorkerAsync();
        }

        private void OnScanCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            btnBooks.Enabled = btnRescan.Enabled = true;
            if (e.Error != null)
            {
                SetStatus(s.F("W_Error", e.Error.Message), false);
                return;
            }
            report = (Report)e.Result;
            btnExport.Enabled = true;
            FillTree();
            int problems = report.Sections.Count(x => x.Level == Level.Problem);
            int warn = report.Sections.Count(x => x.Level == Level.Warn);
            int ok = report.Sections.Count(x => x.Level == Level.Ok || x.Level == Level.Info);
            string summary = s.F("Hx_Books", report.BookChoiceText) + ". " + s.F("W_Summary", problems, warn, ok);
            if (source.ProjectDirectory == null) summary += " " + s["W_NoFolder"];
            SetStatus(s.F("W_Done", clock.Elapsed.TotalSeconds, summary), false);
            if (ScanFinished != null) ScanFinished(this, EventArgs.Empty);
        }

        private void FillTree()
        {
            string selected = tree.SelectedNode != null ? tree.SelectedNode.Name : null;
            tree.BeginUpdate();
            tree.Nodes.Clear();
            int n = 0;
            foreach (Section sec in report.Sections)
            {
                n++;
                TreeNode node = tree.Nodes.Add(sec.Id, n + ". " + sec.Title + "  -  " + s["Level_" + sec.Level], sec.Level.ToString(), sec.Level.ToString());
                node.Tag = sec;
                node.NodeFont = new Font(Font, FontStyle.Bold);
                node.Text = node.Text;   // the bold font needs the text set again to size the label
                if (sec.Error != null)
                {
                    TreeNode e = node.Nodes.Add(sec.Id + "/error", sec.Error, Level.Warn.ToString(), Level.Warn.ToString());
                    e.Tag = sec;
                }
                foreach (Finding f in sec.Findings)
                {
                    string text = f.Text;
                    string chg = HtmlExport.Change(f, s);
                    if (chg.Length > 0) text += "   (" + chg + ")";
                    TreeNode c = node.Nodes.Add(sec.Id + "/" + f.Id, text, f.Level.ToString(), f.Level.ToString());
                    c.Tag = f;
                    c.ToolTipText = text;
                }
                if (sec.Level != Level.Ok) node.Expand();
            }
            tree.EndUpdate();
            TreeNode[] again = selected != null ? tree.Nodes.Find(selected, true) : new TreeNode[0];
            tree.SelectedNode = again.Length > 0 ? again[0] : tree.Nodes.Count > 0 ? tree.Nodes[0] : null;
            if (tree.SelectedNode != null) tree.SelectedNode.EnsureVisible();
            if (tree.Nodes.Count > 0) tree.Nodes[0].EnsureVisible();
            ShowSelection();
        }

        private void ShowSelection()
        {
            TreeNode node = tree.SelectedNode;
            Section sec = node == null ? null : node.Tag as Section ?? (node.Parent != null ? node.Parent.Tag as Section : null);
            Finding f = node == null ? null : node.Tag as Finding;
            string advice = sec != null ? sec.Advice : "";
            if (f != null)
            {
                string chg = HtmlExport.Change(f, s);
                advice = s.F("W_LevelLine", s["Level_" + f.Level], f.Text) + (chg.Length > 0 ? "  (" + chg + ")" : "")
                    + Environment.NewLine + Environment.NewLine + advice;
                // The plain "what to do" line comes first (the user's request, 1.1).
                if (f.Action.Length > 0) advice = f.Action + Environment.NewLine + Environment.NewLine + advice;
            }
            if (f == null) advice += Environment.NewLine + Environment.NewLine + s["W_SelectFinding"];
            else if (f.Places.Count == 0) advice += Environment.NewLine + Environment.NewLine + s["W_NoPlaces"];
            txtAdvice.Text = advice;
            shown = f != null ? f.Places : new List<Place>();
            current = f;
            grid.RowCount = 0;
            grid.RowCount = shown.Count;
            grid.Invalidate();
            UpdateOpenButton();
        }

        /// <summary>Set by the plugin (Paratext's own tools) or the test host; null = no "Open in Paratext" button.</summary>
        public IOpenInParatext Opener
        {
            get { return opener; }
            set { opener = value; btnOpen.Visible = value != null; UpdateOpenButton(); }
        }

        /// <summary>The book the tool opens on: the selected place's, else the first place's (0 = none needed).</summary>
        private int OpenBook()
        {
            if (current == null) return 0;
            int i = grid.CurrentRow != null ? grid.CurrentRow.Index : -1;
            if (i >= 0 && i < shown.Count && shown[i].Book > 0) return shown[i].Book;
            Place p = current.Places.FirstOrDefault(x => x.Book > 0);
            return p != null ? p.Book : 0;
        }

        private bool OpenNeedsBook(string target)
        {
            return !target.StartsWith("inventory:", StringComparison.Ordinal);
        }

        private void UpdateOpenButton()
        {
            if (btnOpen == null) return;
            bool can = opener != null && current != null && current.Open.Length > 0 && opener.CanOpen(current.Open);
            int book = can && OpenNeedsBook(current.Open) ? OpenBook() : 0;
            if (can && OpenNeedsBook(current.Open) && book <= 0) can = false;
            btnOpen.Enabled = can;
            btnOpen.Text = book > 0 ? s.F("W_OpenBook", Books.Code(book)) : s["W_Open"];
        }

        /// <summary>"Open in Paratext" (1.5): the tool that deals with the finding, filtered, on the selected place's book.</summary>
        private void OpenSelected()
        {
            if (opener == null || current == null || current.Open.Length == 0) return;
            int book = OpenNeedsBook(current.Open) ? OpenBook() : 0;
            string why = opener.Open(current.Open, book, 0);
            if (why != null)
                MessageBox.Show(this, s.F("W_OpenFailed", why), s["ToolName"], MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnCellValueNeeded(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            Place p = shown[e.RowIndex];
            e.Value = e.ColumnIndex == 0 ? (p.Book > 0 ? p.Reference : "") : p.Text;
        }

        private void GoToSelected()
        {
            if (grid.CurrentRow == null) return;
            int i = grid.CurrentRow.Index;
            if (i < 0 || i >= shown.Count) return;
            Place p = shown[i];
            if (p.Book <= 0) return;
            try { source.GoTo(p.Book, Math.Max(1, p.Chapter), p.Verse); }
            catch (Exception) { }
        }

        private void Export()
        {
            if (report == null) return;
            using (var dlg = new SaveFileDialog())
            {
                dlg.Filter = s["W_ExportFilter"];
                dlg.FileName = source.ProjectName + "_ReadinessReport.html";
                string def = HtmlExport.DefaultPath(source.ProjectDirectory);
                if (def != null && Directory.Exists(Path.GetDirectoryName(def))) dlg.InitialDirectory = Path.GetDirectoryName(def);
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                HtmlExport.Write(report, s, dlg.FileName);
                if (MessageBox.Show(this, s.F("W_ExportOpen", dlg.FileName), s["ToolName"], MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    try { Process.Start(dlg.FileName); }
                    catch (Exception) { }
                }
            }
        }
    }
}
