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

        private readonly Button btnBooks, btnRescan, btnStop, btnExport, btnGuide, btnClose;
        private bool booksAfterStop, closeAfterStop;
        private WrapTip treeTip, gridTip;
        private BookChoice choice;
        private readonly Label lblStatus;
        private readonly FlowLayoutPanel topBar;
        private readonly TreeView tree;
        private readonly RichTextBox txtAdvice;
        private Font adviceBold;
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
            // Stop scan (1.13, the user's request): shown only while a scan runs.
            btnStop = Btn(s["W_Stop"]);
            btnStop.Name = "StopScan";
            btnStop.Visible = false;
            btnExport = Btn(s["W_Export"]);
            btnGuide = Btn(s["W_Help"]);
            btnGuide.Visible = showGuide != null;
            lblStatus = new Label { AutoSize = true, Margin = new Padding(12, 8, 0, 0) };
            top.Controls.AddRange(new Control[] { btnBooks, btnRescan, btnStop, btnExport, btnGuide, lblStatus });
            layout.Controls.Add(top, 0, 0);
            topBar = top;
            // 1.25: a long status wraps inside the top bar; unbounded, it widened the layout and pushed the right pane
            // and the bottom buttons off the window (seen with the Spanish "check is running" line).
            top.Resize += delegate { FitStatus(); };

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
            layout.Controls.Add(split, 0, 1);
            split.SplitterDistance = 640;

            tree = new TreeView
            {
                Dock = DockStyle.Fill, ImageList = icons, HideSelection = false, ShowLines = false,
                FullRowSelect = true, Indent = 22, ItemHeight = Font.Height + 8, ShowNodeToolTips = false,
            };
            // The tree's own tooltips sat at the mouse on one line, over the advice or off the screen (1.13):
            // our own box wraps the text and stays inside the tree, just under the line.
            treeTip = new WrapTip(tree);
            tree.NodeMouseHover += delegate(object o, TreeNodeMouseHoverEventArgs e) { ShowTreeTip(e.Node); };
            tree.MouseMove += delegate(object o, MouseEventArgs e) { if (treeTip.ShownFor != null && tree.GetNodeAt(e.Location) != treeTip.ShownFor) treeTip.Hide(); };
            tree.MouseLeave += delegate { treeTip.Hide(); };
            tree.MouseDown += delegate { treeTip.Hide(); };
            tree.MouseWheel += delegate { treeTip.Hide(); };
            tree.AfterSelect += delegate { treeTip.Hide(); };
            tree.AfterCollapse += delegate { treeTip.Hide(); };
            tree.Resize += delegate { treeTip.Hide(); };
            split.Panel1.Controls.Add(tree);

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 260));   // about 1.25 in taller than 1.0 (the user's request)
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            split.Panel2.Controls.Add(right);
            // A RichTextBox so the key words can be highlighted (1.11, AdviceMarks); still plain text to WM_GETTEXT.
            txtAdvice = new RichTextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = RichTextBoxScrollBars.Vertical,
                BackColor = Color.FromArgb(244, 246, 248), DetectUrls = false, WordWrap = true, BorderStyle = BorderStyle.Fixed3D,
            };
            right.Controls.Add(txtAdvice, 0, 0);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, VirtualMode = true, ReadOnly = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, AllowUserToResizeRows = false, RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.FixedSingle, ShowCellToolTips = false,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = s["W_Reference"], Width = 130, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = s["W_What"], AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.RowTemplate.Height = Font.Height + 8;
            right.Controls.Add(grid, 0, 1);
            gridTip = new WrapTip(grid);
            grid.CellMouseEnter += delegate(object o, DataGridViewCellEventArgs e) { ShowGridTip(e.RowIndex, e.ColumnIndex); };
            grid.CellMouseLeave += delegate { gridTip.Hide(); };
            grid.MouseLeave += delegate { gridTip.Hide(); };
            grid.MouseDown += delegate { gridTip.Hide(); };
            grid.Scroll += delegate { gridTip.Hide(); };
            grid.Resize += delegate { gridTip.Hide(); };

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
            btnStop.Click += delegate { StopScan(); };
            btnExport.Click += delegate { Export(); };
            btnGuide.Click += delegate { if (showGuide != null) showGuide(); };
            btnClose.Click += delegate { Close(); };
            btnGo.Click += delegate { GoToSelected(); };
            btnOpen.Click += delegate { OpenSelected(); };
            grid.CurrentCellChanged += delegate { UpdateOpenButton(); };
            tree.AfterSelect += delegate { ShowSelection(); };
            // A double-click or Enter on a finding opens it in Paratext (1.14, the user's request).
            tree.NodeMouseDoubleClick += delegate(object o, TreeNodeMouseClickEventArgs e)
            {
                if (e.Button == MouseButtons.Left && e.Node != null && e.Node.Tag is Finding) { tree.SelectedNode = e.Node; OpenFromTree(); }
            };
            // Enter is a dialog key for a TreeView: without this, the form takes it and KeyDown never sees it.
            tree.PreviewKeyDown += delegate(object o, PreviewKeyDownEventArgs e) { if (e.KeyCode == Keys.Enter) e.IsInputKey = true; };
            tree.KeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter && tree.SelectedNode != null && tree.SelectedNode.Tag is Finding) { OpenFromTree(); e.Handled = e.SuppressKeyPress = true; }
            };
            grid.CellValueNeeded += OnCellValueNeeded;
            grid.CellDoubleClick += delegate(object o, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) GridActivate(); };
            grid.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { GridActivate(); e.Handled = true; } };
            KeyPreview = true;
            KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.F1 && showGuide != null) showGuide(); };

            worker.WorkerReportsProgress = true;
            worker.WorkerSupportsCancellation = true;
            worker.DoWork += delegate(object o, DoWorkEventArgs e)
            {
                Report r;
                try
                {
                    // A stop (1.13) takes effect at the next progress message: the next book, section or check.
                    r = Scanner.Run(source, s, delegate(string msg)
                    {
                        if (worker.CancellationPending) throw new OperationCanceledException();
                        worker.ReportProgress(0, msg);
                    }, choice);
                }
                catch (OperationCanceledException)
                {
                    e.Cancel = true;   // nothing saved: no history, no HTML
                    return;
                }
                if (worker.CancellationPending) { e.Cancel = true; return; }
                Snapshot.CompareWithLast(r);
                try { Snapshot.Save(r); }
                catch (Exception) { }
                try { HtmlExport.WriteDefault(r, s); }
                catch (Exception) { }
                e.Result = r;
            };
            worker.ProgressChanged += delegate(object o, ProgressChangedEventArgs e) { SetStatus(e.UserState as string, true); };
            worker.RunWorkerCompleted += OnScanCompleted;
            Shown += delegate { StartScan(); };
            // Closing during a scan stops it, and the window closes when it has stopped (1.13).
            FormClosing += delegate(object o, FormClosingEventArgs e)
            {
                if (!worker.IsBusy) return;
                e.Cancel = true;
                closeAfterStop = true;
                StopScan();
            };
            FormClosed += delegate { treeTip.Dispose(); gridTip.Dispose(); };
        }

        /// <summary>Stop scan (1.13): asks the scan to stop; OnScanCompleted finishes the job.</summary>
        public void StopScan()
        {
            if (!worker.IsBusy || worker.CancellationPending) return;
            worker.CancelAsync();
            btnStop.Enabled = false;
            SetStatus(s["W_Stopping"], true);
        }

        public bool IsScanning
        {
            get { return worker.IsBusy; }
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
            // During a scan (1.13, the user's request): stop it, and open the chooser once it has stopped.
            if (worker.IsBusy)
            {
                booksAfterStop = true;
                StopScan();
                return;
            }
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

        /// <summary>Limits the status label to the room left in the top bar, so a long text wraps (1.25).</summary>
        private void FitStatus()
        {
            if (topBar == null) return;
            int w = topBar.ClientSize.Width - lblStatus.Left - lblStatus.Margin.Right - 8;
            if (w > 80 && lblStatus.MaximumSize.Width != w) lblStatus.MaximumSize = new Size(w, 0);
        }

        private void SetStatus(string text, bool busy)
        {
            FitStatus();
            lblStatus.Text = text ?? "";
            lblStatus.ForeColor = busy ? Color.FromArgb(178, 106, 0) : SystemColors.ControlText;
            lblStatus.Font = new Font(Font, busy ? FontStyle.Bold : FontStyle.Regular);
        }

        public void StartScan()
        {
            if (worker.IsBusy) return;
            // Books stays usable during a scan (1.13): it stops the scan and opens the chooser.
            btnRescan.Enabled = btnExport.Enabled = false;
            btnStop.Enabled = btnStop.Visible = true;
            booksAfterStop = false;
            clock = Stopwatch.StartNew();
            SetStatus(s.F("Working", "..."), true);
            worker.RunWorkerAsync();
        }

        private void OnScanCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            btnBooks.Enabled = btnRescan.Enabled = true;
            btnStop.Visible = false;
            if (closeAfterStop)
            {
                BeginInvoke(new Action(Close));
                return;
            }
            if (e.Cancelled)
            {
                // The previous report (if any) stays in the tree.
                btnExport.Enabled = report != null;
                SetStatus(s["W_Stopped"], false);
                if (booksAfterStop)
                {
                    booksAfterStop = false;
                    BeginInvoke(new Action(ChooseBooks));
                }
                if (ScanFinished != null) ScanFinished(this, EventArgs.Empty);
                return;
            }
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

        /// <summary>Shows a finding's full text, wrapped, under its line when the line is cut off (1.13, 1.14).</summary>
        private void ShowTreeTip(TreeNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.ToolTipText) || node.Bounds.Right <= tree.ClientSize.Width) { treeTip.Hide(); return; }
            Rectangle near = new Rectangle(8, node.Bounds.Top, tree.ClientSize.Width - 16, node.Bounds.Height);
            treeTip.Show(node, node.ToolTipText, near, tree.ClientSize.Width - 16);
        }

        /// <summary>The places list (1.14): a cut-off cell's whole text, wrapped, under its row, inside the list.</summary>
        private void ShowGridTip(int row, int col)
        {
            if (row < 0 || col < 0 || row >= shown.Count) { gridTip.Hide(); return; }
            Place p = shown[row];
            string text = col == 0 ? (p.Book > 0 ? p.Reference : "") : p.Text;
            Rectangle cell = grid.GetCellDisplayRectangle(col, row, false);
            if (string.IsNullOrEmpty(text) || cell.Width <= 0
                || TextRenderer.MeasureText(text, grid.Font).Width + 6 <= cell.Width) { gridTip.Hide(); return; }
            gridTip.Show(row * 2 + col, text, new Rectangle(cell.Left, cell.Top, cell.Width, cell.Height), grid.ClientSize.Width - 8);
        }

        private void FillTree()
        {
            treeTip.Hide();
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

        /// <summary>
        /// Shows the advice with its key words highlighted (1.11, AdviceMarks): the level word as a badge in the
        /// level's colour, the action verbs bold in dark orange-red. RichTextBox keeps line breaks as "\n", so the
        /// positions are worked out on that form.
        /// </summary>
        private void ShowAdvice(string advice, Level level, int levelStart, int levelLength)
        {
            if (levelStart > 0)
                levelStart -= CountOf(advice.Substring(0, levelStart), "\r\n");
            string text = advice.Replace("\r\n", "\n");
            txtAdvice.SuspendLayout();
            txtAdvice.Text = text;
            try
            {
                if (adviceBold == null) adviceBold = new Font(txtAdvice.Font, FontStyle.Bold);
                Color verb = ColorTranslator.FromHtml(HtmlExport.LevelColor(Level.Problem));
                foreach (Mark m in AdviceMarks.Find(text, s, levelStart, levelLength))
                {
                    txtAdvice.Select(m.Start, m.Length);
                    txtAdvice.SelectionFont = adviceBold;
                    if (m.Kind == MarkKind.Level)
                    {
                        txtAdvice.SelectionBackColor = ColorTranslator.FromHtml(HtmlExport.LevelColor(level));
                        txtAdvice.SelectionColor = ColorTranslator.FromHtml(HtmlExport.LevelTextColor(level));
                    }
                    else txtAdvice.SelectionColor = verb;
                }
            }
            catch (Exception) { }   // the plain text is still there
            txtAdvice.Select(0, 0);
            txtAdvice.ScrollToCaret();
            txtAdvice.ResumeLayout();
        }

        private static int CountOf(string text, string part)
        {
            int n = 0;
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        private void ShowSelection()
        {
            TreeNode node = tree.SelectedNode;
            Section sec = node == null ? null : node.Tag as Section ?? (node.Parent != null ? node.Parent.Tag as Section : null);
            Finding f = node == null ? null : node.Tag as Finding;
            string advice = sec != null ? sec.Advice : "";
            int levelStart = -1, levelLength = 0;
            if (f != null)
            {
                string chg = HtmlExport.Change(f, s);
                // The level word gets its shape (1.11; the colour is never the only sign) and a badge below.
                string levelWord = HtmlExport.LevelMark(f.Level) + " " + s["Level_" + f.Level];
                string levelLine = s.F("W_LevelLine", levelWord, f.Text);
                advice = levelLine + (chg.Length > 0 ? "  (" + chg + ")" : "") + Environment.NewLine + Environment.NewLine + advice;
                levelStart = levelLine.IndexOf(levelWord, StringComparison.Ordinal);
                levelLength = levelStart >= 0 ? levelWord.Length : 0;
                // The plain "what to do" line comes first (the user's request, 1.1).
                if (f.Action.Length > 0)
                {
                    string before = f.Action + Environment.NewLine + Environment.NewLine;
                    advice = before + advice;
                    if (levelStart >= 0) levelStart += before.Length;
                }
            }
            if (f != null)
            {
                // A book in the list of a basic check runs that check on it (1.24, the user's request). Before the
                // tree's double-click line, which stays the last line (the guide says so).
                if (RunsCheckFromGrid(f) && f.Places.Any(x => x.Book > 0))
                    advice += Environment.NewLine + Environment.NewLine + s["W_DoubleClickRun"];
                string opens = DoubleClickText(f);
                if (opens.Length > 0) advice += Environment.NewLine + Environment.NewLine + opens;
            }
            if (f == null) advice += Environment.NewLine + Environment.NewLine + s["W_SelectFinding"];
            else if (f.Places.Count == 0) advice += Environment.NewLine + Environment.NewLine + s["W_NoPlaces"];
            ShowAdvice(advice, f != null ? f.Level : Level.Info, levelStart, levelLength);
            shown = f != null ? f.Places : new List<Place>();
            current = f;
            gridTip.Hide();
            grid.RowCount = 0;
            grid.RowCount = shown.Count;
            grid.Invalidate();
            UpdateOpenButton();
        }

        /// <summary>Set by the plugin (Paratext's own tools) or the test host; null = no "Open in Paratext" button.</summary>
        public IOpenInParatext Opener
        {
            get { return opener; }
            set { opener = value; btnOpen.Visible = value != null; UpdateOpenButton(); if (report != null) ShowSelection(); }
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

        /// <summary>Only a basic check is run on one book; the other tools open on the place's book when there is one.</summary>
        private static bool OpenNeedsBook(string target)
        {
            return target.StartsWith("check:", StringComparison.Ordinal);
        }

        /// <summary>The tools that open at a book: the selected or first place's, else none (Paratext then shows the start).</summary>
        private static bool OpensAtBook(string target)
        {
            foreach (string k in new[] { "check:", "wordlist", "terms", "parallel", "refsettings" })
                if (target.StartsWith(k, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// The advice's last line (1.14): what a double-click on the line opens, in Paratext's own words, or why it
        /// cannot (a plugin that is not installed). "" when nothing opens.
        /// </summary>
        private string DoubleClickText(Finding f)
        {
            string target = Scanner.DoubleClickTarget(f);
            if (target.Length == 0 || opener == null) return "";
            string label = OpenLabel(target);
            if (label.Length == 0) return "";
            if (!opener.CanOpen(target))
                return target.StartsWith("plugin:", StringComparison.Ordinal) ? s.F("W_PluginMissing", label) : "";
            return s.F("W_DoubleClick", label);
        }

        /// <summary>The name of what a target opens ("the Punctuation inventory and ..."), from the Op_* strings.</summary>
        internal string OpenLabel(string target)
        {
            string[] parts = target.Split(':');
            string key;
            switch (parts[0])
            {
                case "inventory": key = "Op_inv_" + (parts.Length > 1 ? parts[1].Replace("+", "_") : ""); break;
                case "plugin": key = "Op_plugin_" + (parts.Length > 1 ? parts[1] : ""); break;
                case "properties": key = "Op_properties_" + (parts.Length > 1 ? parts[1] : "0"); break;
                case "refsettings": key = parts.Length > 1 ? "Op_refsettings_booknames" : "Op_refsettings"; break;
                case "notes": key = "Op_notes_" + (parts.Length > 1 ? parts[1] : "4"); break;
                case "check": key = "Op_check"; break;
                default: key = "Op_" + parts[0]; break;
            }
            if (!s.Has(key)) return "";
            string text = s[key];
            if (parts[0] == "plugin" && parts.Length > 2) text = s.F("Op_plugin_check", text, CheckName(parts[2]));
            return text;
        }

        /// <summary>A Phils Custom (cms) Checks check's name for the advice: the finding's own wording is not at hand, so the catalog id's.</summary>
        private string CheckName(string catalogId)
        {
            string key = "Op_cms_" + catalogId;
            return s.Has(key) ? s[key] : catalogId;
        }

        /// <summary>Opens the selected finding's double-click target (1.14).</summary>
        private void OpenFromTree()
        {
            Finding f = current;
            if (opener == null || f == null) return;
            string target = Scanner.DoubleClickTarget(f);
            if (target.Length == 0 || !opener.CanOpen(target)) return;
            OpenTarget(target);
        }

        private void OpenTarget(string target)
        {
            int book = OpensAtBook(target) ? OpenBook() : 0;
            if (OpenNeedsBook(target) && book <= 0) return;
            string why = opener.Open(target, book, 0);
            if (why != null)
                MessageBox.Show(this, s.F("W_OpenFailed", why), s["ToolName"], MessageBoxButtons.OK, MessageBoxIcon.Information);
            else if (OpenNeedsBook(target) && !worker.IsBusy)
            {
                // 1.25: a check that finds nothing shows no list in Paratext, so say here that it ran.
                string id = target.Substring(target.IndexOf(':') + 1);
                string name = s.Has("Check_" + id) ? s["Check_" + id] : id;
                SetStatus(s.F("W_CheckStarted", name, Books.Code(book)), true);
            }
        }

        private void UpdateOpenButton()
        {
            if (btnOpen == null) return;
            bool can = opener != null && current != null && current.Open.Length > 0 && opener.CanOpen(current.Open);
            int book = can && OpensAtBook(current.Open) ? OpenBook() : 0;
            if (can && OpenNeedsBook(current.Open) && book <= 0) can = false;
            btnOpen.Enabled = can;
            btnOpen.Text = book > 0 ? s.F("W_OpenBook", Books.Code(book)) : s["W_Open"];
        }

        /// <summary>"Open in Paratext" (1.5): the tool that deals with the finding, filtered, on the selected place's book.</summary>
        private void OpenSelected()
        {
            if (opener == null || current == null || current.Open.Length == 0) return;
            OpenTarget(current.Open);
        }

        private void OnCellValueNeeded(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= shown.Count) return;
            Place p = shown[e.RowIndex];
            e.Value = e.ColumnIndex == 0 ? (p.Book > 0 ? p.Reference : "") : p.Text;
        }

        /// <summary>A basic check's finding whose check Paratext can run on one book (1.24).</summary>
        private bool RunsCheckFromGrid(Finding f)
        {
            return opener != null && f != null && f.Open.StartsWith("check:", StringComparison.Ordinal) && opener.CanOpen(f.Open);
        }

        /// <summary>
        /// Double-click or Enter on a place (1.24, the user's request): under a basic check, run that check on the row's
        /// book; anywhere else, go to the place. The Go to button always goes to the place.
        /// </summary>
        private void GridActivate()
        {
            if (grid.CurrentRow == null) return;
            int i = grid.CurrentRow.Index;
            if (i >= 0 && i < shown.Count && shown[i].Book > 0 && RunsCheckFromGrid(current))
            {
                OpenTarget(current.Open);
                return;
            }
            GoToSelected();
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
