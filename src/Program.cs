using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace TaskDock
{
    public static class Program
    {
        private static Mutex _instanceMutex;
        private static NotifyIcon _trayIcon;
        private static Icon _generatedIcon;
        private static FloatingTriggerWindow _triggerWindow;
        private static TaskPanelWindow _panelWindow;
        private static StorageService _storage;
        private static AppSettings _settings;
        private static List<TaskItem> _tasks;
        private static System.Windows.Forms.Timer _jiraSyncTimer;

        [STAThread]
        public static void Main(string[] args)
        {
            bool createdNew;
            _instanceMutex = new Mutex(true, "TaskDock_SingleInstance_Mutex_v1", out createdNew);
            if (!createdNew)
            {
                return;
            }

            NativeMethods.EnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            _storage = new StorageService();
            _settings = _storage.LoadSettings();
            _tasks = _storage.LoadTasks();

            _triggerWindow = new FloatingTriggerWindow(_settings);
            _panelWindow = new TaskPanelWindow(_storage, _settings, _tasks);

            WireEvents();
            SetupTrayIcon();
            RefreshBadge();

            // Trim initial startup working set once idle + optional initial Jira sync
            System.Windows.Forms.Timer initTrim = new System.Windows.Forms.Timer { Interval = 1400 };
            initTrim.Tick += delegate
            {
                initTrim.Stop();
                initTrim.Dispose();
                if (_settings.HasJiraCredentials())
                {
                    _panelWindow.SyncJiraAsync(true);
                }
                NativeMethods.TrimMemory();
            };
            initTrim.Start();

            SetupJiraAutoSync();

            _triggerWindow.Show();
            Application.Run();
        }

        private static void SetupJiraAutoSync()
        {
            if (_jiraSyncTimer == null)
            {
                _jiraSyncTimer = new System.Windows.Forms.Timer();
                _jiraSyncTimer.Tick += delegate
                {
                    if (_settings.HasJiraCredentials())
                    {
                        _panelWindow.SyncJiraAsync(true);
                    }
                };
            }
            int mins = Math.Max(1, _settings.JiraSyncMinutes);
            _jiraSyncTimer.Interval = mins * 60 * 1000;
            _jiraSyncTimer.Enabled = _settings.HasJiraCredentials();
        }

        private static void WireEvents()
        {
            _triggerWindow.TogglePanelRequested += delegate
            {
                TogglePanel(false);
            };

            _triggerWindow.OpenSettingsRequested += delegate
            {
                _panelWindow.ShowNearTrigger(_triggerWindow, true);
            };

            _triggerWindow.ResetPositionRequested += delegate
            {
                ResetOrbPosition();
            };

            _triggerWindow.ExitRequested += delegate
            {
                ExitApp();
            };

            _triggerWindow.VerticalOffsetChanged += delegate(double offset)
            {
                _settings.VerticalOffset = offset;
                _storage.SaveSettings(_settings);
                if (_panelWindow.Visible)
                {
                    _panelWindow.ShowNearTrigger(_triggerWindow, false);
                }
            };

            _panelWindow.TasksChanged += delegate
            {
                RefreshBadge();
            };

            _panelWindow.NotificationsChanged += delegate
            {
                _triggerWindow.UpdateNotificationBadge(_panelWindow.GetUnreadNotificationCount());
            };

            _panelWindow.NewNotificationArrived += delegate(string title, string body)
            {
                if (_trayIcon != null)
                {
                    _trayIcon.ShowBalloonTip(4500, title, body, ToolTipIcon.Info);
                }
            };

            _panelWindow.SettingsChanged += delegate
            {
                _triggerWindow.ApplyTheme(_settings.DarkTheme);
                _triggerWindow.RefreshIdleOpacity();
                SetupJiraAutoSync();
            };

            _panelWindow.ResetPositionRequested += delegate
            {
                ResetOrbPosition();
            };

            _panelWindow.ExitRequested += delegate
            {
                ExitApp();
            };

            _panelWindow.OpenStateChanged += delegate(bool isOpen)
            {
                _triggerWindow.SetPanelOpenState(isOpen);
            };
        }

        private static void TogglePanel(bool openSettings)
        {
            if (_panelWindow.Visible)
            {
                _panelWindow.HideSmoothly();
                return;
            }
            if (_panelWindow.WasJustDeactivated())
            {
                return;
            }
            _panelWindow.ShowNearTrigger(_triggerWindow, openSettings);
        }

        private static void ResetOrbPosition()
        {
            _settings.VerticalOffset = 78.0;
            _storage.SaveSettings(_settings);
            _triggerWindow.PositionOnRightEdge();
        }

        private static void RefreshBadge()
        {
            int pending = 0;
            for (int i = 0; i < _tasks.Count; i++)
            {
                if (!_tasks[i].IsCompleted) pending++;
            }
            _triggerWindow.UpdateBadge(pending);
            _triggerWindow.UpdateNotificationBadge(_panelWindow.GetUnreadNotificationCount());
            if (_trayIcon != null)
            {
                _trayIcon.Text = pending == 0
                    ? "TaskDock · Tüm görevler tamamlandı"
                    : "TaskDock · " + pending + " görev kaldı";
            }
        }

        private static void SetupTrayIcon()
        {
            _generatedIcon = CreateTrayIconBitmap();

            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _generatedIcon;
            _trayIcon.Visible = true;
            _trayIcon.Text = "TaskDock · Haftalık Görevler";

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Paneli Aç / Kapat", null, delegate { TogglePanel(false); });
            menu.Items.Add("Jira'yı Eşitle", null, delegate { _panelWindow.SyncJiraAsync(false); });
            menu.Items.Add("Ayarlar", null, delegate { _panelWindow.ShowNearTrigger(_triggerWindow, true); });
            menu.Items.Add("Simgeyi Başlangıç Konumuna Al", null, delegate { ResetOrbPosition(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Çıkış", null, delegate { ExitApp(); });

            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) TogglePanel(false);
            };
        }

        private static Icon CreateTrayIconBitmap()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    using (GraphicsPath path = UiHelpers.CreateRoundedRect(new RectangleF(2, 2, 28, 28), 8f))
                    using (LinearGradientBrush bg = new LinearGradientBrush(
                        new Point(0, 0), new Point(32, 32),
                        Color.FromArgb(255, 99, 102, 241),
                        Color.FromArgb(255, 139, 92, 246)))
                    {
                        g.FillPath(bg, path);
                    }

                    using (Pen pen = new Pen(Color.White, 2.8f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;
                        g.DrawLines(pen, new PointF[]
                        {
                            new PointF(9.5f, 16.5f),
                            new PointF(14.0f, 21.0f),
                            new PointF(22.5f, 11.5f)
                        });
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                Icon clone = (Icon)Icon.FromHandle(hIcon).Clone();
                NativeMethods.DestroyIcon(hIcon);
                return clone;
            }
        }

        private static void ExitApp()
        {
            try
            {
                if (_jiraSyncTimer != null)
                {
                    _jiraSyncTimer.Stop();
                    _jiraSyncTimer.Dispose();
                    _jiraSyncTimer = null;
                }
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
                if (_generatedIcon != null)
                {
                    _generatedIcon.Dispose();
                    _generatedIcon = null;
                }
                if (_panelWindow != null) _panelWindow.Close();
                if (_triggerWindow != null) _triggerWindow.Close();
            }
            catch { }

            if (_instanceMutex != null)
            {
                try { _instanceMutex.ReleaseMutex(); } catch { }
                _instanceMutex.Dispose();
            }

            Application.Exit();
        }
    }
}
