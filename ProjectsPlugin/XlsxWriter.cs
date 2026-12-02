using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace PublicationReadiness
{
    /// <summary>The cell looks the sheet offers (index = position in styles.xml's cellXfs).</summary>
    public enum CellStyle
    {
        Normal = 0,
        Bold = 1,
        Header = 2,
        Title = 3,
        Ok = 4,
        Info = 5,
        Warn = 6,
        Problem = 7,
        OkBold = 8,
        InfoBold = 9,
        WarnBold = 10,
        ProblemBold = 11,
        Muted = 12,
    }

    public sealed class XlsxCell
    {
        public string Text;          // a text cell, or
        public double? Number;       // a number cell; both null = empty (but styled)
        public CellStyle Style;

        public static XlsxCell Of(string text, CellStyle style = CellStyle.Normal)
        {
            return new XlsxCell { Text = text, Style = style };
        }

        public static XlsxCell Of(double number, CellStyle style = CellStyle.Normal)
        {
            return new XlsxCell { Number = number, Style = style };
        }
    }

    public sealed class XlsxRow
    {
        public readonly List<XlsxCell> Cells = new List<XlsxCell>();
        /// <summary>0 = top level; 1 = grouped under the row above (Excel's outline).</summary>
        public int OutlineLevel;
        public bool Hidden;
        /// <summary>Set on a top-level row whose grouped rows below are hidden (shows the + button).</summary>
        public bool Collapsed;
    }

    /// <summary>
    /// Writes a one-sheet .xlsx (Office Open XML) with plain inline strings, a few fixed styles, column
    /// widths, frozen panes and row outlines. A zip of hand-written XML parts, so nothing but .NET is
    /// needed; Excel and LibreOffice open it.
    /// </summary>
    public sealed class XlsxWriter
    {
        public string SheetName = "Sheet1";
        public readonly List<XlsxRow> Rows = new List<XlsxRow>();
        public readonly List<double> ColumnWidths = new List<double>();
        public int FreezeColumns, FreezeRows;

        public XlsxRow AddRow(params XlsxCell[] cells)
        {
            var row = new XlsxRow();
            row.Cells.AddRange(cells);
            Rows.Add(row);
            return row;
        }

        public void Save(string path)
        {
            string folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string temp = path + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                Part(zip, "[Content_Types].xml", ContentTypes);
                Part(zip, "_rels/.rels", RootRels);
                Part(zip, "xl/workbook.xml", Workbook());
                Part(zip, "xl/_rels/workbook.xml.rels", WorkbookRels);
                Part(zip, "xl/styles.xml", Styles);
                Part(zip, "xl/worksheets/sheet1.xml", Sheet());
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        private static void Part(ZipArchive zip, string name, string xml)
        {
            ZipArchiveEntry e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(e.Open(), new UTF8Encoding(false)))
                w.Write(xml);
        }

        private const string Head = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";
        private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        private const string ContentTypes = Head +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
            "</Types>";

        private const string RootRels = Head +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"" + Rel + "/officeDocument\" Target=\"xl/workbook.xml\"/>" +
            "</Relationships>";

        private const string WorkbookRels = Head +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"" + Rel + "/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"" + Rel + "/styles\" Target=\"styles.xml\"/>" +
            "</Relationships>";

        private string Workbook()
        {
            // Excel refuses sheet names over 31 characters or with []:*?/\
            string name = SheetName ?? "Sheet1";
            foreach (char c in "[]:*?/\\") name = name.Replace(c, ' ');
            if (name.Length > 31) name = name.Substring(0, 31);
            return Head + "<workbook xmlns=\"" + Main + "\" xmlns:r=\"" + Rel + "\"><sheets>" +
                "<sheet name=\"" + Esc(name) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>";
        }

        // Fills (light, so black text stays readable): the tool's green / blue / orange / red.
        private static readonly string Styles = Head +
            "<styleSheet xmlns=\"" + Main + "\">" +
            "<fonts count=\"3\">" +
            "<font><sz val=\"11\"/><name val=\"Calibri\"/></font>" +
            "<font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font>" +
            "<font><b/><sz val=\"14\"/><name val=\"Calibri\"/></font>" +
            "</fonts>" +
            "<fills count=\"8\">" +
            "<fill><patternFill patternType=\"none\"/></fill>" +
            "<fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFA9C8F5\"/></patternFill></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFEEF2F8\"/></patternFill></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF4D6CC\"/></patternFill></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE08A6E\"/></patternFill></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE0E0E0\"/></patternFill></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF5F5F5\"/></patternFill></fill>" +
            "</fills>" +
            "<borders count=\"2\"><border/>" +
            "<border><left style=\"thin\"><color rgb=\"FFD0D0D0\"/></left><right style=\"thin\"><color rgb=\"FFD0D0D0\"/></right>" +
            "<top style=\"thin\"><color rgb=\"FFD0D0D0\"/></top><bottom style=\"thin\"><color rgb=\"FFD0D0D0\"/></bottom></border>" +
            "</borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"13\">" +
            X(0, 0, 0, false) +   // Normal
            X(1, 0, 0, false) +   // Bold
            X(1, 6, 1, true) +    // Header
            X(2, 0, 0, false, false) +   // Title (no wrap: it runs on across the empty cells to its right)
            X(0, 2, 1, true) + X(0, 3, 1, true) + X(0, 4, 1, true) + X(0, 5, 1, true) +   // levels
            X(1, 2, 1, true) + X(1, 3, 1, true) + X(1, 4, 1, true) + X(1, 5, 1, true) +   // levels, bold
            X(0, 7, 1, true) +    // Muted (light grey, for empty project cells)
            "</cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";

        private static string X(int font, int fill, int border, bool center, bool wrap = true)
        {
            return "<xf numFmtId=\"0\" fontId=\"" + font + "\" fillId=\"" + fill + "\" borderId=\"" + border + "\" xfId=\"0\"" +
                (font > 0 ? " applyFont=\"1\"" : "") + (fill > 0 ? " applyFill=\"1\"" : "") + (border > 0 ? " applyBorder=\"1\"" : "") +
                " applyAlignment=\"1\"><alignment vertical=\"top\"" + (wrap ? " wrapText=\"1\"" : "") + (center ? " horizontal=\"center\"" : "") + "/></xf>";
        }

        private string Sheet()
        {
            var sb = new StringBuilder(Head);
            sb.Append("<worksheet xmlns=\"").Append(Main).Append("\" xmlns:r=\"").Append(Rel).Append("\">");
            // The + / - buttons of a group sit on the row ABOVE its rows (the section row).
            sb.Append("<sheetPr><outlinePr summaryBelow=\"0\"/></sheetPr>");
            sb.Append("<sheetViews><sheetView workbookViewId=\"0\"");
            if (FreezeColumns > 0 || FreezeRows > 0)
            {
                string top = Ref(FreezeColumns, FreezeRows);
                string pane = FreezeColumns > 0 && FreezeRows > 0 ? "bottomRight" : FreezeRows > 0 ? "bottomLeft" : "topRight";
                sb.Append("><pane");
                if (FreezeColumns > 0) sb.Append(" xSplit=\"").Append(FreezeColumns).Append('"');
                if (FreezeRows > 0) sb.Append(" ySplit=\"").Append(FreezeRows).Append('"');
                sb.Append(" topLeftCell=\"").Append(top).Append("\" activePane=\"").Append(pane).Append("\" state=\"frozen\"/>");
                sb.Append("<selection pane=\"").Append(pane).Append("\" activeCell=\"").Append(top).Append("\" sqref=\"").Append(top).Append("\"/>");
                sb.Append("</sheetView>");
            }
            else sb.Append("/>");
            sb.Append("</sheetViews>");
            sb.Append("<sheetFormatPr defaultRowHeight=\"15\" outlineLevelRow=\"1\"/>");
            if (ColumnWidths.Count > 0)
            {
                sb.Append("<cols>");
                for (int i = 0; i < ColumnWidths.Count; i++)
                    sb.Append("<col min=\"").Append(i + 1).Append("\" max=\"").Append(i + 1).Append("\" width=\"")
                      .Append(ColumnWidths[i].ToString("0.##", CultureInfo.InvariantCulture)).Append("\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            for (int r = 0; r < Rows.Count; r++)
            {
                XlsxRow row = Rows[r];
                sb.Append("<row r=\"").Append(r + 1).Append('"');
                if (row.OutlineLevel > 0) sb.Append(" outlineLevel=\"").Append(row.OutlineLevel).Append('"');
                if (row.Hidden) sb.Append(" hidden=\"1\"");
                if (row.Collapsed) sb.Append(" collapsed=\"1\"");
                sb.Append('>');
                for (int c = 0; c < row.Cells.Count; c++)
                {
                    XlsxCell cell = row.Cells[c];
                    if (cell == null) continue;
                    sb.Append("<c r=\"").Append(Ref(c, r)).Append('"');
                    if ((int)cell.Style != 0) sb.Append(" s=\"").Append((int)cell.Style).Append('"');
                    if (cell.Number.HasValue)
                        sb.Append("><v>").Append(cell.Number.Value.ToString("R", CultureInfo.InvariantCulture)).Append("</v></c>");
                    else if (cell.Text != null)
                        sb.Append(" t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(Esc(cell.Text)).Append("</t></is></c>");
                    else sb.Append("/>");
                }
                sb.Append("</row>");
            }
            sb.Append("</sheetData></worksheet>");
            return sb.ToString();
        }

        /// <summary>"A1" style reference of a zero-based column and row.</summary>
        public static string Ref(int col, int row)
        {
            string letters = "";
            int n = col + 1;
            while (n > 0)
            {
                int m = (n - 1) % 26;
                letters = (char)('A' + m) + letters;
                n = (n - 1) / 26;
            }
            return letters + (row + 1).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>XML-escapes text and drops characters XML 1.0 does not allow.</summary>
        private static string Esc(string text)
        {
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { sb.Append(c).Append(text[++i]); continue; }
                if (char.IsSurrogate(c)) continue;
                if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') continue;
                if (c == 0xFFFE || c == 0xFFFF) continue;
                sb.Append(c);
            }
            return SecurityElement.Escape(sb.ToString());
        }
    }
}
