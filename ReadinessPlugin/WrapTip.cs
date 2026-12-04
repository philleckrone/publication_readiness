using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace PublicationReadiness
{
    /// <summary>
    /// A tooltip that wraps its text into several lines and stays inside its control (1.13 for the tree,
    /// 1.14 shared with the places list; the user's request: Windows' own tooltips were one long line that
    /// covered the right side or ran off the screen). The text is broken into lines here, so the box is
    /// multi-line even where Windows ignores the owner-drawn size.
    /// </summary>
    internal sealed class WrapTip : IDisposable
    {
        private const int Pad = 6;
        private static readonly TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

        private readonly Control owner;
        private readonly ToolTip tip = new ToolTip { OwnerDraw = true, UseAnimation = false, UseFading = false, ShowAlways = true };
        private string shownText;
        private Size shownSize;

        public WrapTip(Control owner)
        {
            this.owner = owner;
            tip.Popup += delegate(object o, PopupEventArgs e) { if (shownText != null) e.ToolTipSize = shownSize; };
            tip.Draw += OnDraw;
        }

        /// <summary>Whatever is shown now ("" when hidden): the key the caller compares with.</summary>
        public object ShownFor { get; private set; }

        /// <summary>
        /// Shows the text wrapped to at most maxWidth pixels, just below the given rectangle of the owner
        /// (above it when there is no room below), starting at its left edge, and never past the owner.
        /// </summary>
        public void Show(object key, string text, Rectangle near, int maxWidth)
        {
            if (string.IsNullOrEmpty(text)) { Hide(); return; }
            if (key != null && Equals(key, ShownFor)) return;
            Font font = owner.Font;
            maxWidth = Math.Max(120, Math.Min(maxWidth, owner.ClientSize.Width - 8));
            string wrapped = WrapLines(text, font, maxWidth - 2 * Pad);
            Size t = TextRenderer.MeasureText(wrapped, font, new Size(int.MaxValue, int.MaxValue), Flags);
            shownText = wrapped;
            shownSize = new Size(Math.Min(maxWidth, t.Width + 2 * Pad), t.Height + 2 * Pad);
            int x = Math.Max(4, Math.Min(near.Left, owner.ClientSize.Width - shownSize.Width - 4));
            int y = near.Bottom + 2;
            if (y + shownSize.Height > owner.ClientSize.Height && near.Top - shownSize.Height - 2 >= 0)
                y = near.Top - shownSize.Height - 2;
            ShownFor = key;
            tip.Show(wrapped, owner, x, y);
        }

        public void Hide()
        {
            if (ShownFor == null && shownText == null) return;
            ShownFor = null;
            shownText = null;
            tip.Hide(owner);
        }

        private void OnDraw(object sender, DrawToolTipEventArgs e)
        {
            using (var back = new SolidBrush(Color.FromArgb(255, 255, 238)))
                e.Graphics.FillRectangle(back, e.Bounds);
            Rectangle r = e.Bounds;
            r.Width -= 1;
            r.Height -= 1;
            e.Graphics.DrawRectangle(SystemPens.ControlDark, r);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, owner.Font, Rectangle.Inflate(e.Bounds, -Pad, -Pad), SystemColors.InfoText, Flags);
        }

        /// <summary>
        /// The text broken into lines no wider than width: at spaces, and a word longer than a line by
        /// characters. Existing line breaks are kept.
        /// </summary>
        internal static string WrapLines(string text, Font font, int width)
        {
            var lines = new List<string>();
            foreach (string para in text.Replace("\r\n", "\n").Split('\n'))
            {
                var line = new StringBuilder();
                foreach (string word in para.Split(' '))
                {
                    string candidate = line.Length == 0 ? word : line + " " + word;
                    if (Width(candidate, font) <= width) { line.Length = 0; line.Append(candidate); continue; }
                    if (line.Length > 0) { lines.Add(line.ToString()); line.Length = 0; }
                    string rest = word;
                    while (rest.Length > 1 && Width(rest, font) > width)
                    {
                        int n = rest.Length - 1;
                        while (n > 1 && Width(rest.Substring(0, n), font) > width) n--;
                        lines.Add(rest.Substring(0, n));
                        rest = rest.Substring(n);
                    }
                    line.Append(rest);
                }
                lines.Add(line.ToString());
            }
            return string.Join("\n", lines.ToArray());
        }

        private static int Width(string s, Font font)
        {
            return TextRenderer.MeasureText(s, font, new Size(int.MaxValue, int.MaxValue), Flags).Width;
        }

        public void Dispose()
        {
            tip.Dispose();
        }
    }
}
