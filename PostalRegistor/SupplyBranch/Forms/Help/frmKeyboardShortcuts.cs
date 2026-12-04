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

Global Ctrl and Alt shortcuts are disabled.
The shortcuts below work while a list has focus.


NAVIGATION
────────────────────────────────

Esc             Close current window
F5              Refresh current data
Ctrl+Shift+X    Export current grid to Excel
Ctrl+Shift+E    Export current grid to CSV
Ctrl+Shift+P    Print preview of current grid";

            WindowChrome.Attach(this);
        }
    }
}