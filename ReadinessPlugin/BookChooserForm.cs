using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace PublicationReadiness
{
    /// <summary>Chooses the books to be published: the project's books with tick boxes and quick choices
    /// (a copy of BT Reapproval's chooser), or (1.7) one or more of the project's Paratext priorities.</summary>
    public sealed class BookChooserForm : Form
    {
        private readonly IList<int> books;
        private readonly CheckedListBox list = new CheckedListBox();
        private readonly List<Priority> priorities;
        private readonly CheckedListBox priorityList = new CheckedListBox();
        private readonly RadioButton usePriorities = new RadioButton();
        private readonly RadioButton useBooks = new RadioButton();
        private readonly RadioButton useOwn = new RadioButton();
        private readonly bool hasOwn;
        private readonly FlowLayoutPanel quick = new FlowLayoutPanel();
        private bool[] bookTicks;   // the user's own book ticks, kept while priorities are previewed

        public BookChooserForm(IList<int> books, Func<int, bool> isIncluded, Strings s, Font font)
            : this(books, isIncluded, s, font, null, null)
        {
        }

        public BookChooserForm(IList<int> books, Func<int, bool> isIncluded, Strings s, Font font,
            List<Priority> projectPriorities, ICollection<string> chosenPriorities)
            : this(books, isIncluded, s, font, projectPriorities, chosenPriorities, null, false)
        {
        }

        /// <param name="ownLabel">The several-projects tool (1.7): a first choice "Each project's own saved choice"; null = none.</param>
        public BookChooserForm(IList<int> books, Func<int, bool> isIncluded, Strings s, Font font,
            List<Priority> projectPriorities, ICollection<string> chosenPriorities, string ownLabel, bool ownChosen)
        {
            this.books = books;
            priorities = projectPriorities ?? new List<Priority>();
            hasOwn = ownLabel != null;
            Text = s["B_Title"];
            Name = "BookChooserForm";
            AutoScaleMode = AutoScaleMode.Font;
            Font = font;
            ClientSize = new Size(600, priorities.Count > 0 ? 680 : 540);
            MinimumSize = new Size(460, 400);
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;

            var table = new TableLayoutPanel();
            table.Dock = DockStyle.Fill;
            table.Padding = new Padding(10);
            table.ColumnCount = 2;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.RowCount = 6;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // intro
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // "Paratext priorities" (1.7)
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, priorities.Count > 0 ? Math.Min(8, priorities.Count) * (font.Height + 4) + 8 : 0));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // "The books ticked below"
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));  // books
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // OK / Cancel

            var intro = new Label();
            intro.AutoSize = true;
            intro.MaximumSize = new Size(520, 0);
            intro.Text = s["B_Intro"];
            intro.Margin = new Padding(3, 0, 3, 6);
            if (hasOwn)
            {
                // The several-projects tool: "Each project's own saved choice" first (1.7).
                var head = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
                intro.Text = s["M_BooksIntro"];
                useOwn.Name = "UseOwn";
                useOwn.Text = ownLabel;
                useOwn.AutoSize = true;
                useOwn.Margin = new Padding(3, 0, 3, 6);
                head.Controls.Add(intro);
                head.Controls.Add(useOwn);
                table.Controls.Add(head, 0, 0);
                table.SetColumnSpan(head, 2);
            }
            else
            {
                table.Controls.Add(intro, 0, 0);
                table.SetColumnSpan(intro, 2);
            }

            list.Name = "Books";
            list.ItemCheck += delegate(object o, ItemCheckEventArgs e) { if (!UsingPriorities && bookTicks != null) bookTicks[e.Index] = e.NewValue == CheckState.Checked; };
            list.Dock = DockStyle.Fill;
            list.CheckOnClick = true;
            list.MultiColumn = true;
            list.ColumnWidth = 80;
            list.IntegralHeight = false;
            foreach (int b in books)
                list.Items.Add(Books.Code(b), isIncluded(b));
            table.Controls.Add(list, 0, 4);

            // Paratext priorities (1.7): shown only when the project has some.
            usePriorities.Name = "UsePriorities";
            usePriorities.Text = s["B_UsePriorities"];
            usePriorities.AutoSize = true;
            useBooks.Name = "UseBooks";
            useBooks.Text = s["B_UseBooks"];
            useBooks.AutoSize = true;
            useBooks.Margin = new Padding(3, 8, 3, 3);
            priorityList.Name = "Priorities";
            priorityList.Dock = DockStyle.Fill;
            priorityList.CheckOnClick = true;
            priorityList.IntegralHeight = false;
            priorityList.Margin = new Padding(20, 0, 3, 3);
            foreach (Priority p in priorities)
            {
                int n = p.Books.Keys.Count(books.Contains);
                bool chosen = chosenPriorities != null && chosenPriorities.Any(id => string.Equals(id, p.Id, StringComparison.OrdinalIgnoreCase));
                priorityList.Items.Add(s.F(p.HasPartialBooks ? "B_PriorityBooksPartial" : "B_PriorityBooks", p.Name(s.Language), n), chosen);
            }
            if (priorities.Count > 0)
            {
                table.Controls.Add(usePriorities, 0, 1);
                table.SetColumnSpan(usePriorities, 2);
                table.Controls.Add(priorityList, 0, 2);
                table.SetColumnSpan(priorityList, 2);
            }
            if (priorities.Count > 0 || hasOwn)
            {
                table.Controls.Add(useBooks, 0, 3);
                table.SetColumnSpan(useBooks, 2);
            }
            bookTicks = books.Select(b => isIncluded(b)).ToArray();
            bool startWithPriorities = !ownChosen && priorities.Count > 0 && priorityList.CheckedItems.Count > 0;
            useOwn.Checked = hasOwn && ownChosen;
            usePriorities.Checked = startWithPriorities;
            useBooks.Checked = !startWithPriorities && !useOwn.Checked;
            // The three choices sit in different panels, which Windows Forms would treat as separate radio groups.
            foreach (RadioButton rb in new[] { useOwn, usePriorities, useBooks })
            {
                RadioButton me = rb;
                me.CheckedChanged += delegate
                {
                    if (me.Checked)
                        foreach (RadioButton other in new[] { useOwn, usePriorities, useBooks })
                            if (other != me && other.Checked) other.Checked = false;
                    ShowMode();
                };
            }
            priorityList.ItemCheck += delegate { BeginInvoke(new MethodInvoker(ShowMode)); };

            quick.FlowDirection = FlowDirection.TopDown;
            quick.AutoSize = true;
            quick.WrapContents = false;
            quick.Margin = new Padding(8, 0, 0, 0);
            quick.Controls.Add(QuickButton(s["B_All"], b => true));
            quick.Controls.Add(QuickButton(s["B_None"], b => false));
            quick.Controls.Add(QuickButton(s["B_OT"], b => b >= 1 && b <= 39));
            quick.Controls.Add(QuickButton(s["B_NT"], b => b >= 40 && b <= 66));
            if (books.Any(b => b > 66 && Books.IsScripture(b)))
                quick.Controls.Add(ToggleButton(s["B_Deutero"], b => b > 66 && Books.IsScripture(b)));
            if (books.Any(b => !Books.IsScripture(b)))
                quick.Controls.Add(ToggleButton(s["B_Other"], b => !Books.IsScripture(b)));
            table.Controls.Add(quick, 1, 4);

            var buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.AutoSize = true;
            buttons.Dock = DockStyle.Fill;
            buttons.Margin = new Padding(0, 8, 0, 0);
            var cancel = MakeButton(s["B_Cancel"]);
            cancel.DialogResult = DialogResult.Cancel;
            var ok = MakeButton(s["B_Ok"]);
            ok.Click += delegate
            {
                if (UseOwn) { DialogResult = DialogResult.OK; Close(); return; }
                if (UsingPriorities && priorityList.CheckedItems.Count == 0)
                {
                    MessageBox.Show(this, s["B_NoPriorityChosen"], s["B_Title"], MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (!UsingPriorities && list.CheckedItems.Count == 0)
                {
                    MessageBox.Show(this, s["B_NoneChosen"], s["B_Title"], MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                DialogResult = DialogResult.OK;
                Close();
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            table.Controls.Add(buttons, 0, 5);
            table.SetColumnSpan(buttons, 2);
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(table);
            ShowMode();
        }

        private bool UsingPriorities
        {
            get { return priorities.Count > 0 && usePriorities.Checked; }
        }

        /// <summary>The several-projects tool: "Each project's own saved choice" is chosen.</summary>
        public bool UseOwn
        {
            get { return hasOwn && useOwn.Checked; }
        }

        /// <summary>Priorities chosen: the book list is greyed and shows their books (a preview);
        /// books chosen: the list shows the user's own ticks again.</summary>
        private void ShowMode()
        {
            if (IsDisposed) return;
            bool pr = UsingPriorities;
            bool own = UseOwn;
            priorityList.Enabled = pr;
            list.Enabled = !pr && !own;
            quick.Enabled = !pr && !own;
            if (pr)
            {
                var inPriorities = new HashSet<int>();
                foreach (int i in priorityList.CheckedIndices) foreach (int b in priorities[i].Books.Keys) inPriorities.Add(b);
                for (int i = 0; i < books.Count; i++) list.SetItemChecked(i, inPriorities.Contains(books[i]));
            }
            else
            {
                for (int i = 0; i < books.Count; i++) list.SetItemChecked(i, bookTicks[i]);
            }
        }

        /// <summary>The codes of the books left unticked, separated by spaces ("" when all are ticked).
        /// With priorities chosen, the books ticked before are kept here (for when the priorities are dropped).</summary>
        public string ExcludedBooks
        {
            get
            {
                var excluded = new List<string>();
                for (int i = 0; i < books.Count; i++)
                    if (!(UsingPriorities ? bookTicks[i] : list.GetItemChecked(i))) excluded.Add(Books.Code(books[i]));
                return string.Join(" ", excluded.ToArray());
            }
        }

        /// <summary>The ids of the chosen priorities (empty = a book choice).</summary>
        public List<string> PriorityIds
        {
            get
            {
                var ids = new List<string>();
                if (UsingPriorities) foreach (int i in priorityList.CheckedIndices) ids.Add(priorities[i].Id);
                return ids;
            }
        }

        /// <summary>A quick choice: ticks exactly the books it selects.</summary>
        private Button QuickButton(string text, Func<int, bool> select)
        {
            Button b = MakeButton(text);
            b.Margin = new Padding(0, 0, 0, 6);
            b.Dock = DockStyle.Fill;
            b.Click += delegate
            {
                for (int i = 0; i < books.Count; i++)
                    list.SetItemChecked(i, select(books[i]));
            };
            return b;
        }

        /// <summary>Adds or takes away a group: ticks them all, or unticks them all when all are ticked.</summary>
        private Button ToggleButton(string text, Func<int, bool> group)
        {
            Button b = MakeButton(text);
            b.Margin = new Padding(0, 0, 0, 6);
            b.Dock = DockStyle.Fill;
            b.Click += delegate
            {
                bool allTicked = true;
                for (int i = 0; i < books.Count; i++)
                    if (group(books[i]) && !list.GetItemChecked(i)) allTicked = false;
                for (int i = 0; i < books.Count; i++)
                    if (group(books[i])) list.SetItemChecked(i, !allTicked);
            };
            return b;
        }

        private static Button MakeButton(string text)
        {
            var b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(8, 2, 8, 2);
            b.Margin = new Padding(6, 0, 0, 0);
            return b;
        }
    }
}
