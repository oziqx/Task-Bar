using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TaskDock
{
    public class FloatingTriggerWindow : Form
    {
        private readonly AppSettings _settings;
        private ThemePalette _theme;
        private float _dpi = 1.0f;

        private int _pendingCount;
        private int _unreadNotifCount;
        private bool _isPanelOpen;
        private bool _isHovered;
        private bool _isPressed;
        private float _currentAlpha = 1.0f;
        private float _targetAlpha = 1.0f;

        private bool _isPointerDown;
        private bool _isDragging;
        private Point _dragStartScreen;
        private int _dragStartTop;

        private readonly Timer _fadeTimer;
        private readonly ContextMenuStrip _menu;

        public event Action TogglePanelRequested;
        public event Action OpenSettingsRequested;
        public event Action ResetPositionRequested;
        public event Action ExitRequested;
        public event Action<double> VerticalOffsetChanged;

        public FloatingTriggerWindow(AppSettings settings)
        {
            _settings = settings;
            _theme = ThemePalette.Create(settings.DarkTheme);

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Cursor = Cursors.Hand;

            using (Graphics g = CreateGraphics())
            {
                _dpi = g.DpiX / 96f;
            }

            Width = S(68);
            Height = S(68);

            _menu = BuildContextMenu();

            _fadeTimer = new Timer();
            _fadeTimer.Interval = 16;
            _fadeTimer.Tick += OnFadeTick;

            PositionOnRightEdge();
            _currentAlpha = ComputeTargetAlpha();
            _targetAlpha = _currentAlpha;

            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RenderLayeredOrb();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                if (_fadeTimer != null) _fadeTimer.Dispose();
                if (_menu != null) _menu.Dispose();
            }
            base.Dispose(disposing);
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpi);
        }

        private float Sf(float px)
        {
            return px * _dpi;
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            if (IsHandleCreated)
            {
                BeginInvoke(new Action(PositionOnRightEdge));
            }
        }

        private ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Paneli Aç / Kapat", null, delegate
            {
                if (TogglePanelRequested != null) TogglePanelRequested();
            });
            m.Items.Add("Ayarlar", null, delegate
            {
                if (OpenSettingsRequested != null) OpenSettingsRequested();
            });
            m.Items.Add("Başlangıç Konumuna Al", null, delegate
            {
                if (ResetPositionRequested != null) ResetPositionRequested();
            });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Çıkış", null, delegate
            {
                if (ExitRequested != null) ExitRequested();
            });
            return m;
        }

        public void PositionOnRightEdge()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int offset = (int)Math.Round(_settings.VerticalOffset * _dpi);
            int minOff = S(16);
            int maxOff = Math.Max(minOff, wa.Height - Height - S(16));
            if (offset < minOff) offset = minOff;
            if (offset > maxOff) offset = maxOff;

            Left = wa.Right - Width - S(4);
            Top = wa.Top + offset;
            if (IsHandleCreated) RenderLayeredOrb();
        }

        public void ApplyTheme(bool isDark)
        {
            _theme = ThemePalette.Create(isDark);
            RenderLayeredOrb();
        }

        public void UpdateBadge(int pendingCount)
        {
            if (_pendingCount == pendingCount && IsHandleCreated) return;
            _pendingCount = pendingCount;
            RenderLayeredOrb();
        }

        public void UpdateNotificationBadge(int unreadCount)
        {
            if (_unreadNotifCount == unreadCount && IsHandleCreated) return;
            _unreadNotifCount = unreadCount;
            RenderLayeredOrb();
        }

        public void SetPanelOpenState(bool isOpen)
        {
            _isPanelOpen = isOpen;
            UpdateTargetAlpha();
            RenderLayeredOrb();
        }

        public void RefreshIdleOpacity()
        {
            UpdateTargetAlpha();
        }

        private float ComputeTargetAlpha()
        {
            if (_isPanelOpen || _isHovered || _isDragging || !_settings.DimWhenIdle)
            {
                return 1.0f;
            }
            return 0.66f;
        }

        private void UpdateTargetAlpha()
        {
            _targetAlpha = ComputeTargetAlpha();
            if (Math.Abs(_currentAlpha - _targetAlpha) > 0.01f)
            {
                if (!_fadeTimer.Enabled) _fadeTimer.Start();
            }
            else
            {
                _currentAlpha = _targetAlpha;
                RenderLayeredOrb();
            }
        }

        private void OnFadeTick(object sender, EventArgs e)
        {
            float diff = _targetAlpha - _currentAlpha;
            if (Math.Abs(diff) < 0.03f)
            {
                _currentAlpha = _targetAlpha;
                _fadeTimer.Stop();
            }
            else
            {
                _currentAlpha += diff * 0.30f;
            }
            RenderLayeredOrb();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _isHovered = true;
            UpdateTargetAlpha();
            RenderLayeredOrb();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _isHovered = false;
            _isPressed = false;
            UpdateTargetAlpha();
            RenderLayeredOrb();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                _menu.Show(Cursor.Position);
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            _isPointerDown = true;
            _isDragging = false;
            _isPressed = true;
            _dragStartScreen = Cursor.Position;
            _dragStartTop = Top;
            Capture = true;
            RenderLayeredOrb();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_isPointerDown) return;

            Point cur = Cursor.Position;
            int dy = cur.Y - _dragStartScreen.Y;
            if (!_isDragging && Math.Abs(dy) > S(6))
            {
                _isDragging = true;
            }

            if (_isDragging)
            {
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                int newTop = _dragStartTop + dy;
                int minTop = wa.Top + S(16);
                int maxTop = wa.Bottom - Height - S(16);
                if (newTop < minTop) newTop = minTop;
                if (newTop > maxTop) newTop = maxTop;
                Top = newTop;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_isPointerDown || e.Button != MouseButtons.Left) return;

            _isPointerDown = false;
            _isPressed = false;
            Capture = false;
            RenderLayeredOrb();

            if (_isDragging)
            {
                _isDragging = false;
                Rectangle wa = Screen.PrimaryScreen.WorkingArea;
                double logicalOffset = (Top - wa.Top) / _dpi;
                _settings.VerticalOffset = logicalOffset;
                if (VerticalOffsetChanged != null) VerticalOffsetChanged(logicalOffset);
            }
            else
            {
                if (TogglePanelRequested != null) TogglePanelRequested();
            }
        }

        private void RenderLayeredOrb()
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0) return;

            using (Bitmap bmp = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);

                    float size = _isPressed ? Sf(44f) : (_isHovered ? Sf(48f) : Sf(46f));
                    float ox = (Width - size) / 2f;
                    float oy = (Height - size) / 2f;
                    RectangleF orbRect = new RectangleF(ox, oy, size, size);
                    float radius = Sf(14f);

                    // Lightweight multi-layer soft shadow (zero shader RAM)
                    int baseShadowA = _theme.IsDark ? 34 : 18;
                    for (int i = 3; i >= 1; i--)
                    {
                        float spread = Sf(i * 1.8f);
                        RectangleF shRect = new RectangleF(
                            orbRect.X - spread * 0.5f,
                            orbRect.Y + Sf(1.6f) + spread * 0.3f,
                            orbRect.Width + spread,
                            orbRect.Height + spread);
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(baseShadowA / i, 0, 0, 0)))
                        {
                            UiHelpers.FillRoundedRect(g, sb, shRect, radius + spread * 0.4f);
                        }
                    }

                    // Orb body
                    using (SolidBrush bgBrush = new SolidBrush(_theme.OrbBg))
                    {
                        UiHelpers.FillRoundedRect(g, bgBrush, orbRect, radius);
                    }

                    Color borderCol = (_isPanelOpen || _isHovered) ? _theme.Accent : _theme.OrbBorder;
                    using (Pen borderPen = new Pen(borderCol, Sf(1.35f)))
                    {
                        UiHelpers.DrawRoundedRect(g, borderPen, orbRect, radius);
                    }

                    // Crisp gradient checklist vector logo
                    float cx = orbRect.X + orbRect.Width / 2f;
                    float cy = orbRect.Y + orbRect.Height / 2f;
                    float iconS = Sf(10.5f);
                    using (LinearGradientBrush iconBrush = new LinearGradientBrush(
                        new PointF(cx - iconS, cy - iconS),
                        new PointF(cx + iconS, cy + iconS),
                        Color.FromArgb(255, 129, 140, 248),
                        Color.FromArgb(255, 192, 132, 252)))
                    using (Pen iconPen = new Pen(iconBrush, Sf(2.15f)))
                    {
                        iconPen.StartCap = LineCap.Round;
                        iconPen.EndCap = LineCap.Round;
                        iconPen.LineJoin = LineJoin.Round;

                        // Check 1
                        g.DrawLines(iconPen, new PointF[]
                        {
                            new PointF(cx - iconS * 0.85f, cy - iconS * 0.35f),
                            new PointF(cx - iconS * 0.55f, cy - iconS * 0.05f),
                            new PointF(cx - iconS * 0.05f, cy - iconS * 0.65f)
                        });
                        g.DrawLine(iconPen, cx + iconS * 0.25f, cy - iconS * 0.35f, cx + iconS * 0.90f, cy - iconS * 0.35f);

                        // Check 2
                        g.DrawLines(iconPen, new PointF[]
                        {
                            new PointF(cx - iconS * 0.85f, cy + iconS * 0.45f),
                            new PointF(cx - iconS * 0.55f, cy + iconS * 0.75f),
                            new PointF(cx - iconS * 0.05f, cy + iconS * 0.15f)
                        });
                        g.DrawLine(iconPen, cx + iconS * 0.25f, cy + iconS * 0.45f, cx + iconS * 0.90f, cy + iconS * 0.45f);
                    }

                    // Pending task count badge
                    if (_pendingCount > 0)
                    {
                        string text = _pendingCount > 99 ? "99+" : _pendingCount.ToString();
                        using (Font badgeFont = new Font("Segoe UI", 8.0f, FontStyle.Bold))
                        {
                            SizeF txtSize = g.MeasureString(text, badgeFont);
                            float bh = Sf(19f);
                            float bw = Math.Max(bh, txtSize.Width + Sf(7f));
                            RectangleF badgeRect = new RectangleF(Sf(4f), Sf(4f), bw, bh);

                            using (SolidBrush accentBrush = new SolidBrush(_theme.Accent))
                            {
                                UiHelpers.FillRoundedRect(g, accentBrush, badgeRect, bh / 2f);
                            }
                            using (Pen ringPen = new Pen(_theme.OrbBg, Sf(1.5f)))
                            {
                                UiHelpers.DrawRoundedRect(g, ringPen, badgeRect, bh / 2f);
                            }

                            StringFormat sf = new StringFormat();
                            sf.Alignment = StringAlignment.Center;
                            sf.LineAlignment = StringAlignment.Center;
                            using (SolidBrush white = new SolidBrush(Color.White))
                            {
                                g.DrawString(text, badgeFont, white, new RectangleF(badgeRect.X, badgeRect.Y + Sf(0.5f), badgeRect.Width, badgeRect.Height), sf);
                            }
                        }
                    }

                    // Unread Jira notification alert badge at top-right of the orb
                    if (_unreadNotifCount > 0)
                    {
                        string nText = _unreadNotifCount > 9 ? "9+" : _unreadNotifCount.ToString();
                        using (Font nFont = new Font("Segoe UI", 7.2f, FontStyle.Bold))
                        {
                            float nh = Sf(17f);
                            float nw = _unreadNotifCount > 9 ? Sf(22f) : nh;
                            RectangleF nRect = new RectangleF(Width - nw - Sf(4f), Sf(4f), nw, nh);
                            using (SolidBrush alertBrush = new SolidBrush(_theme.Danger))
                                UiHelpers.FillRoundedRect(g, alertBrush, nRect, nh / 2f);
                            using (Pen ringPen = new Pen(_theme.OrbBg, Sf(1.5f)))
                                UiHelpers.DrawRoundedRect(g, ringPen, nRect, nh / 2f);

                            StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                            using (SolidBrush white = new SolidBrush(Color.White))
                                g.DrawString(nText, nFont, white, new RectangleF(nRect.X, nRect.Y + Sf(0.5f), nRect.Width, nRect.Height), sf);
                        }
                    }
                }

                ApplyBitmapToLayeredWindow(bmp, (byte)Math.Round(_currentAlpha * 255f));
            }
        }

        private void ApplyBitmapToLayeredWindow(Bitmap bmp, byte alpha)
        {
            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

                NativeMethods.SIZE size = new NativeMethods.SIZE(bmp.Width, bmp.Height);
                NativeMethods.POINT ptSrc = new NativeMethods.POINT(0, 0);
                NativeMethods.POINT ptDst = new NativeMethods.POINT(Left, Top);
                NativeMethods.BLENDFUNCTION blend = new NativeMethods.BLENDFUNCTION
                {
                    BlendOp = NativeMethods.AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = alpha,
                    AlphaFormat = NativeMethods.AC_SRC_ALPHA
                };

                NativeMethods.UpdateLayeredWindow(
                    Handle, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, NativeMethods.ULW_ALPHA);
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(memDc, oldBitmap);
                    NativeMethods.DeleteObject(hBitmap);
                }
                NativeMethods.DeleteDC(memDc);
            }
        }
    }
}
