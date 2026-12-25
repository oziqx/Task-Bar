using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace TaskDock
{
    public class TaskPanelWindow : Form
    {
        private readonly StorageService _storage;
        private readonly AppSettings _settings;
        private readonly List<TaskItem> _tasks;
        private readonly List<JiraNotification> _notifications;
        private string _jiraCurrentUserDisplayName = "";
        private ThemePalette _theme;
        private float _dpi = 1.0f;

        private string _activeFilter = "all"; // "all", "pending", "jira", "local", "done"
        private string _expandedTaskId = null;
        private bool _isSettingsView = false;
        private bool _isNotificationsView = false;
        private int _settingsTab = 0; // 0 = Genel, 1 = Jira
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;

        // Pending "Lokal mi Jira mı?" choice after typing a task
        private string _pendingNewTaskTitle = null;
        private Rectangle _choiceBannerRect;
        private Rectangle _choiceLocalBtnRect;
        private Rectangle _choiceJiraBtnRect;
        private Rectangle _choiceCancelBtnRect;

        // Status banner for Jira feedback
        private string _statusMessage = null;
        private bool _statusIsError = false;
        private bool _isSyncingJira = false;
        private readonly System.Windows.Forms.Timer _statusClearTimer;

        // Cached Jira transitions & comments for currently expanded Jira card
        private string _transitionsForKey = null;
        private List<JiraTransition> _activeTransitions = new List<JiraTransition>();
        private bool _loadingTransitions = false;
        private string _commentsForKey = null;
        private List<JiraCommentItem> _activeComments = new List<JiraCommentItem>();
        private bool _loadingComments = false;
        private bool _postingComment = false;
        private bool _addingNewComment = false;
        private string _editingCommentId = null;
        private string _hoveredCommentId = null;
        private int _commentScrollOffset = 0;
        private int _commentContentHeight = 0;
        private readonly List<HitArea> _commentHits = new List<HitArea>();

        // Window open/close animation
        private readonly System.Windows.Forms.Timer _windowAnimTimer;
        private readonly System.Windows.Forms.Timer _trimTimer;
        private bool _animOpening;
        private float _windowAnimProgress;
        private int _targetLeft;
        private int _startLeft;

        // Accordion animation
        private readonly System.Windows.Forms.Timer _accordionTimer;
        private readonly Dictionary<string, float> _expandProgress = new Dictionary<string, float>();

        // Fonts
        private Font _fontTitle;
        private Font _fontSub;
        private Font _fontCardTitle;
        private Font _fontCardTitleDone;
        private Font _fontMeta;
        private Font _fontMetaBold;
        private Font _fontPill;
        private Font _fontSmallBold;
        private Font _fontBtn;

        // Header hitboxes
        private Rectangle _bellBtnRect;
        private Rectangle _syncBtnRect;
        private Rectangle _pinBtnRect;
        private Rectangle _settingsBtnRect;
        private Rectangle _closeBtnRect;
        private int _hoveredHeaderBtn = -1; // 0=pin, 1=settings, 2=close, 3=sync, 4=bell

        // Quick Add & Filter
        private Rectangle _quickAddBoxRect;
        private Rectangle _quickAddBtnRect;
        private TextBox _quickAddInput;
        private bool _quickAddFocused;
        private readonly List<HitArea> _filterHits = new List<HitArea>();

        // Task list canvas + single reusable inline editor
        private DoubleBufferedPanel _taskCanvas;
        private int _scrollOffset = 0;
        private int _contentHeight = 0;
        private string _hoveredTaskId = null;
        private bool _draggingScrollbar = false;
        private int _scrollDragStartY = 0;
        private int _scrollDragStartOffset = 0;
        private Rectangle _scrollThumbRect = Rectangle.Empty;

        private readonly List<CardLayout> _cardLayouts = new List<CardLayout>();
        private readonly List<SectionLayout> _sectionLayouts = new List<SectionLayout>();
        private readonly HashSet<string> _collapsedSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private string _hoveredSectionKey = null;

        // Drag-and-drop between Jira columns
        private TaskItem _dragCandidateItem = null;
        private Point _dragStartPoint;
        private Point _dragCursorPos;
        private bool _isDraggingTask = false;
        private string _dragSourceColumn = null;
        private string _dragTargetColumn = null;

        private DoubleBufferedPanel _inlineEditor;
        private TextBox _editTitleBox;
        private TextBox _editNotesBox;
        private DoubleBufferedPanel _commentsPanel;
        private TextBox _commentEditorBox;
        private bool _suppressEditEvents;
        private readonly List<HitArea> _editorHits = new List<HitArea>();

        // Settings canvas + Jira form inputs
        private DoubleBufferedPanel _settingsCanvas;
        private readonly List<HitArea> _settingsHits = new List<HitArea>();

        // Notifications inbox canvas
        private DoubleBufferedPanel _notificationsCanvas;
        private int _notifScrollOffset = 0;
        private int _notifContentHeight = 0;
        private readonly List<HitArea> _notifHits = new List<HitArea>();
        private TextBox _jiraUrlBox;
        private TextBox _jiraEmailBox;
        private TextBox _jiraTokenBox;
        private TextBox _jiraProjectBox;
        private TextBox _jiraTypeBox;
        private string _jiraTestResult = null;
        private bool _jiraTestError = false;
        private bool _jiraTesting = false;

        public event Action TasksChanged;
        public event Action SettingsChanged;
        public event Action NotificationsChanged;
        public event Action<string, string> NewNotificationArrived;
        public event Action ResetPositionRequested;
        public event Action ExitRequested;
        public event Action<bool> OpenStateChanged;

        private class HitArea
        {
            public Rectangle Rect;
            public string Key;
            public Action OnClick;
        }

        private class SectionLayout
        {
            public string Key;
            public string Title;
            public int Count;
            public bool IsCollapsed;
            public Color DotColor;
            public Rectangle Rect;
        }

        private class CardLayout
        {
            public TaskItem Item;
            public Rectangle CardRect;
            public Rectangle HeaderRect;
            public Rectangle CheckRect;
            public Rectangle ExpandedRect;
            public float ExpandRatio;
        }

        public TaskPanelWindow(StorageService storage, AppSettings settings, List<TaskItem> tasks)
        {
            _storage = storage;
            _settings = settings;
            _tasks = tasks;
            _notifications = _storage.LoadNotifications();
            _theme = ThemePalette.Create(settings.DarkTheme);
            LoadCollapsedSectionsFromSettings();

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;

            using (Graphics g = CreateGraphics())
            {
                _dpi = g.DpiX / 96f;
            }

            InitFonts();

            Width = S(396);
            Height = S(556);
            BackColor = _theme.PanelBg;

            BuildControlsOnce();
            LoadJiraFieldsIntoInputs();
            ApplyThemeToControls();

            _windowAnimTimer = new System.Windows.Forms.Timer { Interval = 15 };
            _windowAnimTimer.Tick += OnWindowAnimTick;

            _accordionTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _accordionTimer.Tick += OnAccordionTick;

            _trimTimer = new System.Windows.Forms.Timer { Interval = 450 };
            _trimTimer.Tick += delegate
            {
                _trimTimer.Stop();
                if (!Visible) NativeMethods.TrimMemory();
            };

            _statusClearTimer = new System.Windows.Forms.Timer { Interval = 4000 };
            _statusClearTimer.Tick += delegate
            {
                _statusClearTimer.Stop();
                if (!_statusIsError)
                {
                    _statusMessage = null;
                    UpdateTaskCanvasBounds();
                    Invalidate();
                }
            };

            Deactivate += OnFormDeactivate;
            KeyDown += OnFormKeyDown;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
                cp.ClassStyle |= NativeMethods.CS_DROPSHADOW;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.ApplyWin11PanelStyle(Handle, _settings.DarkTheme, _theme.PanelBorder);
            UiHelpers.SetPlaceholder(_quickAddInput, "Yeni görev ekle... (Enter)");
            UiHelpers.SetPlaceholder(_editNotesBox, "Not, detay veya açıklama yaz...");
            UiHelpers.SetPlaceholder(_commentEditorBox, "Yorumunu yaz... (Ctrl+Enter kaydet)");
            UiHelpers.SetPlaceholder(_jiraUrlBox, "https://sirket.atlassian.net");
            UiHelpers.SetPlaceholder(_jiraEmailBox, "ad@sirket.com (Server PAT için boş)");
            UiHelpers.SetPlaceholder(_jiraTokenBox, "API Token veya PAT");
            UiHelpers.SetPlaceholder(_jiraProjectBox, "Otomatik bulunur");
            UiHelpers.SetPlaceholder(_jiraTypeBox, "Task");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_windowAnimTimer != null) _windowAnimTimer.Dispose();
                if (_accordionTimer != null) _accordionTimer.Dispose();
                if (_trimTimer != null) _trimTimer.Dispose();
                if (_statusClearTimer != null) _statusClearTimer.Dispose();
                if (_fontTitle != null) _fontTitle.Dispose();
                if (_fontSub != null) _fontSub.Dispose();
                if (_fontCardTitle != null) _fontCardTitle.Dispose();
                if (_fontCardTitleDone != null) _fontCardTitleDone.Dispose();
                if (_fontMeta != null) _fontMeta.Dispose();
                if (_fontMetaBold != null) _fontMetaBold.Dispose();
                if (_fontPill != null) _fontPill.Dispose();
                if (_fontSmallBold != null) _fontSmallBold.Dispose();
                if (_fontBtn != null) _fontBtn.Dispose();
            }
            base.Dispose(disposing);
        }

        private int S(int px) { return (int)Math.Round(px * _dpi); }
        private float Sf(float px) { return px * _dpi; }

        private void InitFonts()
        {
            _fontTitle = new Font("Segoe UI Semibold", 11.5f);
            _fontSub = new Font("Segoe UI", 8.2f);
            _fontCardTitle = new Font("Segoe UI Semibold", 9.3f);
            _fontCardTitleDone = new Font("Segoe UI", 9.3f, FontStyle.Strikeout);
            _fontMeta = new Font("Segoe UI", 7.9f);
            _fontMetaBold = new Font("Segoe UI Semibold", 7.8f);
            _fontPill = new Font("Segoe UI Semibold", 8.1f);
            _fontSmallBold = new Font("Segoe UI Semibold", 7.2f);
            _fontBtn = new Font("Segoe UI Semibold", 8.4f);
        }

        private void BuildControlsOnce()
        {
            // Header buttons (right to left: Close, Settings, Pin, Sync, Bell)
            int btnSz = S(28);
            int topY = S(15);
            _closeBtnRect = new Rectangle(Width - S(16) - btnSz, topY, btnSz, btnSz);
            _settingsBtnRect = new Rectangle(_closeBtnRect.Left - S(4) - btnSz, topY, btnSz, btnSz);
            _pinBtnRect = new Rectangle(_settingsBtnRect.Left - S(4) - btnSz, topY, btnSz, btnSz);
            _syncBtnRect = new Rectangle(_pinBtnRect.Left - S(4) - btnSz, topY, btnSz, btnSz);
            _bellBtnRect = new Rectangle(_syncBtnRect.Left - S(4) - btnSz, topY, btnSz, btnSz);

            // Quick add box
            _quickAddBoxRect = new Rectangle(S(16), S(78), Width - S(32), S(38));
            int addBtnSz = S(26);
            _quickAddBtnRect = new Rectangle(
                _quickAddBoxRect.Right - S(6) - addBtnSz,
                _quickAddBoxRect.Top + (_quickAddBoxRect.Height - addBtnSz) / 2,
                addBtnSz, addBtnSz);

            _quickAddInput = new TextBox();
            _quickAddInput.BorderStyle = BorderStyle.None;
            _quickAddInput.Font = new Font("Segoe UI", 9.4f);
            _quickAddInput.Location = new Point(_quickAddBoxRect.Left + S(12), _quickAddBoxRect.Top + S(10));
            _quickAddInput.Width = _quickAddBtnRect.Left - _quickAddInput.Left - S(8);
            _quickAddInput.GotFocus += delegate { _quickAddFocused = true; Invalidate(_quickAddBoxRect); };
            _quickAddInput.LostFocus += delegate { _quickAddFocused = false; Invalidate(_quickAddBoxRect); };
            _quickAddInput.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    HandleQuickAddSubmit();
                }
            };
            Controls.Add(_quickAddInput);

            // Task list canvas
            _taskCanvas = new DoubleBufferedPanel();
            _taskCanvas.Paint += OnTaskCanvasPaint;
            _taskCanvas.MouseMove += OnTaskCanvasMouseMove;
            _taskCanvas.MouseLeave += delegate
            {
                if (_hoveredTaskId != null || _hoveredSectionKey != null)
                {
                    _hoveredTaskId = null;
                    _hoveredSectionKey = null;
                    _taskCanvas.Invalidate();
                }
            };
            _taskCanvas.MouseDown += OnTaskCanvasMouseDown;
            _taskCanvas.MouseUp += OnTaskCanvasMouseUp;
            _taskCanvas.MouseWheel += OnTaskCanvasMouseWheel;

            // Single reusable inline editor
            _inlineEditor = new DoubleBufferedPanel();
            _inlineEditor.Visible = false;
            _inlineEditor.Paint += OnInlineEditorPaint;
            _inlineEditor.MouseDown += OnInlineEditorMouseDown;
            _inlineEditor.MouseMove += OnInlineEditorMouseMove;

            _editTitleBox = new TextBox();
            _editTitleBox.BorderStyle = BorderStyle.None;
            _editTitleBox.Font = new Font("Segoe UI", 9.1f);
            _editTitleBox.TextChanged += OnEditTitleChanged;

            _editNotesBox = new TextBox();
            _editNotesBox.BorderStyle = BorderStyle.None;
            _editNotesBox.Font = new Font("Segoe UI", 8.7f);
            _editNotesBox.Multiline = true;
            _editNotesBox.ScrollBars = ScrollBars.Vertical;
            _editNotesBox.TextChanged += OnEditNotesChanged;

            _commentsPanel = new DoubleBufferedPanel();
            _commentsPanel.Visible = false;
            _commentsPanel.Paint += OnCommentsPanelPaint;
            _commentsPanel.MouseDown += OnCommentsPanelMouseDown;
            _commentsPanel.MouseMove += OnCommentsPanelMouseMove;
            _commentsPanel.MouseLeave += delegate
            {
                if (_hoveredCommentId != null) { _hoveredCommentId = null; _commentsPanel.Invalidate(); }
            };
            _commentsPanel.MouseWheel += OnCommentsPanelMouseWheel;

            _commentEditorBox = new TextBox();
            _commentEditorBox.BorderStyle = BorderStyle.None;
            _commentEditorBox.Font = new Font("Segoe UI", 8.4f);
            _commentEditorBox.Multiline = true;
            _commentEditorBox.ScrollBars = ScrollBars.Vertical;
            _commentEditorBox.Visible = false;
            _commentEditorBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SaveActiveCommentEdit();
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    e.SuppressKeyPress = true;
                    CancelCommentEditing();
                }
            };
            _commentsPanel.Controls.Add(_commentEditorBox);

            _inlineEditor.Controls.Add(_editTitleBox);
            _inlineEditor.Controls.Add(_editNotesBox);
            _inlineEditor.Controls.Add(_commentsPanel);
            _taskCanvas.Controls.Add(_inlineEditor);
            Controls.Add(_taskCanvas);

            // Settings canvas + Jira TextBoxes
            _settingsCanvas = new DoubleBufferedPanel();
            _settingsCanvas.Location = new Point(0, S(68));
            _settingsCanvas.Size = new Size(Width, Height - S(76));
            _settingsCanvas.Visible = false;
            _settingsCanvas.Paint += OnSettingsCanvasPaint;
            _settingsCanvas.MouseDown += OnSettingsCanvasMouseDown;
            _settingsCanvas.MouseMove += OnSettingsCanvasMouseMove;

            _jiraUrlBox = CreateSettingsTextBox(false);
            _jiraEmailBox = CreateSettingsTextBox(false);
            _jiraTokenBox = CreateSettingsTextBox(true);
            _jiraProjectBox = CreateSettingsTextBox(false);
            _jiraTypeBox = CreateSettingsTextBox(false);

            _jiraUrlBox.TextChanged += delegate
            {
                string u = (_jiraUrlBox.Text ?? "").ToLowerInvariant();
                if (u.Contains(".atlassian.net") && _settings.JiraMode != "cloud")
                {
                    _settings.JiraMode = "cloud";
                    _settingsCanvas.Invalidate();
                }
            };

            _settingsCanvas.Controls.Add(_jiraUrlBox);
            _settingsCanvas.Controls.Add(_jiraEmailBox);
            _settingsCanvas.Controls.Add(_jiraTokenBox);
            _settingsCanvas.Controls.Add(_jiraProjectBox);
            _settingsCanvas.Controls.Add(_jiraTypeBox);
            Controls.Add(_settingsCanvas);

            // Notifications canvas
            _notificationsCanvas = new DoubleBufferedPanel();
            _notificationsCanvas.Location = new Point(0, S(68));
            _notificationsCanvas.Size = new Size(Width, Height - S(76));
            _notificationsCanvas.Visible = false;
            _notificationsCanvas.Paint += OnNotificationsCanvasPaint;
            _notificationsCanvas.MouseDown += OnNotificationsCanvasMouseDown;
            _notificationsCanvas.MouseMove += OnNotificationsCanvasMouseMove;
            _notificationsCanvas.MouseWheel += OnNotificationsCanvasMouseWheel;
            Controls.Add(_notificationsCanvas);

            UpdateTaskCanvasBounds();
        }

        private TextBox CreateSettingsTextBox(bool password)
        {
            TextBox tb = new TextBox();
            tb.BorderStyle = BorderStyle.None;
            tb.Font = new Font("Segoe UI", 8.9f);
            tb.Visible = false;
            if (password) tb.UseSystemPasswordChar = true;
            return tb;
        }

        private void UpdateTaskCanvasBounds()
        {
            int topY = S(156);
            if (!string.IsNullOrEmpty(_pendingNewTaskTitle)) topY += S(48);
            if (!string.IsNullOrEmpty(_statusMessage)) topY += S(30);

            _taskCanvas.Location = new Point(0, topY);
            _taskCanvas.Size = new Size(Width, Math.Max(S(100), Height - topY - S(10)));
            RebuildTaskLayouts();
        }

        public bool WasJustDeactivated()
        {
            return (DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 280;
        }

        public int GetUnreadNotificationCount()
        {
            int c = 0;
            for (int i = 0; i < _notifications.Count; i++)
            {
                if (!_notifications[i].IsRead) c++;
            }
            return c;
        }

        public void ShowNearTrigger(Form trigger, bool openSettings)
        {
            _trimTimer.Stop();
            if (openSettings)
            {
                _isSettingsView = true;
                _isNotificationsView = false;
            }
            SwitchViewVisibility();

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int desiredLeft = trigger.Left - Width + S(4);
            int desiredTop = trigger.Top + S(2);

            if (desiredLeft < wa.Left + S(10)) desiredLeft = wa.Left + S(10);
            if (desiredTop + Height > wa.Bottom - S(10)) desiredTop = wa.Bottom - Height - S(10);
            if (desiredTop < wa.Top + S(10)) desiredTop = wa.Top + S(10);

            _targetLeft = desiredLeft;
            _startLeft = desiredLeft + S(16);
            Top = desiredTop;
            Left = _startLeft;
            Opacity = 0.0;

            UpdateTaskCanvasBounds();
            Invalidate();
            _taskCanvas.Invalidate();
            _settingsCanvas.Invalidate();

            Show();
            Activate();

            _animOpening = true;
            _windowAnimProgress = 0f;
            _windowAnimTimer.Start();

            if (OpenStateChanged != null) OpenStateChanged(true);
        }

        public void HideSmoothly()
        {
            if (!Visible) return;
            _animOpening = false;
            _windowAnimProgress = 0f;
            _windowAnimTimer.Start();
        }

        public void ApplyTheme()
        {
            _theme = ThemePalette.Create(_settings.DarkTheme);
            ApplyThemeToControls();
            if (IsHandleCreated)
            {
                NativeMethods.ApplyWin11PanelStyle(Handle, _settings.DarkTheme, _theme.PanelBorder);
            }
            Invalidate();
            _taskCanvas.Invalidate();
            _inlineEditor.Invalidate();
            _settingsCanvas.Invalidate();
            _notificationsCanvas.Invalidate();
        }

        private void ApplyThemeToControls()
        {
            BackColor = _theme.PanelBg;
            _taskCanvas.BackColor = _theme.PanelBg;
            _settingsCanvas.BackColor = _theme.PanelBg;
            _notificationsCanvas.BackColor = _theme.PanelBg;
            _inlineEditor.BackColor = _theme.CardExpandedBg;

            _quickAddInput.BackColor = _theme.InputBg;
            _quickAddInput.ForeColor = _theme.TextPrimary;

            _editTitleBox.BackColor = _theme.InputBg;
            _editTitleBox.ForeColor = _theme.TextPrimary;

            _editNotesBox.BackColor = _theme.InputBg;
            _editNotesBox.ForeColor = _theme.TextPrimary;

            _commentsPanel.BackColor = _theme.CardExpandedBg;
            _commentEditorBox.BackColor = _theme.InputBg;
            _commentEditorBox.ForeColor = _theme.TextPrimary;

            TextBox[] jiraInputs = new TextBox[] { _jiraUrlBox, _jiraEmailBox, _jiraTokenBox, _jiraProjectBox, _jiraTypeBox };
            for (int i = 0; i < jiraInputs.Length; i++)
            {
                jiraInputs[i].BackColor = _theme.InputBg;
                jiraInputs[i].ForeColor = _theme.TextPrimary;
            }
        }

        private void SwitchViewVisibility()
        {
            bool showTasks = !_isSettingsView && !_isNotificationsView;
            _quickAddInput.Visible = showTasks;
            _taskCanvas.Visible = showTasks;
            _settingsCanvas.Visible = _isSettingsView;
            _notificationsCanvas.Visible = _isNotificationsView;
            UpdateJiraInputsVisibility();
            if (showTasks) UpdateTaskCanvasBounds();
            Invalidate();
            if (_isSettingsView) _settingsCanvas.Invalidate();
            else if (_isNotificationsView) _notificationsCanvas.Invalidate();
            else _taskCanvas.Invalidate();
        }

        private void UpdateJiraInputsVisibility()
        {
            bool showJiraFields = _isSettingsView && (_settingsTab == 1);
            _jiraUrlBox.Visible = showJiraFields;
            _jiraEmailBox.Visible = showJiraFields;
            _jiraTokenBox.Visible = showJiraFields;
            _jiraProjectBox.Visible = showJiraFields;
            _jiraTypeBox.Visible = showJiraFields;

            if (showJiraFields)
            {
                int x = S(16);
                int w = _settingsCanvas.Width - S(32);
                int inX = x + S(20);
                int inW = w - S(40);

                _jiraUrlBox.SetBounds(inX, S(166), inW, S(20));
                _jiraEmailBox.SetBounds(inX, S(214), inW, S(20));
                _jiraTokenBox.SetBounds(inX, S(262), inW, S(20));

                int halfW = (w - S(36)) / 2;
                _jiraProjectBox.SetBounds(inX, S(310), halfW - S(14), S(20));
                _jiraTypeBox.SetBounds(x + S(14) + halfW + S(14), S(310), halfW - S(14), S(20));
            }
        }

        private void LoadJiraFieldsIntoInputs()
        {
            _jiraUrlBox.Text = _settings.JiraBaseUrl ?? "";
            _jiraEmailBox.Text = _settings.JiraEmail ?? "";
            _jiraTokenBox.Text = SecretProtector.Unprotect(_settings.JiraTokenProtected);
            _jiraProjectBox.Text = _settings.JiraProjectKey ?? "";
            _jiraTypeBox.Text = string.IsNullOrWhiteSpace(_settings.JiraIssueType) ? "Task" : _settings.JiraIssueType;
        }

        private void SaveJiraInputsToSettings()
        {
            _settings.JiraBaseUrl = (_jiraUrlBox.Text ?? "").Trim();
            _settings.JiraEmail = (_jiraEmailBox.Text ?? "").Trim();
            string rawTok = (_jiraTokenBox.Text ?? "").Trim();
            _settings.JiraTokenProtected = string.IsNullOrEmpty(rawTok) ? "" : SecretProtector.Protect(rawTok);
            _settings.JiraProjectKey = (_jiraProjectBox.Text ?? "").Trim().ToUpperInvariant();
            string iType = (_jiraTypeBox.Text ?? "").Trim();
            _settings.JiraIssueType = string.IsNullOrEmpty(iType) ? "Task" : iType;
            _storage.SaveSettings(_settings);
        }

        private void ShowStatus(string message, bool isError)
        {
            _statusMessage = message;
            _statusIsError = isError;
            _statusClearTimer.Stop();
            if (!isError && !string.IsNullOrEmpty(message))
            {
                _statusClearTimer.Start();
            }
            UpdateTaskCanvasBounds();
            Invalidate();
            _taskCanvas.Invalidate();
        }

        // ==================== JIRA ASYNC OPERATIONS ====================

        public void SyncJiraAsync(bool silentIfUnconfigured)
        {
            if (!_settings.HasJiraCredentials())
            {
                if (!silentIfUnconfigured)
                {
                    ShowStatus("Jira bağlı değil. Ayarlar > Jira Bağlantısı'ndan ekleyebilirsin.", true);
                }
                return;
            }
            if (_isSyncingJira) return;
            _isSyncingJira = true;
            if (!silentIfUnconfigured) ShowStatus("Jira görevleri senkronize ediliyor...", false);

            AppSettings snap = CloneSettingsForAsync();
            bool needUserName = string.IsNullOrEmpty(_jiraCurrentUserDisplayName);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string fetchedMe = _jiraCurrentUserDisplayName;
                    if (needUserName)
                    {
                        try
                        {
                            JiraUserInfo me = JiraService.TestConnection(snap);
                            if (me != null && !string.IsNullOrEmpty(me.DisplayName)) fetchedMe = me.DisplayName;
                        }
                        catch { }
                    }

                    List<TaskItem> remote = JiraService.FetchAssignedIssues(snap);
                    RunOnUi(delegate
                    {
                        _isSyncingJira = false;
                        if (!string.IsNullOrEmpty(fetchedMe)) _jiraCurrentUserDisplayName = fetchedMe;
                        int newAlertCount = MergeJiraTasks(remote);
                        if (newAlertCount > 0)
                        {
                            ShowStatus("Jira: " + newAlertCount + " yeni bildirim var!", false);
                        }
                        else if (!silentIfUnconfigured)
                        {
                            ShowStatus("Jira senkronize edildi (" + remote.Count + " görev) · " + DateTime.Now.ToString("HH:mm"), false);
                        }
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(delegate
                    {
                        _isSyncingJira = false;
                        if (!silentIfUnconfigured)
                        {
                            ShowStatus("Jira sync hatası: " + ShortenError(ex.Message), true);
                        }
                    });
                }
            });
        }

        private int MergeJiraTasks(List<TaskItem> remoteIssues)
        {
            // Snapshot previous Jira tasks by JiraKey for accurate change detection
            Dictionary<string, TaskItem> oldByKey = new Dictionary<string, TaskItem>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _tasks.Count; i++)
            {
                if (_tasks[i].IsJira)
                {
                    oldByKey[_tasks[i].JiraKey] = _tasks[i];
                }
            }

            bool hadPreviousJiraSnapshot = oldByKey.Count > 0;
            List<JiraNotification> newlyDetected = new List<JiraNotification>();

            for (int i = 0; i < remoteIssues.Count; i++)
            {
                TaskItem rem = remoteIssues[i];
                TaskItem old;
                if (oldByKey.TryGetValue(rem.JiraKey, out old))
                {
                    // 1. Detect column / status change
                    if (!string.IsNullOrEmpty(old.JiraStatus) && !string.IsNullOrEmpty(rem.JiraStatus) &&
                        !string.Equals(old.JiraStatus.Trim(), rem.JiraStatus.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        JiraNotification n = new JiraNotification();
                        n.Type = "status";
                        n.JiraKey = rem.JiraKey;
                        n.JiraUrl = rem.JiraUrl;
                        n.Title = rem.JiraKey + " · Kolon değişti";
                        n.Message = old.JiraStatus + " → " + rem.JiraStatus + " · " + rem.Title;
                        newlyDetected.Add(n);
                    }

                    // 2. Detect new comment / message (skip if first baseline snapshot or written by current user)
                    bool hadCommentBaseline = (old.JiraCommentCount >= 0);
                    bool commentChanged = hadCommentBaseline &&
                        !string.IsNullOrEmpty(rem.JiraLastCommentId) &&
                        !string.Equals(old.JiraLastCommentId ?? "", rem.JiraLastCommentId, StringComparison.Ordinal) &&
                        rem.JiraCommentCount >= old.JiraCommentCount;

                    if (commentChanged)
                    {
                        bool isOwnComment = !string.IsNullOrEmpty(_jiraCurrentUserDisplayName) &&
                            string.Equals(rem.JiraLastCommentAuthor ?? "", _jiraCurrentUserDisplayName, StringComparison.OrdinalIgnoreCase);

                        if (!isOwnComment)
                        {
                            string who = string.IsNullOrEmpty(rem.JiraLastCommentAuthor) ? "Birisi" : rem.JiraLastCommentAuthor;
                            JiraNotification n = new JiraNotification();
                            n.Type = "comment";
                            n.JiraKey = rem.JiraKey;
                            n.JiraUrl = rem.JiraUrl;
                            n.Title = rem.JiraKey + " · " + who + " mesaj yazdı";
                            n.Message = string.IsNullOrEmpty(rem.JiraLastCommentPreview) ? rem.Title : rem.JiraLastCommentPreview;
                            newlyDetected.Add(n);
                        }
                    }
                }
                else if (hadPreviousJiraSnapshot && !rem.IsCompleted)
                {
                    // 3. Newly assigned Jira task
                    JiraNotification n = new JiraNotification();
                    n.Type = "assigned";
                    n.JiraKey = rem.JiraKey;
                    n.JiraUrl = rem.JiraUrl;
                    n.Title = rem.JiraKey + " · Sana yeni görev atandı";
                    n.Message = rem.Title + (string.IsNullOrEmpty(rem.JiraStatus) ? "" : " (" + rem.JiraStatus + ")");
                    newlyDetected.Add(n);
                }
            }

            if (newlyDetected.Count > 0)
            {
                for (int i = newlyDetected.Count - 1; i >= 0; i--)
                {
                    _notifications.Insert(0, newlyDetected[i]);
                }
                while (_notifications.Count > 50) _notifications.RemoveAt(_notifications.Count - 1);
                _storage.SaveNotifications(_notifications);
                if (NotificationsChanged != null) NotificationsChanged();

                if (_settings.JiraPopupAlerts && NewNotificationArrived != null)
                {
                    if (newlyDetected.Count == 1)
                    {
                        NewNotificationArrived(newlyDetected[0].Title, newlyDetected[0].Message);
                    }
                    else
                    {
                        NewNotificationArrived("TaskDock · " + newlyDetected.Count + " yeni Jira bildirimi", newlyDetected[0].Title + " ve diğerleri");
                    }
                }
            }

            // Keep all local tasks untouched; replace/update Jira tasks with fresh remote list
            List<TaskItem> merged = new List<TaskItem>();
            for (int i = 0; i < remoteIssues.Count; i++)
            {
                merged.Add(remoteIssues[i]);
            }
            for (int i = 0; i < _tasks.Count; i++)
            {
                if (!_tasks[i].IsJira)
                {
                    merged.Add(_tasks[i]);
                }
            }

            _tasks.Clear();
            _tasks.AddRange(merged);

            // Auto-detect project key from synced Jira tasks if not set yet
            if (string.IsNullOrWhiteSpace(_settings.JiraProjectKey))
            {
                string detected = JiraService.DetectMostCommonProjectKey(remoteIssues);
                if (!string.IsNullOrEmpty(detected))
                {
                    _settings.JiraProjectKey = detected;
                    _storage.SaveSettings(_settings);
                    if (string.IsNullOrWhiteSpace(_jiraProjectBox.Text))
                    {
                        _jiraProjectBox.Text = detected;
                    }
                }
            }

            SaveAndNotifyTasks();
            RebuildTaskLayouts();
            Invalidate();
            _taskCanvas.Invalidate();
            if (_isNotificationsView) _notificationsCanvas.Invalidate();
            return newlyDetected.Count;
        }

        private void CreateJiraTaskAsync(string title)
        {
            ShowStatus("Jira'da görev oluşturuluyor...", false);
            AppSettings snap = CloneSettingsForAsync();
            List<TaskItem> taskSnap = new List<TaskItem>(_tasks);

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    TaskItem created = JiraService.CreateIssue(snap, taskSnap, title, "", "medium");
                    RunOnUi(delegate
                    {
                        // Persist auto-detected project key or issue type if newly discovered
                        bool settingsUpdated = false;
                        if (string.IsNullOrWhiteSpace(_settings.JiraProjectKey) && !string.IsNullOrWhiteSpace(snap.JiraProjectKey))
                        {
                            _settings.JiraProjectKey = snap.JiraProjectKey;
                            if (string.IsNullOrWhiteSpace(_jiraProjectBox.Text)) _jiraProjectBox.Text = snap.JiraProjectKey;
                            settingsUpdated = true;
                        }
                        if (!string.IsNullOrWhiteSpace(snap.JiraIssueType) && snap.JiraIssueType != _settings.JiraIssueType)
                        {
                            _settings.JiraIssueType = snap.JiraIssueType;
                            _jiraTypeBox.Text = snap.JiraIssueType;
                            settingsUpdated = true;
                        }
                        if (settingsUpdated) _storage.SaveSettings(_settings);

                        _tasks.Insert(0, created);
                        if (_activeFilter == "done" || _activeFilter == "local") _activeFilter = "jira";
                        _scrollOffset = 0;
                        SaveAndNotifyTasks();
                        RebuildTaskLayouts();
                        Invalidate();
                        _taskCanvas.Invalidate();
                        ShowStatus("Jira'da oluşturuldu: " + created.JiraKey, false);
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(delegate
                    {
                        ShowStatus("Jira oluşturma hatası: " + ShortenError(ex.Message), true);
                    });
                }
            });
        }

        private void SaveExpandedJiraTaskAsync(TaskItem item)
        {
            if (item == null || !item.IsJira) return;
            ShowStatus(item.JiraKey + " Jira'da güncelleniyor...", false);

            AppSettings snap = CloneSettingsForAsync();
            TaskItem copy = new TaskItem
            {
                Id = item.Id,
                JiraKey = item.JiraKey,
                Title = item.Title,
                Notes = item.Notes,
                Priority = item.Priority
            };

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    JiraService.UpdateIssue(snap, copy);
                    RunOnUi(delegate
                    {
                        SaveAndNotifyTasks();
                        ShowStatus(copy.JiraKey + " Jira'da güncellendi ✓", false);
                        _expandedTaskId = null;
                        _inlineEditor.Visible = false;
                        StartAccordionAnimation();
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(delegate
                    {
                        ShowStatus("Güncelleme hatası: " + ShortenError(ex.Message), true);
                    });
                }
            });
        }

        private void ToggleJiraCompletionAsync(TaskItem item, bool targetDone)
        {
            ShowStatus(item.JiraKey + " durumu güncelleniyor...", false);
            AppSettings snap = CloneSettingsForAsync();
            string key = item.JiraKey;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    JiraTransition applied = JiraService.TransitionByCompletion(snap, key, targetDone);
                    RunOnUi(delegate
                    {
                        item.IsCompleted = targetDone;
                        if (applied != null && !string.IsNullOrEmpty(applied.TargetStatusName))
                        {
                            item.JiraStatus = applied.TargetStatusName;
                        }
                        _transitionsForKey = null; // reload transitions next time
                        SaveAndNotifyTasks();
                        RebuildTaskLayouts();
                        Invalidate();
                        _taskCanvas.Invalidate();
                        ShowStatus(key + " → " + item.JiraStatus, false);
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(delegate
                    {
                        ShowStatus("Statü geçiş hatası: " + ShortenError(ex.Message), true);
                    });
                }
            });
        }

        private void ApplyJiraTransitionAsync(TaskItem item, JiraTransition tr)
        {
            if (item == null || tr == null) return;
            ShowStatus(item.JiraKey + " → " + tr.TargetStatusName + "...", false);
            AppSettings snap = CloneSettingsForAsync();
            string key = item.JiraKey;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    JiraService.TransitionIssue(snap, key, tr.Id);
                    RunOnUi(delegate
                    {
                        item.JiraStatus = tr.TargetStatusName;
                        item.IsCompleted = tr.TargetCategoryKey.Equals("done", StringComparison.OrdinalIgnoreCase);
                        _transitionsForKey = null;
                        SaveAndNotifyTasks();
                        LoadTransitionsForTaskAsync(item);
                        RebuildTaskLayouts();
                        Invalidate();
                        _taskCanvas.Invalidate();
                        ShowStatus(key + " → " + tr.TargetStatusName + " ✓", false);
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(delegate
                    {
                        ShowStatus("Statü hatası: " + ShortenError(ex.Message), true);
                    });
                }
            });
        }

        private void MoveJiraTaskToColumnAsync(TaskItem item, string targetColumn)
        {
            if (item == null || !item.IsJira || string.IsNullOrEmpty(targetColumn)) return;
            if (!_settings.HasJiraCredentials())
            {
                ShowStatus("Jira bağlı değil.", true);
                return;
            }

            ShowStatus(item.JiraKey + " → " + targetColumn + " taşınıyor...", false);
            AppSettings snap = CloneSettingsForAsync();
            string key = item.JiraKey;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    JiraTransition applied = JiraService.TransitionToColumn(snap, key, targetColumn);
                    RunOnUi(delegate
                    {
                        if (applied != null && !string.IsNullOrEmpty(applied.TargetStatusName))
                        {
                            item.JiraStatus = applied.TargetStatusName;
                            item.IsCompleted = (applied.TargetCategoryKey ?? "").Equals("done", StringComparison.OrdinalIgnoreCase)
                                || targetColumn.Equals("Done", StringComparison.OrdinalIgnoreCase);
                        }
                        else
                        {
                            item.JiraStatus = targetColumn;
                            item.IsCompleted = targetColumn.Equals("Done", StringComparison.OrdinalIgnoreCase);
                        }
                        _transitionsForKey = null;
                        SaveAndNotifyTasks();
                        RebuildTaskLayouts();
                        Invalidate();
                        _taskCanvas.Invalidate();
                        ShowStatus(key + " → " + item.JiraStatus + " ✓", false);
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(delegate
                    {
                        ShowStatus(ShortenError(ex.Message), true);
                        RebuildTaskLayouts();
                        _taskCanvas.Invalidate();
                    });
                }
            });
        }

        private void LoadTransitionsForTaskAsync(TaskItem item)
        {
            if (item == null || !item.IsJira || !_settings.HasJiraCredentials()) return;
            if (_transitionsForKey == item.JiraKey && !_loadingTransitions) return;

            _transitionsForKey = item.JiraKey;
            _activeTransitions = new List<JiraTransition>();
            _loadingTransitions = true;
            _inlineEditor.Invalidate();

            AppSettings snap = CloneSettingsForAsync();
            string key = item.JiraKey;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<JiraTransition> list = JiraService.GetTransitions(snap, key);
                    RunOnUi(delegate
                    {
                        if (_transitionsForKey == key)
                        {
                            _activeTransitions = list;
                            _loadingTransitions = false;
                            _inlineEditor.Invalidate();
                        }
                    });
                }
                catch
                {
                    RunOnUi(delegate
                    {
                        if (_transitionsForKey == key)
                        {
                            _loadingTransitions = false;
                            _inlineEditor.Invalidate();
                        }
                    });
                }
            });
        }

        private void LoadCommentsForTaskAsync(TaskItem item)
        {
            if (item == null || !item.IsJira || !_settings.HasJiraCredentials()) return;
            if (_commentsForKey == item.JiraKey && !_loadingComments)
            {
                _commentsPanel.Invalidate();
                return;
            }

            _commentsForKey = item.JiraKey;
            _activeComments = new List<JiraCommentItem>();
            _loadingComments = true;
            _addingNewComment = false;
            _editingCommentId = null;
            _commentScrollOffset = 0;
            _commentEditorBox.Visible = false;
            _inlineEditor.Invalidate();
            _commentsPanel.Invalidate();

            AppSettings snap = CloneSettingsForAsync();
            string key = item.JiraKey;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<JiraCommentItem> list = JiraService.GetComments(snap, key);
                    RunOnUi(delegate
                    {
                        if (_commentsForKey == key)
                        {
                            _activeComments = list;
                            _loadingComments = false;
                            _inlineEditor.Invalidate();
                            _commentsPanel.Invalidate();
                        }
                    });
                }
                catch
                {
                    RunOnUi(delegate
                    {
                        if (_commentsForKey == key)
                        {
                            _loadingComments = false;
                            _inlineEditor.Invalidate();
                            _commentsPanel.Invalidate();
                        }
                    });
                }
            });
        }

        private void StartAddingNewComment()
        {
            _addingNewComment = true;
            _editingCommentId = null;
            _commentScrollOffset = 0;
            _commentEditorBox.Text = "";
            _commentEditorBox.Visible = true;
            _commentsPanel.Invalidate();
            _commentEditorBox.Focus();
        }

        private void StartEditingComment(JiraCommentItem comment)
        {
            if (comment == null || string.IsNullOrEmpty(comment.Id)) return;
            _addingNewComment = false;
            _editingCommentId = comment.Id;
            _commentEditorBox.Text = comment.Body ?? "";
            _commentEditorBox.Visible = true;
            _commentsPanel.Invalidate();
            _commentEditorBox.Focus();
            try
            {
                _commentEditorBox.SelectionStart = _commentEditorBox.TextLength;
            }
            catch { }
        }

        private void CancelCommentEditing()
        {
            _addingNewComment = false;
            _editingCommentId = null;
            _commentEditorBox.Visible = false;
            _commentEditorBox.Text = "";
            _commentsPanel.Invalidate();
        }

        private void SaveActiveCommentEdit()
        {
            if (_postingComment) return;
            TaskItem item = GetExpandedItem();
            if (item == null || !item.IsJira || !_settings.HasJiraCredentials()) return;

            string text = (_commentEditorBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;

            AppSettings snap = CloneSettingsForAsync();
            string key = item.JiraKey;

            if (_addingNewComment)
            {
                _postingComment = true;
                ShowStatus(key + " için yorum gönderiliyor...", false);
                _commentsPanel.Invalidate();

                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        JiraCommentItem added = JiraService.AddComment(snap, key, text);
                        RunOnUi(delegate
                        {
                            _postingComment = false;
                            _addingNewComment = false;
                            _commentEditorBox.Visible = false;
                            _commentEditorBox.Text = "";

                            if (_commentsForKey == key)
                            {
                                _activeComments.Add(added);
                            }

                            if (!string.IsNullOrEmpty(added.Id)) item.JiraLastCommentId = added.Id;
                            item.JiraCommentCount = Math.Max(item.JiraCommentCount + 1, _activeComments.Count);
                            item.JiraLastCommentAuthor = added.Author;
                            string prev = (added.Body ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                            item.JiraLastCommentPreview = prev.Length > 100 ? prev.Substring(0, 97) + "..." : prev;
                            SaveAndNotifyTasks();

                            _inlineEditor.Invalidate();
                            _commentsPanel.Invalidate();
                            ShowStatus(key + " · Yorum eklendi ✓", false);
                        });
                    }
                    catch (Exception ex)
                    {
                        RunOnUi(delegate
                        {
                            _postingComment = false;
                            _commentsPanel.Invalidate();
                            ShowStatus("Yorum hatası: " + ShortenError(ex.Message), true);
                        });
                    }
                });
            }
            else if (!string.IsNullOrEmpty(_editingCommentId))
            {
                string commentId = _editingCommentId;
                _postingComment = true;
                ShowStatus(key + " yorumu güncelleniyor...", false);
                _commentsPanel.Invalidate();

                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        JiraCommentItem updated = JiraService.UpdateComment(snap, key, commentId, text);
                        RunOnUi(delegate
                        {
                            _postingComment = false;
                            _editingCommentId = null;
                            _commentEditorBox.Visible = false;
                            _commentEditorBox.Text = "";

                            if (_commentsForKey == key)
                            {
                                for (int i = 0; i < _activeComments.Count; i++)
                                {
                                    if (_activeComments[i].Id == commentId)
                                    {
                                        _activeComments[i].Body = updated.Body;
                                        break;
                                    }
                                }
                            }

                            if (item.JiraLastCommentId == commentId)
                            {
                                string prev = (updated.Body ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                                item.JiraLastCommentPreview = prev.Length > 100 ? prev.Substring(0, 97) + "..." : prev;
                                SaveAndNotifyTasks();
                            }

                            _inlineEditor.Invalidate();
                            _commentsPanel.Invalidate();
                            ShowStatus(key + " · Yorum güncellendi ✓", false);
                        });
                    }
                    catch (Exception ex)
                    {
                        RunOnUi(delegate
                        {
                            _postingComment = false;
                            _commentsPanel.Invalidate();
                            ShowStatus("Yorum düzenleme hatası: " + ShortenError(ex.Message), true);
                        });
                    }
                });
            }
        }

        private void TestJiraConnectionAsync()
        {
            SaveJiraInputsToSettings();
            _jiraTesting = true;
            _jiraTestError = false;
            _jiraTestResult = "Bağlantı test ediliyor...";
            _settingsCanvas.Invalidate();

            AppSettings snap = CloneSettingsForAsync();
            snap.JiraEnabled = true;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    JiraUserInfo info = JiraService.TestConnection(snap);
                    RunOnUi(delegate
                    {
                        _jiraTesting = false;
                        _jiraTestError = false;
                        _jiraTestResult = "✓ Bağlandı: " + info.DisplayName;
                        _settingsCanvas.Invalidate();
                    });
                }
                catch (Exception ex)
                {
                    RunOnUi(delegate
                    {
                        _jiraTesting = false;
                        _jiraTestError = true;
                        _jiraTestResult = "Hata: " + ShortenError(ex.Message);
                        _settingsCanvas.Invalidate();
                    });
                }
            });
        }

        private AppSettings CloneSettingsForAsync()
        {
            return new AppSettings
            {
                JiraEnabled = _settings.JiraEnabled,
                JiraMode = _settings.JiraMode,
                JiraBaseUrl = _settings.JiraBaseUrl,
                JiraEmail = _settings.JiraEmail,
                JiraTokenProtected = _settings.JiraTokenProtected,
                JiraProjectKey = _settings.JiraProjectKey,
                JiraIssueType = _settings.JiraIssueType
            };
        }

        private void RunOnUi(Action action)
        {
            if (IsDisposed) return;
            if (IsHandleCreated && InvokeRequired)
            {
                try { BeginInvoke(action); } catch { }
            }
            else
            {
                action();
            }
        }

        private static string ShortenError(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return "Bilinmeyen hata";
            string clean = msg.Replace("\r", " ").Replace("\n", " ").Trim();
            return clean.Length > 72 ? clean.Substring(0, 69) + "..." : clean;
        }

        // ==================== ANIMATIONS & FORM EVENTS ====================

        private void OnWindowAnimTick(object sender, EventArgs e)
        {
            if (_animOpening)
            {
                _windowAnimProgress += 0.14f;
                if (_windowAnimProgress >= 1f)
                {
                    _windowAnimProgress = 1f;
                    Opacity = 1.0;
                    Left = _targetLeft;
                    _windowAnimTimer.Stop();
                    return;
                }
                float eased = UiHelpers.EaseOutCubic(_windowAnimProgress);
                Opacity = eased;
                Left = _startLeft + (int)Math.Round((_targetLeft - _startLeft) * eased);
            }
            else
            {
                _windowAnimProgress += 0.22f;
                if (_windowAnimProgress >= 1f)
                {
                    _windowAnimTimer.Stop();
                    Hide();
                    Opacity = 1.0;
                    if (OpenStateChanged != null) OpenStateChanged(false);
                    _trimTimer.Start();
                    return;
                }
                Opacity = 1.0 - _windowAnimProgress;
                Left = _targetLeft + (int)Math.Round(S(10) * _windowAnimProgress);
            }
        }

        private void OnFormDeactivate(object sender, EventArgs e)
        {
            if (!_settings.IsPinned && Visible && !_windowAnimTimer.Enabled)
            {
                _lastDeactivatedUtc = DateTime.UtcNow;
                HideSmoothly();
            }
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                if (_isDraggingTask || _dragCandidateItem != null)
                {
                    CancelTaskDrag();
                }
                else if (!string.IsNullOrEmpty(_pendingNewTaskTitle))
                {
                    _pendingNewTaskTitle = null;
                    UpdateTaskCanvasBounds();
                    Invalidate();
                }
                else if (_isSettingsView || _isNotificationsView)
                {
                    _isSettingsView = false;
                    _isNotificationsView = false;
                    SwitchViewVisibility();
                }
                else if (_expandedTaskId != null)
                {
                    _expandedTaskId = null;
                    _inlineEditor.Visible = false;
                    StartAccordionAnimation();
                }
                else
                {
                    HideSmoothly();
                }
            }
        }

        // ==================== FORM HEADER, QUICK ADD & CHOICE BAR PAINT ====================

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_theme.PanelBg);

            using (Pen borderPen = new Pen(_theme.PanelBorder, 1f))
            {
                g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);
            }

            // Header Accent dot + Title
            Color headDot = _isNotificationsView ? _theme.Danger : _theme.Accent;
            using (SolidBrush acc = new SolidBrush(headDot))
                g.FillEllipse(acc, S(18), S(21), S(8), S(8));

            string headTitle = _isSettingsView ? "Ayarlar" : (_isNotificationsView ? "Jira Bildirimleri" : "Haftalık Görevler");
            using (SolidBrush txtP = new SolidBrush(_theme.TextPrimary))
                g.DrawString(headTitle, _fontTitle, txtP, S(32), S(14));

            int unreadNotifs = GetUnreadNotificationCount();
            string subText;
            if (_isSettingsView)
            {
                subText = "Başlangıç, tema ve Jira bağlantısı";
            }
            else if (_isNotificationsView)
            {
                subText = unreadNotifs > 0 ? unreadNotifs + " okunmamış bildirim" : "Tüm bildirimler okundu";
            }
            else
            {
                subText = BuildWeekSubtitle();
            }
            using (SolidBrush txtM = new SolidBrush(_theme.TextMuted))
                g.DrawString(subText, _fontSub, txtM, S(32), S(38));

            // Header buttons
            if (_settings.HasJiraCredentials() || _notifications.Count > 0)
            {
                DrawHeaderButton(g, _bellBtnRect, _isNotificationsView, _hoveredHeaderBtn == 4, 4);
                if (unreadNotifs > 0)
                {
                    string uStr = unreadNotifs > 9 ? "9+" : unreadNotifs.ToString();
                    int bw = unreadNotifs > 9 ? S(18) : S(14);
                    Rectangle bRect = new Rectangle(_bellBtnRect.Right - bw + S(2), _bellBtnRect.Top - S(2), bw, S(14));
                    using (SolidBrush rb = new SolidBrush(_theme.Danger))
                        UiHelpers.FillRoundedRect(g, rb, bRect, Sf(7f));
                    using (SolidBrush wt = new SolidBrush(Color.White))
                    {
                        StringFormat bsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(uStr, _fontSmallBold, wt, bRect, bsf);
                    }
                }
            }
            if (_settings.HasJiraCredentials() && !_isSettingsView)
            {
                DrawHeaderButton(g, _syncBtnRect, _isSyncingJira, _hoveredHeaderBtn == 3, 3);
            }
            DrawHeaderButton(g, _pinBtnRect, _settings.IsPinned, _hoveredHeaderBtn == 0, 0);
            DrawHeaderButton(g, _settingsBtnRect, _isSettingsView, _hoveredHeaderBtn == 1, 1);
            DrawHeaderButton(g, _closeBtnRect, false, _hoveredHeaderBtn == 2, 2);

            if (_isSettingsView || _isNotificationsView) return;

            // Progress bar
            RectangleF trackRect = new RectangleF(S(16), S(62), Width - S(32), Sf(4f));
            using (SolidBrush trackBrush = new SolidBrush(_theme.PillBg))
                UiHelpers.FillRoundedRect(g, trackBrush, trackRect, Sf(2f));

            int total = _tasks.Count;
            int done = 0;
            int jiraCount = 0;
            for (int i = 0; i < _tasks.Count; i++)
            {
                if (_tasks[i].IsCompleted) done++;
                if (_tasks[i].IsJira) jiraCount++;
            }
            if (total > 0 && done > 0)
            {
                float fillW = Math.Max(Sf(6f), trackRect.Width * ((float)done / total));
                RectangleF fillRect = new RectangleF(trackRect.X, trackRect.Y, fillW, trackRect.Height);
                using (LinearGradientBrush grad = new LinearGradientBrush(
                    new PointF(trackRect.X, trackRect.Y),
                    new PointF(trackRect.Right, trackRect.Y),
                    _theme.Accent, _theme.Success))
                {
                    UiHelpers.FillRoundedRect(g, grad, fillRect, Sf(2f));
                }
            }

            // Quick Add rounded box
            using (SolidBrush inBg = new SolidBrush(_theme.InputBg))
                UiHelpers.FillRoundedRect(g, inBg, _quickAddBoxRect, Sf(11f));
            using (Pen inBorder = new Pen(_quickAddFocused ? _theme.Accent : _theme.InputBorder, 1f))
                UiHelpers.DrawRoundedRect(g, inBorder, _quickAddBoxRect, Sf(11f));
            using (SolidBrush addBg = new SolidBrush(_theme.Accent))
                UiHelpers.FillRoundedRect(g, addBg, _quickAddBtnRect, Sf(7f));
            UiHelpers.DrawPlusIcon(g, _quickAddBtnRect, Color.White);

            // Filter pills
            _filterHits.Clear();
            int pending = total - done;
            int localCount = total - jiraCount;
            int fx = S(16);
            int fy = S(124);
            fx = DrawFilterPill(g, fx, fy, "Tümü (" + total + ")", "all");
            fx = DrawFilterPill(g, fx, fy, "Açık (" + pending + ")", "pending");
            if (_settings.HasJiraCredentials() || jiraCount > 0)
            {
                fx = DrawFilterPill(g, fx, fy, "Jira (" + jiraCount + ")", "jira");
            }
            fx = DrawFilterPill(g, fx, fy, "Lokal (" + localCount + ")", "local");
            DrawFilterPill(g, fx, fy, "Bitti (" + done + ")", "done");

            int nextY = S(156);

            // "Lokal mi Jira mı?" choice prompt bar
            _choiceBannerRect = Rectangle.Empty;
            _choiceLocalBtnRect = Rectangle.Empty;
            _choiceJiraBtnRect = Rectangle.Empty;
            _choiceCancelBtnRect = Rectangle.Empty;

            if (!string.IsNullOrEmpty(_pendingNewTaskTitle))
            {
                _choiceBannerRect = new Rectangle(S(16), nextY, Width - S(32), S(40));
                using (SolidBrush bg = new SolidBrush(_theme.CardExpandedBg))
                    UiHelpers.FillRoundedRect(g, bg, _choiceBannerRect, Sf(10f));
                using (Pen bp = new Pen(_theme.AccentBorder, 1f))
                    UiHelpers.DrawRoundedRect(g, bp, _choiceBannerRect, Sf(10f));

                using (SolidBrush tp = new SolidBrush(_theme.TextPrimary))
                    g.DrawString("Nereye eklensin?", _fontPill, tp, _choiceBannerRect.X + S(10), _choiceBannerRect.Y + S(12));

                int btnH = S(24);
                int btnY = _choiceBannerRect.Y + (_choiceBannerRect.Height - btnH) / 2;
                _choiceCancelBtnRect = new Rectangle(_choiceBannerRect.Right - S(26), btnY, S(20), btnH);

                string jiraLabel = string.IsNullOrEmpty(_settings.JiraProjectKey) ? "Jira" : "Jira (" + _settings.JiraProjectKey + ")";
                SizeF jSz = g.MeasureString(jiraLabel, _fontPill);
                int jiraW = (int)Math.Ceiling(jSz.Width) + S(16);
                _choiceJiraBtnRect = new Rectangle(_choiceCancelBtnRect.Left - S(6) - jiraW, btnY, jiraW, btnH);
                _choiceLocalBtnRect = new Rectangle(_choiceJiraBtnRect.Left - S(6) - S(58), btnY, S(58), btnH);

                StringFormat centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using (SolidBrush locBg = new SolidBrush(_theme.PillBg))
                    UiHelpers.FillRoundedRect(g, locBg, _choiceLocalBtnRect, Sf(7f));
                using (SolidBrush locTxt = new SolidBrush(_theme.TextPrimary))
                    g.DrawString("Lokal", _fontPill, locTxt, _choiceLocalBtnRect, centerSf);

                using (SolidBrush jBg = new SolidBrush(_theme.JiraBlue))
                    UiHelpers.FillRoundedRect(g, jBg, _choiceJiraBtnRect, Sf(7f));
                using (SolidBrush jTxt = new SolidBrush(Color.White))
                    g.DrawString(jiraLabel, _fontPill, jTxt, _choiceJiraBtnRect, centerSf);

                using (SolidBrush xTxt = new SolidBrush(_theme.TextMuted))
                    g.DrawString("✕", _fontMeta, xTxt, _choiceCancelBtnRect, centerSf);

                nextY += S(48);
            }

            // Status toast bar
            if (!string.IsNullOrEmpty(_statusMessage))
            {
                Rectangle stR = new Rectangle(S(16), nextY, Width - S(32), S(24));
                Color stBg = _statusIsError ? _theme.DangerSoft : _theme.JiraSoft;
                Color stTxt = _statusIsError ? _theme.Danger : _theme.JiraBlue;
                using (SolidBrush sb = new SolidBrush(stBg))
                    UiHelpers.FillRoundedRect(g, sb, stR, Sf(7f));
                using (SolidBrush tb = new SolidBrush(stTxt))
                    g.DrawString(_statusMessage, _fontMeta, tb, new RectangleF(stR.X + S(8), stR.Y + S(5), stR.Width - S(16), S(16)));
            }
        }

        private void DrawHeaderButton(Graphics g, Rectangle rect, bool active, bool hovered, int kind)
        {
            if (active || hovered)
            {
                Color bg = active ? _theme.AccentSoft : _theme.PillBg;
                using (SolidBrush sb = new SolidBrush(bg))
                    UiHelpers.FillRoundedRect(g, sb, rect, Sf(7f));
                if (active)
                {
                    using (Pen bp = new Pen(_theme.AccentBorder, 1f))
                        UiHelpers.DrawRoundedRect(g, bp, rect, Sf(7f));
                }
            }

            Color iconCol = active ? _theme.AccentText : _theme.TextSecondary;
            RectangleF iconRect = new RectangleF(rect.X + S(4), rect.Y + S(4), rect.Width - S(8), rect.Height - S(8));
            if (kind == 0) UiHelpers.DrawPinIcon(g, iconRect, iconCol);
            else if (kind == 1) UiHelpers.DrawGearIcon(g, iconRect, iconCol);
            else if (kind == 3) UiHelpers.DrawSyncIcon(g, iconRect, _isSyncingJira ? _theme.JiraBlue : iconCol);
            else if (kind == 4) UiHelpers.DrawBellIcon(g, iconRect, active ? _theme.AccentText : (GetUnreadNotificationCount() > 0 ? _theme.Warning : iconCol));
            else UiHelpers.DrawCloseIcon(g, iconRect, iconCol);
        }

        private int DrawFilterPill(Graphics g, int x, int y, string text, string key)
        {
            bool active = (_activeFilter == key);
            SizeF sz = g.MeasureString(text, _fontMetaBold);
            int w = (int)Math.Ceiling(sz.Width) + S(12);
            int h = S(25);
            Rectangle r = new Rectangle(x, y, w, h);

            if (active)
            {
                Color bg = key == "jira" ? _theme.JiraSoft : _theme.AccentSoft;
                Color bd = key == "jira" ? _theme.JiraBlue : _theme.AccentBorder;
                using (SolidBrush sb = new SolidBrush(bg))
                    UiHelpers.FillRoundedRect(g, sb, r, Sf(8f));
                using (Pen bp = new Pen(bd, 1f))
                    UiHelpers.DrawRoundedRect(g, bp, r, Sf(8f));
            }
            else
            {
                using (Pen bp = new Pen(_theme.Divider, 1f))
                    UiHelpers.DrawRoundedRect(g, bp, r, Sf(8f));
            }

            Color txtCol = active ? (key == "jira" ? _theme.JiraBlue : _theme.AccentText) : _theme.TextSecondary;
            using (SolidBrush tb = new SolidBrush(txtCol))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(text, _fontMetaBold, tb, r, sf);
            }

            _filterHits.Add(new HitArea
            {
                Rect = r,
                Key = key,
                OnClick = delegate
                {
                    _activeFilter = key;
                    _scrollOffset = 0;
                    RebuildTaskLayouts();
                    Invalidate();
                    _taskCanvas.Invalidate();
                }
            });
            return x + w + S(4);
        }

        private string BuildWeekSubtitle()
        {
            CultureInfo tr = new CultureInfo("tr-TR");
            DateTime today = DateTime.Today;
            int diff = (7 + (today.DayOfWeek - DayOfWeek.Monday)) % 7;
            DateTime mon = today.AddDays(-diff);
            DateTime sun = mon.AddDays(6);

            int pending = 0;
            for (int i = 0; i < _tasks.Count; i++) if (!_tasks[i].IsCompleted) pending++;
            string status = pending == 0 ? "Tüm görevler tamamlandı" : pending + " görev kaldı";
            return mon.ToString("dd MMM", tr) + " - " + sun.ToString("dd MMM", tr) + "  ·  " + status;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int newHover = -1;
            if (_pinBtnRect.Contains(e.Location)) newHover = 0;
            else if (_settingsBtnRect.Contains(e.Location)) newHover = 1;
            else if (_closeBtnRect.Contains(e.Location)) newHover = 2;
            else if (_settings.HasJiraCredentials() && !_isSettingsView && _syncBtnRect.Contains(e.Location)) newHover = 3;
            else if ((_settings.HasJiraCredentials() || _notifications.Count > 0) && _bellBtnRect.Contains(e.Location)) newHover = 4;

            if (newHover != _hoveredHeaderBtn)
            {
                _hoveredHeaderBtn = newHover;
                Invalidate(new Rectangle(_bellBtnRect.Left - 4, _bellBtnRect.Top - 4, _closeBtnRect.Right - _bellBtnRect.Left + 8, _closeBtnRect.Height + 8));
            }

            bool onTasks = !_isSettingsView && !_isNotificationsView;
            bool hand = (newHover >= 0)
                || (onTasks && _quickAddBtnRect.Contains(e.Location))
                || _choiceLocalBtnRect.Contains(e.Location)
                || _choiceJiraBtnRect.Contains(e.Location)
                || _choiceCancelBtnRect.Contains(e.Location);

            if (!hand && onTasks)
            {
                for (int i = 0; i < _filterHits.Count; i++)
                {
                    if (_filterHits[i].Rect.Contains(e.Location)) { hand = true; break; }
                }
            }
            Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoveredHeaderBtn != -1)
            {
                _hoveredHeaderBtn = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;

            if ((_settings.HasJiraCredentials() || _notifications.Count > 0) && _bellBtnRect.Contains(e.Location))
            {
                _isNotificationsView = !_isNotificationsView;
                if (_isNotificationsView) _isSettingsView = false;
                _notifScrollOffset = 0;
                SwitchViewVisibility();
                return;
            }
            if (_settings.HasJiraCredentials() && !_isSettingsView && _syncBtnRect.Contains(e.Location))
            {
                SyncJiraAsync(false);
                return;
            }
            if (_pinBtnRect.Contains(e.Location))
            {
                _settings.IsPinned = !_settings.IsPinned;
                _storage.SaveSettings(_settings);
                Invalidate();
                return;
            }
            if (_settingsBtnRect.Contains(e.Location))
            {
                _isSettingsView = !_isSettingsView;
                if (_isSettingsView) _isNotificationsView = false;
                SwitchViewVisibility();
                return;
            }
            if (_closeBtnRect.Contains(e.Location))
            {
                HideSmoothly();
                return;
            }

            if (_isSettingsView || _isNotificationsView) return;

            if (_choiceLocalBtnRect.Contains(e.Location) && !string.IsNullOrEmpty(_pendingNewTaskTitle))
            {
                string t = _pendingNewTaskTitle;
                _pendingNewTaskTitle = null;
                AddLocalTask(t);
                UpdateTaskCanvasBounds();
                Invalidate();
                return;
            }
            if (_choiceJiraBtnRect.Contains(e.Location) && !string.IsNullOrEmpty(_pendingNewTaskTitle))
            {
                string t = _pendingNewTaskTitle;
                _pendingNewTaskTitle = null;
                UpdateTaskCanvasBounds();
                Invalidate();
                CreateJiraTaskAsync(t);
                return;
            }
            if (_choiceCancelBtnRect.Contains(e.Location) && !string.IsNullOrEmpty(_pendingNewTaskTitle))
            {
                _pendingNewTaskTitle = null;
                UpdateTaskCanvasBounds();
                Invalidate();
                return;
            }

            if (_quickAddBtnRect.Contains(e.Location))
            {
                HandleQuickAddSubmit();
                return;
            }
            if (_quickAddBoxRect.Contains(e.Location))
            {
                _quickAddInput.Focus();
                return;
            }
            for (int i = 0; i < _filterHits.Count; i++)
            {
                if (_filterHits[i].Rect.Contains(e.Location))
                {
                    _filterHits[i].OnClick();
                    return;
                }
            }
        }

        private void HandleQuickAddSubmit()
        {
            string title = _quickAddInput.Text.Trim();
            if (string.IsNullOrEmpty(title)) return;
            _quickAddInput.Text = "";

            if (_settings.HasJiraCredentials())
            {
                // Ask user: Local or Jira?
                _pendingNewTaskTitle = title;
                UpdateTaskCanvasBounds();
                Invalidate();
            }
            else
            {
                AddLocalTask(title);
            }
        }

        private void AddLocalTask(string title)
        {
            TaskItem item = new TaskItem();
            item.Title = title;
            item.Priority = "medium";
            item.DayTag = "Genel";
            item.IsCompleted = false;

            _tasks.Insert(0, item);
            if (_activeFilter == "done" || _activeFilter == "jira") _activeFilter = "local";
            _scrollOffset = 0;

            SaveAndNotifyTasks();
            RebuildTaskLayouts();
            Invalidate();
            _taskCanvas.Invalidate();
        }

        // ==================== TASK LIST CANVAS & ACCORDION ====================

        private void LoadCollapsedSectionsFromSettings()
        {
            _collapsedSections.Clear();
            string raw = _settings.CollapsedSections;
            if (raw == null) raw = "In Progress,In Review,Done";
            string[] parts = raw.Split(',');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (!string.IsNullOrEmpty(p)) _collapsedSections.Add(p);
            }
        }

        private void SaveCollapsedSectionsToSettings()
        {
            List<string> list = new List<string>(_collapsedSections);
            _settings.CollapsedSections = string.Join(",", list.ToArray());
            _storage.SaveSettings(_settings);
        }

        private static string NormalizeJiraColumn(TaskItem item)
        {
            string raw = (item.JiraStatus ?? "").Trim();
            string low = raw.Replace('İ', 'I').Replace('ı', 'i').ToLowerInvariant();

            if (item.IsCompleted || low.Contains("done") || low.Contains("tamam") || low.Contains("closed") || low.Contains("resolved") || low.Contains("bitti"))
                return "Done";
            if (low.Contains("daily") || low.Contains("günlük") || low.Contains("gunluk"))
                return "Daily Task";
            if (low.Contains("progress") || low.Contains("devam"))
                return "In Progress";
            if (low.Contains("review") || low.Contains("inceleme") || low.Contains("qa") || low.Contains("test"))
                return "In Review";
            if (string.IsNullOrEmpty(low) || low.Contains("to do") || low.Contains("todo") || low.Contains("yapılacak") || low.Contains("yapilacak") || low.Contains("open") || low.Contains("backlog"))
                return "To Do";

            return raw;
        }

        private Color GetSectionDotColor(string sectionKey)
        {
            if (sectionKey.Equals("Daily Task", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(255, 168, 85, 247);
            if (sectionKey.Equals("To Do", StringComparison.OrdinalIgnoreCase)) return _theme.JiraBlue;
            if (sectionKey.Equals("In Progress", StringComparison.OrdinalIgnoreCase)) return _theme.Warning;
            if (sectionKey.Equals("In Review", StringComparison.OrdinalIgnoreCase)) return Color.FromArgb(255, 6, 182, 212);
            if (sectionKey.Equals("Done", StringComparison.OrdinalIgnoreCase)) return _theme.Success;
            return _theme.Accent;
        }

        private List<TaskItem> GetFilteredTasks()
        {
            List<TaskItem> list = new List<TaskItem>();
            for (int i = 0; i < _tasks.Count; i++)
            {
                TaskItem t = _tasks[i];
                if (_activeFilter == "pending" && t.IsCompleted) continue;
                if (_activeFilter == "jira" && !t.IsJira) continue;
                if (_activeFilter == "local" && t.IsJira) continue;
                if (_activeFilter == "done" && !t.IsCompleted) continue;
                list.Add(t);
            }
            return list;
        }

        private void RebuildTaskLayouts()
        {
            _cardLayouts.Clear();
            _sectionLayouts.Clear();
            List<TaskItem> visible = GetFilteredTasks();

            int cardX = S(16);
            int cardW = _taskCanvas.Width - S(32);
            int y = S(2);
            int expandedLocalH = S(228);
            int expandedJiraH = S(340);

            bool hasAnyJira = false;
            for (int i = 0; i < visible.Count; i++)
            {
                if (visible[i].IsJira) { hasAnyJira = true; break; }
            }

            bool useGroupedSections = (_activeFilter == "jira") ||
                ((_activeFilter == "all" || _activeFilter == "pending") && (hasAnyJira || _settings.HasJiraCredentials()));

            using (Graphics g = _taskCanvas.CreateGraphics())
            {
                if (!useGroupedSections)
                {
                    for (int i = 0; i < visible.Count; i++)
                    {
                        y = AppendCardLayout(g, visible[i], cardX, cardW, y, expandedLocalH, expandedJiraH);
                    }
                }
                else
                {
                    List<KeyValuePair<string, List<TaskItem>>> groups = BuildOrderedGroups(visible);
                    for (int gi = 0; gi < groups.Count; gi++)
                    {
                        string secKey = groups[gi].Key;
                        List<TaskItem> items = groups[gi].Value;
                        bool isCollapsed = _collapsedSections.Contains(secKey);

                        SectionLayout sl = new SectionLayout();
                        sl.Key = secKey;
                        sl.Title = secKey;
                        sl.Count = items.Count;
                        sl.IsCollapsed = isCollapsed;
                        sl.DotColor = GetSectionDotColor(secKey);
                        sl.Rect = new Rectangle(cardX, y, cardW, S(28));
                        _sectionLayouts.Add(sl);
                        y += S(32);

                        if (!isCollapsed)
                        {
                            for (int i = 0; i < items.Count; i++)
                            {
                                y = AppendCardLayout(g, items[i], cardX, cardW, y, expandedLocalH, expandedJiraH);
                            }
                            if (items.Count > 0) y += S(4);
                        }
                    }
                }
            }

            _contentHeight = y + S(6);
            int maxScroll = Math.Max(0, _contentHeight - _taskCanvas.Height);
            if (_scrollOffset > maxScroll) _scrollOffset = maxScroll;
            if (_scrollOffset < 0) _scrollOffset = 0;

            PositionInlineEditor();
        }

        private List<KeyValuePair<string, List<TaskItem>>> BuildOrderedGroups(List<TaskItem> visible)
        {
            List<KeyValuePair<string, List<TaskItem>>> result = new List<KeyValuePair<string, List<TaskItem>>>();
            List<TaskItem> localItems = new List<TaskItem>();
            Dictionary<string, List<TaskItem>> jiraBuckets = new Dictionary<string, List<TaskItem>>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < visible.Count; i++)
            {
                TaskItem t = visible[i];
                if (!t.IsJira)
                {
                    localItems.Add(t);
                }
                else
                {
                    string col = NormalizeJiraColumn(t);
                    List<TaskItem> bucket;
                    if (!jiraBuckets.TryGetValue(col, out bucket))
                    {
                        bucket = new List<TaskItem>();
                        jiraBuckets[col] = bucket;
                    }
                    bucket.Add(t);
                }
            }

            if (_activeFilter != "jira" && localItems.Count > 0)
            {
                result.Add(new KeyValuePair<string, List<TaskItem>>("Lokal Görevler", localItems));
            }

            string[] coreBeforeDone = new string[] { "Daily Task", "To Do", "In Progress", "In Review" };
            bool alwaysShowFiveCols = (_activeFilter == "jira") || _isDraggingTask;

            for (int i = 0; i < coreBeforeDone.Length; i++)
            {
                string col = coreBeforeDone[i];
                List<TaskItem> items;
                if (!jiraBuckets.TryGetValue(col, out items)) items = new List<TaskItem>();
                if (alwaysShowFiveCols || items.Count > 0)
                {
                    result.Add(new KeyValuePair<string, List<TaskItem>>(col, items));
                }
                jiraBuckets.Remove(col);
            }

            // Any custom non-Done Jira statuses go cleanly right before Done
            List<TaskItem> doneItems;
            if (!jiraBuckets.TryGetValue("Done", out doneItems)) doneItems = new List<TaskItem>();
            jiraBuckets.Remove("Done");

            foreach (KeyValuePair<string, List<TaskItem>> extra in jiraBuckets)
            {
                if (extra.Value.Count > 0)
                {
                    result.Add(extra);
                }
            }

            // Done always at the very bottom (shown on "Açık" tab too while dragging so user can drop into Done)
            if ((_activeFilter != "pending" || _isDraggingTask) && (alwaysShowFiveCols || doneItems.Count > 0))
            {
                result.Add(new KeyValuePair<string, List<TaskItem>>("Done", doneItems));
            }

            return result;
        }

        private int AppendCardLayout(Graphics g, TaskItem item, int cardX, int cardW, int y, int expandedLocalH, int expandedJiraH)
        {
            float ratio;
            if (!_expandProgress.TryGetValue(item.Id, out ratio))
            {
                ratio = (item.Id == _expandedTaskId) ? 1f : 0f;
                _expandProgress[item.Id] = ratio;
            }

            string titleStr = string.IsNullOrEmpty(item.Title) ? "(Başlıksız görev)" : item.Title;
            int titleAvailW = cardW - S(74);
            SizeF titleSz = g.MeasureString(titleStr, item.IsCompleted ? _fontCardTitleDone : _fontCardTitle, titleAvailW);
            int headerH = Math.Max(S(58), (int)Math.Ceiling(titleSz.Height) + S(38));
            int fullH = item.IsJira ? expandedJiraH : expandedLocalH;
            int expH = (int)Math.Round(fullH * UiHelpers.EaseOutCubic(ratio));

            CardLayout cl = new CardLayout();
            cl.Item = item;
            cl.ExpandRatio = ratio;
            cl.CardRect = new Rectangle(cardX, y, cardW, headerH + expH);
            cl.HeaderRect = new Rectangle(cardX, y, cardW, headerH);
            cl.CheckRect = new Rectangle(cardX + S(12), y + S(13), S(19), S(19));
            cl.ExpandedRect = new Rectangle(cardX + S(1), y + headerH, cardW - S(2), expH);

            _cardLayouts.Add(cl);
            return y + headerH + expH + S(8);
        }

        private void PositionInlineEditor()
        {
            if (_expandedTaskId == null)
            {
                _inlineEditor.Visible = false;
                return;
            }

            CardLayout target = null;
            for (int i = 0; i < _cardLayouts.Count; i++)
            {
                if (_cardLayouts[i].Item.Id == _expandedTaskId)
                {
                    target = _cardLayouts[i];
                    break;
                }
            }

            if (target == null || target.ExpandRatio < 0.25f)
            {
                _inlineEditor.Visible = false;
                return;
            }

            Rectangle r = new Rectangle(
                target.ExpandedRect.X + S(10),
                target.ExpandedRect.Y - _scrollOffset,
                target.ExpandedRect.Width - S(20),
                Math.Max(0, target.ExpandedRect.Height - S(8)));

            if (r.Height < S(40))
            {
                _inlineEditor.Visible = false;
                return;
            }

            _inlineEditor.Bounds = r;
            LayoutInlineEditorFields(r.Width);

            if (!_inlineEditor.Visible)
            {
                LoadItemIntoEditor(target.Item);
                _inlineEditor.Visible = true;
            }
            _inlineEditor.Invalidate();
        }

        private void LayoutInlineEditorFields(int w)
        {
            int pad = S(2);
            int inputW = Math.Max(S(60), w - pad * 2 - S(12));

            _editTitleBox.Location = new Point(pad + S(6), S(24));
            _editTitleBox.Width = inputW;

            _editNotesBox.Location = new Point(pad + S(6), S(68));
            _editNotesBox.Size = new Size(inputW, S(48));

            TaskItem item = GetExpandedItem();
            bool isJira = (item != null && item.IsJira);
            _commentsPanel.Visible = isJira;

            if (isJira)
            {
                _commentsPanel.SetBounds(S(2), S(188), Math.Max(S(60), w - S(4)), S(108));
                _commentsPanel.Invalidate();
            }
            else
            {
                _commentEditorBox.Visible = false;
            }
        }

        private void LoadItemIntoEditor(TaskItem item)
        {
            _suppressEditEvents = true;
            _editTitleBox.Text = item.Title ?? "";
            _editNotesBox.Text = item.Notes ?? "";
            _addingNewComment = false;
            _editingCommentId = null;
            _commentEditorBox.Visible = false;
            _commentEditorBox.Text = "";
            _suppressEditEvents = false;

            if (item.IsJira)
            {
                LoadTransitionsForTaskAsync(item);
                LoadCommentsForTaskAsync(item);
            }
        }

        private TaskItem GetExpandedItem()
        {
            if (_expandedTaskId == null) return null;
            for (int i = 0; i < _tasks.Count; i++)
            {
                if (_tasks[i].Id == _expandedTaskId) return _tasks[i];
            }
            return null;
        }

        private void OnEditTitleChanged(object sender, EventArgs e)
        {
            if (_suppressEditEvents) return;
            TaskItem item = GetExpandedItem();
            if (item == null) return;
            item.Title = _editTitleBox.Text;
            SaveAndNotifyTasks();
            _taskCanvas.Invalidate();
        }

        private void OnEditNotesChanged(object sender, EventArgs e)
        {
            if (_suppressEditEvents) return;
            TaskItem item = GetExpandedItem();
            if (item == null) return;
            item.Notes = _editNotesBox.Text;
            SaveAndNotifyTasks();
            _taskCanvas.Invalidate();
        }

        private void StartAccordionAnimation()
        {
            if (!_accordionTimer.Enabled) _accordionTimer.Start();
        }

        private void OnAccordionTick(object sender, EventArgs e)
        {
            bool anyMoving = false;
            List<string> keys = new List<string>(_expandProgress.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                string id = keys[i];
                float target = (id == _expandedTaskId) ? 1f : 0f;
                float cur = _expandProgress[id];
                float diff = target - cur;
                if (Math.Abs(diff) < 0.04f)
                {
                    _expandProgress[id] = target;
                }
                else
                {
                    _expandProgress[id] = cur + (diff > 0 ? 0.14f : -0.18f);
                    if (_expandProgress[id] < 0f) _expandProgress[id] = 0f;
                    if (_expandProgress[id] > 1f) _expandProgress[id] = 1f;
                    anyMoving = true;
                }
            }

            RebuildTaskLayouts();
            _taskCanvas.Invalidate();

            if (!anyMoving) _accordionTimer.Stop();
        }

        private void OnTaskCanvasPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_theme.PanelBg);

            if (_cardLayouts.Count == 0 && _sectionLayouts.Count == 0)
            {
                Rectangle emptyR = new Rectangle(S(16), S(20), _taskCanvas.Width - S(32), S(104));
                using (SolidBrush cb = new SolidBrush(_theme.CardBg))
                    UiHelpers.FillRoundedRect(g, cb, emptyR, Sf(13f));
                using (Pen bp = new Pen(_theme.CardBorder, 1f))
                    UiHelpers.DrawRoundedRect(g, bp, emptyR, Sf(13f));

                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center };
                string heading = _activeFilter == "jira" ? "Jira görevi bulunamadı" :
                    (_activeFilter == "local" ? "Lokal görev bulunamadı" :
                    (_activeFilter == "done" ? "Henüz tamamlanan görev yok" : "Harika, liste tertemiz!"));
                using (SolidBrush tp = new SolidBrush(_theme.TextPrimary))
                    g.DrawString(heading, _fontCardTitle, tp, new RectangleF(emptyR.X, emptyR.Y + S(24), emptyR.Width, S(24)), sf);
                using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                    g.DrawString("Yukarıdan hemen yeni görev ekleyebilir\nveya Ayarlar'dan Jira'ya bağlanabilirsin.", _fontSub, tm,
                        new RectangleF(emptyR.X + S(12), emptyR.Y + S(50), emptyR.Width - S(24), S(40)), sf);
                return;
            }

            // Draw collapsible section headers (Daily Task -> To Do -> In Progress -> In Review -> Done)
            for (int si = 0; si < _sectionLayouts.Count; si++)
            {
                SectionLayout sl = _sectionLayouts[si];
                Rectangle secR = new Rectangle(sl.Rect.X, sl.Rect.Y - _scrollOffset, sl.Rect.Width, sl.Rect.Height);
                if (secR.Bottom < -10 || secR.Top > _taskCanvas.Height + 10) continue;

                bool isDropTarget = _isDraggingTask && !string.IsNullOrEmpty(_dragTargetColumn) &&
                    sl.Key.Equals(_dragTargetColumn, StringComparison.OrdinalIgnoreCase) &&
                    !sl.Key.Equals(_dragSourceColumn, StringComparison.OrdinalIgnoreCase) &&
                    !sl.Key.Equals("Lokal Görevler", StringComparison.OrdinalIgnoreCase);

                bool hoverSec = (!_isDraggingTask && sl.Key == _hoveredSectionKey);
                if (isDropTarget)
                {
                    using (SolidBrush sb = new SolidBrush(UiHelpers.Blend(_theme.PanelBg, sl.DotColor, 0.24f)))
                        UiHelpers.FillRoundedRect(g, sb, secR, Sf(8f));
                    using (Pen bp = new Pen(sl.DotColor, Sf(1.5f)))
                        UiHelpers.DrawRoundedRect(g, bp, secR, Sf(8f));
                }
                else if (hoverSec || sl.IsCollapsed || (_isDraggingTask && !sl.Key.Equals("Lokal Görevler", StringComparison.OrdinalIgnoreCase)))
                {
                    Color secBg = hoverSec ? _theme.CardHoverBg : _theme.InputBg;
                    using (SolidBrush sb = new SolidBrush(secBg))
                        UiHelpers.FillRoundedRect(g, sb, secR, Sf(8f));
                }

                // Status color dot
                int dotY = secR.Top + (secR.Height - S(7)) / 2;
                using (SolidBrush db = new SolidBrush(sl.DotColor))
                    g.FillEllipse(db, secR.Left + S(8), dotY, S(7), S(7));

                // Title
                int tx = secR.Left + S(21);
                SizeF tSz = g.MeasureString(sl.Title, _fontPill);
                using (SolidBrush tb = new SolidBrush((sl.Count == 0 && !isDropTarget) ? _theme.TextMuted : _theme.TextPrimary))
                    g.DrawString(sl.Title, _fontPill, tb, tx, secR.Top + S(6));

                // Count pill
                int cx = tx + (int)Math.Ceiling(tSz.Width) + S(6);
                string countStr = sl.Count.ToString();
                SizeF cSz = g.MeasureString(countStr, _fontMetaBold);
                Rectangle cntR = new Rectangle(cx, secR.Top + S(6), Math.Max(S(18), (int)Math.Ceiling(cSz.Width) + S(8)), S(16));
                using (SolidBrush cb = new SolidBrush(_theme.PillBg))
                    UiHelpers.FillRoundedRect(g, cb, cntR, Sf(8f));
                using (SolidBrush ct = new SolidBrush(_theme.TextSecondary))
                {
                    StringFormat csf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(countStr, _fontMetaBold, ct, cntR, csf);
                }

                if (isDropTarget)
                {
                    string hint = "Buraya bırak";
                    SizeF hSz = g.MeasureString(hint, _fontMetaBold);
                    Rectangle hintR = new Rectangle(secR.Right - (int)Math.Ceiling(hSz.Width) - S(16), secR.Top + S(5), (int)Math.Ceiling(hSz.Width) + S(10), S(18));
                    using (SolidBrush hb = new SolidBrush(sl.DotColor))
                        UiHelpers.FillRoundedRect(g, hb, hintR, Sf(6f));
                    using (SolidBrush ht = new SolidBrush(Color.White))
                    {
                        StringFormat hsf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(hint, _fontMetaBold, ht, hintR, hsf);
                    }
                }
                else
                {
                    // Subtle line when expanded
                    if (!sl.IsCollapsed)
                    {
                        int lineStart = cntR.Right + S(8);
                        int lineEnd = secR.Right - S(26);
                        if (lineEnd > lineStart + S(12))
                        {
                            using (Pen lp = new Pen(_theme.Divider, 1f))
                                g.DrawLine(lp, lineStart, secR.Top + secR.Height / 2, lineEnd, secR.Top + secR.Height / 2);
                        }
                    }

                    // Open/Collapsed chevron on right
                    PointF chevPt = new PointF(secR.Right - S(14), secR.Top + secR.Height / 2f);
                    UiHelpers.DrawChevron(g, chevPt, Sf(7.5f), _theme.TextMuted, !sl.IsCollapsed);
                }
            }

            for (int i = 0; i < _cardLayouts.Count; i++)
            {
                CardLayout cl = _cardLayouts[i];
                Rectangle cardR = new Rectangle(cl.CardRect.X, cl.CardRect.Y - _scrollOffset, cl.CardRect.Width, cl.CardRect.Height);
                if (cardR.Bottom < -10 || cardR.Top > _taskCanvas.Height + 10) continue;

                bool isDraggedSource = _isDraggingTask && _dragCandidateItem != null && cl.Item.Id == _dragCandidateItem.Id;
                if (isDraggedSource)
                {
                    using (SolidBrush phBg = new SolidBrush(_theme.InputBg))
                        UiHelpers.FillRoundedRect(g, phBg, cardR, Sf(12f));
                    using (Pen dashPen = new Pen(_theme.AccentBorder, 1.2f))
                    {
                        dashPen.DashStyle = DashStyle.Dash;
                        UiHelpers.DrawRoundedRect(g, dashPen, cardR, Sf(12f));
                    }
                    continue;
                }

                bool isExp = (cl.Item.Id == _expandedTaskId);
                bool isHover = (!isExp && !_isDraggingTask && cl.Item.Id == _hoveredTaskId);

                Color bg = isExp ? _theme.CardExpandedBg : (isHover ? _theme.CardHoverBg : _theme.CardBg);
                Color border = isExp ? (cl.Item.IsJira ? _theme.JiraBlue : _theme.AccentBorder) : _theme.CardBorder;

                using (SolidBrush cardBrush = new SolidBrush(bg))
                    UiHelpers.FillRoundedRect(g, cardBrush, cardR, Sf(12f));
                using (Pen cardPen = new Pen(border, 1f))
                    UiHelpers.DrawRoundedRect(g, cardPen, cardR, Sf(12f));

                // Checkbox
                Rectangle chkR = new Rectangle(cl.CheckRect.X, cl.CheckRect.Y - _scrollOffset, cl.CheckRect.Width, cl.CheckRect.Height);
                if (cl.Item.IsCompleted)
                {
                    using (SolidBrush sb = new SolidBrush(_theme.Success))
                        UiHelpers.FillRoundedRect(g, sb, chkR, Sf(5.5f));
                    UiHelpers.DrawCheckmark(g, chkR, Color.White);
                }
                else
                {
                    using (Pen cp = new Pen(cl.Item.IsJira ? _theme.JiraBlue : _theme.TextMuted, Sf(1.5f)))
                        UiHelpers.DrawRoundedRect(g, cp, chkR, Sf(5.5f));
                }

                // Title
                string titleStr = string.IsNullOrEmpty(cl.Item.Title) ? "(Başlıksız görev)" : cl.Item.Title;
                RectangleF titleRect = new RectangleF(chkR.Right + S(10), cardR.Top + S(10), cardR.Width - S(72), cl.HeaderRect.Height - S(28));
                using (SolidBrush tb = new SolidBrush(cl.Item.IsCompleted ? _theme.TextMuted : _theme.TextPrimary))
                    g.DrawString(titleStr, cl.Item.IsCompleted ? _fontCardTitleDone : _fontCardTitle, tb, titleRect);

                // Meta row
                int metaY = cardR.Top + cl.HeaderRect.Height - S(23);
                int mx = chkR.Right + S(10);

                if (cl.Item.IsJira)
                {
                    // Jira key pill (e.g. PROJ-142)
                    SizeF kSz = g.MeasureString(cl.Item.JiraKey, _fontMetaBold);
                    Rectangle keyR = new Rectangle(mx, metaY - S(1), (int)Math.Ceiling(kSz.Width) + S(10), S(16));
                    using (SolidBrush jBg = new SolidBrush(_theme.JiraSoft))
                        UiHelpers.FillRoundedRect(g, jBg, keyR, Sf(4f));
                    using (SolidBrush jTxt = new SolidBrush(_theme.JiraBlue))
                    {
                        StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        g.DrawString(cl.Item.JiraKey, _fontMetaBold, jTxt, keyR, sf);
                    }
                    mx += keyR.Width + S(6);

                    // Jira status badge
                    if (!string.IsNullOrEmpty(cl.Item.JiraStatus))
                    {
                        SizeF sSz = g.MeasureString(cl.Item.JiraStatus, _fontMeta);
                        Rectangle stR = new Rectangle(mx, metaY - S(1), (int)Math.Ceiling(sSz.Width) + S(10), S(16));
                        using (SolidBrush sBg = new SolidBrush(_theme.PillBg))
                            UiHelpers.FillRoundedRect(g, sBg, stR, Sf(4f));
                        using (SolidBrush sTxt = new SolidBrush(_theme.TextSecondary))
                        {
                            StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                            g.DrawString(cl.Item.JiraStatus, _fontMeta, sTxt, stR, sf);
                        }
                        mx += stR.Width + S(6);
                    }
                }
                else
                {
                    Color pCol = _theme.GetPriorityColor(cl.Item.Priority);
                    using (SolidBrush pb = new SolidBrush(pCol))
                        g.FillEllipse(pb, mx, metaY + S(4), S(6), S(6));
                    mx += S(10);

                    string pLbl = ThemePalette.GetPriorityLabel(cl.Item.Priority);
                    SizeF pSz = g.MeasureString(pLbl, _fontMeta);
                    using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                        g.DrawString(pLbl, _fontMeta, tm, mx, metaY);
                    mx += (int)Math.Ceiling(pSz.Width) + S(6);

                    if (!string.IsNullOrEmpty(cl.Item.DayTag) && cl.Item.DayTag != "Genel")
                    {
                        SizeF dSz = g.MeasureString(cl.Item.DayTag, _fontMeta);
                        Rectangle dayR = new Rectangle(mx, metaY - S(1), (int)Math.Ceiling(dSz.Width) + S(10), S(16));
                        using (SolidBrush dBg = new SolidBrush(_theme.PillBg))
                            UiHelpers.FillRoundedRect(g, dBg, dayR, Sf(4f));
                        using (SolidBrush dTxt = new SolidBrush(_theme.TextSecondary))
                        {
                            StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                            g.DrawString(cl.Item.DayTag, _fontMeta, dTxt, dayR, sf);
                        }
                        mx += dayR.Width + S(6);
                    }
                }

                if (!string.IsNullOrWhiteSpace(cl.Item.Notes) && mx < cardR.Right - S(60))
                {
                    using (SolidBrush nb = new SolidBrush(_theme.AccentText))
                        g.DrawString("Not var", _fontMeta, nb, mx, metaY);
                }

                PointF chevCenter = new PointF(cardR.Right - S(18), cardR.Top + S(20));
                UiHelpers.DrawChevron(g, chevCenter, Sf(8f), _theme.TextMuted, isExp);
            }

            // Floating ghost card following cursor while dragging between columns
            if (_isDraggingTask && _dragCandidateItem != null)
            {
                int gw = _taskCanvas.Width - S(44);
                int gh = S(44);
                int gx = Math.Max(S(12), Math.Min(_taskCanvas.Width - gw - S(12), _dragCursorPos.X - gw / 2));
                int gy = Math.Max(S(4), Math.Min(_taskCanvas.Height - gh - S(4), _dragCursorPos.Y - gh / 2));
                Rectangle ghostR = new Rectangle(gx, gy, gw, gh);

                // Soft shadow under ghost
                Rectangle shR = new Rectangle(gx + S(2), gy + S(4), gw, gh);
                using (SolidBrush sh = new SolidBrush(Color.FromArgb(65, 0, 0, 0)))
                    UiHelpers.FillRoundedRect(g, sh, shR, Sf(11f));

                using (SolidBrush gb = new SolidBrush(_theme.CardExpandedBg))
                    UiHelpers.FillRoundedRect(g, gb, ghostR, Sf(11f));
                using (Pen gp = new Pen(_theme.JiraBlue, Sf(1.6f)))
                    UiHelpers.DrawRoundedRect(g, gp, ghostR, Sf(11f));

                int rx = ghostR.Left + S(10);
                int ry = ghostR.Top + (gh - S(18)) / 2;
                SizeF kSz = g.MeasureString(_dragCandidateItem.JiraKey, _fontMetaBold);
                Rectangle keyR = new Rectangle(rx, ry, (int)Math.Ceiling(kSz.Width) + S(10), S(18));
                using (SolidBrush jBg = new SolidBrush(_theme.JiraSoft))
                    UiHelpers.FillRoundedRect(g, jBg, keyR, Sf(5f));
                using (SolidBrush jTxt = new SolidBrush(_theme.JiraBlue))
                {
                    StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString(_dragCandidateItem.JiraKey, _fontMetaBold, jTxt, keyR, sf);
                }

                string gTitle = _dragCandidateItem.Title ?? "";
                RectangleF tRect = new RectangleF(keyR.Right + S(8), ghostR.Top + S(13), ghostR.Right - keyR.Right - S(18), S(20));
                StringFormat trimSf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                using (SolidBrush tb = new SolidBrush(_theme.TextPrimary))
                    g.DrawString(gTitle, _fontCardTitle, tb, tRect, trimSf);
            }

            // Custom thin scrollbar
            _scrollThumbRect = Rectangle.Empty;
            if (_contentHeight > _taskCanvas.Height)
            {
                int trackH = _taskCanvas.Height - S(8);
                int thumbH = Math.Max(S(28), (int)Math.Round(trackH * ((double)_taskCanvas.Height / _contentHeight)));
                int maxScroll = _contentHeight - _taskCanvas.Height;
                int thumbY = S(4) + (int)Math.Round((trackH - thumbH) * ((double)_scrollOffset / maxScroll));
                _scrollThumbRect = new Rectangle(_taskCanvas.Width - S(9), thumbY, S(5), thumbH);
                using (SolidBrush sb = new SolidBrush(_theme.ScrollThumb))
                    UiHelpers.FillRoundedRect(g, sb, _scrollThumbRect, Sf(2.5f));
            }
        }

        private bool IsCursorOverControl(Control ctrl)
        {
            if (ctrl == null || !ctrl.Visible || !ctrl.IsHandleCreated) return false;
            Point pt = ctrl.PointToClient(Cursor.Position);
            return ctrl.ClientRectangle.Contains(pt);
        }

        private void ScrollCommentsByDelta(int delta)
        {
            int viewH = _commentsPanel.Height;
            if (_commentContentHeight <= viewH) return;
            _commentScrollOffset -= (int)Math.Round(delta * 0.32);
            int maxScroll = Math.Max(0, _commentContentHeight - viewH);
            if (_commentScrollOffset < 0) _commentScrollOffset = 0;
            if (_commentScrollOffset > maxScroll) _commentScrollOffset = maxScroll;
            _commentsPanel.Invalidate();
        }

        private void OnTaskCanvasMouseWheel(object sender, MouseEventArgs e)
        {
            HandledMouseEventArgs he = e as HandledMouseEventArgs;

            // If pointer is over the comments box, scroll ONLY comments and never the outer task list
            if (_inlineEditor.Visible && IsCursorOverControl(_commentsPanel))
            {
                ScrollCommentsByDelta(e.Delta);
                if (he != null) he.Handled = true;
                return;
            }

            // If pointer is over multiline notes editor, let it scroll itself without moving the task list
            if (_inlineEditor.Visible && IsCursorOverControl(_editNotesBox))
            {
                if (he != null) he.Handled = true;
                return;
            }

            if (_contentHeight <= _taskCanvas.Height) return;
            _scrollOffset -= (int)Math.Round(e.Delta * 0.35);
            int maxScroll = Math.Max(0, _contentHeight - _taskCanvas.Height);
            if (_scrollOffset < 0) _scrollOffset = 0;
            if (_scrollOffset > maxScroll) _scrollOffset = maxScroll;
            PositionInlineEditor();
            _taskCanvas.Invalidate();
            if (he != null) he.Handled = true;
        }

        private string FindDropColumnAt(int yDoc)
        {
            string matched = null;
            for (int i = 0; i < _sectionLayouts.Count; i++)
            {
                SectionLayout sl = _sectionLayouts[i];
                int top = sl.Rect.Top;
                int bottom = (i + 1 < _sectionLayouts.Count) ? _sectionLayouts[i + 1].Rect.Top : int.MaxValue;
                if (yDoc >= top - S(6) && yDoc < bottom)
                {
                    if (!sl.Key.Equals("Lokal Görevler", StringComparison.OrdinalIgnoreCase))
                    {
                        matched = sl.Key;
                    }
                    break;
                }
            }
            return matched;
        }

        private void CancelTaskDrag()
        {
            bool wasDragging = _isDraggingTask;
            _dragCandidateItem = null;
            _isDraggingTask = false;
            _dragSourceColumn = null;
            _dragTargetColumn = null;
            _taskCanvas.Capture = false;
            _taskCanvas.Cursor = Cursors.Default;
            if (wasDragging)
            {
                RebuildTaskLayouts();
                _taskCanvas.Invalidate();
            }
        }

        private void OnTaskCanvasMouseMove(object sender, MouseEventArgs e)
        {
            if (_draggingScrollbar)
            {
                int trackH = _taskCanvas.Height - S(8);
                int maxScroll = Math.Max(1, _contentHeight - _taskCanvas.Height);
                int thumbH = Math.Max(S(28), _scrollThumbRect.Height);
                int denom = Math.Max(1, trackH - thumbH);
                int deltaY = e.Y - _scrollDragStartY;
                _scrollOffset = _scrollDragStartOffset + (int)Math.Round((double)deltaY * maxScroll / denom);
                if (_scrollOffset < 0) _scrollOffset = 0;
                if (_scrollOffset > maxScroll) _scrollOffset = maxScroll;
                PositionInlineEditor();
                _taskCanvas.Invalidate();
                return;
            }

            if (_dragCandidateItem != null)
            {
                _dragCursorPos = e.Location;
                int dx = e.X - _dragStartPoint.X;
                int dy = e.Y - _dragStartPoint.Y;
                if (!_isDraggingTask && (dx * dx + dy * dy) > S(7) * S(7))
                {
                    _isDraggingTask = true;
                    _taskCanvas.Capture = true;
                    if (_expandedTaskId != null)
                    {
                        _expandedTaskId = null;
                        _inlineEditor.Visible = false;
                    }
                    RebuildTaskLayouts();
                }

                if (_isDraggingTask)
                {
                    // Gentle edge auto-scroll while dragging near top/bottom
                    int maxScroll = Math.Max(0, _contentHeight - _taskCanvas.Height);
                    if (maxScroll > 0)
                    {
                        if (e.Y < S(24)) _scrollOffset = Math.Max(0, _scrollOffset - S(10));
                        else if (e.Y > _taskCanvas.Height - S(24)) _scrollOffset = Math.Min(maxScroll, _scrollOffset + S(10));
                    }

                    _dragTargetColumn = FindDropColumnAt(e.Y + _scrollOffset);
                    _taskCanvas.Cursor = Cursors.SizeAll;
                    _taskCanvas.Invalidate();
                    return;
                }
            }

            string foundHover = null;
            string foundSection = null;
            bool hand = _scrollThumbRect.Contains(e.Location);
            int yDoc = e.Y + _scrollOffset;

            for (int i = 0; i < _sectionLayouts.Count; i++)
            {
                if (_sectionLayouts[i].Rect.Contains(e.X, yDoc))
                {
                    foundSection = _sectionLayouts[i].Key;
                    hand = true;
                    break;
                }
            }

            if (foundSection == null)
            {
                for (int i = 0; i < _cardLayouts.Count; i++)
                {
                    if (_cardLayouts[i].HeaderRect.Contains(e.X, yDoc))
                    {
                        foundHover = _cardLayouts[i].Item.Id;
                        hand = true;
                        break;
                    }
                }
            }

            _taskCanvas.Cursor = hand ? Cursors.Hand : Cursors.Default;
            if (foundHover != _hoveredTaskId || foundSection != _hoveredSectionKey)
            {
                _hoveredTaskId = foundHover;
                _hoveredSectionKey = foundSection;
                _taskCanvas.Invalidate();
            }
        }

        private void OnTaskCanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            if (_scrollThumbRect.Contains(e.Location))
            {
                _draggingScrollbar = true;
                _scrollDragStartY = e.Y;
                _scrollDragStartOffset = _scrollOffset;
                _taskCanvas.Capture = true;
                return;
            }

            int yDoc = e.Y + _scrollOffset;

            // Check collapsible section headers first
            for (int i = 0; i < _sectionLayouts.Count; i++)
            {
                if (_sectionLayouts[i].Rect.Contains(e.X, yDoc))
                {
                    string secKey = _sectionLayouts[i].Key;
                    if (_collapsedSections.Contains(secKey))
                        _collapsedSections.Remove(secKey);
                    else
                        _collapsedSections.Add(secKey);

                    SaveCollapsedSectionsToSettings();
                    RebuildTaskLayouts();
                    _taskCanvas.Invalidate();
                    return;
                }
            }
            for (int i = 0; i < _cardLayouts.Count; i++)
            {
                CardLayout cl = _cardLayouts[i];
                Rectangle chkHit = Rectangle.Inflate(cl.CheckRect, S(4), S(4));
                if (chkHit.Contains(e.X, yDoc))
                {
                    if (cl.Item.IsJira && _settings.HasJiraCredentials())
                    {
                        ToggleJiraCompletionAsync(cl.Item, !cl.Item.IsCompleted);
                    }
                    else
                    {
                        cl.Item.IsCompleted = !cl.Item.IsCompleted;
                        SaveAndNotifyTasks();
                        RebuildTaskLayouts();
                        Invalidate();
                        _taskCanvas.Invalidate();
                    }
                    return;
                }

                if (cl.HeaderRect.Contains(e.X, yDoc))
                {
                    // Jira cards in grouped view support drag-between-columns (click still expands on MouseUp)
                    if (cl.Item.IsJira && _sectionLayouts.Count > 0 && _settings.HasJiraCredentials())
                    {
                        _dragCandidateItem = cl.Item;
                        _dragStartPoint = e.Location;
                        _dragCursorPos = e.Location;
                        _dragSourceColumn = NormalizeJiraColumn(cl.Item);
                        _dragTargetColumn = _dragSourceColumn;
                        _isDraggingTask = false;
                        return;
                    }

                    if (_expandedTaskId == cl.Item.Id)
                    {
                        _expandedTaskId = null;
                        _inlineEditor.Visible = false;
                    }
                    else
                    {
                        _expandedTaskId = cl.Item.Id;
                        LoadItemIntoEditor(cl.Item);
                    }
                    StartAccordionAnimation();
                    return;
                }
            }
        }

        private void OnTaskCanvasMouseUp(object sender, MouseEventArgs e)
        {
            if (_draggingScrollbar)
            {
                _draggingScrollbar = false;
                _taskCanvas.Capture = false;
                return;
            }

            if (_dragCandidateItem != null)
            {
                TaskItem item = _dragCandidateItem;
                bool wasDragging = _isDraggingTask;
                string sourceCol = _dragSourceColumn;
                string targetCol = _dragTargetColumn;

                _dragCandidateItem = null;
                _isDraggingTask = false;
                _dragSourceColumn = null;
                _dragTargetColumn = null;
                _taskCanvas.Capture = false;
                _taskCanvas.Cursor = Cursors.Default;

                if (!wasDragging)
                {
                    // Normal click -> expand / collapse card
                    if (_expandedTaskId == item.Id)
                    {
                        _expandedTaskId = null;
                        _inlineEditor.Visible = false;
                    }
                    else
                    {
                        _expandedTaskId = item.Id;
                        LoadItemIntoEditor(item);
                    }
                    StartAccordionAnimation();
                }
                else
                {
                    RebuildTaskLayouts();
                    _taskCanvas.Invalidate();
                    if (!string.IsNullOrEmpty(targetCol) && !targetCol.Equals(sourceCol, StringComparison.OrdinalIgnoreCase))
                    {
                        MoveJiraTaskToColumnAsync(item, targetCol);
                    }
                }
            }
        }

        // ==================== INLINE EDITOR PAINT & CLICKS ====================

        private void OnInlineEditorPaint(object sender, PaintEventArgs e)
        {
            TaskItem item = GetExpandedItem();
            if (item == null) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_theme.CardExpandedBg);
            _editorHits.Clear();

            int w = _inlineEditor.Width;
            StringFormat centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            using (Pen div = new Pen(_theme.Divider, 1f))
                g.DrawLine(div, 0, 1, w, 1);

            using (SolidBrush lblB = new SolidBrush(_theme.TextMuted))
            {
                g.DrawString("BAŞLIK", _fontSmallBold, lblB, S(2), S(8));
                g.DrawString(item.IsJira ? "AÇIKLAMA / NOT" : "NOTLAR / DETAY", _fontSmallBold, lblB, S(2), S(51));
            }

            Rectangle titleBoxR = new Rectangle(S(2), S(20), w - S(4), S(26));
            Rectangle notesBoxR = new Rectangle(S(2), S(64), w - S(4), S(56));
            using (SolidBrush inBg = new SolidBrush(_theme.InputBg))
            using (Pen inBd = new Pen(_theme.InputBorder, 1f))
            {
                UiHelpers.FillRoundedRect(g, inBg, titleBoxR, Sf(7f));
                UiHelpers.DrawRoundedRect(g, inBd, titleBoxR, Sf(7f));
                UiHelpers.FillRoundedRect(g, inBg, notesBoxR, Sf(7f));
                UiHelpers.DrawRoundedRect(g, inBd, notesBoxR, Sf(7f));
            }

            if (item.IsJira)
            {
                // Jira status transitions row
                using (SolidBrush lblB = new SolidBrush(_theme.TextMuted))
                    g.DrawString("JIRA DURUMU (" + (item.JiraStatus ?? "-") + ")", _fontSmallBold, lblB, S(2), S(126));

                int tx = S(2);
                int ty = S(140);
                if (_loadingTransitions)
                {
                    using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                        g.DrawString("Statüler yükleniyor...", _fontMeta, tm, tx, ty + S(2));
                }
                else if (_activeTransitions.Count == 0)
                {
                    using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                        g.DrawString("Geçiş bulunamadı", _fontMeta, tm, tx, ty + S(2));
                }
                else
                {
                    for (int i = 0; i < _activeTransitions.Count; i++)
                    {
                        JiraTransition tr = _activeTransitions[i];
                        string lbl = tr.TargetStatusName ?? tr.Name;
                        SizeF sz = g.MeasureString(lbl, _fontMeta);
                        int pw = (int)Math.Ceiling(sz.Width) + S(14);
                        if (tx + pw > w - S(2)) break;

                        bool isDoneTr = tr.TargetCategoryKey.Equals("done", StringComparison.OrdinalIgnoreCase);
                        Rectangle pr = new Rectangle(tx, ty, pw, S(21));
                        using (SolidBrush sb = new SolidBrush(isDoneTr ? UiHelpers.Blend(_theme.CardExpandedBg, _theme.Success, 0.22f) : _theme.InputBg))
                            UiHelpers.FillRoundedRect(g, sb, pr, Sf(6f));
                        using (Pen bp = new Pen(isDoneTr ? _theme.Success : _theme.CardBorder, 1f))
                            UiHelpers.DrawRoundedRect(g, bp, pr, Sf(6f));
                        using (SolidBrush tb = new SolidBrush(isDoneTr ? _theme.Success : _theme.TextPrimary))
                            g.DrawString(lbl, _fontMeta, tb, pr, centerSf);

                        JiraTransition capturedTr = tr;
                        _editorHits.Add(new HitArea
                        {
                            Rect = pr,
                            OnClick = delegate { ApplyJiraTransitionAsync(item, capturedTr); }
                        });
                        tx += pw + S(5);
                    }
                }

                // Jira comments header + compact "+" button
                string commLbl = _loadingComments ? "YORUMLAR (yükleniyor...)" : "YORUMLAR (" + _activeComments.Count + ")";
                using (SolidBrush lblB = new SolidBrush(_theme.TextMuted))
                    g.DrawString(commLbl, _fontSmallBold, lblB, S(2), S(169));

                Rectangle addCommR = new Rectangle(w - S(24), S(165), S(22), S(19));
                using (SolidBrush ab = new SolidBrush(_addingNewComment ? _theme.PillBg : _theme.Accent))
                    UiHelpers.FillRoundedRect(g, ab, addCommR, Sf(6f));
                UiHelpers.DrawPlusIcon(g, new RectangleF(addCommR.X + S(1), addCommR.Y, addCommR.Width - S(2), addCommR.Height), Color.White);

                _editorHits.Add(new HitArea
                {
                    Rect = addCommR,
                    OnClick = delegate
                    {
                        if (_addingNewComment) CancelCommentEditing();
                        else StartAddingNewComment();
                    }
                });

                // Footer row for Jira task: Jira'da Aç + Jira'ya Kaydet
                int fy = S(302);
                Rectangle openR = new Rectangle(S(2), fy, S(86), S(23));
                using (SolidBrush ob = new SolidBrush(_theme.JiraSoft))
                    UiHelpers.FillRoundedRect(g, ob, openR, Sf(6f));
                using (SolidBrush ot = new SolidBrush(_theme.JiraBlue))
                    g.DrawString("Jira'da Aç ↗", _fontPill, ot, openR, centerSf);

                _editorHits.Add(new HitArea
                {
                    Rect = openR,
                    OnClick = delegate
                    {
                        if (!string.IsNullOrEmpty(item.JiraUrl))
                        {
                            try { Process.Start(item.JiraUrl); } catch { }
                        }
                    }
                });

                Rectangle saveR = new Rectangle(w - S(106), fy, S(104), S(23));
                using (SolidBrush sb = new SolidBrush(_theme.JiraBlue))
                    UiHelpers.FillRoundedRect(g, sb, saveR, Sf(6f));
                using (SolidBrush st = new SolidBrush(Color.White))
                    g.DrawString("Jira'ya Kaydet", _fontPill, st, saveR, centerSf);

                _editorHits.Add(new HitArea
                {
                    Rect = saveR,
                    OnClick = delegate { SaveExpandedJiraTaskAsync(item); }
                });
                return;
            }

            // Local task controls: Priority + Day + Delete + Done
            using (SolidBrush lblB = new SolidBrush(_theme.TextMuted))
            {
                g.DrawString("ÖNCELİK", _fontSmallBold, lblB, S(2), S(124));
                g.DrawString("GÜN", _fontSmallBold, lblB, S(2), S(162));
            }

            string[] prios = new string[] { "low", "medium", "high" };
            int px = S(2);
            int py = S(137);
            for (int i = 0; i < prios.Length; i++)
            {
                string p = prios[i];
                bool sel = (item.Priority == p);
                Color pCol = _theme.GetPriorityColor(p);
                string lbl = ThemePalette.GetPriorityLabel(p);
                SizeF sz = g.MeasureString(lbl, _fontMeta);
                Rectangle pr = new Rectangle(px, py, (int)Math.Ceiling(sz.Width) + S(24), S(21));

                Color fill = sel ? UiHelpers.Blend(_theme.CardExpandedBg, pCol, 0.22f) : _theme.InputBg;
                using (SolidBrush sb = new SolidBrush(fill))
                    UiHelpers.FillRoundedRect(g, sb, pr, Sf(6f));
                using (Pen bp = new Pen(sel ? pCol : _theme.CardBorder, 1f))
                    UiHelpers.DrawRoundedRect(g, bp, pr, Sf(6f));

                using (SolidBrush db = new SolidBrush(pCol))
                    g.FillEllipse(db, pr.X + S(7), pr.Y + S(7), S(6), S(6));
                using (SolidBrush tb = new SolidBrush(sel ? _theme.TextPrimary : _theme.TextSecondary))
                    g.DrawString(lbl, _fontMeta, tb, pr.X + S(16), pr.Y + S(3));

                string capturedP = p;
                _editorHits.Add(new HitArea
                {
                    Rect = pr,
                    OnClick = delegate
                    {
                        item.Priority = capturedP;
                        SaveAndNotifyTasks();
                        _inlineEditor.Invalidate();
                        _taskCanvas.Invalidate();
                    }
                });
                px += pr.Width + S(6);
            }

            string[] days = new string[] { "Genel", "Pzt", "Sal", "Çar", "Per", "Cum" };
            int dx = S(2);
            int dy = S(175);
            for (int i = 0; i < days.Length; i++)
            {
                string d = days[i];
                bool sel = (item.DayTag == d);
                SizeF sz = g.MeasureString(d, _fontMeta);
                Rectangle dr = new Rectangle(dx, dy, (int)Math.Ceiling(sz.Width) + S(13), S(20));

                using (SolidBrush sb = new SolidBrush(sel ? _theme.AccentSoft : _theme.InputBg))
                    UiHelpers.FillRoundedRect(g, sb, dr, Sf(5.5f));
                using (Pen bp = new Pen(sel ? _theme.Accent : _theme.CardBorder, 1f))
                    UiHelpers.DrawRoundedRect(g, bp, dr, Sf(5.5f));
                using (SolidBrush tb = new SolidBrush(sel ? _theme.AccentText : _theme.TextSecondary))
                    g.DrawString(d, _fontMeta, tb, dr, centerSf);

                string capturedD = d;
                _editorHits.Add(new HitArea
                {
                    Rect = dr,
                    OnClick = delegate
                    {
                        item.DayTag = capturedD;
                        SaveAndNotifyTasks();
                        _inlineEditor.Invalidate();
                        _taskCanvas.Invalidate();
                    }
                });
                dx += dr.Width + S(4);
            }

            int lfy = S(200);
            using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                g.DrawString(item.CreatedAt ?? "", _fontMeta, tm, S(2), lfy + S(4));

            Rectangle okR = new Rectangle(w - S(62), lfy, S(60), S(22));
            Rectangle delR = new Rectangle(okR.Left - S(48), lfy, S(42), S(22));

            using (SolidBrush delBg = new SolidBrush(_theme.DangerSoft))
                UiHelpers.FillRoundedRect(g, delBg, delR, Sf(6f));
            using (SolidBrush delTxt = new SolidBrush(_theme.Danger))
                g.DrawString("Sil", _fontPill, delTxt, delR, centerSf);

            using (SolidBrush okBg = new SolidBrush(_theme.Accent))
                UiHelpers.FillRoundedRect(g, okBg, okR, Sf(6f));
            using (SolidBrush okTxt = new SolidBrush(Color.White))
                g.DrawString("Tamam", _fontPill, okTxt, okR, centerSf);

            _editorHits.Add(new HitArea
            {
                Rect = delR,
                OnClick = delegate
                {
                    _tasks.Remove(item);
                    _expandedTaskId = null;
                    _inlineEditor.Visible = false;
                    SaveAndNotifyTasks();
                    RebuildTaskLayouts();
                    Invalidate();
                    _taskCanvas.Invalidate();
                }
            });
            _editorHits.Add(new HitArea
            {
                Rect = okR,
                OnClick = delegate
                {
                    _expandedTaskId = null;
                    _inlineEditor.Visible = false;
                    StartAccordionAnimation();
                }
            });
        }

        private void OnInlineEditorMouseMove(object sender, MouseEventArgs e)
        {
            bool hand = false;
            for (int i = 0; i < _editorHits.Count; i++)
            {
                if (_editorHits[i].Rect.Contains(e.Location)) { hand = true; break; }
            }
            _inlineEditor.Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        private void OnInlineEditorMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < _editorHits.Count; i++)
            {
                if (_editorHits[i].Rect.Contains(e.Location))
                {
                    _editorHits[i].OnClick();
                    return;
                }
            }
        }

        // ==================== SEPARATE EDITABLE COMMENT CARDS ====================

        private void OnCommentsPanelPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_theme.CardExpandedBg);
            _commentHits.Clear();

            int panelW = _commentsPanel.Width;
            int panelH = _commentsPanel.Height;
            int cardW = panelW - S(8);
            StringFormat centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            bool editorPlaced = false;
            int y = -_commentScrollOffset;
            int totalH = 0;

            // 1. Inline "Yeni Yorum" box at top when "+" is clicked
            if (_addingNewComment)
            {
                int boxH = S(88);
                Rectangle boxR = new Rectangle(0, y, cardW, boxH);
                using (SolidBrush bg = new SolidBrush(_theme.InputBg))
                    UiHelpers.FillRoundedRect(g, bg, boxR, Sf(8f));
                using (Pen bd = new Pen(_theme.Accent, 1.2f))
                    UiHelpers.DrawRoundedRect(g, bd, boxR, Sf(8f));

                using (SolidBrush lb = new SolidBrush(_theme.AccentText))
                    g.DrawString("Yeni Yorum", _fontSmallBold, lb, boxR.Left + S(8), boxR.Top + S(5));

                if (boxR.Bottom > 0 && boxR.Top < panelH)
                {
                    _commentEditorBox.SetBounds(boxR.Left + S(8), boxR.Top + S(20), Math.Max(S(40), cardW - S(16)), S(38));
                    if (!_commentEditorBox.Visible) _commentEditorBox.Visible = true;
                    editorPlaced = true;
                }

                Rectangle sendR = new Rectangle(boxR.Right - S(62), boxR.Bottom - S(24), S(56), S(19));
                Rectangle cancelR = new Rectangle(sendR.Left - S(48), boxR.Bottom - S(24), S(44), S(19));

                using (SolidBrush cb = new SolidBrush(_theme.PillBg))
                    UiHelpers.FillRoundedRect(g, cb, cancelR, Sf(5f));
                using (SolidBrush ct = new SolidBrush(_theme.TextSecondary))
                    g.DrawString("İptal", _fontMeta, ct, cancelR, centerSf);

                using (SolidBrush sb = new SolidBrush(_postingComment ? _theme.PillBg : _theme.Accent))
                    UiHelpers.FillRoundedRect(g, sb, sendR, Sf(5f));
                using (SolidBrush st = new SolidBrush(Color.White))
                    g.DrawString(_postingComment ? "..." : "Gönder", _fontMetaBold, st, sendR, centerSf);

                _commentHits.Add(new HitArea { Rect = cancelR, OnClick = CancelCommentEditing });
                _commentHits.Add(new HitArea { Rect = sendR, OnClick = SaveActiveCommentEdit });

                y += boxH + S(6);
                totalH += boxH + S(6);
            }

            // 2. Empty / loading state
            if (!_addingNewComment && _activeComments.Count == 0)
            {
                Rectangle emptyR = new Rectangle(0, 0, cardW, S(46));
                using (SolidBrush bg = new SolidBrush(_theme.InputBg))
                    UiHelpers.FillRoundedRect(g, bg, emptyR, Sf(8f));
                using (Pen bd = new Pen(_theme.CardBorder, 1f))
                    UiHelpers.DrawRoundedRect(g, bd, emptyR, Sf(8f));
                using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                    g.DrawString(_loadingComments ? "Yorumlar yükleniyor..." : "Henüz yorum yok. Eklemek için + butonuna tıkla.",
                        _fontMeta, tm, emptyR, centerSf);
                _commentContentHeight = 0;
                if (!editorPlaced && _commentEditorBox.Visible) _commentEditorBox.Visible = false;
                return;
            }

            // 3. Render each comment in its own separate editable card (newest first)
            for (int i = _activeComments.Count - 1; i >= 0; i--)
            {
                JiraCommentItem c = _activeComments[i];
                bool isEditing = (!string.IsNullOrEmpty(_editingCommentId) && _editingCommentId == c.Id);
                bool isHovered = (!isEditing && _hoveredCommentId == c.Id);

                int cardH;
                if (isEditing)
                {
                    cardH = S(92);
                }
                else
                {
                    string bodyStr = string.IsNullOrEmpty(c.Body) ? "(Boş yorum)" : c.Body;
                    SizeF bodySz = g.MeasureString(bodyStr, _fontMeta, Math.Max(S(60), cardW - S(16)));
                    int textH = Math.Min(S(74), Math.Max(S(16), (int)Math.Ceiling(bodySz.Height)));
                    cardH = S(26) + textH + S(6);
                }

                Rectangle cRect = new Rectangle(0, y, cardW, cardH);

                if (cRect.Bottom >= -4 && cRect.Top <= panelH + 4)
                {
                    using (SolidBrush bg = new SolidBrush(_theme.InputBg))
                        UiHelpers.FillRoundedRect(g, bg, cRect, Sf(8f));
                    Color bdCol = isEditing ? _theme.JiraBlue : (isHovered ? _theme.AccentBorder : _theme.CardBorder);
                    using (Pen bd = new Pen(bdCol, isEditing ? 1.2f : 1f))
                        UiHelpers.DrawRoundedRect(g, bd, cRect, Sf(8f));

                    // Author + timestamp header
                    string authorStr = string.IsNullOrEmpty(c.Author) ? "Kullanıcı" : c.Author;
                    SizeF aSz = g.MeasureString(authorStr, _fontMetaBold);
                    using (SolidBrush ab = new SolidBrush(_theme.TextPrimary))
                        g.DrawString(authorStr, _fontMetaBold, ab, cRect.Left + S(8), cRect.Top + S(5));

                    if (!string.IsNullOrEmpty(c.Created))
                    {
                        using (SolidBrush tb = new SolidBrush(_theme.TextMuted))
                            g.DrawString(c.Created, _fontSmallBold, tb, cRect.Left + S(12) + aSz.Width, cRect.Top + S(6));
                    }

                    if (isEditing)
                    {
                        if (cRect.Bottom > 0 && cRect.Top < panelH)
                        {
                            _commentEditorBox.SetBounds(cRect.Left + S(8), cRect.Top + S(22), Math.Max(S(40), cardW - S(16)), S(40));
                            if (!_commentEditorBox.Visible) _commentEditorBox.Visible = true;
                            editorPlaced = true;
                        }

                        Rectangle saveR = new Rectangle(cRect.Right - S(60), cRect.Bottom - S(24), S(54), S(19));
                        Rectangle cancelR = new Rectangle(saveR.Left - S(46), cRect.Bottom - S(24), S(42), S(19));

                        using (SolidBrush cb = new SolidBrush(_theme.PillBg))
                            UiHelpers.FillRoundedRect(g, cb, cancelR, Sf(5f));
                        using (SolidBrush ct = new SolidBrush(_theme.TextSecondary))
                            g.DrawString("İptal", _fontMeta, ct, cancelR, centerSf);

                        using (SolidBrush sb = new SolidBrush(_postingComment ? _theme.PillBg : _theme.JiraBlue))
                            UiHelpers.FillRoundedRect(g, sb, saveR, Sf(5f));
                        using (SolidBrush st = new SolidBrush(Color.White))
                            g.DrawString(_postingComment ? "..." : "Kaydet", _fontMetaBold, st, saveR, centerSf);

                        _commentHits.Add(new HitArea { Rect = cancelR, OnClick = CancelCommentEditing });
                        _commentHits.Add(new HitArea { Rect = saveR, OnClick = SaveActiveCommentEdit });
                    }
                    else
                    {
                        if (isHovered)
                        {
                            using (SolidBrush eb = new SolidBrush(_theme.AccentText))
                                g.DrawString("Düzenle", _fontSmallBold, eb, cRect.Right - S(46), cRect.Top + S(6));
                        }

                        string bodyStr = string.IsNullOrEmpty(c.Body) ? "(Boş yorum)" : c.Body;
                        using (SolidBrush bb = new SolidBrush(_theme.TextSecondary))
                            g.DrawString(bodyStr, _fontMeta, bb, new RectangleF(cRect.Left + S(8), cRect.Top + S(22), cardW - S(16), cardH - S(26)));

                        JiraCommentItem capturedC = c;
                        _commentHits.Add(new HitArea
                        {
                            Key = c.Id,
                            Rect = cRect,
                            OnClick = delegate { StartEditingComment(capturedC); }
                        });
                    }
                }

                y += cardH + S(6);
                totalH += cardH + S(6);
            }

            _commentContentHeight = totalH;
            if (!editorPlaced && _commentEditorBox.Visible)
            {
                _commentEditorBox.Visible = false;
            }

            // Sleek thin scrollbar for comments list
            if (_commentContentHeight > panelH && panelH > S(16))
            {
                int trackH = panelH - S(4);
                int thumbH = Math.Max(S(18), (int)Math.Round(trackH * ((double)panelH / _commentContentHeight)));
                int maxScroll = Math.Max(1, _commentContentHeight - panelH);
                int thumbY = S(2) + (int)Math.Round((trackH - thumbH) * ((double)_commentScrollOffset / maxScroll));
                Rectangle thumbR = new Rectangle(panelW - S(5), thumbY, S(4), thumbH);
                using (SolidBrush sb = new SolidBrush(_theme.ScrollThumb))
                    UiHelpers.FillRoundedRect(g, sb, thumbR, Sf(2f));
            }
        }

        private void OnCommentsPanelMouseWheel(object sender, MouseEventArgs e)
        {
            ScrollCommentsByDelta(e.Delta);
            HandledMouseEventArgs he = e as HandledMouseEventArgs;
            if (he != null) he.Handled = true;
        }

        private void OnCommentsPanelMouseMove(object sender, MouseEventArgs e)
        {
            string hoverId = null;
            bool hand = false;
            for (int i = 0; i < _commentHits.Count; i++)
            {
                if (_commentHits[i].Rect.Contains(e.Location))
                {
                    hand = true;
                    hoverId = _commentHits[i].Key;
                    break;
                }
            }
            _commentsPanel.Cursor = hand ? Cursors.Hand : Cursors.Default;
            if (hoverId != _hoveredCommentId)
            {
                _hoveredCommentId = hoverId;
                _commentsPanel.Invalidate();
            }
        }

        private void OnCommentsPanelMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < _commentHits.Count; i++)
            {
                if (_commentHits[i].Rect.Contains(e.Location))
                {
                    _commentHits[i].OnClick();
                    return;
                }
            }
        }

        // ==================== SETTINGS CANVAS (GENEL + JIRA) ====================

        private void OnSettingsCanvasPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_theme.PanelBg);
            _settingsHits.Clear();

            int x = S(16);
            int w = _settingsCanvas.Width - S(32);
            int y = S(4);
            StringFormat centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            // Top row: Back + Genel tab + Jira tab
            Rectangle backR = new Rectangle(x, y, S(94), S(28));
            using (SolidBrush sb = new SolidBrush(_theme.PillBg))
                UiHelpers.FillRoundedRect(g, sb, backR, Sf(8f));
            using (SolidBrush tb = new SolidBrush(_theme.TextPrimary))
                g.DrawString("← Görevler", _fontBtn, tb, backR, centerSf);
            _settingsHits.Add(new HitArea
            {
                Rect = backR,
                OnClick = delegate { _isSettingsView = false; SwitchViewVisibility(); }
            });

            Rectangle tabGenR = new Rectangle(backR.Right + S(10), y, S(76), S(28));
            Rectangle tabJiraR = new Rectangle(tabGenR.Right + S(6), y, S(124), S(28));

            DrawSettingsTab(g, tabGenR, "Genel", _settingsTab == 0, false, delegate
            {
                _settingsTab = 0;
                UpdateJiraInputsVisibility();
                _settingsCanvas.Invalidate();
            });
            DrawSettingsTab(g, tabJiraR, "Jira Bağlantısı", _settingsTab == 1, true, delegate
            {
                _settingsTab = 1;
                UpdateJiraInputsVisibility();
                _settingsCanvas.Invalidate();
            });

            y += S(38);

            if (_settingsTab == 0)
            {
                DrawGeneralSettingsTab(g, x, y, w);
            }
            else
            {
                DrawJiraSettingsTab(g, x, y, w);
            }
        }

        private void DrawSettingsTab(Graphics g, Rectangle r, string label, bool active, bool isJira, Action onClick)
        {
            Color bg = active ? (isJira ? _theme.JiraSoft : _theme.AccentSoft) : Color.Transparent;
            Color bd = active ? (isJira ? _theme.JiraBlue : _theme.AccentBorder) : _theme.Divider;
            Color fg = active ? (isJira ? _theme.JiraBlue : _theme.AccentText) : _theme.TextSecondary;

            if (active)
            {
                using (SolidBrush sb = new SolidBrush(bg))
                    UiHelpers.FillRoundedRect(g, sb, r, Sf(8f));
            }
            using (Pen bp = new Pen(bd, 1f))
                UiHelpers.DrawRoundedRect(g, bp, r, Sf(8f));
            using (SolidBrush tb = new SolidBrush(fg))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(label, _fontBtn, tb, r, sf);
            }
            _settingsHits.Add(new HitArea { Rect = r, OnClick = onClick });
        }

        private void DrawGeneralSettingsTab(Graphics g, int x, int y, int w)
        {
            int rowH = S(50);
            Rectangle card1 = new Rectangle(x, y, w, rowH * 4);
            using (SolidBrush cb = new SolidBrush(_theme.CardBg))
                UiHelpers.FillRoundedRect(g, cb, card1, Sf(13f));
            using (Pen bp = new Pen(_theme.CardBorder, 1f))
                UiHelpers.DrawRoundedRect(g, bp, card1, Sf(13f));

            bool autoStart = StartupService.IsAutoStartEnabled();
            DrawSettingsToggleRow(g, x, y, w, rowH, "Windows ile otomatik başlat",
                "PC açıldığında sağ üst simge otomatik gelir", autoStart, true, delegate
                {
                    StartupService.SetAutoStart(!autoStart);
                    _settingsCanvas.Invalidate();
                });

            DrawSettingsToggleRow(g, x, y + rowH, w, rowH, "Koyu tema",
                "Koyu ve açık Windows 11 görünümü", _settings.DarkTheme, true, delegate
                {
                    _settings.DarkTheme = !_settings.DarkTheme;
                    _storage.SaveSettings(_settings);
                    ApplyTheme();
                    if (SettingsChanged != null) SettingsChanged();
                });

            DrawSettingsToggleRow(g, x, y + rowH * 2, w, rowH, "Beklemede simgeyi soluklaştır",
                "Çalışırken dikkat dağıtmaz, üzerine gelince netleşir", _settings.DimWhenIdle, true, delegate
                {
                    _settings.DimWhenIdle = !_settings.DimWhenIdle;
                    _storage.SaveSettings(_settings);
                    if (SettingsChanged != null) SettingsChanged();
                    _settingsCanvas.Invalidate();
                });

            DrawSettingsToggleRow(g, x, y + rowH * 3, w, rowH, "Jira bildirim uyarısı (popup)",
                "Yorum veya kolon değişiminde sağ alttan uyar", _settings.JiraPopupAlerts, false, delegate
                {
                    _settings.JiraPopupAlerts = !_settings.JiraPopupAlerts;
                    _storage.SaveSettings(_settings);
                    _settingsCanvas.Invalidate();
                });

            y += card1.Height + S(10);

            int actRowH = S(48);
            Rectangle card2 = new Rectangle(x, y, w, actRowH * 3);
            using (SolidBrush cb = new SolidBrush(_theme.CardBg))
                UiHelpers.FillRoundedRect(g, cb, card2, Sf(13f));
            using (Pen bp = new Pen(_theme.CardBorder, 1f))
                UiHelpers.DrawRoundedRect(g, bp, card2, Sf(13f));

            DrawSettingsActionRow(g, x, y, w, actRowH, "Simgeyi başlangıç konumuna al",
                "Sağ üstün biraz altına geri hizalar", "Sıfırla", true, delegate
                {
                    if (ResetPositionRequested != null) ResetPositionRequested();
                });

            DrawSettingsActionRow(g, x, y + actRowH, w, actRowH, "Tamamlanan lokal görevleri temizle",
                "Yeni haftaya temiz bir sayfa ile başla", "Temizle", true, delegate
                {
                    _tasks.RemoveAll(delegate(TaskItem t) { return !t.IsJira && t.IsCompleted; });
                    _expandedTaskId = null;
                    _inlineEditor.Visible = false;
                    SaveAndNotifyTasks();
                    RebuildTaskLayouts();
                    _isSettingsView = false;
                    SwitchViewVisibility();
                });

            DrawSettingsActionRow(g, x, y + actRowH * 2, w, actRowH, "Veri klasörünü aç",
                "Görevlerin saklandığı JSON dosyalarını gör", "Aç", false, delegate
                {
                    try { Process.Start("explorer.exe", _storage.DataDirectory); } catch { }
                });

            y += card2.Height + S(14);

            Rectangle exitR = new Rectangle(x, y, w, S(38));
            using (SolidBrush eb = new SolidBrush(_theme.DangerSoft))
                UiHelpers.FillRoundedRect(g, eb, exitR, Sf(11f));
            using (Pen ep = new Pen(Color.FromArgb(110, _theme.Danger), 1f))
                UiHelpers.DrawRoundedRect(g, ep, exitR, Sf(11f));
            using (SolidBrush et = new SolidBrush(_theme.Danger))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("Uygulamadan Çık", _fontBtn, et, exitR, sf);
            }
            _settingsHits.Add(new HitArea
            {
                Rect = exitR,
                OnClick = delegate { if (ExitRequested != null) ExitRequested(); }
            });
        }

        private void DrawJiraSettingsTab(Graphics g, int x, int y, int w)
        {
            StringFormat centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            // Top card: Enable toggle + Cloud/Server selector
            Rectangle topCard = new Rectangle(x, y, w, S(94));
            using (SolidBrush cb = new SolidBrush(_theme.CardBg))
                UiHelpers.FillRoundedRect(g, cb, topCard, Sf(13f));
            using (Pen bp = new Pen(_theme.CardBorder, 1f))
                UiHelpers.DrawRoundedRect(g, bp, topCard, Sf(13f));

            DrawSettingsToggleRow(g, x, y, w, S(50), "Jira bağlantısını etkinleştir",
                "Görevleri çek, düzenle ve Jira'da yeni görev aç", _settings.JiraEnabled, true, delegate
                {
                    _settings.JiraEnabled = !_settings.JiraEnabled;
                    _storage.SaveSettings(_settings);
                    if (SettingsChanged != null) SettingsChanged();
                    _settingsCanvas.Invalidate();
                });

            bool isCloud = (_settings.JiraMode ?? "cloud").Equals("cloud", StringComparison.OrdinalIgnoreCase);
            int modeY = y + S(58);
            int halfW = (w - S(34)) / 2;
            Rectangle cloudR = new Rectangle(x + S(14), modeY, halfW, S(26));
            Rectangle serverR = new Rectangle(cloudR.Right + S(6), modeY, halfW, S(26));

            DrawModePill(g, cloudR, "Jira Cloud (.atlassian)", isCloud, delegate
            {
                _settings.JiraMode = "cloud";
                _settingsCanvas.Invalidate();
            });
            DrawModePill(g, serverR, "Server / Data Center", !isCloud, delegate
            {
                _settings.JiraMode = "server";
                _settingsCanvas.Invalidate();
            });

            // Form fields card
            Rectangle formCard = new Rectangle(x, S(142), w, S(202));
            using (SolidBrush cb = new SolidBrush(_theme.CardBg))
                UiHelpers.FillRoundedRect(g, cb, formCard, Sf(13f));
            using (Pen bp = new Pen(_theme.CardBorder, 1f))
                UiHelpers.DrawRoundedRect(g, bp, formCard, Sf(13f));

            int fx = x + S(14);
            int fw = w - S(28);
            DrawInputChrome(g, fx, S(148), fw, "JIRA URL", S(162));
            DrawInputChrome(g, fx, S(196), fw, "E-POSTA / KULLANICI ADI", S(210));
            DrawInputChrome(g, fx, S(244), fw, "API TOKEN / PAT (DPAPI ŞİFRELİ)", S(258));

            int fHalfW = (w - S(36)) / 2;
            DrawInputChrome(g, fx, S(292), fHalfW, "PROJE KODU (OTOMATİK)", S(306));
            DrawInputChrome(g, fx + fHalfW + S(8), S(292), fHalfW, "GÖREV TİPİ", S(306));

            // Action buttons: Test & Save+Sync
            int btnY = S(356);
            int btnHalfW = (w - S(8)) / 2;
            Rectangle testR = new Rectangle(x, btnY, btnHalfW, S(34));
            Rectangle saveR = new Rectangle(testR.Right + S(8), btnY, btnHalfW, S(34));

            using (SolidBrush tb = new SolidBrush(_theme.PillBg))
                UiHelpers.FillRoundedRect(g, tb, testR, Sf(10f));
            using (SolidBrush tt = new SolidBrush(_theme.TextPrimary))
                g.DrawString(_jiraTesting ? "Test ediliyor..." : "Bağlantıyı Test Et", _fontBtn, tt, testR, centerSf);

            using (SolidBrush sb = new SolidBrush(_theme.JiraBlue))
                UiHelpers.FillRoundedRect(g, sb, saveR, Sf(10f));
            using (SolidBrush st = new SolidBrush(Color.White))
                g.DrawString("Kaydet & Eşitle", _fontBtn, st, saveR, centerSf);

            _settingsHits.Add(new HitArea
            {
                Rect = testR,
                OnClick = delegate { if (!_jiraTesting) TestJiraConnectionAsync(); }
            });
            _settingsHits.Add(new HitArea
            {
                Rect = saveR,
                OnClick = delegate
                {
                    _settings.JiraEnabled = true;
                    SaveJiraInputsToSettings();
                    if (SettingsChanged != null) SettingsChanged();
                    _isSettingsView = false;
                    SwitchViewVisibility();
                    SyncJiraAsync(false);
                }
            });

            // Test result / Security info line
            int infoY = S(400);
            if (!string.IsNullOrEmpty(_jiraTestResult))
            {
                Rectangle resR = new Rectangle(x, infoY, w, S(38));
                using (SolidBrush rb = new SolidBrush(_jiraTestError ? _theme.DangerSoft : _theme.JiraSoft))
                    UiHelpers.FillRoundedRect(g, rb, resR, Sf(9f));
                using (SolidBrush rt = new SolidBrush(_jiraTestError ? _theme.Danger : _theme.Success))
                    g.DrawString(_jiraTestResult, _fontMeta, rt, new RectangleF(resR.X + S(10), resR.Y + S(6), resR.Width - S(20), S(28)));
            }
            else
            {
                using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                {
                    g.DrawString("Token Windows DPAPI ile şifrelenir; sadece bu oturumda çözülür.\nCloud: id.atlassian.com > Security > API Tokens",
                        _fontMeta, tm, new RectangleF(x + S(2), infoY, w - S(4), S(36)));
                }
            }
        }

        private void DrawModePill(Graphics g, Rectangle r, string label, bool selected, Action onClick)
        {
            using (SolidBrush sb = new SolidBrush(selected ? _theme.JiraSoft : _theme.InputBg))
                UiHelpers.FillRoundedRect(g, sb, r, Sf(7f));
            using (Pen bp = new Pen(selected ? _theme.JiraBlue : _theme.CardBorder, 1f))
                UiHelpers.DrawRoundedRect(g, bp, r, Sf(7f));
            using (SolidBrush tb = new SolidBrush(selected ? _theme.JiraBlue : _theme.TextSecondary))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(label, _fontMetaBold, tb, r, sf);
            }
            _settingsHits.Add(new HitArea { Rect = r, OnClick = onClick });
        }

        private void DrawInputChrome(Graphics g, int x, int labelY, int w, string label, int boxY)
        {
            using (SolidBrush lb = new SolidBrush(_theme.TextMuted))
                g.DrawString(label, _fontSmallBold, lb, x, labelY);
            Rectangle boxR = new Rectangle(x, boxY, w, S(26));
            using (SolidBrush bg = new SolidBrush(_theme.InputBg))
                UiHelpers.FillRoundedRect(g, bg, boxR, Sf(7f));
            using (Pen bd = new Pen(_theme.InputBorder, 1f))
                UiHelpers.DrawRoundedRect(g, bd, boxR, Sf(7f));
        }

        private void DrawSettingsToggleRow(Graphics g, int x, int y, int w, int h, string title, string desc, bool val, bool drawDivider, Action onToggle)
        {
            using (SolidBrush tp = new SolidBrush(_theme.TextPrimary))
                g.DrawString(title, _fontCardTitle, tp, x + S(14), y + S(9));
            using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                g.DrawString(desc, _fontMeta, tm, x + S(14), y + S(28));

            Rectangle toggleR = new Rectangle(x + w - S(54), y + (h - S(22)) / 2, S(40), S(22));
            UiHelpers.DrawToggleSwitch(g, toggleR, val, _theme);

            if (drawDivider)
            {
                using (Pen dp = new Pen(_theme.Divider, 1f))
                    g.DrawLine(dp, x + S(14), y + h - 1, x + w - S(14), y + h - 1);
            }

            _settingsHits.Add(new HitArea { Rect = new Rectangle(x, y, w, h), OnClick = onToggle });
        }

        private void DrawSettingsActionRow(Graphics g, int x, int y, int w, int h, string title, string desc, string btnText, bool drawDivider, Action onClick)
        {
            using (SolidBrush tp = new SolidBrush(_theme.TextPrimary))
                g.DrawString(title, _fontCardTitle, tp, x + S(14), y + S(9));
            using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                g.DrawString(desc, _fontMeta, tm, x + S(14), y + S(28));

            Rectangle btnR = new Rectangle(x + w - S(76), y + (h - S(26)) / 2, S(62), S(26));
            using (SolidBrush sb = new SolidBrush(_theme.PillBg))
                UiHelpers.FillRoundedRect(g, sb, btnR, Sf(7f));
            using (SolidBrush tb = new SolidBrush(_theme.TextPrimary))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(btnText, _fontPill, tb, btnR, sf);
            }

            if (drawDivider)
            {
                using (Pen dp = new Pen(_theme.Divider, 1f))
                    g.DrawLine(dp, x + S(14), y + h - 1, x + w - S(14), y + h - 1);
            }

            _settingsHits.Add(new HitArea { Rect = btnR, OnClick = onClick });
        }

        private void OnSettingsCanvasMouseMove(object sender, MouseEventArgs e)
        {
            bool hand = false;
            for (int i = 0; i < _settingsHits.Count; i++)
            {
                if (_settingsHits[i].Rect.Contains(e.Location)) { hand = true; break; }
            }
            _settingsCanvas.Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        private void OnSettingsCanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < _settingsHits.Count; i++)
            {
                if (_settingsHits[i].Rect.Contains(e.Location))
                {
                    _settingsHits[i].OnClick();
                    return;
                }
            }
        }

        // ==================== NOTIFICATIONS INBOX CANVAS ====================

        private void OnNotificationsCanvasPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_theme.PanelBg);
            _notifHits.Clear();

            int x = S(16);
            int w = _notificationsCanvas.Width - S(32);
            StringFormat centerSf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            // Top action bar (pinned at top of notifications canvas)
            int barY = S(4);
            Rectangle backR = new Rectangle(x, barY, S(92), S(27));
            using (SolidBrush sb = new SolidBrush(_theme.PillBg))
                UiHelpers.FillRoundedRect(g, sb, backR, Sf(8f));
            using (SolidBrush tb = new SolidBrush(_theme.TextPrimary))
                g.DrawString("← Görevler", _fontBtn, tb, backR, centerSf);
            _notifHits.Add(new HitArea
            {
                Rect = backR,
                OnClick = delegate
                {
                    _isNotificationsView = false;
                    SwitchViewVisibility();
                }
            });

            if (_notifications.Count > 0)
            {
                Rectangle clearR = new Rectangle(x + w - S(64), barY, S(64), S(27));
                Rectangle readAllR = new Rectangle(clearR.Left - S(6) - S(94), barY, S(94), S(27));

                using (SolidBrush rb = new SolidBrush(_theme.AccentSoft))
                    UiHelpers.FillRoundedRect(g, rb, readAllR, Sf(8f));
                using (SolidBrush rt = new SolidBrush(_theme.AccentText))
                    g.DrawString("Tümünü Oku", _fontMetaBold, rt, readAllR, centerSf);

                using (SolidBrush cb = new SolidBrush(_theme.PillBg))
                    UiHelpers.FillRoundedRect(g, cb, clearR, Sf(8f));
                using (SolidBrush ct = new SolidBrush(_theme.TextSecondary))
                    g.DrawString("Temizle", _fontMetaBold, ct, clearR, centerSf);

                _notifHits.Add(new HitArea
                {
                    Rect = readAllR,
                    OnClick = delegate
                    {
                        for (int i = 0; i < _notifications.Count; i++) _notifications[i].IsRead = true;
                        _storage.SaveNotifications(_notifications);
                        if (NotificationsChanged != null) NotificationsChanged();
                        Invalidate();
                        _notificationsCanvas.Invalidate();
                    }
                });
                _notifHits.Add(new HitArea
                {
                    Rect = clearR,
                    OnClick = delegate
                    {
                        _notifications.Clear();
                        _notifScrollOffset = 0;
                        _storage.SaveNotifications(_notifications);
                        if (NotificationsChanged != null) NotificationsChanged();
                        Invalidate();
                        _notificationsCanvas.Invalidate();
                    }
                });
            }

            int listTop = S(40);
            if (_notifications.Count == 0)
            {
                Rectangle emptyR = new Rectangle(x, listTop + S(12), w, S(116));
                using (SolidBrush cb = new SolidBrush(_theme.CardBg))
                    UiHelpers.FillRoundedRect(g, cb, emptyR, Sf(13f));
                using (Pen bp = new Pen(_theme.CardBorder, 1f))
                    UiHelpers.DrawRoundedRect(g, bp, emptyR, Sf(13f));

                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center };
                using (SolidBrush tp = new SolidBrush(_theme.TextPrimary))
                    g.DrawString("Henüz Jira bildirimi yok", _fontCardTitle, tp, new RectangleF(emptyR.X, emptyR.Y + S(24), emptyR.Width, S(24)), sf);
                using (SolidBrush tm = new SolidBrush(_theme.TextMuted))
                    g.DrawString("Birisi görevine yorum yazdığında, kolon\ndeğiştirdiğinde veya yeni görev atandığında\nburada anında görünecek.", _fontSub, tm,
                        new RectangleF(emptyR.X + S(12), emptyR.Y + S(50), emptyR.Width - S(24), S(52)), sf);
                _notifContentHeight = 0;
                return;
            }

            // Clip scrollable list area below top action bar
            Region oldClip = g.Clip;
            g.SetClip(new Rectangle(0, listTop, _notificationsCanvas.Width, _notificationsCanvas.Height - listTop));

            int y = listTop - _notifScrollOffset;
            int totalH = 0;

            for (int i = 0; i < _notifications.Count; i++)
            {
                JiraNotification n = _notifications[i];
                SizeF msgSz = g.MeasureString(n.Message ?? "", _fontSub, w - S(24));
                int cardH = Math.Max(S(78), S(54) + (int)Math.Ceiling(msgSz.Height));
                Rectangle cardR = new Rectangle(x, y, w, cardH);

                if (cardR.Bottom >= listTop - 10 && cardR.Top <= _notificationsCanvas.Height + 10)
                {
                    Color cardBg = n.IsRead ? _theme.CardBg : _theme.CardExpandedBg;
                    Color cardBd = n.IsRead ? _theme.CardBorder : _theme.AccentBorder;

                    using (SolidBrush cb = new SolidBrush(cardBg))
                        UiHelpers.FillRoundedRect(g, cb, cardR, Sf(12f));
                    using (Pen bp = new Pen(cardBd, 1f))
                        UiHelpers.DrawRoundedRect(g, bp, cardR, Sf(12f));

                    int rx = cardR.Left + S(12);
                    int ry = cardR.Top + S(10);

                    // Unread indicator dot
                    if (!n.IsRead)
                    {
                        using (SolidBrush ub = new SolidBrush(_theme.Danger))
                            g.FillEllipse(ub, rx, ry + S(4), S(7), S(7));
                        rx += S(12);
                    }

                    // Type pill (Yorum / Kolon / Yeni Görev)
                    string typeLabel = n.Type == "comment" ? "Yorum" : (n.Type == "assigned" ? "Yeni" : "Kolon");
                    Color typeColor = n.Type == "comment" ? _theme.Accent : (n.Type == "assigned" ? _theme.Success : _theme.Warning);
                    SizeF tSz = g.MeasureString(typeLabel, _fontMetaBold);
                    Rectangle typeR = new Rectangle(rx, ry, (int)Math.Ceiling(tSz.Width) + S(10), S(16));
                    using (SolidBrush tb = new SolidBrush(UiHelpers.Blend(cardBg, typeColor, 0.22f)))
                        UiHelpers.FillRoundedRect(g, tb, typeR, Sf(4f));
                    using (SolidBrush tt = new SolidBrush(typeColor))
                        g.DrawString(typeLabel, _fontMetaBold, tt, typeR, centerSf);
                    rx += typeR.Width + S(6);

                    // Jira key pill
                    if (!string.IsNullOrEmpty(n.JiraKey))
                    {
                        SizeF kSz = g.MeasureString(n.JiraKey, _fontMetaBold);
                        Rectangle keyR = new Rectangle(rx, ry, (int)Math.Ceiling(kSz.Width) + S(10), S(16));
                        using (SolidBrush jb = new SolidBrush(_theme.JiraSoft))
                            UiHelpers.FillRoundedRect(g, jb, keyR, Sf(4f));
                        using (SolidBrush jt = new SolidBrush(_theme.JiraBlue))
                            g.DrawString(n.JiraKey, _fontMetaBold, jt, keyR, centerSf);
                    }

                    // Timestamp on right
                    string ts = n.Timestamp ?? "";
                    SizeF tsSz = g.MeasureString(ts, _fontMeta);
                    using (SolidBrush tmb = new SolidBrush(_theme.TextMuted))
                        g.DrawString(ts, _fontMeta, tmb, cardR.Right - S(10) - tsSz.Width, ry + S(1));

                    // Title
                    using (SolidBrush titleB = new SolidBrush(_theme.TextPrimary))
                        g.DrawString(n.Title ?? "", _fontCardTitle, titleB, new RectangleF(cardR.Left + S(12), ry + S(21), w - S(24), S(19)));

                    // Message preview
                    using (SolidBrush msgB = new SolidBrush(_theme.TextSecondary))
                        g.DrawString(n.Message ?? "", _fontSub, msgB, new RectangleF(cardR.Left + S(12), ry + S(41), w - S(24), cardH - S(50)));

                    // Clickable card opens the related Jira task inside TaskDock (or in browser if archived)
                    JiraNotification captured = n;
                    Rectangle visibleHit = Rectangle.Intersect(cardR, new Rectangle(0, listTop, _notificationsCanvas.Width, _notificationsCanvas.Height - listTop));
                    if (visibleHit.Height > 4)
                    {
                        _notifHits.Add(new HitArea
                        {
                            Rect = visibleHit,
                            OnClick = delegate { OpenNotificationTarget(captured); }
                        });
                    }
                }

                y += cardH + S(8);
                totalH += cardH + S(8);
            }

            _notifContentHeight = totalH + S(8);
            g.Clip = oldClip;

            // Scrollbar for notifications
            int viewH = _notificationsCanvas.Height - listTop;
            if (_notifContentHeight > viewH && viewH > S(20))
            {
                int trackH = viewH - S(8);
                int thumbH = Math.Max(S(26), (int)Math.Round(trackH * ((double)viewH / _notifContentHeight)));
                int maxScroll = Math.Max(1, _notifContentHeight - viewH);
                int thumbY = listTop + S(4) + (int)Math.Round((trackH - thumbH) * ((double)_notifScrollOffset / maxScroll));
                Rectangle thumbR = new Rectangle(_notificationsCanvas.Width - S(9), thumbY, S(5), thumbH);
                using (SolidBrush sb = new SolidBrush(_theme.ScrollThumb))
                    UiHelpers.FillRoundedRect(g, sb, thumbR, Sf(2.5f));
            }
        }

        private void OpenNotificationTarget(JiraNotification n)
        {
            if (n == null) return;
            if (!n.IsRead)
            {
                n.IsRead = true;
                _storage.SaveNotifications(_notifications);
                if (NotificationsChanged != null) NotificationsChanged();
            }

            // Locate matching task in list, expand its section and card
            TaskItem match = null;
            for (int i = 0; i < _tasks.Count; i++)
            {
                if (_tasks[i].IsJira && string.Equals(_tasks[i].JiraKey, n.JiraKey, StringComparison.OrdinalIgnoreCase))
                {
                    match = _tasks[i];
                    break;
                }
            }

            if (match != null)
            {
                string col = NormalizeJiraColumn(match);
                if (_collapsedSections.Contains(col))
                {
                    _collapsedSections.Remove(col);
                    SaveCollapsedSectionsToSettings();
                }
                _activeFilter = "jira";
                _expandedTaskId = match.Id;
                _expandProgress[match.Id] = 1f;
                LoadItemIntoEditor(match);
                _isNotificationsView = false;
                SwitchViewVisibility();
                RebuildTaskLayouts();

                // Scroll target card into view
                for (int i = 0; i < _cardLayouts.Count; i++)
                {
                    if (_cardLayouts[i].Item.Id == match.Id)
                    {
                        _scrollOffset = Math.Max(0, _cardLayouts[i].CardRect.Top - S(36));
                        int maxScroll = Math.Max(0, _contentHeight - _taskCanvas.Height);
                        if (_scrollOffset > maxScroll) _scrollOffset = maxScroll;
                        PositionInlineEditor();
                        break;
                    }
                }
                _taskCanvas.Invalidate();
            }
            else if (!string.IsNullOrEmpty(n.JiraUrl))
            {
                try { Process.Start(n.JiraUrl); } catch { }
                Invalidate();
                _notificationsCanvas.Invalidate();
            }
        }

        private void OnNotificationsCanvasMouseWheel(object sender, MouseEventArgs e)
        {
            int viewH = _notificationsCanvas.Height - S(40);
            if (_notifContentHeight <= viewH) return;
            _notifScrollOffset -= (int)Math.Round(e.Delta * 0.35);
            int maxScroll = Math.Max(0, _notifContentHeight - viewH);
            if (_notifScrollOffset < 0) _notifScrollOffset = 0;
            if (_notifScrollOffset > maxScroll) _notifScrollOffset = maxScroll;
            _notificationsCanvas.Invalidate();
        }

        private void OnNotificationsCanvasMouseMove(object sender, MouseEventArgs e)
        {
            bool hand = false;
            for (int i = 0; i < _notifHits.Count; i++)
            {
                if (_notifHits[i].Rect.Contains(e.Location)) { hand = true; break; }
            }
            _notificationsCanvas.Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        private void OnNotificationsCanvasMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            for (int i = 0; i < _notifHits.Count; i++)
            {
                if (_notifHits[i].Rect.Contains(e.Location))
                {
                    _notifHits[i].OnClick();
                    return;
                }
            }
        }

        private void SaveAndNotifyTasks()
        {
            _storage.SaveTasks(_tasks);
            Invalidate(new Rectangle(0, 0, Width, S(74)));
            if (TasksChanged != null) TasksChanged();
        }
    }
}
