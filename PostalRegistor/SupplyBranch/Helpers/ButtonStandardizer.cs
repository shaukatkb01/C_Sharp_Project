using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Gives every text button in the application the same size and the same
    /// font, so Save / Cancel / New / Delete style actions look identical on
    /// every screen. Buttons that are docked or live inside a TableLayoutPanel
    /// are left alone because their container owns the layout.
    /// </summary>
    internal static class ButtonStandardizer
    {
        public const int StandardWidth = 176;
        public const int StandardHeight = 40;

        private const int Gap = 8;
        private const int EdgePadding = 8;

        public static void Apply(Form form)
        {
            if (form == null || form.IsDisposed)
                return;

            Dictionary<Control, List<Entry>> groups = new Dictionary<Control, List<Entry>>();
            Collect(form, groups);

            foreach (KeyValuePair<Control, List<Entry>> group in groups)
                Arrange(group.Key, group.Value);
        }

        private static void Collect(Control parent, Dictionary<Control, List<Entry>> groups)
        {
            foreach (Control child in parent.Controls)
            {
                if (child is ToolStrip)
                    continue;

                Button button = child as Button;
                if (button != null && IsEligible(button))
                {
                    List<Entry> list;
                    if (!groups.TryGetValue(parent, out list))
                    {
                        list = new List<Entry>();
                        groups.Add(parent, list);
                    }

                    list.Add(new Entry
                    {
                        Button = button,
                        OriginalBounds = button.Bounds
                    });
                }

                if (child.HasChildren)
                    Collect(child, groups);
            }
        }

        private static bool IsEligible(Button button)
        {
            if (button == null || button.IsDisposed)
                return false;

            if (string.IsNullOrWhiteSpace(button.Text))
                return false;

            // Docked buttons (sidebar items, toolbar cells, footer bars) get
            // their size from the parent container.
            if (button.Dock != DockStyle.None)
                return false;

            // Grid based layouts decide the cell size themselves.
            if (button.Parent is TableLayoutPanel)
                return false;

            return true;
        }

        private static void Arrange(Control parent, List<Entry> entries)
        {
            if (entries == null || entries.Count == 0)
                return;

            foreach (Entry entry in entries)
            {
                Button button = entry.Button;
                button.AutoSize = false;
                button.Font = ThemeFonts.Button;

                if (button.MinimumSize.Width > StandardWidth ||
                    button.MinimumSize.Height > StandardHeight)
                {
                    button.MinimumSize = Size.Empty;
                }

                button.Size = new Size(StandardWidth, StandardHeight);
            }

            // A FlowLayoutPanel repositions its children automatically.
            if (parent is FlowLayoutPanel)
            {
                parent.PerformLayout();
                return;
            }

            List<List<Entry>> rows = BuildRows(entries);
            foreach (List<Entry> row in rows)
                LayoutRow(parent, row);
        }

        private static List<List<Entry>> BuildRows(List<Entry> entries)
        {
            List<Entry> ordered = entries
                .OrderBy(e => e.OriginalBounds.Top)
                .ThenBy(e => e.OriginalBounds.Left)
                .ToList();

            List<List<Entry>> rows = new List<List<Entry>>();
            List<Entry> current = new List<Entry>();

            foreach (Entry entry in ordered)
            {
                if (current.Count == 0)
                {
                    current.Add(entry);
                    continue;
                }

                Rectangle rowBounds = Rectangle.Union(
                    current[0].OriginalBounds,
                    current[current.Count - 1].OriginalBounds);

                int overlap = Math.Min(rowBounds.Bottom, entry.OriginalBounds.Bottom) -
                              Math.Max(rowBounds.Top, entry.OriginalBounds.Top);

                int minHeight = Math.Min(rowBounds.Height, entry.OriginalBounds.Height);

                if (overlap >= minHeight / 2)
                {
                    current.Add(entry);
                }
                else
                {
                    rows.Add(current);
                    current = new List<Entry> { entry };
                }
            }

            if (current.Count > 0)
                rows.Add(current);

            return rows;
        }

        private static void LayoutRow(Control parent, List<Entry> row)
        {
            row = row.OrderBy(e => e.OriginalBounds.Left).ToList();

            int totalWidth = row.Count * StandardWidth + (row.Count - 1) * Gap;

            bool alignRight = row.All(e =>
                (e.Button.Anchor & AnchorStyles.Right) == AnchorStyles.Right &&
                (e.Button.Anchor & AnchorStyles.Left) != AnchorStyles.Left);

            int maxRight = row.Max(e => e.OriginalBounds.Right);
            int minLeft = row.Min(e => e.OriginalBounds.Left);

            int startLeft = alignRight
                ? maxRight - totalWidth
                : minLeft;

            int parentWidth = parent.ClientSize.Width;
            if (parentWidth > 0 && startLeft + totalWidth > parentWidth - EdgePadding)
                startLeft = Math.Max(EdgePadding, parentWidth - totalWidth - EdgePadding);
            if (startLeft < EdgePadding)
                startLeft = EdgePadding;

            int rowTop = row.Min(e => e.OriginalBounds.Top);
            int rowBottom = row.Max(e => e.OriginalBounds.Bottom);
            int top = rowTop + ((rowBottom - rowTop) - StandardHeight) / 2;
            if (top < 0)
                top = 0;

            for (int i = 0; i < row.Count; i++)
            {
                Button button = row[i].Button;
                button.Location = new Point(
                    startLeft + i * (StandardWidth + Gap),
                    top);
            }
        }

        private sealed class Entry
        {
            public Button Button { get; set; }
            public Rectangle OriginalBounds { get; set; }
        }
    }
}
