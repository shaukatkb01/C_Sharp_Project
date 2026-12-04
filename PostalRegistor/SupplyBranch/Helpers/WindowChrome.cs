using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SupplyBranch.Controls;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Gives a normal WinForms dialog the same borderless, rounded window frame
    /// used by the main window: custom title bar, app icon, drag support and
    /// (optionally) minimise / maximise buttons.
    ///
    /// The existing controls are moved into a content host that keeps the exact
    /// original client size, so no layout, position or docking is changed.
    /// </summary>
    public static class WindowChrome
    {
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        private const int DWMWCP_ROUND = 2;

        private const int TitleBarHeight = 40;
        private const int ButtonWidth = 46;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(
            IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(
            IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public static void Attach(Form form, bool showMinimize = false, bool showMaximize = false)
        {
            if (form == null || form.IsDisposed)
                return;

            // Never attach twice (or to a form that already has no frame).
            if (form.FormBorderStyle == FormBorderStyle.None)
                return;

            Size contentSize = form.ClientSize;
            Padding contentPadding = form.Padding;

            form.SuspendLayout();

            form.FormBorderStyle = FormBorderStyle.None;
            form.Padding = Padding.Empty;
            form.ClientSize = new Size(
                contentSize.Width,
                contentSize.Height + TitleBarHeight);

            // Move the existing controls into a host that is exactly the size
            // of the original client area, so every position stays identical.
            Panel contentHost = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = contentPadding,
                BackColor = form.BackColor
            };

            Control[] children = new Control[form.Controls.Count];
            form.Controls.CopyTo(children, 0);
            foreach (Control child in children)
                contentHost.Controls.Add(child);

            DragState dragState = new DragState();

            Control titleBar = BuildTitleBar(
                form, showMinimize, showMaximize, dragState);

            TableLayoutPanel shell = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = form.BackColor,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, TitleBarHeight));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            shell.Controls.Add(titleBar, 0, 0);
            shell.Controls.Add(contentHost, 0, 1);

            form.Controls.Add(shell);
            form.ResumeLayout(true);

            form.BackColorChanged += (s, e) =>
            {
                if (!form.IsDisposed)
                {
                    contentHost.BackColor = form.BackColor;
                    shell.BackColor = form.BackColor;
                }
            };

            form.HandleCreated += (s, e) => ApplyDwmFrame(form);
            form.Load += (s, e) =>
            {
                ApplyDwmFrame(form);
                ApplyRoundRegion(form);
            };
            form.Resize += (s, e) => ApplyRoundRegion(form);

            EventHandler themeHandler = (s, e) =>
            {
                ApplyDwmFrame(form);
                if (!form.IsDisposed)
                    contentHost.BackColor = form.BackColor;
            };

            AppTheme.ThemeChanged += themeHandler;
            form.FormClosed += (s, e) => AppTheme.ThemeChanged -= themeHandler;
            form.Disposed += (s, e) => AppTheme.ThemeChanged -= themeHandler;

            AppIcon.Apply(form);
            ApplyDwmFrame(form);
        }

        private sealed class DragState
        {
            public bool Armed;
            public Point Start;
        }

        private static Control BuildTitleBar(
            Form form,
            bool showMinimize,
            bool showMaximize,
            DragState dragState)
        {
            ThemedPanel bar = new ThemedPanel
            {
                Dock = DockStyle.Fill,
                Role = PanelRole.Header,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            TableLayoutPanel frame = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));

            int buttonCount = 1 + (showMinimize ? 1 : 0) + (showMaximize ? 1 : 0);
            int buttonsWidth = buttonCount * ButtonWidth;
            int maxLeft = Math.Max(140, form.ClientSize.Width - buttonsWidth - 24);
            int leftWidth = Math.Min(maxLeft, 330);

            TableLayoutPanel row = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, leftWidth));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, buttonsWidth));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // ----- Left: app icon + window caption -----
            Panel left = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Margin = Padding.Empty
            };

            IconBadge badge = new IconBadge
            {
                Glyph = ThemeIcons.Package,
                Accent = AppTheme.P.Primary,
                Size = new Size(24, 24),
                Radius = 7,
                Location = new Point(12, (TitleBarHeight - 24) / 2 - 1)
            };

            ThemedLabel caption = new ThemedLabel
            {
                Text = form.Text,
                Role = LabelRole.Primary,
                Font = ThemeFonts.BodyBold,
                AutoSize = true,
                Location = new Point(44, 11)
            };

            left.Controls.Add(badge);
            left.Controls.Add(caption);

            // ----- Middle: empty drag area -----
            Panel dragArea = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent,
                Margin = Padding.Empty
            };

            // ----- Right: window buttons -----
            TableLayoutPanel buttons = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = buttonCount,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            for (int i = 0; i < buttonCount; i++)
                buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, ButtonWidth));
            buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            ToolTip toolTip = new ToolTip();
            int column = 0;

            if (showMinimize)
            {
                WindowButton minimize = new WindowButton
                {
                    Glyph = ThemeIcons.WindowMinimize,
                    AccessibleName = "Minimize",
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty
                };
                toolTip.SetToolTip(minimize, "Minimize");
                minimize.Click += (s, e) => form.WindowState = FormWindowState.Minimized;
                buttons.Controls.Add(minimize, column++, 0);
            }

            if (showMaximize)
            {
                WindowButton maximize = new WindowButton
                {
                    Glyph = ThemeIcons.WindowMaximize,
                    AccessibleName = "Maximize",
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty
                };
                toolTip.SetToolTip(maximize, "Maximize");

                EventHandler refreshGlyph = (s, e) =>
                {
                    bool maximized = form.WindowState == FormWindowState.Maximized;
                    maximize.Glyph = maximized
                        ? ThemeIcons.WindowRestore
                        : ThemeIcons.WindowMaximize;
                    toolTip.SetToolTip(maximize, maximized ? "Restore Down" : "Maximize");
                };

                maximize.Click += (s, e) =>
                {
                    form.WindowState = form.WindowState == FormWindowState.Maximized
                        ? FormWindowState.Normal
                        : FormWindowState.Maximized;
                    refreshGlyph(s, e);
                };
                form.Resize += (s, e) => refreshGlyph(s, e);

                buttons.Controls.Add(maximize, column++, 0);
            }

            WindowButton close = new WindowButton
            {
                Glyph = ThemeIcons.WindowClose,
                AccessibleName = "Close",
                IsCloseButton = true,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            toolTip.SetToolTip(close, "Close");
            close.Click += (s, e) => form.Close();
            buttons.Controls.Add(close, column, 0);

            Panel divider = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ColorUtil.Blend(AppTheme.P.Header, AppTheme.P.TextPrimary, 0.10F),
                Margin = Padding.Empty
            };

            row.Controls.Add(left, 0, 0);
            row.Controls.Add(dragArea, 1, 0);
            row.Controls.Add(buttons, 2, 0);

            frame.Controls.Add(row, 0, 0);
            frame.Controls.Add(divider, 0, 1);
            bar.Controls.Add(frame);

            HookDrag(bar, form, showMaximize, dragState);
            HookDrag(left, form, showMaximize, dragState);
            HookDrag(badge, form, showMaximize, dragState);
            HookDrag(caption, form, showMaximize, dragState);
            HookDrag(dragArea, form, showMaximize, dragState);

            form.Disposed += (s, e) => toolTip.Dispose();

            return bar;
        }

        private static void HookDrag(
            Control control,
            Form form,
            bool allowMaximize,
            DragState dragState)
        {
            control.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left)
                    return;

                if (e.Clicks >= 2 && allowMaximize)
                {
                    dragState.Armed = false;
                    form.WindowState = form.WindowState == FormWindowState.Maximized
                        ? FormWindowState.Normal
                        : FormWindowState.Maximized;
                    return;
                }

                dragState.Armed = true;
                dragState.Start = Cursor.Position;
            };

            control.MouseMove += (s, e) =>
            {
                if (!dragState.Armed || e.Button != MouseButtons.Left)
                    return;

                Point current = Cursor.Position;

                if (Math.Abs(current.X - dragState.Start.X) < 4 &&
                    Math.Abs(current.Y - dragState.Start.Y) < 4)
                    return;

                dragState.Armed = false;
                ReleaseCapture();
                SendMessage(form.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            };

            control.MouseUp += (s, e) => dragState.Armed = false;
        }

        private static void ApplyDwmFrame(Form form)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
                return;

            try
            {
                int dark = AppTheme.IsDark ? 1 : 0;
                DwmSetWindowAttribute(
                    form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                int corner = DWMWCP_ROUND;
                DwmSetWindowAttribute(
                    form.Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
            }
            catch
            {
                // Older Windows versions simply keep the square frame.
            }
        }

        private static void ApplyRoundRegion(Form form)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
                return;

            if (form.WindowState != FormWindowState.Normal ||
                form.Width < 40 || form.Height < 40)
            {
                Region oldMax = form.Region;
                form.Region = null;

                if (oldMax != null)
                    oldMax.Dispose();

                return;
            }

            using (GraphicsPath path = DrawUtil.RoundedRect(
                new Rectangle(0, 0, form.Width, form.Height), 14))
            {
                Region old = form.Region;
                form.Region = new Region(path);

                if (old != null)
                    old.Dispose();
            }
        }
    }
}
