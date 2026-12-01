using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace SupplyBranch.Helpers
{
    /// <summary>
    /// Hand-drawn, stroke based sidebar icon set. Icons are authored on a
    /// 24 x 24 grid and scaled to the target box, so they stay crisp at any
    /// size and use exactly the same stroke weight everywhere.
    /// </summary>
    public static class SidebarIcons
    {
        public const string Dashboard = "dashboard";
        public const string Zone = "zone";
        public const string Office = "office";
        public const string Category = "category";
        public const string Money = "money";
        public const string Convert = "convert";
        public const string Users = "users";
        public const string StockIn = "stockin";
        public const string Balance = "balance";
        public const string Adjust = "adjust";
        public const string Indent = "indent";
        public const string Correction = "correction";
        public const string Search = "search";
        public const string Draft = "draft";
        public const string Return = "return";
        public const string Stationery = "stationery";
        public const string Report = "report";
        public const string Print = "print";
        public const string Lock = "lock";
        public const string Backup = "backup";
        public const string Restore = "restore";
        public const string Refresh = "refresh";
        public const string Help = "help";
        public const string Keyboard = "keyboard";
        public const string Info = "info";

        public static bool IsKnown(string key)
        {
            switch (key)
            {
                case Dashboard:
                case Zone:
                case Office:
                case Category:
                case Money:
                case Convert:
                case Users:
                case StockIn:
                case Balance:
                case Adjust:
                case Indent:
                case Correction:
                case Search:
                case Draft:
                case Return:
                case Stationery:
                case Report:
                case Print:
                case Lock:
                case Backup:
                case Restore:
                case Refresh:
                case Help:
                case Keyboard:
                case Info:
                    return true;
                default:
                    return false;
            }
        }

        public static void Draw(Graphics g, string key, RectangleF box, Color color)
        {
            if (g == null || string.IsNullOrEmpty(key) || box.Width <= 0f || box.Height <= 0f)
                return;

            GraphicsState state = g.Save();
            try
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                float scale = Math.Min(box.Width, box.Height) / 24f;
                g.TranslateTransform(box.X, box.Y);
                g.ScaleTransform(scale, scale);

                using (Pen pen = new Pen(color, 2f))
                using (SolidBrush brush = new SolidBrush(color))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;

                    switch (key)
                    {
                        case Dashboard: DrawDashboard(g, pen); break;
                        case Zone: DrawZone(g, pen); break;
                        case Office: DrawOffice(g, pen, brush); break;
                        case Category: DrawCategory(g, pen); break;
                        case Money: DrawMoney(g, pen); break;
                        case Convert: DrawConvert(g, pen); break;
                        case Users: DrawUsers(g, pen); break;
                        case StockIn: DrawStockIn(g, pen); break;
                        case Balance: DrawBalance(g, pen, brush); break;
                        case Adjust: DrawAdjust(g, pen, brush); break;
                        case Indent: DrawIndent(g, pen); break;
                        case Correction: DrawCorrection(g, pen); break;
                        case Search: DrawSearch(g, pen); break;
                        case Draft: DrawDraft(g, pen); break;
                        case Return: DrawReturn(g, pen); break;
                        case Stationery: DrawStationery(g, pen); break;
                        case Report: DrawReport(g, pen, brush); break;
                        case Print: DrawPrint(g, pen, brush); break;
                        case Lock: DrawLock(g, pen, brush); break;
                        case Backup: DrawTransfer(g, pen, true); break;
                        case Restore: DrawTransfer(g, pen, false); break;
                        case Refresh: DrawRefresh(g, pen); break;
                        case Help: DrawHelp(g, pen, brush); break;
                        case Keyboard: DrawKeyboard(g, pen, brush); break;
                        case Info: DrawInfo(g, pen, brush); break;
                        default:
                            g.FillEllipse(brush, 9f, 9f, 6f, 6f);
                            break;
                    }
                }
            }
            finally
            {
                g.Restore(state);
            }
        }

        // -----------------------------------------------------------------
        // Icons
        // -----------------------------------------------------------------

        private static void DrawDashboard(Graphics g, Pen pen)
        {
            using (GraphicsPath roof = new GraphicsPath())
            {
                roof.AddLine(3.6f, 10.8f, 12f, 3.2f);
                roof.AddLine(12f, 3.2f, 20.4f, 10.8f);
                g.DrawPath(pen, roof);
            }

            using (GraphicsPath body = Rounded(new RectangleF(5.8f, 9.8f, 12.4f, 10.6f), 2.2f))
                g.DrawPath(pen, body);

            g.DrawLines(pen, new[]
            {
                new PointF(9.9f, 20.4f),
                new PointF(9.9f, 15.2f),
                new PointF(14.1f, 15.2f),
                new PointF(14.1f, 20.4f)
            });
        }

        private static void DrawZone(Graphics g, Pen pen)
        {
            PointF[] map =
            {
                new PointF(3.4f, 6.4f),
                new PointF(9.2f, 4.4f),
                new PointF(14.8f, 6.4f),
                new PointF(20.6f, 4.4f),
                new PointF(20.6f, 17.6f),
                new PointF(14.8f, 19.6f),
                new PointF(9.2f, 17.6f),
                new PointF(3.4f, 19.6f)
            };

            g.DrawPolygon(pen, map);
            g.DrawLine(pen, 9.2f, 4.4f, 9.2f, 17.6f);
            g.DrawLine(pen, 14.8f, 6.4f, 14.8f, 19.6f);
        }

        private static void DrawOffice(Graphics g, Pen pen, SolidBrush brush)
        {
            using (GraphicsPath body = Rounded(new RectangleF(5.2f, 3.2f, 13.6f, 17.4f), 2f))
                g.DrawPath(pen, body);

            float[] columns = { 8.0f, 13.4f };
            float[] rows = { 6.4f, 10.8f };

            foreach (float x in columns)
            {
                foreach (float y in rows)
                    g.FillRectangle(brush, x, y, 2.6f, 2.6f);
            }

            g.DrawLines(pen, new[]
            {
                new PointF(10.1f, 20.5f),
                new PointF(10.1f, 15.4f),
                new PointF(13.9f, 15.4f),
                new PointF(13.9f, 20.5f)
            });
        }

        private static void DrawCategory(Graphics g, Pen pen)
        {
            using (GraphicsPath tag = new GraphicsPath())
            {
                tag.AddLine(4.2f, 4.2f, 12.8f, 4.2f);
                tag.AddLine(12.8f, 4.2f, 19.8f, 11.2f);
                tag.AddLine(19.8f, 11.2f, 19.8f, 19.8f);
                tag.AddLine(19.8f, 19.8f, 4.2f, 19.8f);
                tag.CloseFigure();
                g.DrawPath(pen, tag);
            }

            g.DrawEllipse(pen, 6.9f, 6.9f, 2.9f, 2.9f);
        }

        private static void DrawMoney(Graphics g, Pen pen)
        {
            using (GraphicsPath note = Rounded(new RectangleF(2.6f, 7f, 18.8f, 10f), 2.4f))
                g.DrawPath(pen, note);

            g.DrawEllipse(pen, 9f, 9f, 6f, 6f);
        }

        private static void DrawConvert(Graphics g, Pen pen)
        {
            g.DrawLine(pen, 4f, 8.8f, 19f, 8.8f);
            g.DrawLines(pen, new[]
            {
                new PointF(15.6f, 5.6f),
                new PointF(19f, 8.8f),
                new PointF(15.6f, 12f)
            });

            g.DrawLine(pen, 20f, 15.2f, 5f, 15.2f);
            g.DrawLines(pen, new[]
            {
                new PointF(8.4f, 12f),
                new PointF(5f, 15.2f),
                new PointF(8.4f, 18.4f)
            });
        }

        private static void DrawUsers(Graphics g, Pen pen)
        {
            g.DrawEllipse(pen, 4.8f, 4.6f, 7.2f, 7.2f);

            using (GraphicsPath body = new GraphicsPath())
            {
                body.AddBezier(2.6f, 20.8f, 2.6f, 15.4f, 5.2f, 13.4f, 8.4f, 13.4f);
                body.AddBezier(8.4f, 13.4f, 11.6f, 13.4f, 14.2f, 15.4f, 14.2f, 20.8f);
                g.DrawPath(pen, body);
            }

            g.DrawEllipse(pen, 14.8f, 7.6f, 5.2f, 5.2f);

            using (GraphicsPath body = new GraphicsPath())
            {
                body.AddBezier(15.4f, 20.8f, 15.4f, 17.6f, 16.4f, 15.8f, 18.2f, 15.8f);
                body.AddBezier(18.2f, 15.8f, 19.9f, 15.8f, 20.9f, 17.1f, 21f, 19.1f);
                g.DrawPath(pen, body);
            }
        }

        private static void DrawStockIn(Graphics g, Pen pen)
        {
            g.DrawLines(pen, new[]
            {
                new PointF(3.2f, 12.6f),
                new PointF(3.2f, 20.2f),
                new PointF(20.8f, 20.2f),
                new PointF(20.8f, 12.6f)
            });

            g.DrawLine(pen, 12f, 3.4f, 12f, 15.2f);
            g.DrawLines(pen, new[]
            {
                new PointF(8.2f, 11.4f),
                new PointF(12f, 15.2f),
                new PointF(15.8f, 11.4f)
            });
        }

        private static void DrawBalance(Graphics g, Pen pen, SolidBrush brush)
        {
            g.FillEllipse(brush, 11.1f, 3f, 1.9f, 1.9f);
            g.DrawLine(pen, 12f, 4.9f, 12f, 20.6f);
            g.DrawLine(pen, 7.8f, 21f, 16.2f, 21f);
            g.DrawLine(pen, 4.8f, 7.4f, 19.2f, 7.4f);

            g.DrawArc(pen, 1.2f, 3.9f, 7.2f, 7.2f, 0f, 180f);
            g.DrawArc(pen, 15.6f, 3.9f, 7.2f, 7.2f, 0f, 180f);
        }

        private static void DrawAdjust(Graphics g, Pen pen, SolidBrush brush)
        {
            g.DrawLine(pen, 3.4f, 6.6f, 20.6f, 6.6f);
            g.DrawLine(pen, 3.4f, 12f, 20.6f, 12f);
            g.DrawLine(pen, 3.4f, 17.4f, 20.6f, 17.4f);

            g.FillEllipse(brush, 13.2f, 4.6f, 4f, 4f);
            g.FillEllipse(brush, 6.2f, 10f, 4f, 4f);
            g.FillEllipse(brush, 14.4f, 15.4f, 4f, 4f);
        }

        private static void DrawIndent(Graphics g, Pen pen)
        {
            DrawFile(g, pen);

            g.DrawLine(pen, 12.3f, 12f, 12.3f, 17.6f);
            g.DrawLine(pen, 9.5f, 14.8f, 15.1f, 14.8f);
        }

        private static void DrawCorrection(Graphics g, Pen pen)
        {
            using (GraphicsPath pencil = new GraphicsPath())
            {
                pencil.AddLine(4.4f, 19.7f, 5.6f, 15.2f);
                pencil.AddLine(5.6f, 15.2f, 16.2f, 4.6f);
                pencil.AddLine(16.2f, 4.6f, 19.4f, 7.8f);
                pencil.AddLine(19.4f, 7.8f, 8.8f, 18.4f);
                pencil.CloseFigure();
                g.DrawPath(pen, pencil);
            }

            g.DrawLine(pen, 5.6f, 15.2f, 8.8f, 18.4f);
        }

        private static void DrawSearch(Graphics g, Pen pen)
        {
            g.DrawEllipse(pen, 4.6f, 4.6f, 11.2f, 11.2f);
            g.DrawLine(pen, 14.6f, 14.6f, 20f, 20f);
        }

        private static void DrawDraft(Graphics g, Pen pen)
        {
            DrawFile(g, pen);

            g.DrawLine(pen, 9f, 12.4f, 15.6f, 12.4f);
            g.DrawLine(pen, 9f, 15.2f, 15.6f, 15.2f);
            g.DrawLine(pen, 9f, 18f, 13.4f, 18f);
        }

        private static void DrawReturn(Graphics g, Pen pen)
        {
            using (GraphicsPath arrow = new GraphicsPath())
            {
                arrow.AddLine(20f, 6.2f, 20f, 11f);
                arrow.AddBezier(20f, 11f, 20f, 14.4f, 17.4f, 17f, 14f, 17f);
                arrow.AddLine(14f, 17f, 6.4f, 17f);
                g.DrawPath(pen, arrow);
            }

            g.DrawLines(pen, new[]
            {
                new PointF(9.6f, 13.6f),
                new PointF(6f, 17f),
                new PointF(9.6f, 20.4f)
            });
        }

        private static void DrawStationery(Graphics g, Pen pen)
        {
            using (GraphicsPath envelope = Rounded(new RectangleF(3.2f, 6.4f, 17.6f, 11.6f), 2f))
                g.DrawPath(pen, envelope);

            g.DrawLines(pen, new[]
            {
                new PointF(4f, 7.6f),
                new PointF(12f, 13.2f),
                new PointF(20f, 7.6f)
            });
        }

        private static void DrawReport(Graphics g, Pen pen, SolidBrush brush)
        {
            g.DrawLines(pen, new[]
            {
                new PointF(3.6f, 3.8f),
                new PointF(3.6f, 20.2f),
                new PointF(20.4f, 20.2f)
            });

            using (GraphicsPath bar = Rounded(new RectangleF(7f, 13.2f, 3.2f, 7f), 1.2f))
                g.FillPath(brush, bar);

            using (GraphicsPath bar = Rounded(new RectangleF(12f, 9.2f, 3.2f, 11f), 1.2f))
                g.FillPath(brush, bar);

            using (GraphicsPath bar = Rounded(new RectangleF(17f, 6.2f, 3.2f, 14f), 1.2f))
                g.FillPath(brush, bar);
        }

        private static void DrawPrint(Graphics g, Pen pen, SolidBrush brush)
        {
            using (GraphicsPath sheet = Rounded(new RectangleF(7.2f, 3.2f, 9.6f, 6f), 1.2f))
                g.DrawPath(pen, sheet);

            using (GraphicsPath body = Rounded(new RectangleF(3.2f, 8.8f, 17.6f, 8f), 2f))
                g.DrawPath(pen, body);

            using (GraphicsPath output = Rounded(new RectangleF(6.8f, 16.2f, 10.4f, 4.4f), 1f))
                g.DrawPath(pen, output);

            g.FillEllipse(brush, 5.4f, 11.1f, 1.8f, 1.8f);
        }

        private static void DrawLock(Graphics g, Pen pen, SolidBrush brush)
        {
            using (GraphicsPath body = Rounded(new RectangleF(5.2f, 10.8f, 13.6f, 9.8f), 2.2f))
                g.DrawPath(pen, body);

            using (GraphicsPath shackle = new GraphicsPath())
            {
                shackle.AddLine(8.4f, 10.8f, 8.4f, 8.4f);
                shackle.AddArc(8.4f, 4.8f, 7.2f, 7.2f, 180f, 180f);
                shackle.AddLine(15.6f, 8.4f, 15.6f, 10.8f);
                g.DrawPath(pen, shackle);
            }

            g.FillEllipse(brush, 11.1f, 13.7f, 1.8f, 1.8f);
            g.DrawLine(pen, 12f, 15.3f, 12f, 17.4f);
        }

        private static void DrawTransfer(Graphics g, Pen pen, bool up)
        {
            if (up)
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(3.2f, 13.2f),
                    new PointF(3.2f, 20.2f),
                    new PointF(20.8f, 20.2f),
                    new PointF(20.8f, 13.2f)
                });

                g.DrawLine(pen, 12f, 18.6f, 12f, 4.4f);
                g.DrawLines(pen, new[]
                {
                    new PointF(8.2f, 8.2f),
                    new PointF(12f, 4.4f),
                    new PointF(15.8f, 8.2f)
                });
            }
            else
            {
                g.DrawLines(pen, new[]
                {
                    new PointF(3.2f, 3.8f),
                    new PointF(3.2f, 10.8f),
                    new PointF(20.8f, 10.8f),
                    new PointF(20.8f, 3.8f)
                });

                g.DrawLine(pen, 12f, 5.4f, 12f, 19.6f);
                g.DrawLines(pen, new[]
                {
                    new PointF(8.2f, 15.8f),
                    new PointF(12f, 19.6f),
                    new PointF(15.8f, 15.8f)
                });
            }
        }

        private static void DrawRefresh(Graphics g, Pen pen)
        {
            g.DrawArc(pen, 4f, 4f, 16f, 16f, 180f, 180f);
            g.DrawArc(pen, 4f, 4f, 16f, 16f, 0f, 180f);

            g.DrawLines(pen, new[]
            {
                new PointF(17.2f, 9.2f),
                new PointF(20f, 12f),
                new PointF(17.2f, 14.8f)
            });

            g.DrawLines(pen, new[]
            {
                new PointF(6.8f, 14.8f),
                new PointF(4f, 12f),
                new PointF(6.8f, 9.2f)
            });
        }

        private static void DrawHelp(Graphics g, Pen pen, SolidBrush brush)
        {
            g.DrawEllipse(pen, 3.6f, 3.6f, 16.8f, 16.8f);

            using (GraphicsPath mark = new GraphicsPath())
            {
                mark.AddBezier(9.3f, 9.4f, 9.3f, 6.8f, 11.1f, 5.6f, 12.6f, 5.6f);
                mark.AddBezier(12.6f, 5.6f, 14.8f, 5.6f, 16f, 7f, 16f, 8.8f);
                mark.AddBezier(16f, 8.8f, 16f, 10.9f, 14.3f, 11.5f, 13.1f, 12.3f);
                mark.AddBezier(13.1f, 12.3f, 12.3f, 12.8f, 12f, 13.3f, 12f, 14.3f);
                g.DrawPath(pen, mark);
            }

            g.FillEllipse(brush, 11.2f, 15.9f, 1.7f, 1.7f);
        }

        private static void DrawKeyboard(Graphics g, Pen pen, SolidBrush brush)
        {
            using (GraphicsPath board = Rounded(new RectangleF(2.8f, 7f, 18.4f, 10.4f), 1.8f))
                g.DrawPath(pen, board);

            float[] xs = { 5.6f, 8.4f, 11.2f, 14f, 16.8f };
            float[] ys = { 9.8f, 12.2f };

            foreach (float y in ys)
            {
                foreach (float x in xs)
                    g.FillRectangle(brush, x, y, 1.7f, 1.7f);
            }

            using (GraphicsPath space = Rounded(new RectangleF(8.4f, 14.6f, 7.2f, 1.7f), 0.8f))
                g.FillPath(brush, space);
        }

        private static void DrawInfo(Graphics g, Pen pen, SolidBrush brush)
        {
            g.DrawEllipse(pen, 3.6f, 3.6f, 16.8f, 16.8f);
            g.FillEllipse(brush, 11.1f, 7.3f, 1.8f, 1.8f);
            g.DrawLine(pen, 12f, 10.8f, 12f, 16.4f);
        }

        // -----------------------------------------------------------------
        // Shared shapes
        // -----------------------------------------------------------------

        private static void DrawFile(Graphics g, Pen pen)
        {
            using (GraphicsPath file = new GraphicsPath())
            {
                file.AddLine(6f, 3.4f, 14.2f, 3.4f);
                file.AddLine(14.2f, 3.4f, 18.6f, 7.8f);
                file.AddLine(18.6f, 7.8f, 18.6f, 20.6f);
                file.AddLine(18.6f, 20.6f, 6f, 20.6f);
                file.CloseFigure();
                g.DrawPath(pen, file);
            }

            g.DrawLines(pen, new[]
            {
                new PointF(14.2f, 3.4f),
                new PointF(14.2f, 7.8f),
                new PointF(18.6f, 7.8f)
            });
        }

        private static GraphicsPath Rounded(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();

            if (radius <= 0f)
            {
                path.AddRectangle(rect);
                return path;
            }

            float d = radius * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }
}
