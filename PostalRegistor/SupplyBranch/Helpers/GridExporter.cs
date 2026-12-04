using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Exports the visible contents of a DataGridView to a CSV file.
    /// Attach once per grid, preferably in the form's Load event:
    ///     GridExporter.Attach(dgvStockBalance, "Stock Balance");
    /// The grid then gets a right-click "Export to CSV..." menu and Ctrl+Shift+E.
    /// </summary>
    public static class GridExporter
    {
        private const string ExportAllName = "GridExportAll";
        private const string ExportSelectedName = "GridExportSelected";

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
                dialog.FileName = BuildFileName(defaultFileName);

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
            List<DataGridViewColumn> columns = grid.Columns
                .Cast<DataGridViewColumn>()
                .Where(c => c.Visible
                    && !(c is DataGridViewButtonColumn)
                    && !(c is DataGridViewImageColumn)
                    && !IsSensitiveColumn(c))
                .OrderBy(c => c.DisplayIndex)
                .ToList();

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

        private static string BuildFileName(string defaultFileName)
        {
            string name = string.IsNullOrWhiteSpace(defaultFileName)
                ? "Export"
                : defaultFileName.Trim();

            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');

            name = name.Replace(' ', '_');

            return name + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm") + ".csv";
        }
    }
}
