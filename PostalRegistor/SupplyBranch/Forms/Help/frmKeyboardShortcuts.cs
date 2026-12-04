using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using SupplyBranch.Helpers;

namespace SupplyBranch.Forms.Help
{
    public partial class frmKeyboardShortcuts : Form
    {
        public frmKeyboardShortcuts()
        {
            InitializeComponent();
            UITheme.Apply(this);

            rtbShortcuts.Text =
        @"SUPPLY BRANCH MANAGEMENT SYSTEM
KEYBOARD SHORTCUTS


NAVIGATION
────────────────────────────────

Ctrl+K          Search the sidebar menu
Ctrl+B          Collapse or expand the sidebar
Esc             Close the active screen or dialog
F5              Refresh the current data
Enter           Move to the next field (in forms)
Tab             Move to the next control

GRIDS
────────────────────────────────

Ctrl+C          Copy the selected cell(s)
Ctrl+Shift+X    Export current grid to Excel
Ctrl+Shift+E    Export current grid to CSV
Ctrl+Shift+P    Print preview of current grid

TIPS
────────────────────────────────

Click the Supply Branch logo to return to the Dashboard.
Right-click any grid for export and print options.
Recent users can be picked from the login screen.";

            WindowChrome.Attach(this);
        }
    }
}