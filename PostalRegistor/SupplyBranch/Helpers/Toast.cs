using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SupplyBranch.Controls;

namespace SupplyBranch.Helpers
{
    public enum ToastKind
    {
        Info,
        Success,
        Warning,
        Error
    }

    /// <summary>
    /// Lightweight, non-modal notification that slides in at the bottom-right
    /// of the active window. Used instead of a MessageBox for short success
    /// messages so the user does not have to dismiss another dialog.
    /// </summary>
    public static class Toast
    {
        private static readonly List<ToastForm> Active = new List<ToastForm>();

        public static void Show(
            IWin32Window owner,
            string message,
            ToastKind kind = ToastKind.Info,
            Action onClick = null)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;

            Form form = ResolveForm(owner);
            ToastForm toast = new ToastForm(message, kind, onClick);

            toast.FormClosed += delegate
            {
                Active.Remove(toast);
                Reposition(form);
            };

            Active.Add(toast);

            if (form != null && !form.IsDisposed)
                toast.Show(form);
            else
                toast.Show();

            Reposition(form);
        }

        public static void Success(IWin32Window owner, string message, Action onClick = null)
        {
            Show(owner, message, ToastKind.Success, onClick);
        }

        public static void Info(IWin32Window owner, string message, Action onClick = null)
        {
            Show(owner, message, ToastKind.Info, onClick);
        }

        public static void Warning(IWin32Window owner, string message, Action onClick = null)
        {
            Show(owner, message, ToastKind.Warning, onClick);
        }

        public static void Error(IWin32Window owner, string message, Action onClick = null)
        {
            Show(owner, message, ToastKind.Error, onClick);
        }

        private static Form ResolveForm(IWin32Window owner)
        {
            Form form = owner as Form;

            if (form == null && owner is Control)
                form = ((Control)owner).FindForm();

            if (form == null)
                form = Form.ActiveForm;

            while (form != null && !form.TopLevel)
            {
                Control parent = form.Parent;
                while (parent != null && !(parent is Form))
                    parent = parent.Parent;

                form = parent as Form;
            }

            return form;
        }

        private static void Reposition(Form owner)
        {
            Rectangle area = owner != null && !owner.IsDisposed
                ? Screen.FromControl(owner).WorkingArea
                : Screen.PrimaryScreen.WorkingArea;

            const int margin = 20;
            int bottom = area.Bottom - margin;

            for (int i = Active.Count - 1; i >= 0; i--)
            {
                ToastForm toast = Active[i];
                if (toast == null || toast.IsDisposed)
                    continue;

                toast.Location = new Point(
                    area.Right - toast.Width - margin,
                    bottom - toast.Height);

                bottom -= toast.Height + 8;
            }
        }
    }

    internal sealed class ToastForm : Form
    {
        private const int WsExNoActivate = 0x08000000;
        private const int WsExToolWindow = 0x00000080;

        private const int FadeInMs = 180;
        private const int HoldMs = 3600;
        private const int FadeOutMs = 260;

        private readonly string _message;
        private readonly ToastKind _kind;
        private readonly Action _onClick;
        private readonly Timer _timer;

        private int _elapsed;
        private int _phase;
        private bool _hover;

        public ToastForm(string message, ToastKind kind, Action onClick)
        {
            _message = message;
            _kind = kind;
            _onClick = onClick;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = AppTheme.P.Surface;
            DoubleBuffered = true;
            Size = new Size(360, 68);

            SetStyle(
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw,
                true);

            UpdateRegion();

            _timer = new Timer { Interval = 40 };
            _timer.Tick += Timer_Tick;
            _timer.Start();

            AppTheme.ThemeChanged += HandleThemeChanged;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WsExNoActivate | WsExToolWindow;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Opacity = 0;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateRegion();
        }

        private void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0)
                return;

            using (GraphicsPath path = DrawUtil.RoundedRect(
                new Rectangle(0, 0, Width, Height), 12))
            {
                Region old = Region;
                Region = new Region(path);
                if (old != null)
                    old.Dispose();
            }
        }

        private void HandleThemeChanged(object sender, EventArgs e)
        {
            BackColor = AppTheme.P.Surface;
            Invalidate();
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            if (_hover)
                return;

            _elapsed += _timer.Interval;

            if (_phase == 0)
            {
                Opacity = Math.Min(1D, (double)_elapsed / FadeInMs);

                if (_elapsed >= FadeInMs)
                {
                    _phase = 1;
                    _elapsed = 0;
                    Opacity = 1;
                }
            }
            else if (_phase == 1)
            {
                if (_elapsed >= HoldMs)
                {
                    _phase = 2;
                    _elapsed = 0;
                }
            }
            else
            {
                Opacity = Math.Max(0D, 1D - (double)_elapsed / FadeOutMs);

                if (_elapsed >= FadeOutMs)
                    Close();
            }
        }

        private Color AccentColor
        {
            get
            {
                ThemePalette p = AppTheme.P;

                switch (_kind)
                {
                    case ToastKind.Success:
                        return p.Success;
                    case ToastKind.Warning:
                        return p.Warning;
                    case ToastKind.Error:
                        return p.Danger;
                    default:
                        return p.Primary;
                }
            }
        }

        private string AccentGlyph
        {
            get
            {
                switch (_kind)
                {
                    case ToastKind.Success:
                        return ThemeIcons.Check;
                    case ToastKind.Warning:
                        return ThemeIcons.Warning;
                    case ToastKind.Error:
                        return ThemeIcons.Cancel;
                    default:
                        return ThemeIcons.Info;
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ThemePalette p = AppTheme.P;
            Graphics g = e.Graphics;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(p.Surface);

            Rectangle bounds = new Rectangle(0, 0, Width - 1, Height - 1);

            using (GraphicsPath path = DrawUtil.RoundedRect(bounds, 12))
            {
                using (SolidBrush fill = new SolidBrush(p.Surface))
                    g.FillPath(fill, path);

                using (Pen border = new Pen(p.Border, 1F))
                    g.DrawPath(border, path);
            }

            Color accent = AccentColor;

            using (SolidBrush bar = new SolidBrush(accent))
                g.FillRectangle(bar, 0, 12, 4, Height - 24);

            Rectangle badge = new Rectangle(16, (Height - 34) / 2, 34, 34);

            using (GraphicsPath badgePath = DrawUtil.RoundedRect(badge, 9))
            using (SolidBrush badgeBrush = new SolidBrush(accent))
                g.FillPath(badgeBrush, badgePath);

            TextRenderer.DrawText(
                g,
                AccentGlyph,
                ThemeFonts.Icon,
                badge,
                Color.White,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix);

            Rectangle textRect = new Rectangle(62, 6, Width - 92, Height - 12);

            TextRenderer.DrawText(
                g,
                _message,
                ThemeFonts.Body,
                textRect,
                p.TextPrimary,
                TextFormatFlags.Left |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.WordBreak |
                TextFormatFlags.NoPrefix |
                TextFormatFlags.EndEllipsis);

            Rectangle closeRect = new Rectangle(Width - 28, 8, 18, 18);

            TextRenderer.DrawText(
                g,
                ThemeIcons.Cancel,
                ThemeFonts.IconSmall,
                closeRect,
                p.TextMuted,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Cursor = Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            // Clicking the small X only dismisses the toast.
            bool closeHit = e.X >= Width - 34 && e.Y <= 30;
            Action action = closeHit ? null : _onClick;

            if (action != null)
            {
                try
                {
                    action();
                }
                catch
                {
                    // A toast action must never crash the app.
                }
            }

            Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                AppTheme.ThemeChanged -= HandleThemeChanged;

                if (_timer != null)
                {
                    _timer.Stop();
                    _timer.Dispose();
                }

                if (Region != null)
                {
                    Region.Dispose();
                    Region = null;
                }
            }

            base.Dispose(disposing);
        }
    }
}
