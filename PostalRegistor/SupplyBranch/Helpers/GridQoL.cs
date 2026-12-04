using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Small quality-of-life additions shared by every data grid:
    /// an empty-state message, Ctrl+C copy (cell or selected block) and an
    /// optional double-click handler for opening a record.
    /// </summary>
    public static class GridQoL
    {
        private sealed class GridState
        {
            public string EmptyText;
            public Action<DataGridViewRow> OpenDetail;
        }

        private static readonly ConditionalWeakTable<DataGridView, GridState> States =
            new ConditionalWeakTable<DataGridView, GridState>();

        public static void Attach(
            DataGridView grid,
            string emptyText = "No records found.",
            Action<DataGridViewRow> openDetail = null)
        {
            if (grid == null)
                return;

            GridState state;
            if (States.TryGetValue(grid, out state))
            {
                if (!string.IsNullOrWhiteSpace(emptyText))
                    state.EmptyText = emptyText;

                if (openDetail != null)
                    state.OpenDetail = openDetail;

                return;
            }

            state = new GridState
            {
                EmptyText = string.IsNullOrWhiteSpace(emptyText) ? "No records found." : emptyText,
                OpenDetail = openDetail
            };

            States.Add(grid, state);

            grid.Paint += delegate(object sender, PaintEventArgs e)
            {
                PaintEmptyState(grid, state, e);
            };

            grid.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Control && !e.Shift && !e.Alt && e.KeyCode == Keys.C)
                {
                    string text = BuildCopyText(grid);
                    if (!string.IsNullOrEmpty(text))
                    {
                        try
                        {
                            Clipboard.SetText(text);
                        }
                        catch
                        {
                            // Clipboard can be locked by another process.
                        }

                        e.Handled = true;
                        e.SuppressKeyPress = true;
                    }
                }
            };

            grid.DataBindingComplete += delegate { grid.Invalidate(); };
            grid.DataSourceChanged += delegate { grid.Invalidate(); };
            grid.RowsAdded += delegate { grid.Invalidate(); };
            grid.RowsRemoved += delegate { grid.Invalidate(); };

            grid.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || state.OpenDetail == null)
                    return;

                state.OpenDetail(grid.Rows[e.RowIndex]);
            };
        }

        private static bool HasRows(DataGridView grid)
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (!row.IsNewRow)
                    return true;
            }

            return false;
        }

        private static void PaintEmptyState(DataGridView grid, GridState state, PaintEventArgs e)
        {
            if (grid == null || state == null || grid.IsDisposed || !grid.Visible || HasRows(grid))
                return;

            int top = grid.ColumnHeadersVisible ? grid.ColumnHeadersHeight : 0;
            int height = grid.ClientSize.Height - top;

            if (height <= 12)
                return;

            System.Drawing.Rectangle area = new System.Drawing.Rectangle(
                0,
                top,
                grid.ClientSize.Width,
                height);

            TextRenderer.DrawText(
                e.Graphics,
                state.EmptyText,
                ThemeFonts.Body,
                area,
                AppTheme.P.TextMuted,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.EndEllipsis |
                TextFormatFlags.WordBreak);
        }

        private static string BuildCopyText(DataGridView grid)
        {
            if (grid == null)
                return string.Empty;

            if (grid.SelectedCells.Count > 1)
            {
                List<DataGridViewCell> cells = grid.SelectedCells
                    .Cast<DataGridViewCell>()
                    .Where(c => c.Visible && c.OwningColumn != null && c.OwningColumn.Visible)
                    .OrderBy(c => c.RowIndex)
                    .ThenBy(c => c.ColumnIndex)
                    .ToList();

                if (cells.Count == 0)
                    return string.Empty;

                StringBuilder builder = new StringBuilder();
                int currentRow = cells[0].RowIndex;

                for (int i = 0; i < cells.Count; i++)
                {
                    DataGridViewCell cell = cells[i];

                    if (i > 0)
                    {
                        if (cell.RowIndex != currentRow)
                        {
                            builder.AppendLine();
                            currentRow = cell.RowIndex;
                        }
                        else
                        {
                            builder.Append('\t');
                        }
                    }

                    builder.Append(Convert.ToString(cell.FormattedValue));
                }

                return builder.ToString();
            }

            if (grid.CurrentCell != null)
                return Convert.ToString(grid.CurrentCell.FormattedValue);

            return string.Empty;
        }
    }
}
