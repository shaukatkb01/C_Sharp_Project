using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Shared keyboard/accessibility polish:
    ///  - Enter moves to the next field instead of submitting early.
    ///  - Esc closes a dialog that has no CancelButton.
    ///  - Tab order follows the visual layout (top-to-bottom, left-to-right).
    /// </summary>
    public static class AccessibilityHelper
    {
        private static readonly ConditionalWeakTable<Form, object> Applied =
            new ConditionalWeakTable<Form, object>();

        /// <summary>
        /// Called from Application.Idle so every form (including designer
        /// dialogs) gets the behaviour without editing each one.
        /// </summary>
        public static void ApplyToOpenForms()
        {
            Form[] forms = Application.OpenForms.Cast<Form>().ToArray();

            foreach (Form form in forms)
            {
                if (form == null || form.IsDisposed || !form.Visible)
                    continue;

                object marker;
                if (Applied.TryGetValue(form, out marker))
                    continue;

                Applied.Add(form, new object());
                Apply(form);
            }
        }

        public static void Apply(Form form, bool autoTabOrder = true, bool enterNavigation = true)
        {
            if (form == null)
                return;

            // The main shell already has its own Esc/F5/Ctrl+K handling.
            if (string.Equals(form.GetType().Name, "frmMain", StringComparison.Ordinal))
                return;

            if (autoTabOrder)
                OrderTabStops(form);

            if (enterNavigation)
            {
                form.KeyPreview = true;
                form.KeyDown += Form_KeyDown;
            }
        }

        private static void Form_KeyDown(object sender, KeyEventArgs e)
        {
            Form form = sender as Form;
            if (form == null || form.IsDisposed)
                return;

            if (e.KeyCode == Keys.Escape)
            {
                if (form.CancelButton == null && form.Modal)
                {
                    form.DialogResult = DialogResult.Cancel;
                    form.Close();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }

                return;
            }

            if (e.KeyCode != Keys.Enter || e.Control || e.Alt || e.Shift)
                return;

            Control active = form.ActiveControl;
            if (active == null)
                return;

            Control editor = active;
            while (editor != null &&
                   !(editor is TextBoxBase) &&
                   !(editor is ComboBox) &&
                   editor.Controls.Count == 1)
            {
                editor = editor.Controls[0];
            }

            TextBoxBase textBox = editor as TextBoxBase;
            if (textBox != null)
            {
                if (textBox.Multiline)
                    return;

                if (form.SelectNextControl(active, true, true, true, false))
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }

                return;
            }

            ComboBox combo = editor as ComboBox;
            if (combo == null)
                return;

            if (combo.DroppedDown)
            {
                combo.DroppedDown = false;
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            if (form.SelectNextControl(active, true, true, true, false))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private static void OrderTabStops(Control parent)
        {
            if (parent == null || parent.Controls.Count == 0)
                return;

            Control[] ordered = parent.Controls
                .Cast<Control>()
                .OrderBy(c => c.Top)
                .ThenBy(c => c.Left)
                .ToArray();

            for (int i = 0; i < ordered.Length; i++)
            {
                Control child = ordered[i];

                try
                {
                    child.TabIndex = i;
                }
                catch
                {
                    // Some composite controls do not allow a TabIndex change.
                }

                if (child.HasChildren &&
                    !(child is DataGridView) &&
                    !(child is ToolStrip) &&
                    !(child is TabControl))
                {
                    OrderTabStops(child);
                }
            }
        }
    }
}
