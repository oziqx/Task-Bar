using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TaskDock
{
    public static class UiHelpers
    {
        private const int EM_SETCUEBANNER = 0x1501;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        public static void SetPlaceholder(TextBox tb, string text)
        {
            if (tb == null || !tb.IsHandleCreated) return;
            try
            {
                SendMessage(tb.Handle, EM_SETCUEBANNER, new IntPtr(1), text);
            }
            catch { }
        }

        public static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float r = Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2f);
            if (r <= 0.5f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            float d = r * 2f;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRoundedRect(Graphics g, Brush brush, RectangleF rect, float radius)
        {
            using (GraphicsPath path = CreateRoundedRect(rect, radius))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRoundedRect(Graphics g, Pen pen, RectangleF rect, float radius)
        {
            using (GraphicsPath path = CreateRoundedRect(rect, radius))
            {
                g.DrawPath(pen, path);
            }
        }

        public static float EaseOutCubic(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        public static Color Blend(Color a, Color b, float amount)
        {
            int r = (int)Math.Round(a.R + (b.R - a.R) * amount);
            int gr = (int)Math.Round(a.G + (b.G - a.G) * amount);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * amount);
            return Color.FromArgb(255, Math.Max(0, Math.Min(255, r)), Math.Max(0, Math.Min(255, gr)), Math.Max(0, Math.Min(255, bl)));
        }

        public static void DrawPinIcon(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = r.Width * 0.44f;
            using (Pen p = new Pen(color, Math.Max(1.4f, r.Width * 0.08f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                // Top bar & pin body
                g.DrawLine(p, cx - s * 0.55f, cy - s * 0.85f, cx + s * 0.55f, cy - s * 0.85f);
                g.DrawLine(p, cx - s * 0.35f, cy - s * 0.85f, cx - s * 0.35f, cy - s * 0.05f);
                g.DrawLine(p, cx + s * 0.35f, cy - s * 0.85f, cx + s * 0.35f, cy - s * 0.05f);
                g.DrawLine(p, cx - s * 0.72f, cy + s * 0.18f, cx + s * 0.72f, cy + s * 0.18f);
                g.DrawLine(p, cx - s * 0.35f, cy - s * 0.05f, cx - s * 0.72f, cy + s * 0.18f);
                g.DrawLine(p, cx + s * 0.35f, cy - s * 0.05f, cx + s * 0.72f, cy + s * 0.18f);
                g.DrawLine(p, cx, cy + s * 0.18f, cx, cy + s * 0.92f);
            }
        }

        public static void DrawGearIcon(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float inner = r.Width * 0.18f;
            float outer = r.Width * 0.36f;
            using (Pen p = new Pen(color, Math.Max(1.5f, r.Width * 0.085f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawEllipse(p, cx - inner, cy - inner, inner * 2f, inner * 2f);
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4.0;
                    float x1 = cx + (float)(Math.Cos(ang) * (inner + r.Width * 0.08f));
                    float y1 = cy + (float)(Math.Sin(ang) * (inner + r.Width * 0.08f));
                    float x2 = cx + (float)(Math.Cos(ang) * outer);
                    float y2 = cy + (float)(Math.Sin(ang) * outer);
                    g.DrawLine(p, x1, y1, x2, y2);
                }
            }
        }

        public static void DrawCloseIcon(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = r.Width * 0.26f;
            using (Pen p = new Pen(color, Math.Max(1.6f, r.Width * 0.085f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx - s, cy - s, cx + s, cy + s);
                g.DrawLine(p, cx + s, cy - s, cx - s, cy + s);
            }
        }

        public static void DrawPlusIcon(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = r.Width * 0.25f;
            using (Pen p = new Pen(color, Math.Max(1.8f, r.Width * 0.09f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawLine(p, cx, cy - s, cx, cy + s);
                g.DrawLine(p, cx - s, cy, cx + s, cy);
            }
        }

        public static void DrawSyncIcon(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float rad = r.Width * 0.32f;
            RectangleF arcRect = new RectangleF(cx - rad, cy - rad, rad * 2f, rad * 2f);
            using (Pen p = new Pen(color, Math.Max(1.5f, r.Width * 0.085f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawArc(p, arcRect, -45, 250);
                // Arrowhead at top-right
                float ax = cx + rad * 0.72f;
                float ay = cy - rad * 0.70f;
                float asz = r.Width * 0.16f;
                g.DrawLine(p, ax, ay, ax - asz, ay + asz * 0.15f);
                g.DrawLine(p, ax, ay, ax - asz * 0.15f, ay - asz);
            }
        }

        public static void DrawBellIcon(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = r.Width * 0.36f;
            using (Pen p = new Pen(color, Math.Max(1.5f, r.Width * 0.085f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;

                // Bell dome
                RectangleF dome = new RectangleF(cx - s * 0.78f, cy - s * 0.88f, s * 1.56f, s * 1.56f);
                g.DrawArc(p, dome, 180, 180);
                // Bell sides & flare
                g.DrawLine(p, cx - s * 0.78f, cy - s * 0.10f, cx - s * 0.96f, cy + s * 0.56f);
                g.DrawLine(p, cx + s * 0.78f, cy - s * 0.10f, cx + s * 0.96f, cy + s * 0.56f);
                g.DrawLine(p, cx - s * 0.96f, cy + s * 0.56f, cx + s * 0.96f, cy + s * 0.56f);
                // Clapper
                g.DrawArc(p, new RectangleF(cx - s * 0.28f, cy + s * 0.44f, s * 0.56f, s * 0.48f), 0, 180);
            }
        }

        public static void DrawChevron(Graphics g, PointF center, float size, Color color, bool expanded)
        {
            float s = size * 0.5f;
            float dir = expanded ? -1f : 1f;
            using (Pen p = new Pen(color, Math.Max(1.5f, size * 0.16f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[]
                {
                    new PointF(center.X - s, center.Y - dir * s * 0.45f),
                    new PointF(center.X, center.Y + dir * s * 0.55f),
                    new PointF(center.X + s, center.Y - dir * s * 0.45f)
                });
            }
        }

        public static void DrawCheckmark(Graphics g, RectangleF box, Color color)
        {
            using (Pen p = new Pen(color, Math.Max(1.8f, box.Width * 0.12f)))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[]
                {
                    new PointF(box.X + box.Width * 0.24f, box.Y + box.Height * 0.52f),
                    new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.72f),
                    new PointF(box.X + box.Width * 0.78f, box.Y + box.Height * 0.30f)
                });
            }
        }

        public static void DrawToggleSwitch(Graphics g, Rectangle rect, bool isOn, ThemePalette theme)
        {
            float r = rect.Height / 2f;
            using (SolidBrush trackBrush = new SolidBrush(isOn ? theme.Accent : theme.PillBg))
            {
                FillRoundedRect(g, trackBrush, rect, r);
            }
            using (Pen borderPen = new Pen(isOn ? theme.Accent : theme.InputBorder, 1f))
            {
                DrawRoundedRect(g, borderPen, new RectangleF(rect.X, rect.Y, rect.Width - 1, rect.Height - 1), r);
            }

            int pad = Math.Max(3, rect.Height / 7);
            int thumbSize = rect.Height - pad * 2;
            int thumbX = isOn ? (rect.Right - pad - thumbSize) : (rect.Left + pad);
            RectangleF thumbRect = new RectangleF(thumbX, rect.Top + pad, thumbSize, thumbSize);
            using (SolidBrush white = new SolidBrush(Color.White))
            {
                g.FillEllipse(white, thumbRect);
            }
        }
    }

    public class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }
    }
}
