using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Exports the visible contents of a DataGridView to Excel (.xlsx) or CSV,
    /// and prints / previews it. Attach once per grid, preferably in the form's
    /// Load event:
    ///     GridExporter.Attach(dgvStockBalance, "Stock Balance");
    /// The grid then gets a right-click export/print menu, Ctrl+Shift+X (Excel),
    /// Ctrl+Shift+E (CSV) and Ctrl+Shift+P (print preview).
    /// </summary>
    public static class GridExporter
    {
        private const string ExportExcelName = "GridExportExcel";
        private const string ExportAllName = "GridExportAll";
        private const string ExportSelectedName = "GridExportSelected";
        private const string PrintName = "GridPrintPreview";

        /// <summary>
        /// Adds an Export menu and the Ctrl+Shift+E shortcut to a grid.
        /// Safe to call more than once; duplicate items are not added.
        /// </summary>
        public static void Attach(DataGridView grid, string defaultFileName)
        {
            if (grid == null)
                return;

            ContextMenuStrip menu = grid.ContextMenuStrip;
            bool ownsMenu = false;

            if (menu == null)
            {
                menu = new ContextMenuStrip();
                grid.ContextMenuStrip = menu;
                ownsMenu = true;
            }

            if (menu.Items.OfType<ToolStripMenuItem>().Any(i => i.Name == ExportAllName))
                return;

            if (menu.Items.Count > 0)
                menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem exportExcel = new ToolStripMenuItem("Export to Excel...")
            {
                Name = ExportExcelName,
                ShortcutKeyDisplayString = "Ctrl+Shift+X"
            };
            exportExcel.Click += delegate { ExportExcel(grid, defaultFileName, grid.FindForm(), false); };
            menu.Items.Add(exportExcel);

            ToolStripMenuItem exportAll = new ToolStripMenuItem("Export to CSV...")
            {
                Name = ExportAllName,
                ShortcutKeyDisplayString = "Ctrl+Shift+E"
            };
            exportAll.Click += delegate { Export(grid, defaultFileName, grid.FindForm(), false); };
            menu.Items.Add(exportAll);

            ToolStripMenuItem exportSelected = new ToolStripMenuItem("Export Selected Rows...")
            {
                Name = ExportSelectedName
            };
            exportSelected.Click += delegate { Export(grid, defaultFileName, grid.FindForm(), true); };
            menu.Items.Add(exportSelected);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem print = new ToolStripMenuItem("Print Preview...")
            {
                Name = PrintName,
                ShortcutKeyDisplayString = "Ctrl+Shift+P"
            };
            print.Click += delegate { Print(grid, defaultFileName, grid.FindForm()); };
            menu.Items.Add(print);

            menu.Opening += delegate
            {
                exportSelected.Enabled = grid.SelectedRows.Count > 0;
            };

            grid.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Control && e.Shift && e.KeyCode == Keys.E)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    Export(grid, defaultFileName, grid.FindForm(), false);
                }
                else if (e.Control && e.Shift && e.KeyCode == Keys.X)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    ExportExcel(grid, defaultFileName, grid.FindForm(), false);
                }
                else if (e.Control && e.Shift && e.KeyCode == Keys.P)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    Print(grid, defaultFileName, grid.FindForm());
                }
            };

            if (ownsMenu)
            {
                grid.Disposed += delegate
                {
                    menu.Dispose();
                };
            }
        }

        /// <summary>
        /// Shows a Save dialog and exports the grid (all rows or selected rows).
        /// </summary>
        public static void Export(
            DataGridView grid,
            string defaultFileName,
            IWin32Window owner = null,
            bool selectedOnly = false)
        {
            if (grid == null)
                return;

            try
            {
                grid.EndEdit();
            }
            catch
            {
                // Ignore; export the committed values.
            }

            List<DataGridViewRow> rows = GetRows(grid, selectedOnly);
            if (rows.Count == 0)
            {
                MessageBox.Show(
                    owner ?? grid.FindForm(),
                    "There is no data to export.",
                    "Export",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Export to CSV";
                dialog.Filter = "CSV (Comma delimited) (*.csv)|*.csv|All files (*.*)|*.*";
                dialog.DefaultExt = "csv";
                dialog.AddExtension = true;
                dialog.OverwritePrompt = true;
                dialog.FileName = BuildFileName(defaultFileName, "csv");

                IWin32Window target = owner ?? grid.FindForm();
                DialogResult result = target == null
                    ? dialog.ShowDialog()
                    : dialog.ShowDialog(target);

                if (result != DialogResult.OK)
                    return;

                try
                {
                    Cursor previous = Cursor.Current;
                    Cursor.Current = Cursors.WaitCursor;

                    try
                    {
                        WriteCsv(grid, rows, dialog.FileName);
                    }
                    finally
                    {
                        Cursor.Current = previous;
                    }

                    string message = string.Format(
                        "{0} row(s) exported successfully.\n\n{1}\n\nOpen the file now?",
                        rows.Count,
                        dialog.FileName);

                    DialogResult open = MessageBox.Show(
                        target,
                        message,
                        "Export Complete",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);

                    if (open == DialogResult.Yes)
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(dialog.FileName)
                            {
                                UseShellExecute = true
                            });
                        }
                        catch
                        {
                            // The file is already saved; failing to open it is not an export failure.
                        }
                    }
                }
                catch (Exception ex)
                {
                    Cursor.Current = Cursors.Default;
                    MessageBox.Show(
                        target,
                        "Export failed.\n\n" + ex.Message,
                        "Export",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
        }

        /// <summary>
        /// Exports all rows to the given path without showing any dialog.
        /// Returns the number of exported rows. Used by tests and automation.
        /// </summary>
        public static int ExportToCsv(DataGridView grid, string path)
        {
            if (grid == null)
                throw new ArgumentNullException("grid");

            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("A file path is required.", "path");

            try
            {
                grid.EndEdit();
            }
            catch
            {
                // Ignore.
            }

            List<DataGridViewRow> rows = GetRows(grid, false);
            WriteCsv(grid, rows, path);
            return rows.Count;
        }

        /// <summary>
        /// Shows a Save dialog and exports the grid to a native .xlsx workbook.
        /// </summary>
        public static void ExportExcel(
            DataGridView grid,
            string defaultFileName,
            IWin32Window owner = null,
            bool selectedOnly = false)
        {
            if (grid == null)
                return;

            try
            {
                grid.EndEdit();
            }
            catch
            {
                // Ignore; export the committed values.
            }

            List<DataGridViewRow> rows = GetRows(grid, selectedOnly);
            if (rows.Count == 0)
            {
                MessageBox.Show(
                    owner ?? grid.FindForm(),
                    "There is no data to export.",
                    "Export",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "Export to Excel";
                dialog.Filter = "Excel Workbook (*.xlsx)|*.xlsx|All files (*.*)|*.*";
                dialog.DefaultExt = "xlsx";
                dialog.AddExtension = true;
                dialog.OverwritePrompt = true;
                dialog.FileName = BuildFileName(defaultFileName, "xlsx");

                IWin32Window target = owner ?? grid.FindForm();
                DialogResult result = target == null
                    ? dialog.ShowDialog()
                    : dialog.ShowDialog(target);

                if (result != DialogResult.OK)
                    return;

                try
                {
                    Cursor previous = Cursor.Current;
                    Cursor.Current = Cursors.WaitCursor;

                    try
                    {
                        WriteXlsx(grid, rows, dialog.FileName);
                    }
                    finally
                    {
                        Cursor.Current = previous;
                    }

                    string message = string.Format(
                        "{0} row(s) exported successfully.\n\n{1}\n\nOpen the file now?",
                        rows.Count,
                        dialog.FileName);

                    DialogResult open = MessageBox.Show(
                        target,
                        message,
                        "Export Complete",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);

                    if (open == DialogResult.Yes)
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(dialog.FileName)
                            {
                                UseShellExecute = true
                            });
                        }
                        catch
                        {
                            // The file is already saved.
                        }
                    }
                }
                catch (Exception ex)
                {
                    Cursor.Current = Cursors.Default;
                    MessageBox.Show(
                        target,
                        "Export failed.\n\n" + ex.Message,
                        "Export",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
        }

        /// <summary>
        /// Writes the grid to a .xlsx file without showing any dialog.
        /// Returns the number of exported rows. Used by tests and automation.
        /// </summary>
        public static int ExportToExcel(DataGridView grid, string path)
        {
            if (grid == null)
                throw new ArgumentNullException("grid");

            if (string.IsNullOrWhiteSpace(path))
                throw new ArgumentException("A file path is required.", "path");

            try
            {
                grid.EndEdit();
            }
            catch
            {
                // Ignore.
            }

            List<DataGridViewRow> rows = GetRows(grid, false);
            WriteXlsx(grid, rows, path);
            return rows.Count;
        }

        /// <summary>
        /// Opens a print preview for the grid using the visible columns.
        /// </summary>
        public static void Print(DataGridView grid, string defaultTitle, IWin32Window owner = null)
        {
            if (grid == null)
                return;

            try
            {
                grid.EndEdit();
            }
            catch
            {
                // Ignore.
            }

            List<DataGridViewColumn> columns = GetColumns(grid);
            List<DataGridViewRow> rows = GetRows(grid, false);

            if (columns.Count == 0 || rows.Count == 0)
            {
                MessageBox.Show(
                    owner ?? grid.FindForm(),
                    "There is no data to print.",
                    "Print",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string title = string.IsNullOrWhiteSpace(defaultTitle)
                ? "Report"
                : PrettifyHeader(defaultTitle);

            PrintState state = new PrintState
            {
                Columns = columns,
                Rows = rows,
                Title = title
            };

            using (PrintDocument document = new PrintDocument())
            {
                document.DocumentName = title;
                document.BeginPrint += delegate
                {
                    state.RowIndex = 0;
                    state.PageNumber = 0;
                };
                document.PrintPage += delegate(object sender, PrintPageEventArgs e)
                {
                    PrintGridPage(e, state);
                };

                using (PrintPreviewDialog preview = new PrintPreviewDialog())
                {
                    preview.Document = document;
                    preview.UseAntiAlias = true;
                    preview.Width = 1024;
                    preview.Height = 720;
                    preview.StartPosition = FormStartPosition.CenterParent;

                    IWin32Window target = owner ?? grid.FindForm();
                    if (target != null)
                        preview.ShowDialog(target);
                    else
                        preview.ShowDialog();
                }
            }
        }

        private static void WriteXlsx(
            DataGridView grid,
            List<DataGridViewRow> rows,
            string path)
        {
            List<DataGridViewColumn> columns = GetColumns(grid);

            if (columns.Count == 0)
                throw new InvalidOperationException("No exportable columns were found.");

            string sheetXml = BuildSheetXml(rows, columns);
            string sheetName = SanitizeSheetName(
                string.IsNullOrWhiteSpace(grid.Name) ? "Export" : grid.Name);

            using (FileStream stream = new FileStream(
                path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                WriteZipEntry(zip, "[Content_Types].xml", ContentTypesXml);
                WriteZipEntry(zip, "_rels/.rels", RootRelsXml);
                WriteZipEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheetName));
                WriteZipEntry(zip, "xl/_rels/workbook.xml.rels", WorkbookRelsXml);
                WriteZipEntry(zip, "xl/styles.xml", StylesXml);
                WriteZipEntry(zip, "xl/worksheets/sheet1.xml", sheetXml);
            }
        }

        private static string BuildSheetXml(
            List<DataGridViewRow> rows,
            List<DataGridViewColumn> columns)
        {
            StringBuilder sheet = new StringBuilder(
                rows.Count * columns.Count * 24 + 2048);

            sheet.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sheet.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            sheet.Append("<sheetViews><sheetView workbookViewId=\"0\">");
            sheet.Append("<pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/>");
            sheet.Append("</sheetView></sheetViews>");

            sheet.Append("<cols>");
            for (int i = 0; i < columns.Count; i++)
            {
                int width = EstimateColumnWidth(columns[i], rows);
                sheet.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<col min=\"{0}\" max=\"{0}\" width=\"{1}\" customWidth=\"1\"/>",
                    i + 1,
                    width);
            }
            sheet.Append("</cols>");

            sheet.Append("<sheetData>");

            sheet.Append("<row r=\"1\" ht=\"20\" customHeight=\"1\">");
            for (int i = 0; i < columns.Count; i++)
                AppendInlineCell(sheet, ColumnLetter(i) + "1", GetHeader(columns[i]), 1);
            sheet.Append("</row>");

            for (int r = 0; r < rows.Count; r++)
            {
                int rowNumber = r + 2;
                sheet.AppendFormat(CultureInfo.InvariantCulture, "<row r=\"{0}\">", rowNumber);

                for (int c = 0; c < columns.Count; c++)
                {
                    string text = GetCellText(rows[r].Cells[columns[c].Index]);
                    string reference = ColumnLetter(c) + rowNumber;
                    string number;

                    if (TryFormatNumber(text, out number))
                    {
                        sheet.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "<c r=\"{0}\" s=\"2\"><v>{1}</v></c>",
                            reference,
                            number);
                    }
                    else
                    {
                        AppendInlineCell(sheet, reference, text, 2);
                    }
                }

                sheet.Append("</row>");
            }

            sheet.Append("</sheetData>");

            sheet.AppendFormat(
                CultureInfo.InvariantCulture,
                "<autoFilter ref=\"A1:{0}{1}\"/>",
                ColumnLetter(columns.Count - 1),
                rows.Count + 1);

            sheet.Append("</worksheet>");
            return sheet.ToString();
        }

        private static void AppendInlineCell(
            StringBuilder sheet,
            string reference,
            string text,
            int style)
        {
            if (string.IsNullOrEmpty(text))
            {
                sheet.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "<c r=\"{0}\" s=\"{1}\"/>",
                    reference,
                    style);
                return;
            }

            sheet.AppendFormat(
                CultureInfo.InvariantCulture,
                "<c r=\"{0}\" s=\"{1}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{2}</t></is></c>",
                reference,
                style,
                XmlEscape(text));
        }

        private static int EstimateColumnWidth(
            DataGridViewColumn column,
            List<DataGridViewRow> rows)
        {
            int max = GetHeader(column).Length;
            int step = Math.Max(1, rows.Count / 200);

            for (int i = 0; i < rows.Count; i += step)
                max = Math.Max(max, GetCellText(rows[i].Cells[column.Index]).Length);

            return Math.Min(42, Math.Max(10, max + 2));
        }

        private static string ColumnLetter(int index)
        {
            StringBuilder builder = new StringBuilder(3);
            int value = index + 1;

            while (value > 0)
            {
                int remainder = (value - 1) % 26;
                builder.Insert(0, (char)('A' + remainder));
                value = (value - 1) / 26;
            }

            return builder.ToString();
        }

        private static bool TryFormatNumber(string text, out string invariant)
        {
            invariant = null;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            string trimmed = text.Trim();

            // Keep codes such as "000123" as text.
            if (trimmed.Length > 1 && trimmed[0] == '0' && trimmed[1] != '.')
                return false;

            if (trimmed.Length > 16)
                return false;

            double value;

            if (!double.TryParse(
                    trimmed,
                    NumberStyles.Number | NumberStyles.AllowLeadingSign,
                    CultureInfo.CurrentCulture,
                    out value))
                return false;

            if (double.IsNaN(value) || double.IsInfinity(value))
                return false;

            invariant = value.ToString("R", CultureInfo.InvariantCulture);
            return true;
        }

        private static string XmlEscape(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            StringBuilder builder = new StringBuilder(value.Length + 8);

            foreach (char c in value)
            {
                switch (c)
                {
                    case '&': builder.Append("&amp;"); break;
                    case '<': builder.Append("&lt;"); break;
                    case '>': builder.Append("&gt;"); break;
                    case '"': builder.Append("&quot;"); break;
                    case '\'': builder.Append("&apos;"); break;
                    default:
                        if (c < 32 && c != '\t' && c != '\n' && c != '\r')
                            builder.Append(' ');
                        else
                            builder.Append(c);
                        break;
                }
            }

            return builder.ToString();
        }

        private static string SanitizeSheetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "Export";

            char[] invalid = new char[]
            {
                ':', '\\', '/', '?', '*', '[', ']'
            };

            foreach (char c in invalid)
                name = name.Replace(c, ' ');

            name = name.Trim();

            if (name.Length > 31)
                name = name.Substring(0, 31);

            return name.Length == 0 ? "Export" : name;
        }

        private static string BuildWorkbookXml(string sheetName)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
                "<sheets><sheet name=\"{0}\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>",
                XmlEscape(sheetName));
        }

        private static void WriteZipEntry(ZipArchive zip, string path, string content)
        {
            ZipArchiveEntry entry = zip.CreateEntry(path, CompressionLevel.Optimal);

            using (Stream stream = entry.Open())
            using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
            }
        }

        private const string ContentTypesXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
            "</Types>";

        private const string RootRelsXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
            "</Relationships>";

        private const string WorkbookRelsXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
            "</Relationships>";

        private const string StylesXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<fonts count=\"2\">" +
            "<font><sz val=\"10\"/><name val=\"Segoe UI\"/></font>" +
            "<font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Segoe UI\"/></font>" +
            "</fonts>" +
            "<fills count=\"3\">" +
            "<fill><patternFill patternType=\"none\"/></fill>" +
            "<fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF2563EB\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
            "</fills>" +
            "<borders count=\"2\">" +
            "<border><left/><right/><top/><bottom/><diagonal/></border>" +
            "<border>" +
            "<left style=\"thin\"><color rgb=\"FFD8DEE9\"/></left>" +
            "<right style=\"thin\"><color rgb=\"FFD8DEE9\"/></right>" +
            "<top style=\"thin\"><color rgb=\"FFD8DEE9\"/></top>" +
            "<bottom style=\"thin\"><color rgb=\"FFD8DEE9\"/></bottom>" +
            "<diagonal/>" +
            "</border>" +
            "</borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"3\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>" +
            "</cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";

        private sealed class PrintState
        {
            public List<DataGridViewColumn> Columns;
            public List<DataGridViewRow> Rows;
            public string Title;
            public int RowIndex;
            public int PageNumber;
        }

        private static void PrintGridPage(PrintPageEventArgs e, PrintState state)
        {
            const int CellPadding = 4;
            const int HeaderHeight = 24;
            const int FooterSpace = 22;

            Graphics g = e.Graphics;
            Rectangle bounds = e.MarginBounds;

            state.PageNumber++;

            using (Font titleFont = new Font("Segoe UI Semibold", 14F))
            using (Font metaFont = new Font("Segoe UI", 8F))
            using (Font headerFont = new Font("Segoe UI Semibold", 8.5F))
            using (Font bodyFont = new Font("Segoe UI", 8.5F))
            using (SolidBrush titleBrush = new SolidBrush(Color.FromArgb(15, 23, 42)))
            using (SolidBrush metaBrush = new SolidBrush(Color.FromArgb(100, 116, 139)))
            using (SolidBrush headerBrush = new SolidBrush(Color.FromArgb(37, 99, 235)))
            using (SolidBrush headerText = new SolidBrush(Color.White))
            using (SolidBrush bodyBrush = new SolidBrush(Color.FromArgb(15, 23, 42)))
            using (SolidBrush altBrush = new SolidBrush(Color.FromArgb(248, 250, 252)))
            using (Pen gridPen = new Pen(Color.FromArgb(226, 232, 240)))
            {
                int y = bounds.Top;

                g.DrawString(state.Title, titleFont, titleBrush, bounds.Left, y);
                y += (int)g.MeasureString(state.Title, titleFont).Height + 2;

                g.DrawString(
                    "Generated " + DateTime.Now.ToString("dd MMM yyyy, HH:mm"),
                    metaFont,
                    metaBrush,
                    bounds.Left,
                    y);
                y += (int)g.MeasureString("Generated", metaFont).Height + 10;

                int[] widths = ComputePrintWidths(state.Columns, bounds.Width);
                int totalWidth = widths.Sum();

                Rectangle headerRect = new Rectangle(bounds.Left, y, totalWidth, HeaderHeight);
                g.FillRectangle(headerBrush, headerRect);

                int x = bounds.Left;

                using (StringFormat headerFormat = new StringFormat())
                {
                    headerFormat.Trimming = StringTrimming.EllipsisCharacter;
                    headerFormat.FormatFlags = StringFormatFlags.NoWrap;
                    headerFormat.LineAlignment = StringAlignment.Center;

                    for (int i = 0; i < state.Columns.Count; i++)
                    {
                        Rectangle cell = new Rectangle(
                            x + CellPadding,
                            y,
                            Math.Max(1, widths[i] - CellPadding * 2),
                            HeaderHeight);

                        g.DrawString(
                            GetHeader(state.Columns[i]),
                            headerFont,
                            headerText,
                            cell,
                            headerFormat);
                        x += widths[i];
                    }
                }

                y += HeaderHeight;

                using (StringFormat cellFormat = new StringFormat())
                {
                    cellFormat.Trimming = StringTrimming.EllipsisCharacter;
                    cellFormat.FormatFlags = StringFormatFlags.NoWrap;
                    cellFormat.LineAlignment = StringAlignment.Center;

                    int rowHeight = Math.Max(18, bodyFont.Height + 6);
                    int bottomLimit = bounds.Bottom - FooterSpace;

                    while (state.RowIndex < state.Rows.Count &&
                           y + rowHeight <= bottomLimit)
                    {
                        DataGridViewRow row = state.Rows[state.RowIndex];

                        if ((state.RowIndex % 2) == 1)
                        {
                            g.FillRectangle(
                                altBrush,
                                new Rectangle(bounds.Left, y, totalWidth, rowHeight));
                        }

                        x = bounds.Left;

                        for (int i = 0; i < state.Columns.Count; i++)
                        {
                            Rectangle cell = new Rectangle(
                                x + CellPadding,
                                y,
                                Math.Max(1, widths[i] - CellPadding * 2),
                                rowHeight);

                            cellFormat.Alignment = GetPrintAlignment(state.Columns[i]);

                            g.SetClip(new Rectangle(x, y, widths[i], rowHeight));
                            g.DrawString(
                                FlattenForPrint(GetCellText(row.Cells[state.Columns[i].Index])),
                                bodyFont,
                                bodyBrush,
                                cell,
                                cellFormat);
                            g.ResetClip();

                            g.DrawRectangle(gridPen, x, y, widths[i], rowHeight);
                            x += widths[i];
                        }

                        y += rowHeight;
                        state.RowIndex++;
                    }

                    if (state.RowIndex < state.Rows.Count)
                        e.HasMorePages = true;
                }

                string page = "Page " + state.PageNumber;
                SizeF pageSize = g.MeasureString(page, metaFont);
                g.DrawString(
                    page,
                    metaFont,
                    metaBrush,
                    bounds.Right - pageSize.Width,
                    bounds.Bottom + 6);
            }
        }

        private static int[] ComputePrintWidths(
            List<DataGridViewColumn> columns,
            int available)
        {
            double total = 0;

            for (int i = 0; i < columns.Count; i++)
                total += Math.Max(50, columns[i].Width);

            int[] widths = new int[columns.Count];
            int used = 0;

            for (int i = 0; i < columns.Count; i++)
            {
                widths[i] = Math.Max(
                    40,
                    (int)(available * (Math.Max(50, columns[i].Width) / total)));
                used += widths[i];
            }

            if (columns.Count > 0 && used != available)
            {
                widths[columns.Count - 1] = Math.Max(
                    40,
                    widths[columns.Count - 1] + (available - used));
            }

            return widths;
        }

        private static StringAlignment GetPrintAlignment(DataGridViewColumn column)
        {
            DataGridViewContentAlignment alignment = column.DefaultCellStyle.Alignment;

            if (alignment == DataGridViewContentAlignment.MiddleRight ||
                alignment == DataGridViewContentAlignment.BottomRight ||
                alignment == DataGridViewContentAlignment.TopRight)
                return StringAlignment.Far;

            if (alignment == DataGridViewContentAlignment.MiddleCenter ||
                alignment == DataGridViewContentAlignment.BottomCenter ||
                alignment == DataGridViewContentAlignment.TopCenter)
                return StringAlignment.Center;

            return StringAlignment.Near;
        }

        private static string FlattenForPrint(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            return text
                .Replace("\r\n", " ")
                .Replace('\r', ' ')
                .Replace('\n', ' ');
        }

        private static List<DataGridViewColumn> GetColumns(DataGridView grid)
        {
            return grid.Columns
                .Cast<DataGridViewColumn>()
                .Where(c => c.Visible
                    && !(c is DataGridViewButtonColumn)
                    && !(c is DataGridViewImageColumn)
                    && !IsSensitiveColumn(c))
                .OrderBy(c => c.DisplayIndex)
                .ToList();
        }

        private static List<DataGridViewRow> GetRows(DataGridView grid, bool selectedOnly)
        {
            if (selectedOnly && grid.SelectedRows.Count > 0)
            {
                return grid.SelectedRows
                    .Cast<DataGridViewRow>()
                    .OrderBy(r => r.Index)
                    .ToList();
            }

            return grid.Rows
                .Cast<DataGridViewRow>()
                .Where(r => !r.IsNewRow)
                .ToList();
        }

        private static void WriteCsv(
            DataGridView grid,
            List<DataGridViewRow> rows,
            string path)
        {
            List<DataGridViewColumn> columns = GetColumns(grid);

            if (columns.Count == 0)
                throw new InvalidOperationException("No exportable columns were found.");

            // UTF-8 with BOM so Excel displays Urdu/English text correctly.
            using (StreamWriter writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                writer.WriteLine(string.Join(
                    ",",
                    columns.Select(c => Escape(GetHeader(c)))));

                foreach (DataGridViewRow row in rows)
                {
                    List<string> values = new List<string>(columns.Count);

                    foreach (DataGridViewColumn column in columns)
                        values.Add(Escape(GetCellText(row.Cells[column.Index])));

                    writer.WriteLine(string.Join(",", values));
                }
            }
        }

        private static string GetHeader(DataGridViewColumn column)
        {
            string header = column.HeaderText;

            if (string.IsNullOrWhiteSpace(header))
                header = column.DataPropertyName;

            if (string.IsNullOrWhiteSpace(header))
                header = column.Name;

            return PrettifyHeader(header);
        }

        /// <summary>
        /// Turns auto-generated names such as "OfficeName" or "Supply_No"
        /// into readable headers ("Office Name", "Supply No").
        /// Headers that already contain spaces are left untouched.
        /// </summary>
        private static string PrettifyHeader(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            if (text.IndexOf(' ') >= 0)
                return text.Trim();

            StringBuilder builder = new StringBuilder(text.Length + 8);

            for (int i = 0; i < text.Length; i++)
            {
                char current = text[i];

                if (current == '_')
                {
                    builder.Append(' ');
                    continue;
                }

                if (i > 0
                    && char.IsUpper(current)
                    && (char.IsLower(text[i - 1]) || char.IsDigit(text[i - 1])))
                {
                    builder.Append(' ');
                }

                builder.Append(current);
            }

            return builder.ToString().Trim();
        }

        private static string GetCellText(DataGridViewCell cell)
        {
            if (cell == null)
                return string.Empty;

            try
            {
                if (cell.OwningColumn is DataGridViewCheckBoxColumn)
                {
                    object raw = cell.Value;
                    if (raw == null || raw == DBNull.Value)
                        return string.Empty;

                    return Convert.ToBoolean(raw) ? "Yes" : "No";
                }

                object value = cell.FormattedValue;
                if (value == null || value == DBNull.Value)
                    return string.Empty;

                return value.ToString();
            }
            catch
            {
                return string.Empty;
            }
        }

        private static bool IsSensitiveColumn(DataGridViewColumn column)
        {
            string key = string.Concat(
                column.DataPropertyName,
                " ",
                column.Name,
                " ",
                column.HeaderText).ToLowerInvariant();

            return key.Contains("password")
                || key.Contains("pwd")
                || key.Contains("secret");
        }

        private static string Escape(string value)
        {
            if (value == null)
                return string.Empty;

            value = value.Replace("\r\n", "\n").Replace('\r', '\n');

            // Prevent spreadsheet formula injection from free-text fields.
            if (value.Length > 0
                && "=+-@".IndexOf(value[0]) >= 0
                && !IsNumber(value))
            {
                value = "'" + value;
            }

            bool quote = value.IndexOf(',') >= 0
                || value.IndexOf('"') >= 0
                || value.IndexOf('\n') >= 0
                || value.StartsWith(" ")
                || value.EndsWith(" ");

            if (!quote)
                return value;

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private static bool IsNumber(string value)
        {
            double number;
            return double.TryParse(
                value,
                NumberStyles.Any,
                CultureInfo.CurrentCulture,
                out number);
        }

        private static string BuildFileName(string defaultFileName, string extension)
        {
            string name = string.IsNullOrWhiteSpace(defaultFileName)
                ? "Export"
                : defaultFileName.Trim();

            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');

            name = name.Replace(' ', '_');

            return name + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm") + "." + extension;
        }
    }
}
