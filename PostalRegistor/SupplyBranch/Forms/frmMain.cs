using SupplyBranch.Classes;
using SupplyBranch.Controls;
using SupplyBranch.DataAccess;
using SupplyBranch.Forms.Administration;
using SupplyBranch.Forms.Help;
using SupplyBranch.Forms.Masters;
using SupplyBranch.Forms.Reports;
using SupplyBranch.Forms.Stock;
using SupplyBranch.Forms.Transactions;
using SupplyBranch.Helpers;
using StampStoreApp;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SupplyBranch.Forms
{
    public partial class frmMain : Form
    {
        private readonly List<SidebarButton> navButtons = new List<SidebarButton>();
        private readonly ModuleDAL moduleDAL = new ModuleDAL();

        private TableLayoutPanel rootLayout;
        private TableLayoutPanel rightLayout;
        private ThemedPanel pnlSidebar;
        private ScrollHostPanel pnlNavHost;
        private ThemedPanel pnlHeader;
        private ThemedPanel pnlContentHost;
        private ThemedLabel lblPageTitle;
        private ThemedLabel lblPageSubtitle;
        private ThemedLabel lblHeaderUser;
        private ThemedLabel lblHeaderMeta;
        private ThemedLabel lblSidebarUser;
        private Panel pnlHeaderUser;
        private ThemedLabel lblHeaderRole;
        private Panel pnlSidebarDivider;
        private ModernButton btnThemeToggle;
        private Timer clockTimer;

        // ---- Sidebar search / collapse / layout persistence ----------------
        private const string LastModuleKey = "LastModule";
        private const string SidebarCollapsedKey = "SidebarCollapsed";
        private const string WindowBoundsKey = "MainWindowBounds";
        private const string WindowMaximizedKey = "MainWindowMaximized";

        private sealed class NavEntry
        {
            public Control Control;
            public bool IsSection;
            public string Section;
            public float Height;
        }

        private readonly List<NavEntry> navEntries = new List<NavEntry>();
        private ThemedTable navStack;
        private SidebarSearchBox navSearch;
        private ThemedPanel pnlNavSearchHost;
        private WindowButton btnSidebarToggle;
        private ModernButton logoutButton;
        private Panel sidebarUserRow;
        private ThemedLabel sidebarUserCaption;
        private IconBadge sidebarAvatar;
        private ThemedPanel brandPanel;
        private IconBadge brandLogoBadge;
        private ThemedLabel brandNameLabel;
        private ThemedLabel brandSubtitleLabel;
        private ToolTip uiToolTip;
        private bool _sidebarCollapsed;
        private string _currentNavSection = string.Empty;
        private Rectangle _lastNormalBounds = Rectangle.Empty;

        // ---- Custom window chrome ------------------------------------------
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTCLIENT = 1;
        private const int HTCAPTION = 2;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int CS_DROPSHADOW = 0x00020000;
        private const int ResizeGrip = 6;
        private const int TitleBarHeight = 40;
        private const int WindowCornerRadius = 14;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(
            IntPtr hWnd,
            int msg,
            IntPtr wParam,
            IntPtr lParam);

        private TableLayoutPanel shellLayout;
        private ThemedPanel pnlTitleBar;
        private Panel pnlTitleDivider;
        private WindowButton btnMinimize;
        private WindowButton btnMaximize;
        private WindowButton btnClose;
        private ToolTip windowToolTip;
        private bool _titleDragArmed;
        private Point _titleDragStart;
        private DateTime _lastTitleClick = DateTime.MinValue;
        private Point _lastTitleClickPoint;

        // ---- Modern window frame (DWM) -------------------------------------
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWA_BORDER_COLOR = 34;
        private const int DWMWA_CAPTION_COLOR = 35;
        private const int DWMWA_TEXT_COLOR = 36;
        private const int DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(
            IntPtr hwnd,
            int attribute,
            ref int value,
            int valueSize);

        public frmMain()
        {
            InitializeComponent();
            AppIcon.Apply(this);
            ClearMenuShortcuts(menuStrip1.Items);

            // Custom window frame: borderless, but resizing / snapping / maximise
            // keep working through WM_NCHITTEST and MaximizedBounds.
            FormBorderStyle = FormBorderStyle.None;
            SetStyle(
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.ResizeRedraw,
                true);

            MaximizedBounds = Screen.PrimaryScreen.WorkingArea;

            uiToolTip = new ToolTip();
            BuildShell();

            Resize += FrmMain_Resize;
            LocationChanged += FrmMain_LocationChanged;
            FormClosing += FrmMain_FormClosing;

            this.KeyPreview = true;
            this.KeyDown += frmMain_KeyDown;

            AppTheme.ThemeChanged += HandleThemeChanged;
            this.Disposed += FrmMain_Disposed;
        }

        private void FrmMain_Disposed(object sender, EventArgs e)
        {
            if (clockTimer != null)
            {
                clockTimer.Stop();
                clockTimer.Dispose();
            }

            if (windowToolTip != null)
            {
                windowToolTip.Dispose();
                windowToolTip = null;
            }

            if (uiToolTip != null)
            {
                uiToolTip.Dispose();
                uiToolTip = null;
            }

            AppTheme.ThemeChanged -= HandleThemeChanged;
        }

        // =============================================================
        //  SHELL (sidebar + header + content host)
        // =============================================================

        private void BuildShell()
        {
            SuspendLayout();

            // Detach the legacy chrome but keep menuStrip1 alive because the
            // existing permission logic still walks its menu items.
            Controls.Remove(menuStrip1);
            Controls.Remove(statusStrip1);
            Controls.Remove(lblMain);
            Controls.Remove(pnlMain);

            menuStrip1.Visible = false;
            statusStrip1.Visible = false;
            lblMain.Visible = false;

            BackColor = AppTheme.P.Header;
            ForeColor = AppTheme.P.TextPrimary;
            Font = ThemeFonts.Body;

            rootLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = AppTheme.P.Background,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 252F));
            rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            rootLayout.Controls.Add(BuildSidebar(), 0, 0);

            rightLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = AppTheme.P.Background,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            rightLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            rightLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            rightLayout.Controls.Add(BuildHeader(), 0, 0);

            pnlContentHost = new ThemedPanel
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Background,
                Padding = new Padding(20, 18, 20, 18),
                Margin = Padding.Empty
            };

            pnlMain.Dock = DockStyle.Fill;
            pnlMain.AutoSize = false;
            pnlMain.AutoScroll = true;
            pnlMain.BorderStyle = BorderStyle.None;
            pnlMain.BackColor = AppTheme.P.Background;
            pnlMain.Margin = Padding.Empty;

            pnlContentHost.Controls.Add(pnlMain);
            rightLayout.Controls.Add(pnlContentHost, 0, 1);

            rootLayout.Controls.Add(rightLayout, 1, 0);

            // Custom window chrome sits above the existing shell. The title bar
            // is a normal row, so no control inside the shell is repositioned.
            shellLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = AppTheme.P.Background,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            shellLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            shellLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, (float)TitleBarHeight));
            shellLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            shellLayout.Controls.Add(BuildTitleBar(), 0, 0);
            shellLayout.Controls.Add(rootLayout, 0, 1);

            Controls.Add(shellLayout);

            ResumeLayout(true);
        }

        // =============================================================
        //  CUSTOM TITLE BAR
        // =============================================================

        private Control BuildTitleBar()
        {
            pnlTitleBar = new ThemedPanel
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Header,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            TableLayoutPanel titleLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            titleLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            titleLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));

            TableLayoutPanel bar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190F));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 138F));
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            HookTitleDrag(bar);

            // ----- Left: app logo + name -----
            Panel left = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Margin = Padding.Empty
            };
            HookTitleDrag(left);

            IconBadge logo = new IconBadge
            {
                Glyph = ThemeIcons.Package,
                Accent = AppTheme.P.Primary,
                Size = new Size(26, 26),
                Radius = 7,
                Location = new Point(14, 7)
            };
            HookTitleDrag(logo);

            ThemedLabel name = new ThemedLabel
            {
                Text = "Supply Branch",
                Role = LabelRole.Primary,
                Font = ThemeFonts.BodyBold,
                AutoSize = true,
                Location = new Point(49, 2)
            };
            HookTitleDrag(name);

            ThemedLabel version = new ThemedLabel
            {
                Text = "Version " + AppVersion.CurrentVersion,
                Role = LabelRole.Muted,
                Font = ThemeFonts.Tiny,
                AutoSize = true,
                Location = new Point(50, 19)
            };
            HookTitleDrag(version);

            left.Controls.Add(logo);
            left.Controls.Add(name);
            left.Controls.Add(version);

            btnSidebarToggle = new WindowButton
            {
                Glyph = ThemeIcons.Menu,
                AccessibleName = "Toggle sidebar",
                Size = new Size(30, 28),
                Location = new Point(150, 6),
                TabStop = false
            };
            btnSidebarToggle.Click += (s, e) => ToggleSidebar();
            left.Controls.Add(btnSidebarToggle);

            if (uiToolTip != null)
                uiToolTip.SetToolTip(btnSidebarToggle, "Collapse sidebar (Ctrl+B)");

            // ----- Middle: empty drag area -----
            Panel dragArea = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Margin = Padding.Empty
            };
            HookTitleDrag(dragArea);

            // ----- Right: minimise / maximise / close -----
            TableLayoutPanel buttons = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            for (int i = 0; i < 3; i++)
                buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46F));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            btnMinimize = new WindowButton
            {
                Glyph = ThemeIcons.WindowMinimize,
                AccessibleName = "Minimize",
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            btnMinimize.Click += (s, e) => WindowState = FormWindowState.Minimized;

            btnMaximize = new WindowButton
            {
                Glyph = ThemeIcons.WindowMaximize,
                AccessibleName = "Maximize",
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            btnMaximize.Click += (s, e) => ToggleMaximize();

            btnClose = new WindowButton
            {
                Glyph = ThemeIcons.WindowClose,
                AccessibleName = "Close",
                IsCloseButton = true,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            btnClose.Click += (s, e) => Close();

            buttons.Controls.Add(btnMinimize, 0, 0);
            buttons.Controls.Add(btnMaximize, 1, 0);
            buttons.Controls.Add(btnClose, 2, 0);

            bar.Controls.Add(left, 0, 0);
            bar.Controls.Add(dragArea, 1, 0);
            bar.Controls.Add(buttons, 2, 0);

            pnlTitleDivider = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ColorUtil.Blend(AppTheme.P.Header, AppTheme.P.TextPrimary, 0.10F),
                Margin = Padding.Empty
            };

            titleLayout.Controls.Add(bar, 0, 0);
            titleLayout.Controls.Add(pnlTitleDivider, 0, 1);
            pnlTitleBar.Controls.Add(titleLayout);

            windowToolTip = new ToolTip();
            windowToolTip.SetToolTip(btnMinimize, "Minimize");
            windowToolTip.SetToolTip(btnMaximize, "Maximize");
            windowToolTip.SetToolTip(btnClose, "Close");

            return pnlTitleBar;
        }

        private void HookTitleDrag(Control control)
        {
            if (control == null)
                return;

            control.MouseDown += TitleBar_MouseDown;
            control.MouseMove += TitleBar_MouseMove;
            control.MouseUp += TitleBar_MouseUp;
        }

        private void TitleBar_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
                return;

            DateTime now = DateTime.UtcNow;
            Point position = Cursor.Position;

            bool isDoubleClick = e.Clicks >= 2 ||
                ((now - _lastTitleClick).TotalMilliseconds <= SystemInformation.DoubleClickTime &&
                 Math.Abs(position.X - _lastTitleClickPoint.X) <= SystemInformation.DoubleClickSize.Width / 2 &&
                 Math.Abs(position.Y - _lastTitleClickPoint.Y) <= SystemInformation.DoubleClickSize.Height / 2);

            _lastTitleClick = now;
            _lastTitleClickPoint = position;

            if (isDoubleClick)
            {
                _lastTitleClick = DateTime.MinValue;
                _titleDragArmed = false;
                ToggleMaximize();
                return;
            }

            _titleDragArmed = true;
            _titleDragStart = position;
        }

        private void TitleBar_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_titleDragArmed || e.Button != MouseButtons.Left)
                return;

            Point current = Cursor.Position;

            if (Math.Abs(current.X - _titleDragStart.X) < 4 &&
                Math.Abs(current.Y - _titleDragStart.Y) < 4)
                return;

            _titleDragArmed = false;

            // Hand the drag to Windows so snapping and restore-from-maximised
            // keep working exactly like a normal caption.
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        private void TitleBar_MouseUp(object sender, MouseEventArgs e)
        {
            _titleDragArmed = false;
        }

        private void ToggleMaximize()
        {
            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
            }
            else
            {
                UpdateMaximizedBounds();
                WindowState = FormWindowState.Maximized;
            }
        }

        // =============================================================
        //  WINDOW FRAME (rounded shape, resize grips, accent edge)
        // =============================================================

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);

                if ((int)m.Result == HTCLIENT)
                {
                    int lParam = m.LParam.ToInt32();
                    Point screenPoint = new Point(
                        (short)(lParam & 0xFFFF),
                        (short)((lParam >> 16) & 0xFFFF));
                    Point point = PointToClient(screenPoint);

                    bool left = point.X <= ResizeGrip;
                    bool right = point.X >= ClientSize.Width - ResizeGrip;
                    bool top = point.Y <= ResizeGrip;
                    bool bottom = point.Y >= ClientSize.Height - ResizeGrip;

                    if (top && left)
                        m.Result = (IntPtr)HTTOPLEFT;
                    else if (top && right)
                        m.Result = (IntPtr)HTTOPRIGHT;
                    else if (bottom && left)
                        m.Result = (IntPtr)HTBOTTOMLEFT;
                    else if (bottom && right)
                        m.Result = (IntPtr)HTBOTTOMRIGHT;
                    else if (left)
                        m.Result = (IntPtr)HTLEFT;
                    else if (right)
                        m.Result = (IntPtr)HTRIGHT;
                    else if (top)
                        m.Result = (IntPtr)HTTOP;
                    else if (bottom)
                        m.Result = (IntPtr)HTBOTTOM;
                }

                return;
            }

            base.WndProc(ref m);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            if (WindowState != FormWindowState.Normal || Width < 40 || Height < 40)
                return;

            ThemePalette p = AppTheme.P;
            Rectangle bounds = new Rectangle(1, 1, Width - 3, Height - 3);

            using (GraphicsPath path = DrawUtil.RoundedRect(bounds, WindowCornerRadius - 1))
            using (Pen pen = new Pen(ColorUtil.Blend(p.Header, p.Primary, 0.42F), 1F))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.DrawPath(pen, path);
            }
        }

        private void FrmMain_Resize(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Normal && Width > 0 && Height > 0)
                _lastNormalBounds = Bounds;

            ApplyWindowShape();
        }

        private void FrmMain_LocationChanged(object sender, EventArgs e)
        {
            if (WindowState == FormWindowState.Normal)
                UpdateMaximizedBounds();
        }

        private void UpdateMaximizedBounds()
        {
            Screen screen = Screen.FromControl(this);
            MaximizedBounds = screen.WorkingArea;
        }

        private void ApplyWindowShape()
        {
            bool maximized = WindowState == FormWindowState.Maximized;
            Padding target = maximized ? Padding.Empty : new Padding(ResizeGrip);

            if (Padding != target)
                Padding = target;

            if (maximized)
            {
                if (Region != null)
                {
                    Region old = Region;
                    Region = null;
                    old.Dispose();
                }
            }
            else if (Width > 0 && Height > 0)
            {
                using (GraphicsPath path = DrawUtil.RoundedRect(
                    new Rectangle(0, 0, Width, Height), WindowCornerRadius))
                {
                    Region old = Region;
                    Region = new Region(path);

                    if (old != null)
                        old.Dispose();
                }
            }

            UpdateMaximizeButton();
            Invalidate();
        }

        private void UpdateMaximizeButton()
        {
            if (btnMaximize == null)
                return;

            bool maximized = WindowState == FormWindowState.Maximized;
            btnMaximize.Glyph = maximized
                ? ThemeIcons.WindowRestore
                : ThemeIcons.WindowMaximize;

            if (windowToolTip != null)
            {
                windowToolTip.SetToolTip(
                    btnMaximize,
                    maximized ? "Restore Down" : "Maximize");
            }
        }

        private Control BuildSidebar()
        {
            pnlSidebar = new ThemedPanel
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Sidebar,
                Margin = Padding.Empty
            };

            ThemedTable layout = new ThemedTable
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Sidebar,
                ColumnCount = 1,
                RowCount = 4,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 96F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 138F));

            layout.Controls.Add(BuildBrand(), 0, 0);
            layout.Controls.Add(BuildNavSearch(), 0, 1);

            // Scrollable navigation area
            pnlNavHost = new ScrollHostPanel
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Sidebar,
                Margin = Padding.Empty
            };

            navStack = new ThemedTable
            {
                Dock = DockStyle.None,
                AutoSize = false,
                ColumnCount = 1,
                RowCount = 0,
                Role = PanelRole.Sidebar,
                Padding = new Padding(10, 4, 6, 10),
                Margin = Padding.Empty
            };
            navStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            pnlNavHost.SetContent(navStack);
            navStack.Tag = "NAV_STACK";

            layout.Controls.Add(pnlNavHost, 0, 2);
            layout.Controls.Add(BuildSidebarFooter(), 0, 3);

            pnlSidebar.Controls.Add(layout);

            // Populate navigation
            AddNavItem(navStack, "Dashboard", SidebarIcons.Dashboard, null, typeof(frmDashBoard),
                () => OpenForm(new frmDashBoard()));

            AddNavSection(navStack, "Masters");
            AddNavItem(navStack, "Office Zone", SidebarIcons.Zone, "Master", typeof(frmOfficeZone),
                () => OpenForm(new frmOfficeZone()));
            AddNavItem(navStack, "Office", SidebarIcons.Office, "Master", typeof(frmOffice),
                () => OpenForm(new frmOffice()));
            AddNavItem(navStack, "Stamp Category", SidebarIcons.Category, "Master", typeof(frmStampCategory),
                () => OpenForm(new frmStampCategory()));
            AddNavItem(navStack, "Denomination", SidebarIcons.Money, "Master", typeof(frmDenomination),
                () => OpenForm(new frmDenomination()));
            AddNavItem(navStack, "Unit Conversion", SidebarIcons.Convert, "Master", typeof(frmUnitConversionMaster),
                () => OpenForm(new frmUnitConversionMaster()));
            AddNavItem(navStack, "User Management", SidebarIcons.Users, "Master", typeof(frmUserManagement),
                () => OpenForm(new frmUserManagement()), true);

            AddNavSection(navStack, "Stock");
            AddNavItem(navStack, "Stock In", SidebarIcons.StockIn, "StockIn", typeof(frmStockIn),
                () => OpenForm(new frmStockIn()));
            AddNavItem(navStack, "Stock Balance", SidebarIcons.Balance, "StockBalance", typeof(frmStockBalance),
                () => OpenForm(new frmStockBalance()));
            AddNavItem(navStack, "Stock Adjustment", SidebarIcons.Adjust, "StockAdjustment", typeof(frmStockAdjustment),
                () => OpenForm(new frmStockAdjustment()));

            AddNavSection(navStack, "Supply Operations");
            AddNavItem(navStack, "Indent Entry", SidebarIcons.Indent, "IndentEntryer", typeof(frmIndent),
                () => OpenForm(new frmIndent()));
            AddNavItem(navStack, "Indent Correction", SidebarIcons.Correction, "IndentCorrection", typeof(frmIndentSearch),
                () => OpenForm(new frmIndentSearch()));
            AddNavItem(navStack, "Supply Search", SidebarIcons.Search, "SupplySearch", typeof(frmSupplySearch),
                () => OpenForm(new frmSupplySearch()));
            AddNavItem(navStack, "Draft Supply", SidebarIcons.Draft, "DraftSearch", typeof(frmDraftSupply),
                () => OpenForm(new frmDraftSupply()));

            AddNavItem(navStack, "Sale Return", SidebarIcons.Return, "SaleReturn", typeof(frmSaleReturn),
              () => OpenForm(new frmSaleReturn()));

            AddNavItem(navStack, "Postal Stationery", SidebarIcons.Stationery, "SUPPLY", null,
                () => btnPostal_Click(null, EventArgs.Empty));

            AddNavSection(navStack, "Reports");
            AddNavItem(navStack, "Indent & Supply Report", SidebarIcons.Report, "GeneralReport", typeof(frmReport),
                () => OpenForm(new frmReport()));
            AddNavItem(navStack, "Demand Print", SidebarIcons.Print, "DemandPrint", typeof(frmDemandPrint),
                () => OpenForm(new frmDemandPrint()));

            AddNavSection(navStack, "Administration");
            AddNavItem(navStack, "Change Password", SidebarIcons.Lock, "ChangePassword", typeof(frmChangePassword),
                () => OpenForm(new frmChangePassword()));
            AddNavItem(navStack, "Backup Database", SidebarIcons.Backup, "Backup", null,
                () => DatabaseBackup.ChangeBackupLocation());
            AddNavItem(navStack, "Restore Database", SidebarIcons.Restore, "Restore", null,
                () => RestoreDatabase(), true);
            AddNavItem(navStack, "Restore Safety Backup", SidebarIcons.Refresh, "RestoreSafety", null,
                () => RestoreSafetyBackup(), true);

            AddNavSection(navStack, "Help");
            AddNavItem(navStack, "User Guide", SidebarIcons.Help, "Help", null,
                () => ShowDialogForm(new frmUserGuide()));
            AddNavItem(navStack, "Keyboard Shortcuts", SidebarIcons.Keyboard, "Help", null,
                () => ShowDialogForm(new frmKeyboardShortcuts()));
            AddNavItem(navStack, "About", SidebarIcons.Info, "Help", null,
                () => ShowDialogForm(new frmAbout()));

            pnlNavHost.Relayout();

            return pnlSidebar;
        }

        private Control BuildNavSearch()
        {
            pnlNavSearchHost = new ThemedPanel
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Sidebar,
                Padding = new Padding(10, 4, 10, 2),
                Margin = Padding.Empty
            };

            navSearch = new SidebarSearchBox
            {
                Dock = DockStyle.Fill,
                Placeholder = "Search menu (Ctrl+K)"
            };

            navSearch.SearchTextChanged += delegate { ApplyNavFilter(); };
            navSearch.SearchAccepted += delegate { FocusFirstNavResult(); };
            navSearch.SearchCancelled += delegate
            {
                navSearch.Value = string.Empty;
                ApplyNavFilter();
                pnlMain.Focus();
            };

            pnlNavSearchHost.Controls.Add(navSearch);
            return pnlNavSearchHost;
        }

        private Control BuildBrand()
        {
            ThemedPanel brand = new ThemedPanel
            {
                Name = "pnlBrand",
                Dock = DockStyle.Fill,
                Role = PanelRole.Sidebar,
                Margin = Padding.Empty,
                Cursor = Cursors.Hand
            };

            brandPanel = brand;

            IconBadge logo = new IconBadge
            {
                Name = "brandLogo",
                Glyph = ThemeIcons.Package,
                Accent = AppTheme.P.Primary,
                Size = new Size(42, 42),
                Radius = 12,
                Location = new Point(20, 26),
                Cursor = Cursors.Hand
            };

            brandLogoBadge = logo;

            ThemedLabel name = new ThemedLabel
            {
                Name = "brandName",
                Text = "Supply Branch",
                Role = LabelRole.SidebarText,
                Font = ThemeFonts.H3,
                AutoSize = true,
                Location = new Point(72, 24),
                Cursor = Cursors.Hand
            };

            brandNameLabel = name;

            ThemedLabel sub = new ThemedLabel
            {
                Name = "brandSubtitle",
                Text = "Management System",
                Role = LabelRole.SidebarMuted,
                Font = ThemeFonts.Tiny,
                AutoSize = true,
                Location = new Point(73, 46),
                Cursor = Cursors.Hand
            };

            brandSubtitleLabel = sub;

            // Brand logo / name acts as a shortcut back to the dashboard.
            EventHandler openDashboard = delegate
            {
                OpenForm(new frmDashBoard());
            };

            brand.Click += openDashboard;
            logo.Click += openDashboard;
            name.Click += openDashboard;
            sub.Click += openDashboard;

            if (uiToolTip != null)
            {
                uiToolTip.SetToolTip(brand, "Go to Dashboard");
                uiToolTip.SetToolTip(logo, "Go to Dashboard");
                uiToolTip.SetToolTip(name, "Go to Dashboard");
                uiToolTip.SetToolTip(sub, "Go to Dashboard");
            }

            brand.Controls.Add(logo);
            brand.Controls.Add(name);
            brand.Controls.Add(sub);
            return brand;
        }

        private Control BuildSidebarFooter()
        {
            ThemedTable footer = new ThemedTable
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Sidebar,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(14, 10, 14, 14),
                Margin = Padding.Empty
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 9F));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            footer.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));

            pnlSidebarDivider = new Panel
            {
                Dock = DockStyle.Fill,
                Height = 1,
                BackColor = ColorUtil.Blend(AppTheme.P.Sidebar, AppTheme.P.SidebarText, 0.18F),
                Margin = new Padding(0, 0, 0, 8)
            };

            Panel userRow = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Margin = Padding.Empty
            };

            sidebarUserRow = userRow;

            IconBadge avatar = new IconBadge
            {
                Glyph = ThemeIcons.User,
                Accent = AppTheme.P.Primary,
                Size = new Size(36, 36),
                Radius = 18,
                Location = new Point(0, 6)
            };

            sidebarAvatar = avatar;

            ThemedLabel caption = new ThemedLabel
            {
                Text = "Signed in as",
                Role = LabelRole.SidebarMuted,
                Font = ThemeFonts.Tiny,
                AutoSize = true,
                Location = new Point(46, 6)
            };

            sidebarUserCaption = caption;

            lblSidebarUser = new ThemedLabel
            {
                Text = "User",
                Role = LabelRole.SidebarText,
                Font = ThemeFonts.BodyBold,
                AutoSize = false,
                Size = new Size(160, 20),
                Location = new Point(46, 23),
                AutoEllipsis = true
            };

            userRow.Controls.Add(avatar);
            userRow.Controls.Add(caption);
            userRow.Controls.Add(lblSidebarUser);

            ModernButton logout = new ModernButton
            {
                Text = "Logout",
                IconGlyph = ThemeIcons.Power,
                Variant = ButtonVariant.Sidebar,
                Dock = DockStyle.Fill,
                Height = 38,
                Margin = new Padding(0, 6, 0, 0),
                CornerRadius = 8
            };
            logout.Click += (s, e) => Logout();

            logoutButton = logout;

            if (uiToolTip != null)
                uiToolTip.SetToolTip(logout, "Sign out");

            footer.Controls.Add(pnlSidebarDivider, 0, 0);
            footer.Controls.Add(userRow, 0, 1);
            footer.Controls.Add(logout, 0, 2);

            return footer;
        }

        private Control BuildHeader()
        {
            pnlHeader = new ThemedPanel
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Header,
                Padding = new Padding(22, 10, 18, 10),
                Margin = Padding.Empty
            };
            pnlHeader.Resize += (s, e) => UpdateHeaderResponsive();

            ThemedTable header = new ThemedTable
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Header,
                ColumnCount = 2,
                RowCount = 1,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // ----- Title block (two stacked rows) -----
            ThemedTable titleBlock = new ThemedTable
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Header,
                ColumnCount = 1,
                RowCount = 2,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            titleBlock.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleBlock.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            titleBlock.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));

            lblPageTitle = new ThemedLabel
            {
                Text = "Dashboard",
                Role = LabelRole.Primary,
                Font = ThemeFonts.H2,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = Padding.Empty
            };

            lblPageSubtitle = new ThemedLabel
            {
                Text = "Supply Branch Management System",
                Role = LabelRole.Muted,
                Font = ThemeFonts.Small,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.TopLeft,
                AutoEllipsis = true,
                Margin = Padding.Empty
            };

            titleBlock.Controls.Add(lblPageTitle, 0, 0);
            titleBlock.Controls.Add(lblPageSubtitle, 0, 1);

            // ----- Right cluster (auto-sizes, never overflows) -----
            FlowLayoutPanel right = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.None,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = new Padding(12, 0, 0, 0)
            };

            btnThemeToggle = new ModernButton
            {
                Variant = ButtonVariant.Ghost,
                IconGlyph = AppTheme.IsDark ? ThemeIcons.Sun : ThemeIcons.Moon,
                Size = new Size(38, 38),
                Margin = new Padding(8, 9, 0, 0),
                CornerRadius = 9,
                TabStop = false
            };
            btnThemeToggle.Click += (s, e) => AppTheme.Toggle();

            if (uiToolTip != null)
            {
                uiToolTip.SetToolTip(
                    btnThemeToggle,
                    AppTheme.IsDark ? "Switch to light theme" : "Switch to dark theme");
            }

            pnlHeaderUser = new Panel
            {
                Size = new Size(180, 42),
                BackColor = Color.Transparent,
                Margin = new Padding(10, 7, 2, 0)
            };

            IconBadge avatar = new IconBadge
            {
                Glyph = ThemeIcons.User,
                Accent = AppTheme.P.Primary,
                Size = new Size(34, 34),
                Radius = 17,
                Location = new Point(0, 4)
            };

            lblHeaderUser = new ThemedLabel
            {
                Text = "User",
                Role = LabelRole.Primary,
                Font = ThemeFonts.BodyBold,
                AutoSize = false,
                Size = new Size(140, 20),
                Location = new Point(42, 4),
                AutoEllipsis = true
            };

            lblHeaderRole = new ThemedLabel
            {
                Text = "Signed in",
                Role = LabelRole.Muted,
                Font = ThemeFonts.Tiny,
                AutoSize = true,
                Location = new Point(43, 22)
            };

            pnlHeaderUser.Controls.Add(avatar);
            pnlHeaderUser.Controls.Add(lblHeaderUser);
            pnlHeaderUser.Controls.Add(lblHeaderRole);

            lblHeaderMeta = new ThemedLabel
            {
                Text = string.Empty,
                Role = LabelRole.Muted,
                Font = ThemeFonts.Small,
                AutoSize = true,
                Margin = new Padding(0, 21, 12, 0)
            };

            right.Controls.Add(btnThemeToggle);
            right.Controls.Add(pnlHeaderUser);
            right.Controls.Add(lblHeaderMeta);

            header.Controls.Add(titleBlock, 0, 0);
            header.Controls.Add(right, 1, 0);

            pnlHeader.Controls.Add(header);
            return pnlHeader;
        }

        /// <summary>
        /// Hides lower-priority header items on narrow windows so the page
        /// title always stays readable and nothing spills over the sidebar.
        /// </summary>
        private void UpdateHeaderResponsive()
        {
            if (pnlHeader == null)
                return;

            int width = pnlHeader.ClientSize.Width;

            if (lblHeaderMeta != null)
                lblHeaderMeta.Visible = width >= 900;

            if (pnlHeaderUser != null)
                pnlHeaderUser.Visible = width >= 700;

            if (lblPageSubtitle != null)
                lblPageSubtitle.Visible = width >= 620;
        }

        private void AddNavSection(ThemedTable stack, string title)
        {
            ThemedLabel label = new ThemedLabel
            {
                Text = title.ToUpperInvariant(),
                Role = LabelRole.SidebarMuted,
                Font = ThemeFonts.SectionLabel,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.BottomLeft,
                Padding = new Padding(8, 0, 0, 4),
                Margin = new Padding(0, 8, 0, 0)
            };

            _currentNavSection = title;
            AddNavControl(stack, label, 40F);

            navEntries.Add(new NavEntry
            {
                Control = label,
                IsSection = true,
                Section = title,
                Height = 40F
            });
        }

        private SidebarButton AddNavItem(
            ThemedTable stack,
            string text,
            string icon,
            string moduleCode,
            Type formType,
            Action action,
            bool adminOnly = false)
        {
            SidebarButton button = new SidebarButton
            {
                Text = text,
                IconKey = icon,
                Tag = moduleCode,
                NavFormType = formType,
                AdminOnly = adminOnly,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 1, 0, 1)
            };

            button.Click += (s, e) =>
            {
                if (formType != null)
                    SetActiveNav(button);

                if (action != null)
                    action();
            };

            navButtons.Add(button);
            AddNavControl(stack, button, 40F);

            navEntries.Add(new NavEntry
            {
                Control = button,
                IsSection = false,
                Section = _currentNavSection,
                Height = 40F
            });

            if (uiToolTip != null)
                uiToolTip.SetToolTip(button, text);

            button.AccessibleName = text;

            return button;
        }

        private static void AddNavControl(ThemedTable stack, Control control, float rowHeight)
        {
            stack.RowCount++;
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, rowHeight));
            stack.Controls.Add(control, 0, stack.RowCount - 1);
        }

        private void SetActiveNav(SidebarButton button)
        {
            foreach (SidebarButton nav in navButtons)
                nav.IsActive = ReferenceEquals(nav, button);
        }

        private void SetActiveNavByType(Type formType)
        {
            bool found = false;

            foreach (SidebarButton nav in navButtons)
            {
                bool active = nav.NavFormType != null && nav.NavFormType == formType;
                nav.IsActive = active;

                if (active)
                    found = true;
            }

            if (!found)
            {
                foreach (SidebarButton nav in navButtons)
                    nav.IsActive = false;
            }
        }

        private void ApplyNavFilter()
        {
            if (navStack == null)
                return;

            string query = navSearch != null ? (navSearch.Value ?? string.Empty).Trim() : string.Empty;
            bool filtering = query.Length > 0;

            Dictionary<string, bool> sectionHasMatch =
                new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            foreach (NavEntry entry in navEntries)
            {
                if (entry.IsSection)
                    continue;

                string section = entry.Section ?? string.Empty;
                string text = entry.Control != null ? entry.Control.Text ?? string.Empty : string.Empty;

                bool match = !filtering ||
                    text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    section.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

                if (match)
                    sectionHasMatch[section] = true;
            }

            foreach (NavEntry entry in navEntries)
            {
                if (entry.Control == null)
                    continue;

                bool visible;

                if (entry.IsSection)
                {
                    bool hasMatch;
                    sectionHasMatch.TryGetValue(entry.Section ?? string.Empty, out hasMatch);
                    visible = !_sidebarCollapsed && (!filtering || hasMatch);
                }
                else
                {
                    string section = entry.Section ?? string.Empty;
                    string text = entry.Control.Text ?? string.Empty;

                    visible = !filtering ||
                        text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        section.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                }

                entry.Control.Visible = visible;

                int row = navStack.GetRow(entry.Control);
                if (row >= 0 && row < navStack.RowStyles.Count)
                    navStack.RowStyles[row].Height = visible ? entry.Height : 0F;
            }

            pnlNavHost.Relayout();
            pnlNavHost.ScrollToTop();
        }

        private void FocusFirstNavResult()
        {
            foreach (SidebarButton button in navButtons)
            {
                if (button.Visible && button.Enabled)
                {
                    button.Focus();
                    return;
                }
            }
        }

        private void ToggleSidebar()
        {
            _sidebarCollapsed = !_sidebarCollapsed;
            ApplySidebarState(true);
        }

        private void ApplySidebarState(bool persist)
        {
            if (rootLayout != null && rootLayout.ColumnStyles.Count > 0)
                rootLayout.ColumnStyles[0].Width = _sidebarCollapsed ? 76F : 252F;

            if (pnlNavSearchHost != null)
            {
                pnlNavSearchHost.Visible = !_sidebarCollapsed;

                TableLayoutPanel sidebarLayout = pnlNavSearchHost.Parent as TableLayoutPanel;
                if (sidebarLayout != null)
                {
                    int row = sidebarLayout.GetRow(pnlNavSearchHost);
                    if (row >= 0 && row < sidebarLayout.RowStyles.Count)
                        sidebarLayout.RowStyles[row].Height = _sidebarCollapsed ? 0F : 44F;
                }
            }

            if (brandNameLabel != null)
                brandNameLabel.Visible = !_sidebarCollapsed;

            if (brandSubtitleLabel != null)
                brandSubtitleLabel.Visible = !_sidebarCollapsed;

            if (brandLogoBadge != null)
                brandLogoBadge.Location = new Point(_sidebarCollapsed ? 17 : 20, 26);

            if (sidebarUserRow != null)
            {
                if (sidebarUserCaption != null)
                    sidebarUserCaption.Visible = !_sidebarCollapsed;

                if (lblSidebarUser != null)
                    lblSidebarUser.Visible = !_sidebarCollapsed;

                if (sidebarAvatar != null)
                    sidebarAvatar.Location = new Point(_sidebarCollapsed ? 20 : 0, 6);
            }

            if (logoutButton != null)
                logoutButton.Text = _sidebarCollapsed ? string.Empty : "Logout";

            if (navStack != null)
            {
                navStack.Padding = _sidebarCollapsed
                    ? new Padding(8, 4, 8, 10)
                    : new Padding(10, 4, 6, 10);
            }

            foreach (SidebarButton button in navButtons)
                button.Collapsed = _sidebarCollapsed;

            if (uiToolTip != null && btnSidebarToggle != null)
            {
                uiToolTip.SetToolTip(
                    btnSidebarToggle,
                    _sidebarCollapsed ? "Expand sidebar (Ctrl+B)" : "Collapse sidebar (Ctrl+B)");
            }

            ApplyNavFilter();

            if (persist)
                UiSettings.SetBool(SidebarCollapsedKey, _sidebarCollapsed);
        }

        private void RestoreWindowState()
        {
            Rectangle? saved = UiSettings.GetBounds(WindowBoundsKey);
            bool maximized = UiSettings.GetBool(WindowMaximizedKey, false);

            StartPosition = FormStartPosition.Manual;

            if (saved.HasValue && IsVisibleOnAnyScreen(saved.Value))
            {
                Bounds = saved.Value;
            }
            else
            {
                StartPosition = FormStartPosition.CenterScreen;
            }

            if (maximized)
            {
                UpdateMaximizedBounds();
                WindowState = FormWindowState.Maximized;
            }
        }

        private static bool IsVisibleOnAnyScreen(Rectangle bounds)
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle intersection = Rectangle.Intersect(screen.WorkingArea, bounds);

                if (intersection.Width >= 200 && intersection.Height >= 150)
                    return true;
            }

            return false;
        }

        private void FrmMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            // Remember whether the window was maximized even if it is currently
            // minimized, so the next launch opens the same way.
            if (WindowState != FormWindowState.Minimized)
                UiSettings.SetBool(WindowMaximizedKey, WindowState == FormWindowState.Maximized);

            Rectangle bounds = WindowState == FormWindowState.Normal
                ? Bounds
                : _lastNormalBounds;

            // First run in maximized state: fall back to the working area so a
            // restored window is not tiny.
            if (bounds.Width < 640 || bounds.Height < 480)
                bounds = Screen.FromHandle(Handle).WorkingArea;

            if (IsVisibleOnAnyScreen(bounds))
                UiSettings.SetBounds(WindowBoundsKey, bounds);
        }

        private void OpenInitialModule()
        {
            string savedType = UiSettings.GetString(LastModuleKey, string.Empty);

            if (!string.IsNullOrWhiteSpace(savedType))
            {
                SidebarButton saved = navButtons.FirstOrDefault(button =>
                    button.NavFormType != null &&
                    string.Equals(button.NavFormType.Name, savedType, StringComparison.OrdinalIgnoreCase));

                if (saved != null && saved.Visible && saved.Enabled && saved.NavFormType != null)
                {
                    saved.PerformClick();
                    return;
                }
            }

            OpenForm(new frmDashBoard());
        }

        private void HandleThemeChanged(object sender, EventArgs e)
        {
            BackColor = AppTheme.P.Header;

            if (rootLayout != null)
                rootLayout.BackColor = AppTheme.P.Background;

            if (rightLayout != null)
                rightLayout.BackColor = AppTheme.P.Background;

            if (pnlMain != null)
                pnlMain.BackColor = AppTheme.P.Background;

            AppTheme.ApplyScrollbarTheme(pnlMain);

            if (pnlSidebarDivider != null)
                pnlSidebarDivider.BackColor =
                    ColorUtil.Blend(AppTheme.P.Sidebar, AppTheme.P.SidebarText, 0.18F);

            if (pnlTitleDivider != null)
                pnlTitleDivider.BackColor =
                    ColorUtil.Blend(AppTheme.P.Header, AppTheme.P.TextPrimary, 0.10F);

            if (btnThemeToggle != null)
            {
                btnThemeToggle.IconGlyph = AppTheme.IsDark ? ThemeIcons.Sun : ThemeIcons.Moon;
                btnThemeToggle.Invalidate();

                if (uiToolTip != null)
                {
                    uiToolTip.SetToolTip(
                        btnThemeToggle,
                        AppTheme.IsDark ? "Switch to light theme" : "Switch to dark theme");
                }
            }

            ApplyWindowChrome();
            Invalidate(true);
        }

        // =============================================================
        //  WINDOW FRAME (title bar + border)
        // =============================================================

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyWindowChrome();
        }

        /// <summary>
        /// Paints the OS title bar and window border with the active theme so the
        /// frame matches the app instead of the Windows accent colour. DWM
        /// attributes are best-effort: unsupported Windows versions simply keep
        /// the standard frame, so resizing and maximise behaviour never change.
        /// </summary>
        private void ApplyWindowChrome()
        {
            if (!IsHandleCreated)
                return;

            try
            {
                ThemePalette p = AppTheme.P;

                int dark = AppTheme.IsDark ? 1 : 0;
                DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));

                int corners = DWMWCP_ROUND;
                DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corners, sizeof(int));

                int caption = ToColorRef(p.Header);
                DwmSetWindowAttribute(Handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));

                int text = ToColorRef(p.TextPrimary);
                DwmSetWindowAttribute(Handle, DWMWA_TEXT_COLOR, ref text, sizeof(int));

                // Muted accent edge: theme border blended with the primary colour.
                int border = ToColorRef(ColorUtil.Blend(p.Border, p.Primary, 0.35F));
                DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
            }
            catch
            {
                // DWM is optional; the standard frame still works without it.
            }
        }

        private static int ToColorRef(Color color)
        {
            return color.R | (color.G << 8) | (color.B << 16);
        }

        // =============================================================
        //  Navigation helpers
        // =============================================================

        private void OpenForm(Form childForm)
        {
            if (childForm == null)
                return;

            Cursor previousCursor = Cursor;
            UseWaitCursor = true;

            try
            {
                // Close any currently open child forms in pnlMain
                foreach (Form openForm in pnlMain.Controls.OfType<Form>().ToList())
                {
                    openForm.Close();
                    openForm.Dispose();
                    pnlMain.Controls.Remove(openForm);
                }

                if (childForm is frmDashBoard dashboard)
                    dashboard.NavigationRequested += Dashboard_NavigationRequested;

                // Route shell shortcuts (Ctrl+K / Ctrl+B / F5 / Esc) even when
                // keyboard focus is inside the hosted module.
                childForm.KeyPreview = true;
                childForm.KeyDown += frmMain_KeyDown;

                childForm.TopLevel = false;
                childForm.FormBorderStyle = FormBorderStyle.None;
                childForm.Dock = DockStyle.Fill;
                childForm.Margin = new Padding(0);
                childForm.BackColor = AppTheme.P.Background;

                pnlMain.Controls.Add(childForm);
                childForm.BringToFront();
                childForm.Show();

                string title = childForm.Text;

                Control[] foundControls = childForm.Controls.Find("lblSubTitle", true);
                if (foundControls.Length > 0 && foundControls[0] is Label lblSub &&
                    !string.IsNullOrWhiteSpace(lblSub.Text))
                {
                    title = lblSub.Text;
                }

                if (childForm is frmDashBoard)
                    title = "Dashboard";

                lblPageTitle.Text = string.IsNullOrWhiteSpace(title)
                    ? "Supply Branch"
                    : title;

                lblPageSubtitle.Text = "Supply Branch Management System";

                SetActiveNavByType(childForm.GetType());

                // Remember the last module so the next login can resume there.
                // Use the form type name because several sidebar entries share
                // the same module code (for example every Master screen).
                if (childForm is frmDashBoard)
                {
                    UiSettings.SetString(LastModuleKey, string.Empty);
                }
                else
                {
                    SidebarButton match = navButtons.FirstOrDefault(button =>
                        button.NavFormType == childForm.GetType());

                    if (match != null && match.NavFormType != null)
                        UiSettings.SetString(LastModuleKey, match.NavFormType.Name);
                }
            }
            finally
            {
                UseWaitCursor = false;
                Cursor = previousCursor;
            }
        }

        private void ShowDialogForm(Form form)
        {
            if (form == null)
                return;

            using (form)
            {
                form.ShowDialog(this);
            }
        }

        private void RestoreDatabase()
        {
            if (!DatabaseBackup.RestoreDatabase())
                return;

            Application.Restart();
        }

        private void RestoreSafetyBackup()
        {
            if (!DatabaseBackup.RestoreSafetyBackup())
                return;

            Application.Restart();
        }

        private void Dashboard_NavigationRequested(Form childForm)
        {
            OpenForm(childForm);
        }

        // =============================================================
        //  Login / logout
        // =============================================================

        private void Logout()
        {
            DialogResult result = MessageBox.Show(
                "Are you sure you want to logout?",
                "Logout",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result != DialogResult.Yes)
                return;

            // Take Database Backup
            if (!DatabaseBackup.BackupDatabase())
            {
                MessageBox.Show(
                    "Logout cancelled because database backup could not be completed.",
                    "Logout",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);

                return;
            }

            // Clear Current User
            CurrentUser.UserID = 0;
            CurrentUser.UserName = null;
            CurrentUser.FullName = null;

            // Close Forms inside pnlMain
            foreach (Control control in pnlMain.Controls)
            {
                if (control is Form childForm)
                    childForm.Close();
            }

            pnlMain.Controls.Clear();

            // Show Login
            frmLogin login = new frmLogin();
            login.Show();

            if (clockTimer != null)
                clockTimer.Stop();

            AppTheme.ThemeChanged -= HandleThemeChanged;
            this.Hide();
        }

        // =============================================================
        //  Keyboard shortcuts
        // =============================================================

        private void frmMain_KeyDown(object sender, KeyEventArgs e)
        {
            // Ctrl+K = focus the sidebar search
            if (e.Control && e.KeyCode == Keys.K)
            {
                if (_sidebarCollapsed)
                {
                    _sidebarCollapsed = false;
                    ApplySidebarState(true);
                }

                if (navSearch != null)
                    navSearch.FocusInput();

                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            // Ctrl+B = collapse / expand the sidebar
            if (e.Control && e.KeyCode == Keys.B)
            {
                ToggleSidebar();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }

            // F5 = Refresh active form
            if (e.KeyCode == Keys.F5)
            {
                RefreshActiveForm();
                e.Handled = true;
            }
            // Esc = Close active child form
            else if (e.KeyCode == Keys.Escape)
            {
                CloseActiveForm();
                e.Handled = true;
            }
        }

        private void CloseActiveForm()
        {
            Form active = pnlMain.Controls
                .OfType<Form>()
                .FirstOrDefault(f => f.Visible);

            if (active != null)
                active.Close();
        }

        private void RefreshActiveForm()
        {
            Form active = pnlMain.Controls
                .OfType<Form>()
                .FirstOrDefault(f => f.Visible);

            IRefreshable refreshable = active as IRefreshable;
            if (refreshable != null)
                refreshable.RefreshData();
        }

        public interface IRefreshable
        {
            void RefreshData();
        }

        // =============================================================
        //  Menu permissions
        // =============================================================

        private void ApplyMenuPermissions(int userID, string userName)
        {
            bool isSuperAdmin = string.Equals(
                userName != null ? userName.Trim() : null,
                "admin",
                StringComparison.OrdinalIgnoreCase);

            HashSet<string> allowedCodes = isSuperAdmin
                ? null
                : moduleDAL.GetAllowedModuleCodes(userID);

            foreach (ToolStripItem item in menuStrip1.Items)
            {
                ToolStripMenuItem menuItem = item as ToolStripMenuItem;
                if (menuItem != null)
                    ApplyMenuItemPermission(menuItem, isSuperAdmin, allowedCodes);
            }
        }

        private void ApplyMenuItemPermission(
            ToolStripMenuItem menuItem,
            bool isSuperAdmin,
            HashSet<string> allowedCodes)
        {
            bool hasAnyEnabledChild = false;
            bool hasAnyChildMenuItem = false;

            foreach (ToolStripItem dropItem in menuItem.DropDownItems)
            {
                ToolStripMenuItem childMenuItem = dropItem as ToolStripMenuItem;
                if (childMenuItem != null)
                {
                    hasAnyChildMenuItem = true;
                    ApplyMenuItemPermission(childMenuItem, isSuperAdmin, allowedCodes);

                    if (childMenuItem.Enabled)
                        hasAnyEnabledChild = true;
                }
            }

            string moduleCode = Convert.ToString(menuItem.Tag);
            if (moduleCode != null)
                moduleCode = moduleCode.Trim();

            if (isSuperAdmin)
            {
                menuItem.Enabled = true;
                return;
            }

            if (!string.IsNullOrWhiteSpace(moduleCode))
            {
                menuItem.Enabled = allowedCodes != null && allowedCodes.Contains(moduleCode);
            }
            else if (hasAnyChildMenuItem)
            {
                menuItem.Enabled = hasAnyEnabledChild;
            }
        }

        private void ApplyNavPermissions(int userID, string userName)
        {
            bool isAdmin = string.Equals(
                (userName ?? string.Empty).Trim(),
                "admin",
                StringComparison.OrdinalIgnoreCase);

            // Nav buttons ka Tag hi module code hai, is liye permissions seedha
            // SystemModules/UserModuleAccess se check hoti hain (legacy menu se nahi).
            HashSet<string> allowedCodes = isAdmin
                ? null
                : moduleDAL.GetAllowedModuleCodes(userID);

            foreach (SidebarButton button in navButtons)
            {
                if (button.AdminOnly)
                    button.Visible = isAdmin;

                string code = button.Tag as string;
                if (string.IsNullOrWhiteSpace(code))
                    continue; // Dashboard har user ke liye available hai.

                button.Enabled = isAdmin ||
                    (allowedCodes != null && allowedCodes.Contains(code));
            }
        }

        /// <summary>
        /// Dynamically banne wale nav buttons ke module codes ko SystemModules
        /// me ensure karta hai, taake User Permissions checklist me show hon.
        /// </summary>
        private void EnsureDynamicNavModules()
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (SidebarButton button in navButtons)
            {
                string code = button.Tag as string;
                if (string.IsNullOrWhiteSpace(code) || !seen.Add(code))
                    continue;

                try
                {
                    int sortOrder = string.Equals(code, "SaleReturn", StringComparison.OrdinalIgnoreCase)
                        ? 4
                        : 99;

                    moduleDAL.EnsureModule(code, button.Text, sortOrder);
                }
                catch
                {
                    // Permission seeding fail ho to app start block na ho.
                }
            }
        }

        private static void ClearMenuShortcuts(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                ToolStripMenuItem menuItem = item as ToolStripMenuItem;
                if (menuItem == null)
                    continue;

                menuItem.ShortcutKeys = Keys.None;
                ClearMenuShortcuts(menuItem.DropDownItems);
            }
        }

        // =============================================================
        //  Form load
        // =============================================================

        private void frmMain_Load(object sender, EventArgs e)
        {
            ApplyMenuPermissions(CurrentUser.UserID, CurrentUser.UserName);
            EnsureDynamicNavModules();
            ApplyNavPermissions(CurrentUser.UserID, CurrentUser.UserName);

            this.Text = "SupplyBranch Version " + AppVersion.CurrentVersion;

            string displayName = string.IsNullOrWhiteSpace(CurrentUser.FullName)
                ? (CurrentUser.UserName ?? "User")
                : CurrentUser.FullName;

            lblHeaderUser.Text = displayName;
            lblSidebarUser.Text = displayName;

            UpdateHeaderResponsive();
            ApplyWindowChrome();
            UpdateMaximizedBounds();
            ApplyWindowShape();
            AppTheme.ApplyScrollbarTheme(pnlMain);
            UpdateClock();

            _sidebarCollapsed = UiSettings.GetBool(SidebarCollapsedKey, false);
            ApplySidebarState(false);
            RestoreWindowState();

            clockTimer = new Timer { Interval = 1000 };
            clockTimer.Tick += (s, a) => UpdateClock();
            clockTimer.Start();

            bool isAdmin = string.Equals(
                CurrentUser.UserName,
                "admin",
                StringComparison.OrdinalIgnoreCase);

            mnuRestoreDatabase.Visible = isAdmin;
            mnuRestoreSafetyBackup.Visible = isAdmin;
            mnuUserManagement.Visible = isAdmin;

            OpenInitialModule();
        }

        private void UpdateClock()
        {
            if (lblHeaderMeta == null)
                return;

            lblHeaderMeta.Text = DateTime.Now.ToString("ddd, dd MMM yyyy   \u2022   hh:mm:ss tt");
        }

        private async void frmMain_Shown(object sender, EventArgs e)
        {
            await CheckForUpdatesAsync();
        }

        // =============================================================
        //  Update check
        // =============================================================

        private async Task<string> GetLatestVersionAsync()
        {
            string url = "https://raw.githubusercontent.com/shaukatkb01/C_Sharp_Project/SupplyBranch-Only/PostalRegistor/SupplyBranch/UpdateInfo.txt";

            try
            {
                using (HttpClient client = new HttpClient())
                {
                    client.Timeout = TimeSpan.FromSeconds(10);
                    string content = await client.GetStringAsync(url);

                    if (string.IsNullOrWhiteSpace(content))
                        return string.Empty;

                    // Line 1: Version number, Line 2: ZIP download link
                    string[] lines = content.Split(
                        new[] { "\r\n", "\n" },
                        StringSplitOptions.RemoveEmptyEntries);

                    if (lines.Length > 0)
                    {
                        string latestVersion = lines[0].Trim();
                        AppVersionInfo.AvailableVersion = latestVersion;

                        if (lines.Length > 1)
                            AppVersionInfo.DownloadUrl = lines[1].Trim();

                        return latestVersion;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("UPDATE CHECK ERROR: " + ex.Message);
            }

            return string.Empty;
        }

        private async Task CheckForUpdatesAsync()
        {
            this.Text = "SupplyBranch - Checking Update...";

            try
            {
                string currentVersion = AppVersion.CurrentVersion;
                AppVersionInfo.CurrentVersion = currentVersion;

                string latestVersion = await GetLatestVersionAsync();
                AppVersionInfo.AvailableVersion = latestVersion;

                if (!string.IsNullOrWhiteSpace(latestVersion))
                {
                    Version current;
                    Version latest;

                    if (Version.TryParse(AppVersionInfo.CurrentVersion, out current) &&
                        Version.TryParse(latestVersion, out latest) &&
                        latest > current)
                    {
                        DialogResult result = MessageBox.Show(
                            "A new version of SupplyBranch is available!\n\n" +
                            "Current Version: " + AppVersionInfo.CurrentVersion + "\n" +
                            "Latest Version: " + latestVersion + "\n\n" +
                            "Would you like to download and install the update now?",
                            "SupplyBranch Update Available",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Information);

                        if (result == DialogResult.Yes)
                        {
                            if (string.IsNullOrEmpty(AppVersionInfo.DownloadUrl))
                            {
                                MessageBox.Show(
                                    "Download URL missing. Please check UpdateInfo.txt on server.",
                                    "Error",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Error);

                                return;
                            }

                            string tempZipPath = Path.Combine(
                                Path.GetTempPath(),
                                "SupplyBranch_Update.zip");

                            using (frmUpdateDownload downloadForm =
                                new frmUpdateDownload(AppVersionInfo.DownloadUrl, tempZipPath))
                            {
                                if (downloadForm.ShowDialog() == DialogResult.OK)
                                    UpdateDAL.ApplyUpdateAndRestart(tempZipPath);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("VERSION CHECK ERROR: " + ex.ToString());
            }
            finally
            {
                this.Text = "SupplyBranch Version " + AppVersionInfo.CurrentVersion;
            }
        }

        // =============================================================
        //  Legacy menu handlers (still used by sidebar / shortcuts)
        // =============================================================

        private void btnPostal_Click(object sender, EventArgs e)
        {
            frmPostal_Stationery frmPostal = new frmPostal_Stationery();
            frmPostal.ShowDialog();
        }

        private void officeZoneToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmOfficeZone());
        }

        private void officeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmOffice());
        }

        private void stampCategoryToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmStampCategory());
        }

        private void denominationToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmDenomination());
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DatabaseBackup.BackupDatabase();
            Application.Exit();
        }

        private void usersToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmUnitConversionMaster());
        }

        private void indentCorrectionToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmIndentSearch());
        }

        private void indentEntryerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmIndent());
        }

        private void searchIndentToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmSupplySearch());
        }

        private void draftSearchToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmDraftSupply());
        }

        private void officeWiseReportToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmReport());
        }

        private void backgroundWorker1_DoWork(object sender, DoWorkEventArgs e)
        {
        }

        private void logoutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Logout();
        }

        private void changePasswordToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmChangePassword());
        }

        private void backupDatabaseToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DatabaseBackup.ChangeBackupLocation();
        }

        private void taskToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmDashBoard());
        }

        private void aboutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (frmAbout about = new frmAbout())
            {
                about.ShowDialog(this);
            }
        }

        private void userGuideToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (frmUserGuide guide = new frmUserGuide())
            {
                guide.ShowDialog(this);
            }
        }

        private void keyboardShortcutsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            using (frmKeyboardShortcuts shortcuts = new frmKeyboardShortcuts())
            {
                shortcuts.ShowDialog(this);
            }
        }

        private void mnuRestoreDatabase_Click(object sender, EventArgs e)
        {
            RestoreDatabase();
        }

        private void mnuRestoreSafetyBackup_Click(object sender, EventArgs e)
        {
            RestoreSafetyBackup();
        }

        private void mnuUserManagement_Click(object sender, EventArgs e)
        {
            if (!string.Equals(
                CurrentUser.UserName,
                "admin",
                StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    "Only Admin user can access User Management.",
                    "Access Denied",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);

                return;
            }

            OpenForm(new frmUserManagement());
        }

        private void enterStockToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmStockIn());
        }

        private void stockBalanceToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmStockBalance());
        }

        private void stockAdjustmentToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmStockAdjustment());
        }

        private void fileIndexToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // FileIndex is part of the separate PostalStampBranch application.
        }

        private void demandPrintOutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmDemandPrint());
        }

        private void userRolesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenForm(new frmModuleManagement());
        }
    }
}

