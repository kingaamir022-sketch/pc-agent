using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// v0.2.0 redesign: dark sidebar navigation + light card content, status
/// chips, original logo, big STOP always visible in the sidebar.
/// Beginner-friendly Roman Urdu, tray icon, Ctrl+Alt+Shift+S hotkey.
/// Closing the window minimizes to tray. Every control from v0.1.x is
/// kept and wired exactly as before — only the layout/design changed.
/// </summary>
public sealed partial class MainForm : Form
{
    private readonly AgentHost _host;
    private readonly StartupTiming? _timing;
    private bool _settingsBuilt;
    private readonly NotifyIcon? _tray;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private bool _exiting;
    private UpdateCheckResult? _lastUpdate;
    private bool _updateCheckRunning;
    private bool _updateRetryScheduled;
    private int _updateBackgroundRetries;

    private readonly Dictionary<string, Panel> _sections = new();
    private readonly Dictionary<string, NavButton> _nav = new();
    private readonly Label _sectionTitle = new();
    private readonly Label _sectionSubtitle = new();
    private readonly ChipLabel _chipPair = new();
    private readonly ChipLabel _chipRelay = new();
    private readonly ChipLabel _chipLogin = new();
    private readonly ChipLabel _chipStop = new();
    private readonly WrapLabel _statusLabel = new("", 11f);
    private readonly WrapLabel _homeSummary = new("", 11.5f);
    private readonly WrapLabel _pairingLabel = new("", 11f);
    private readonly TextBox _relayCodeBox = new();
    private readonly Label _directCodeLabel = new();
    private readonly RoundedButton _stopButton = new();
    private readonly RoundedButton _reenableButton = new();
    private readonly TextBox _logBox = new();
    private readonly ToggleSwitch _startWithWindows = new();
    // v0.7.1 floating assistant: gol button + chhoti chat panel.
    private readonly ToggleSwitch _floatingAssistant = new();
    // v0.7.6 live health best design (Home): har cheez ka apna
    // gol card + band ki hui cheezon ki saaf rows.
    private readonly LiveMetricCard _liveCpu = new()
    { IconKind = "cpu", MetricLabel = "CPU" };
    private readonly LiveMetricCard _liveRam = new()
    { IconKind = "ram", MetricLabel = "RAM" };
    private readonly LiveMetricCard _liveDisk = new()
    { IconKind = "disk", MetricLabel = "Disk" };
    private readonly LiveMetricCard _liveGpu = new()
    { IconKind = "gpu", MetricLabel = "GPU" };
    private readonly LiveMetricCard _liveTemp = new()
    { IconKind = "temp", MetricLabel = "Temp" };
    private readonly WrapLabel _editingModeLabel = new("", 11f);
    private readonly FlowLayoutPanel _closedAppsHost = new()
    {
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Theme.CardBg, Dock = DockStyle.Top,
    };
    private string _closedAppsSignature = "\0";
    private readonly ToggleSwitch _editingMode = new();
    private readonly NumericUpDown _editingThreshold = new();
    private readonly TextBox _editingSafeApps = new();
    private FloatingAssistantForm? _floating;
    private StatusPillForm? _statusPill;
    private DateTime _lastUiRecover = DateTime.MinValue;
    private readonly ComboBox _permissionMode = new();
    // v0.13.0 CPU/GPU/Auto pasand card.
    private readonly WrapLabel _gpuNoteLabel = new("", 11f);
    private RoundedButton? _gpuModeCpu, _gpuModeGpu, _gpuModeAuto;
    private RoundedButton? _capcutGpuBtn;
    private readonly TextBox _relayUrlBox = new();
    private readonly Panel _updateBanner = new();
    private readonly WrapLabel _updateLabel = new("", 11.5f, bold: true);
    private RoundedButton? _updateNowButton;
    private readonly WrapLabel _securityStatusLabel = new("Firewall/Defender: check nahi hua", 11f);
    private readonly ListBox _securityList = new();
    private readonly TextBox _checklistBox = new();
    // Login page controls (Gmail+password, sirf is PC par app UI mein)
    private readonly WrapLabel _loginStatusLabel = new("", 11f);
    private readonly TextBox _setupEmailBox = new();
    private readonly TextBox _setupPwBox = new();
    private readonly TextBox _setupConfirmBox = new();
    private readonly TextBox _loginEmailBox = new();
    private readonly TextBox _loginPwBox = new();
    private readonly WrapLabel _lockoutLabel = new("", 11f, bold: true);
    private readonly WrapLabel _loginStateLabel = new("", 11.5f);
    private readonly TextBox _curPwBox = new();
    private readonly TextBox _newPwBox = new();
    private readonly TextBox _newConfirmBox = new();
    private readonly CheckBox _resetConfirm = new();
    private Control? _setupCard;
    private Control? _loginCard;
    private Control? _loggedInCard;
    private Control? _changePwCard;
    private Control? _resetCard;
    private RoundedButton? _loginButton;
    private RoundedButton? _resetButton;
    private Control? _loginBannerCard;
    private readonly ListBox _pausedTasksList = new();
    private readonly ListBox _workspacesList = new();
    private readonly TextBox _workspaceNameBox = new();
    private readonly ListBox _connectorsList = new();
    // Connectors page (v0.6.7): har catalog card ki halat label
    private readonly Dictionary<string, WrapLabel> _connectorStatus =
        new();
    // v0.7.2 channel-wise connectors: channel naam likh kar banao,
    // chuno, edit/delete — har channel ke connectors alag.
    private readonly ComboBox _channelCombo = new();
    private readonly TextBox _channelNameBox = new();
    private readonly WrapLabel _channelStateLabel = new("", 11f,
        bold: true);
    // v0.7.3: channel search + har channel ka card (avatar,
    // counts, aakhri kaam) + Home par maujooda channel.
    private readonly TextBox _channelSearchBox = new();
    private readonly TableLayoutPanel _channelCardsHost = new()
    {
        ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Theme.CardBg,
    };
    private string _channelCardsSignature = "";
    private List<ChannelRecord> _visibleChannels = new();
    private readonly ChannelAvatar _homeChannelAvatar = new();
    private readonly WrapLabel _homeChannelLabel = new("", 13f,
        bold: true);
    private readonly WrapLabel _homeChannelCounts = new("", 10.5f,
        muted: true);
    private readonly ComboBox _homeChannelCombo = new();
    private readonly WrapLabel _calendarLabel = new("", 11f);
    // v0.7.3 har channel ki apni voice select.
    private readonly ComboBox _channelVoiceCombo = new();
    private readonly TextBox _channelVoiceNameBox = new();
    private readonly WrapLabel _channelVoiceLabel = new("", 11f,
        bold: true);
    // v0.7.4 direct voice: script box + hisso ki halat.
    private readonly TextBox _voiceScriptBox = new();
    private readonly WrapLabel _voiceScriptLabel = new("", 10.5f,
        muted: true);
    private int _voiceChunkIndex;
    private string _voiceScriptHash = "";
    private readonly Dictionary<string, TextBox> _connectorAccount =
        new();
    private bool _syncingChannels;
    private readonly WrapLabel _connectorPageStatus = new("", 11f,
        bold: true);
    private readonly WrapLabel _healthLabel = new("", 11f);
    private RoundedButton? _healthShutdownNow;
    private readonly ToggleSwitch _healthAutoShutdown = new();
    private readonly NumericUpDown _healthInterval = new();
    private readonly NumericUpDown _healthCountdown = new();
    private readonly ComboBox _healthThreshold = new();
    private readonly ListBox _chatsList = new();
    private readonly ListBox _goalsList = new();
    private readonly ListBox _schedulesList = new();
    private readonly ListBox _approvalsList = new();
    private readonly ListBox _memoryList = new();
    private readonly ToggleSwitch _proactiveEnabled = new();
    // v0.2.0 world-reference Home/Chats
    private readonly Label _heroDevice = new();
    private readonly Label _heroOnline = new();
    private readonly Label _heroMeta = new();
    private readonly ChipLabel _heroChipPair = new();
    private readonly ChipLabel _heroChipRelay = new();
    private readonly ChipLabel _heroChipLogin = new();
    private readonly WrapLabel _quickStatus = new("", 11f, bold: true);
    private readonly BufferedFlowLayoutPanel _stepsHost = new();
    private string _stepsSignature = "";
    private readonly PictureBox _shotPreview = new();
    private readonly BufferedFlowLayoutPanel _threadHost = new();
    private readonly TextBox _composerBox = new();
    private string _threadSignature = "";
    private string? _selectedChatId;
    // Content-side best design: status tiles + timeline/task hosts
    private readonly Dictionary<string, StatusTile> _healthTiles = new();
    private readonly Dictionary<string, StatusTile> _securityTiles = new();
    private readonly Dictionary<string, StatusTile> _pairingTiles = new();
    private readonly Dictionary<string, StatusTile> _loginTiles = new();
    // "Har cheez ka khyal" page + Home care card
    private readonly Dictionary<string, StatusTile> _careTiles = new();
    private readonly Label _careScoreValue = new();
    private readonly WrapLabel _careScoreWords = new("", 13f, bold: true);
    private readonly WrapLabel _careScoreMeta = new("", 10.5f, muted: true);
    private readonly WrapLabel _careNote = new("", 10.5f, muted: true);
    private readonly WrapLabel _careCheckStatus = new(
        "Halka check har ghante khud hota hai, gehra check roz. " +
        "Abhi karna ho to button dabayen.", 11f);
    private RoundedButton? _careCheckButton;
    private RoundedButton? _careDeepButton;
    private bool _careCheckRunning;
    private bool _careFolderReportRunning;
    private bool _updateRunning;
    private bool _quickRunning;
    private Control? _careCrashCard;
    private readonly TextBox _careBackupFolders = new();
    private readonly TextBox _careBackupDest = new();
    private readonly ComboBox _careBackupSchedule = new();
    private readonly WrapLabel _careBackupState = new("", 11f);
    private readonly WrapLabel _careBackupAction = new("", 11f, bold: true);
    private readonly WrapLabel _careFolderReport = new(
        "Documents/Desktop ka size parha ja raha hai...", 10.5f, muted: true);
    private RoundedButton? _careBackupRunButton;
    private RoundedButton? _careBackupDisableButton;
    private bool _careBackupRunning;
    private string? _careBackupSignature;
    private bool _careFolderReportFetched;
    private readonly WrapLabel _careDailyReport = new("", 11f);
    private readonly BufferedFlowLayoutPanel _careSolvedHost = new();
    private string _careSolvedSignature = "";
    private readonly WrapLabel _homeCareScore = new("", 12f, bold: true);
    private readonly WrapLabel _homeCareReport = new("", 10.5f, muted: true);
    // Permission center (Ijazat page): har category ka toggle
    private readonly Dictionary<string, ToggleSwitch> _permissionToggles = new();
    private readonly WrapLabel _permissionStatus = new("", 11f, bold: true);
    private bool _syncingPermissions;
    // Custom ijazat/mana (user khud add/edit/delete, Ijazat page se)
    private readonly TableLayoutPanel _customPermHost = new()
    {
        ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Theme.CardBg,
    };
    private readonly TableLayoutPanel _customForbidHost = new()
    {
        ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Theme.CardBg,
    };
    private readonly TextBox _customPermName = new();
    private readonly TextBox _customPermDesc = new();
    private readonly ToggleSwitch _customPermEnabled = new()
    { Text = "Yeh ijazat ON rakho", Checked = true };
    private readonly TextBox _customForbidName = new();
    private readonly TextBox _customForbidDesc = new();
    private readonly TextBox _customForbidMatch = new();
    private string? _editingCustomPermId;
    private string? _editingCustomForbidId;
    private string _customIjazatSignature = "";
    private SecurityStatusSnapshot? _securitySnapshot;
    private readonly BufferedFlowLayoutPanel _taskCardsHost = new();
    private string _taskCardsSignature = "";
    private readonly BufferedFlowLayoutPanel _timelineHost = new();
    private string _timelineSignature = "";
    private string _logFilter = "sab";
    private readonly Dictionary<string, FilterChip> _logChips = new();
    // v0.3.2 responsive auto-fit: har screen/window/scaling par khud
    // set. Grids/form-rows register hote hain, ApplyResponsive unhein
    // breakpoint ke mutabik dobara bichhata hai.
    private Panel _sidebar = new();
    private Panel _brand = new();
    private PictureBox _brandLogo = new();
    private Label _brandTitle = new();
    private Label _brandSub = new();
    private BufferedFlowLayoutPanel _navHost = new();
    private Panel _sidebarBottom = new();
    private Label _sidebarHint = new();
    // v0.7.0 Muse shell: New chat button + neeche profile row.
    private readonly RoundedButton _newChatButton = new();
    private readonly Label _profileLabel = new();
    // v0.8.0 Muse sidebar: search + chats list nav ke neeche.
    private Panel _newChatHost = new();
    private Panel _searchHost = new();
    private readonly TextBox _chatSearchBox = new();
    private readonly Label _sidebarChatsHeading = new();
    private string _sidebarChatsSignature = "";
    private Panel _profileRow = new();
    // v0.9.0 Muse web shell: patli icon rail, dayein panel,
    // Settings modal, back history.
    private readonly Dictionary<string, RailButton> _rail = new();
    private RailButton? _railStopButton;
    private Panel _rightPanel = new();
    private readonly Label _rightStatus = new();
    private readonly Label _rightProfile = new();
    private readonly BufferedFlowLayoutPanel _todayHost = new();
    private string _todaySignature = "";
    private readonly Dictionary<string, RoundedButton> _rightTabs =
        new();
    private Panel _settingsOverlay = new() { Visible = false };
    private Panel _settingsCard = new();
    private Panel _settingsContent = new();
    private readonly Label _settingsTitle = new();
    private readonly Dictionary<string, SettingsMenuButton>
        _settingsMenu = new();
    private SettingsMenuButton? _settingsLogout;
    private RoundedButton? _deletePausedButton;
    // Smooth wheel scroll ke liye hook kiye gaye controls
    // (dohra hook na lage).
    private readonly HashSet<Control> _wheelHooked = new();
    private string _settingsItem = "general";
    private string? _modalSection;
    private readonly List<string> _navHistory = new();
    private bool _goingBack;
    private BufferedFlowLayoutPanel _headerChips = new();
    private readonly ToolTip _toolTip = new();
    private readonly List<(TableLayoutPanel Grid, Control[] Items,
        int MaxCols, string Kind)> _responsiveGrids = new();
    private readonly List<(TableLayoutPanel Row, Label Label,
        Control[] Controls)> _formRows = new();
    private UiLayout.SidebarMode? _appliedMode;
    private string _currentSection = "home";
    private readonly System.Windows.Forms.Timer _prebuildTimer = new()
        { Interval = UiLayout.PrebuildStartDelayMs };
    private readonly Queue<string> _prebuildQueue = new();
    private Panel _header = new();
    // v0.6.0 rendering architecture: host mein ek waqt mein SIRF
    // ek page hota hai (baaki cache mein, host se bahar). Switch
    // ke dauran refresh band rehta hai aur baad mein ek dafa
    // deferred chalta hai — beech ki khali/overlap halat kabhi
    // paint nahi hoti.
    private bool _switching;
    private string? _pendingSection;
    private bool _refreshPending;
    private bool _refreshQueued;
    private readonly Dictionary<string, Point> _scrollPositions = new();
    private double _appliedScale = 1.0;
    private bool _treeScaled;
    private bool _applyingResponsive;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan,
        uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private const int HotkeyId = 0x5043; // "PC"
    private const int WmHotkey = 0x0312;

    private static readonly (string Id, string Icon, string Title)[] NavItems =
    {
        ("home", "home", "Home"),
        ("pairing", "pairing", "Pairing"),
        ("login", "login", "Login"),
        ("health", "health", "PC Health"),
        ("khyal", "khyal", "Khyal"),
        ("ijazat", "ijazat", "Ijazat"),
        ("connectors", "plug", "Connectors"),
        ("security", "security", "Security"),
        ("kaam", "kaam", "Kaam"),
        ("chats", "chats", "Chats"),
        ("settings", "settings", "Settings"),
        ("log", "log", "Activity Log"),
        ("remotehelp", "pairing", "Remote Help"),
    };

    public MainForm(AgentHost host, StartupTiming? timing = null)
    {
        _host = host;
        _timing = timing;
        Text = "PC Agent — apne PC ka control";
        // Icon/logo fail ho to bhi window khule (v0.5.3).
        try { Icon = Logo.CreateIcon(64); } catch { }
        // v0.4.1 paint/clipping fix (user video, 150% scaling):
        // AutoScaleMode.Dpi bounds scale NAHI kar raha tha — font pt
        // mein hai is liye DPI se barh gaya, lekin har control ki
        // height/width logical reh gayi, har title/label neeche se
        // kata, brand "PC" tak simat gaya. Ab AutoScale band hai aur
        // Load par poora control tree DeviceDpi se manually scale
        // hota hai (ScaleTree); font pt se khud scale hota hai.
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Width = UiLayout.DefaultWindowWidth;
        Height = UiLayout.DefaultWindowHeight;
        MinimumSize = new Size(UiLayout.MinWindowWidth, UiLayout.MinWindowHeight);
        Font = Theme.Font(11f);
        BackColor = Theme.ContentBg;
        StartPosition = FormStartPosition.CenterScreen;

        // v0.9.4: shell + pehla page logical size mein banta hai,
        // Load par ScaleTree ek dafa physical karta hai (dohri
        // scaling se tile/button khali lambay ho jate thay).
        using var logicalBuild = new Theme.LogicalBuildScope();
        Controls.Add(BuildContent());
        Controls.Add(BuildRightPanel());
        Controls.Add(BuildSidebar());
        _timing?.Mark("form_shell_built");
        // v0.9.3 fast open: Settings modal pehle click par banta
        // hai, window se pehle nahi. Home bhi prebuild tartib mein
        // sab se pehle hai — fresh open par sirf Chats banta hai,
        // pehle Home + Chats + Settings modal teeno window se
        // pehle bante thay aur loading dair hoti thi.
        // v0.9.0: fresh open par Muse web jaisa layout — darmiyan
        // bari chat. Chat page na bane to Home khul jayega.
        if (TryEnsureSection("chats", out _))
            ShowSection("chats");
        else
            ShowSection("home");
        _timing?.Mark("form_first_page_built");
        // Resize / maximize / restore / doosri screen (DPI badle) —
        // har dafa layout screen ke mutabik khud set ho jata hai.
        Resize += (_, _) => ApplyResponsive();
        // Settings modal mein PageDown/PageUp se beech walay
        // card (GPU) tak scroll, top-bottom jump nahi.
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (!_settingsOverlay.Visible) return;
            if (ActiveControl is ComboBox or NumericUpDown or
                ListBox or TextBox { Multiline: true }) return;
            var host = _settingsContent.Controls
                .OfType<ScrollableControl>().FirstOrDefault();
            if (host is null) return;
            var pageStep = Math.Max(Theme.Px(this, 200),
                host.ClientSize.Height * 3 / 5);
            var maxY = Math.Max(0,
                host.DisplayRectangle.Height -
                host.ClientSize.Height);
            var y = -host.AutoScrollPosition.Y;
            var next = e.KeyCode switch
            {
                Keys.PageDown => y + pageStep,
                Keys.PageUp => y - pageStep,
                Keys.Home => 0,
                Keys.End => maxY,
                Keys.Down => y + Theme.Px(this,
                    UiLayout.ScrollStepLogical),
                Keys.Up => y - Theme.Px(this,
                    UiLayout.ScrollStepLogical),
                _ => -1,
            };
            if (next < 0) return;
            host.AutoScrollPosition =
                new Point(0, Math.Clamp(next, 0, maxY));
            e.Handled = true;
            e.SuppressKeyPress = true;
        };
        DpiChanged += (_, e) =>
        {
            // Doosri screen / scaling badle: tree naye scale ke
            // hisaab se dobara scale, phir responsive layout.
            var newScale = e.DeviceDpiNew / 96.0;
            Theme.AppScale = newScale;
            if (_treeScaled && Math.Abs(newScale - _appliedScale) > 0.01)
            {
                ScaleTree(newScale / _appliedScale);
                _appliedScale = newScale;
            }
            ApplyResponsive(force: true);
            Invalidate(true);
        };

        // Tray
        // Tray menu bhi dictionary tartib mein (v0.6.1).
        var trayMenu = new ContextMenuStrip();
        // Dictionary tartib: Assistant, Band, PC Agent, STOP.
        trayMenu.Items.Add("Assistant dikhao/chhupao", null,
            (_, _) => ToggleFloatingAssistant());
        trayMenu.Items.Add("Band Karo (Exit)", null, (_, _) =>
        {
            _exiting = true;
            Close();
        });
        trayMenu.Items.Add("PC Agent Kholo", null, (_, _) => ShowWindow());
        trayMenu.Items.Add("STOP", null, (_, _) => EmergencyStop());
        Icon? trayIcon = null;
        try { trayIcon = Logo.CreateIcon(32); }
        catch { try { trayIcon = SystemIcons.Application; } catch { } }
        _tray = new NotifyIcon
        {
            Icon = trayIcon,
            Text = "PC Agent",
            Visible = true,
            ContextMenuStrip = trayMenu,
        };
        _tray!.DoubleClick += (_, _) => ShowWindow();

        _host.Health.AlertRaised += alert => SafeBeginInvoke(() =>
        {
            // v0.10.1 (kaam beech dialog): sirf asal extreme-danger
            // shutdown flow window samne laye. Critical errors jaisi
            // ghair-extreme khabar par sirf tray khabar — kaam beech
            // focus nahi cheenna, warna kaam ke click Health page ke
            // band walay button par par kar dialog khol sakte hain.
            if (alert.ShutdownFlow)
            {
                System.Media.SystemSounds.Exclamation.Play();
                ShowWindow();
                ShowSection("health");
            }
            _tray?.ShowBalloonTip(15000,
                alert.ShutdownFlow
                    ? "PC Agent Health Alert"
                    : "PC Agent Health Khabar — PC band nahi hoga",
                alert.RomanUrduText,
                alert.ShutdownFlow
                    ? ToolTipIcon.Warning : ToolTipIcon.Info);
            RequestRefreshUi();
        });
        // Event refresh jama (coalesce): relay/health/security ke
        // lagataar event har dafa poora refresh na chalayen.
        _host.Health.StateChanged += RequestRefreshUi;
        _host.StateChanged += RequestRefreshUi;
        _host.Relay.StatusChanged += RequestRefreshUi;
        _host.Security.EventRecorded += ev =>
        {
            if (ev.Severity == "high")
            {
                SafeBeginInvoke(() =>
                {
                    var alert = SecurityAlertBuilder.Build(ev);
                    _tray?.ShowBalloonTip(10000, "PC Agent Security Alert",
                        alert.RomanUrduText, ToolTipIcon.Warning);
                    RequestRefreshUi();
                });
            }
        };

        _host.LiveHealthChanged += () =>
            SafeBeginInvoke(RefreshLiveHealth);
        _refreshTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        _refreshTimer.Tick += (_, _) =>
            _host.StartupGuard.TryRun(() =>
            {
                // v0.9.6 speed: window tray mein chhupi ho to
                // poora RefreshUi bekaar UI kaam tha; sirf
                // floating halat taza rakho.
                if (!Visible)
                {
                    try { _floating?.RefreshState(); } catch { }
                    try { _statusPill?.RefreshPill(); } catch { }
                    return;
                }
                // Switch ke dauran ruka refresh yahan poora ho
                // jaye agar deferred post kisi wajah se na chala.
                if (_refreshPending && !_switching)
                    QueueDeferredRefresh();
                else
                    RefreshUi();
            }, "refresh_timer");
        _refreshTimer.Start();

        Load += (_, _) =>
        {
            // Load ka koi hissa fail ho to window phir bhi nazar aaye:
            // exception app ko band na kare, crash.log mein jaye aur
            // agli launch safe mode mein ho (v0.5.2).
            _host.StartupGuard.TryRun(LoadSafely, "load",
                onError: (_, _) =>
                {
                    try
                    {
                        ShowWindow();
                        MessageBox.Show(this,
                            StartupGuard.RomanUrduCrashMessage(
                                "load", appStillRunning: true),
                            "PC Agent", MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                    catch { }
                },
                safeModeNextLaunch: true);
        };
        WireFormClosing();
    }

    private void LoadSafely()
    {
        _host.StartupGuard.Step("form_load");
        {
            // Pehli dafa poora tree asal DPI par scale karo (logical
            // design px -> physical px), phir window screen mein fit.
            // Sirf yahi kaam pehli paint se pehle hai — sahi size
            // ke baghair window kata/overlap dikhegi.
            _appliedScale = DeviceDpi / 96.0;
            Theme.AppScale = _appliedScale;
            if (Math.Abs(_appliedScale - 1.0) > 0.01)
                ScaleTree(_appliedScale);
            _treeScaled = true;
            Width = (int)Math.Ceiling(
                UiLayout.DefaultWindowWidth * _appliedScale);
            Height = (int)Math.Ceiling(
                UiLayout.DefaultWindowHeight * _appliedScale);
            FitWindowToScreen();
            ApplyResponsive(force: true);
            RegisterHotKey(Handle, HotkeyId, 0x0002 | 0x0001 | 0x0004, (uint)Keys.S);
            _timing?.Mark("form_load_scaled");
            ScrollPageToTop(_currentSection);

            // v0.9.3 fast open (user: loading dair mein open hota
            // hai): pehle Load mein hi poora RefreshUi + floating
            // assistant + prebuild shuru ho jata tha — yeh sab
            // pehli paint se pehle/peeche UI thread ko rokta tha,
            // splash dair tak ruka rehta tha. Ab window pehle
            // nazar aati hai, bhaari kaam timer se baad mein:
            // refresh+floating foran baad, prebuild kuch second
            // baad saans le le kar, update/security check sab se
            // baad. Har hisse ka waqt startup.log mein alag step.
            var policy = StartupSafeModePolicy.For(_host.SafeMode);
            var deferred = new System.Windows.Forms.Timer
            {
                Interval = UiLayout.DeferredRefreshDelayMs,
            };
            deferred.Tick += (_, _) =>
            {
                deferred.Stop();
                deferred.Dispose();
                if (IsDisposed || Disposing) return;
                _host.StartupGuard.TryRun(() =>
                {
                    RefreshUi();
                    _timing?.Mark("deferred_refresh_done");
                    // v0.7.1 floating assistant: gol button screen
                    // par. Fail ho to app phir bhi chalti rahe.
                    _host.StartupGuard.TryRun(EnsureFloatingAssistant,
                        "floating_assistant");
                    // v0.10.2 status patti hamesha upar (floating
                    // setting se alag, band nahi hoti).
                    _host.StartupGuard.TryRun(EnsureStatusPill,
                        "status_pill");
                    _timing?.Mark("deferred_floating_done");
                    AppendTimingLog();
                }, "deferred_startup");
            };
            deferred.Start();

            if (policy.PrebuildPages)
            {
                foreach (var id in UiLayout.PrebuildOrder)
                    if (!_sections.ContainsKey(id))
                        _prebuildQueue.Enqueue(id);
                _prebuildTimer.Tick += (_, _) =>
                {
                    if (IsDisposed || Disposing)
                    {
                        _prebuildTimer.Stop();
                        return;
                    }
                    // Pehla tick sirf intezar tha: ab har page ke
                    // darmiyan saans ki jagah (v0.9.3).
                    _prebuildTimer.Interval =
                        UiLayout.PrebuildIntervalMs;
                    if (_prebuildQueue.Count == 0)
                    {
                        _prebuildTimer.Stop();
                        _timing?.Mark("prebuild_done");
                        AppendTimingLog();
                        return;
                    }
                    // Har page alag mehfooz: ek page fail ho to
                    // baaki app chalti rahe, woh page click par
                    // dobara try hoga (v0.5.2).
                    var prebuiltId = _prebuildQueue.Dequeue();
                    if (TryEnsureSection(prebuiltId, out _))
                        // Data bhi pehle se tayyar (v0.6.0): click
                        // par bhaari kaam na ho. Refresh sirf usi
                        // page ka hai (change-only setters).
                        RefreshUi(prebuiltId);
                    if (_prebuildQueue.Count == 0)
                    {
                        _prebuildTimer.Stop();
                        _timing?.Mark("prebuild_done");
                        AppendTimingLog();
                    }
                };
                _prebuildTimer.Start();
            }
            else
            {
                _statusLabel.Text =
                    "Safe mode: sirf Home khula hai. Baaki pages " +
                    "click par ek-ek karke baneinge.";
            }
            if (policy.CheckUpdate)
            {
                _ = DelayedAsync(UiLayout.UpdateCheckDelayMs,
                    () => CheckUpdateAsync(silent: true));
                // v0.14.2 banner jad: pehle sirf khulne par ek
                // check tha; app dinon chalti rahe aur naya
                // version beech mein aye to banner kabhi nahi
                // ata tha. Har 6 ghante khamosh dobara check.
                _ = PeriodicUpdateCheckAsync();
            }
            if (policy.RefreshSecurity)
                _ = DelayedAsync(UiLayout.SecurityRefreshDelayMs,
                    RefreshSecurityAsync);
        }
    }

    private async Task PeriodicUpdateCheckAsync()
    {
        try
        {
            while (!IsDisposed && !Disposing && !_exiting)
            {
                await Task.Delay(TimeSpan.FromHours(6));
                if (IsDisposed || Disposing || _exiting) return;
                await CheckUpdateAsync(silent: true);
            }
        }
        catch { /* periodic check fail ho to app chalti rahe */ }
    }

    /// <summary>Bhaari/network kaam window khulne ke baad:
    /// dair se chalao, band honay par khamoshi se ruk jao.</summary>
    private async Task DelayedAsync(int delayMs,
        Func<Task> work)
    {
        try
        {
            await Task.Delay(delayMs);
            if (IsDisposed || Disposing) return;
            await work();
        }
        catch { /* deferred kaam fail ho to app chalti rahe */ }
    }

    private void AppendTimingLog()
    {
        try
        {
            _timing?.AppendNewToFile(Path.Combine(
                _host.DataDir, "startup.log"));
        }
        catch { }
    }

    private void WireFormClosing()
    {
        FormClosing += (_, e) =>
        {
            if (e.CloseReason is CloseReason.WindowsShutDown
                    or CloseReason.TaskManagerClosing)
            {
                _exiting = true;
                try { _host.Care.MarkCleanExit(); } catch { }
                return;
            }
            if (!_exiting)
            {
                e.Cancel = true;
                Hide();
                _tray?.ShowBalloonTip(3000, "PC Agent",
                    "PC Agent tray mein chal raha hai. STOP ke liye Ctrl+Alt+Shift+S.",
                    ToolTipIcon.Info);
            }
            else
            {
                // Saaf exit (tray Exit / update restart): agli start
                // par crash ki peshkash nahi aayegi.
                try { _host.Care.MarkCleanExit(); } catch { }
            }
        };
        FormClosed += (_, _) =>
        {
            try { _refreshTimer.Stop(); _refreshTimer.Dispose(); }
            catch { }
            try { _prebuildTimer.Stop(); _prebuildTimer.Dispose(); }
            catch { }
            try { UnregisterHotKey(Handle, HotkeyId); } catch { }
            try { _floating?.Close(); _floating?.Dispose(); }
            catch { }
            _floating = null;
            try { _statusPill?.Close(); _statusPill?.Dispose(); }
            catch { }
            _statusPill = null;
            if (_tray is not null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
        };
    }

    /// <summary>Poora control tree ek ratio se scale karo: bounds,
    /// margin, padding, min/max, TableLayout absolute styles.
    /// Dock wale control ki sirf wahi dimension jo layout istemal
    /// karta hai (Top/Bottom=height, Left/Right=width, Fill=koi
    /// nahi). Font NAHI scale hota — pt font DPI se khud barta hai,
    /// yahi asal wajah thi ke sirf bounds scale karne se text fit
    /// ho jata hai.</summary>
    private void ScaleTree(double ratio)
    {
        if (Math.Abs(ratio - 1.0) < 0.001) return;
        SuspendLayout();
        foreach (Control c in Controls) ScaleControl(c, ratio);
        // Cache walay pages host se bahar hain (v0.6.0 single-page
        // host) — DPI badle to unhein bhi scale karo, warna woh
        // purani scaling par khulenge.
        foreach (var page in _sections.Values)
            if (page.Parent != _sectionHost)
                ScaleControl(page, ratio);
        ResumeLayout(true);
    }

    private static void ScaleControl(Control c, double ratio)
    {
        int S(double v) => (int)Math.Ceiling(v * ratio);
        Padding ScalePad(Padding p) => new(
            S(p.Left), S(p.Top), S(p.Right), S(p.Bottom));
        c.Margin = ScalePad(c.Margin);
        c.Padding = ScalePad(c.Padding);
        if (c.MinimumSize != Size.Empty)
            c.MinimumSize = new Size(S(c.MinimumSize.Width),
                S(c.MinimumSize.Height));
        if (c.MaximumSize != Size.Empty)
            c.MaximumSize = new Size(
                c.MaximumSize.Width > 0 ? S(c.MaximumSize.Width) : 0,
                c.MaximumSize.Height > 0 ? S(c.MaximumSize.Height) : 0);
        var loc = c.Location;
        var size = c.Size;
        // v0.8.1: Dock Fill/Top walay control ki height bhi
        // scale hoti hai. Pehle Fill ki height logical reh jati
        // thi, AutoSize row usi ko preferred samajh kar hero/
        // tile/button ko 150% par chhota kar deti thi aur text
        // neeche se kata tha (user screenshot PC Health).
        // Layout Fill/Top par width/height khud set kar deta
        // hai, is liye dono dimension scale karna mehfooz hai.
        if (c.Dock == DockStyle.None)
            c.Bounds = new Rectangle(S(loc.X), S(loc.Y),
                S(size.Width), S(size.Height));
        else
            c.Size = new Size(S(size.Width), S(size.Height));
        if (c is TableLayoutPanel table)
        {
            foreach (ColumnStyle col in table.ColumnStyles)
                if (col.SizeType == SizeType.Absolute)
                    col.Width = (float)(col.Width * ratio);
            foreach (RowStyle row in table.RowStyles)
                if (row.SizeType == SizeType.Absolute)
                    row.Height = (float)(row.Height * ratio);
        }
        if (c is ListBox list)
            list.ItemHeight = Math.Max(1, S(list.ItemHeight));
        foreach (Control child in c.Controls)
            ScaleControl(child, ratio);
    }

    // ---------- layout scaffolding ----------

    /// <summary>v0.9.0 Muse web shell: bayein patli icon rail.
    /// Upar logo, phir Muse wali tartib mein icon (chat, search,
    /// spaces, ideas, tasks, connectors, goals, library, add,
    /// download), neeche STOP aur menu (Settings). Har icon asal
    /// page/action kholta hai, dead icon koi nahi.</summary>
    private Panel BuildSidebar()
    {
        var rail = new BufferedPanel
        {
            Dock = DockStyle.Left,
            Width = UiLayout.RailWidth,
            BackColor = Theme.ContentBg,
        };
        _sidebar = rail;
        rail.Paint += (_, e) =>
        {
            // Halka indigo->pink gradient (colourful rail).
            using (var grad = new System.Drawing.Drawing2D.
                       LinearGradientBrush(
                       new Rectangle(0, 0, Math.Max(1, rail.Width),
                           Math.Max(1, rail.Height)),
                       Theme.SidebarTop, Theme.SidebarBottom,
                       System.Drawing.Drawing2D.
                           LinearGradientMode.Vertical))
                e.Graphics.FillRectangle(grad, rail.ClientRectangle);
            using var pen = new Pen(Theme.CardBorder);
            e.Graphics.DrawLine(pen, rail.Width - 1, 0,
                rail.Width - 1, rail.Height);
        };

        var brand = new BufferedPanel
        {
            Dock = DockStyle.Top,
            Height = UiLayout.RailBrandHeight,
            BackColor = Color.Transparent,
        };
        var logo = new PictureBox
        {
            Image = Logo.CreateBitmapSafe(128),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(34, 34),
            Location = new Point(
                (UiLayout.RailWidth - 34) / 2, 9),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
        };
        _toolTip.SetToolTip(logo, "PC Agent — Home");
        logo.Click += (_, _) => ShowSection("home");
        brand.Controls.Add(logo);
        _brand = brand; _brandLogo = logo;
        _brandTitle.Visible = false;
        _brandSub.Visible = false;

        var navHost = new BufferedFlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = false,
            BackColor = Color.Transparent,
            Padding = new Padding(4, 4, 4, 0),
        };
        // Har rail icon ka apna rang (colourful, pehchan asaan).
        var railColors = new Dictionary<string, Color>
        {
            ["chat"] = Color.FromArgb(59, 130, 246),
            ["search"] = Color.FromArgb(14, 165, 233),
            ["spaces"] = Color.FromArgb(99, 102, 241),
            ["ideas"] = Color.FromArgb(245, 158, 11),
            ["tasks"] = Color.FromArgb(6, 182, 212),
            ["connectors"] = Color.FromArgb(139, 92, 246),
            ["goals"] = Color.FromArgb(236, 72, 153),
            ["library"] = Color.FromArgb(20, 184, 166),
            ["add"] = Color.FromArgb(16, 185, 129),
            ["download"] = Color.FromArgb(249, 115, 22),
            ["menu"] = Color.FromArgb(79, 70, 229),
        };
        foreach (var (id, icon, label, section, shortLabel) in
                 UiLayout.RailItems)
        {
            if (id == "menu") continue; // neeche fixed hai
            var btn = new RailButton(id, icon, label, shortLabel)
            {
                Width = UiLayout.RailButtonSize,
                Height = UiLayout.RailButtonHeight,
                IconColor = railColors.GetValueOrDefault(id),
                GradientBackground = true,
            };
            _toolTip.SetToolTip(btn, label);
            var railId = id;
            var target = section;
            btn.Click += (_, _) => RailClicked(railId, target);
            _rail[id] = btn;
            navHost.Controls.Add(btn);
        }
        _navHost = navHost;

        // Neeche: STOP (laal) + menu (Settings modal). STOP hamesha
        // nazar aaye, right panel chhupa ho tab bhi.
        var bottom = new BufferedPanel
        {
            Dock = DockStyle.Bottom,
            Height = UiLayout.RailBottomHeight,
            BackColor = Color.Transparent,
            Padding = new Padding(4, 4, 4, 8),
        };
        _railStopButton = new RailButton("stop", "stop",
            "STOP — sab band karo", "STOP")
        {
            Width = UiLayout.RailButtonSize,
            Height = UiLayout.RailButtonHeight,
            IconColor = Theme.Danger,
            GradientBackground = true,
            Dock = DockStyle.Top,
        };
        _toolTip.SetToolTip(_railStopButton,
            "STOP — sab band karo");
        _railStopButton.Click += (_, _) =>
        {
            if (_host.Stop.IsStopped)
            {
                _host.Stop.ReEnableLocal();
                RefreshUi();
            }
            else EmergencyStop();
        };
        var menu = new RailButton("menu", "menu", "Settings",
            "Settings")
        {
            Width = UiLayout.RailButtonSize,
            Height = UiLayout.RailButtonHeight,
            IconColor = Color.FromArgb(79, 70, 229),
            GradientBackground = true,
            Dock = DockStyle.Top,
        };
        _toolTip.SetToolTip(menu, "Settings");
        menu.Click += (_, _) => OpenSettingsModal("general");
        _rail["menu"] = menu;
        bottom.Controls.Add(menu);
        bottom.Controls.Add(_railStopButton);
        _sidebarBottom = bottom;

        rail.Controls.Add(navHost);
        rail.Controls.Add(bottom);
        rail.Controls.Add(brand);
        return rail;
    }

    private void RailClicked(string railId, string section)
    {
        switch (railId)
        {
            case "add":
                try
                {
                    var chat = _host.Shell.CreateChat("Nayi chat");
                    _selectedChatId = chat.ChatId;
                    _threadSignature = "";
                }
                catch { /* chat na bane to Chats page khule */ }
                ShowSection("chats");
                RefreshUi();
                break;
            case "download":
                _ = CheckUpdateAsync();
                break;
            case "search":
                ShowSection("chats");
                _chatSearchBox.Focus();
                _chatSearchBox.SelectAll();
                break;
            case "goals":
                ShowSection("chats");
                break;
            default:
                if (section.Length > 0) ShowSection(section);
                break;
        }
    }

    /// <summary>v0.9.0 dayein panel Muse web jaisa: gol avatar,
    /// naam, status line, tabs, Today kaam ki list tartib se,
    /// neeche profile + bara STOP/Dobara ON.</summary>
    private Panel BuildRightPanel()
    {
        var panel = new BufferedPanel
        {
            Dock = DockStyle.Right,
            Width = UiLayout.RightPanelWidth,
            BackColor = Theme.ContentBg,
        };
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.CardBorder);
            e.Graphics.DrawLine(pen, 0, 0, 0, panel.Height);
        };
        // Upar indigo->violet patti (colourful pehchan).
        var topStrip = new BufferedPanel
        {
            Dock = DockStyle.Top,
            Height = 6,
            BackColor = Theme.GradientFrom,
        };
        topStrip.Paint += (_, e) =>
        {
            using var grad = new System.Drawing.Drawing2D.
                LinearGradientBrush(
                new Rectangle(0, 0,
                    Math.Max(1, topStrip.Width), 6),
                Theme.GradientFrom, Theme.GradientTo,
                System.Drawing.Drawing2D.
                    LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(grad, 0, 0,
                topStrip.Width, 6);
        };
        _rightPanel = panel;

        var scroll = new BufferedPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Theme.ContentBg,
            Padding = new Padding(UiLayout.RightPanelPadding, 14,
                UiLayout.RightPanelPadding, 10),
        };
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0),
        };
        stack.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));

        var avatar = new PictureBox
        {
            Image = Logo.CreateBitmapSafe(256),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(UiLayout.RightAvatarSize,
                UiLayout.RightAvatarSize),
            Anchor = AnchorStyles.Top,
            Margin = new Padding(0, 2, 0, 6),
            BackColor = Color.Transparent,
            Cursor = Cursors.Hand,
        };
        _toolTip.SetToolTip(avatar, "Settings");
        avatar.Click += (_, _) => OpenSettingsModal("general");
        var avatarRow = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.ContentBg, Margin = new Padding(0),
        };
        avatarRow.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        avatarRow.Controls.Add(avatar);
        stack.Controls.Add(avatarRow);

        var name = new Label
        {
            Text = "PC Agent",
            Font = Theme.Font(15f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoSize = false,
            Height = 28,
            Dock = DockStyle.Top,
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0),
        };
        stack.Controls.Add(name);
        _rightStatus.Font = Theme.Font(10f);
        _rightStatus.ForeColor = Theme.Muted;
        _rightStatus.AutoSize = false;
        _rightStatus.Height = 22;
        _rightStatus.Dock = DockStyle.Top;
        _rightStatus.TextAlign = ContentAlignment.MiddleCenter;
        _rightStatus.BackColor = Theme.ContentBg;
        _rightStatus.Margin = new Padding(0, 0, 0, 8);
        stack.Controls.Add(_rightStatus);

        // Tabs: Kaam | Health | Log — asal pages kholte hain.
        var tabs = new TableLayoutPanel
        {
            ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.SlateBg,
            Padding = new Padding(4),
            Margin = new Padding(0, 0, 0, 12),
        };
        for (var i = 0; i < 3; i++)
            tabs.ColumnStyles.Add(
                new ColumnStyle(SizeType.Percent, 100f / 3));
        foreach (var (id, label, icon) in new[]
                 {
                     ("kaam", "Kaam", "tasks"),
                     ("health", "Health", "health"),
                     ("log", "Log", "log"),
                 })
        {
            var tab = new RoundedButton
            {
                Text = label,
                IconKind = icon,
                IconSize = 17,
                Variant = "ghost",
                Radius = 14,
                Height = 36,
                Dock = DockStyle.Fill,
                Margin = new Padding(2),
                Font = Theme.Font(9.5f, FontStyle.Bold),
            };
            var target = id;
            tab.Click += (_, _) => ShowSection(target);
            _rightTabs[id] = tab;
            tabs.Controls.Add(tab);
        }
        stack.Controls.Add(tabs);

        var today = new Label
        {
            Text = "Today",
            Font = Theme.Font(12.5f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoSize = false,
            Height = 26,
            Dock = DockStyle.Top,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0, 0, 0, 4),
        };
        stack.Controls.Add(today);
        _todayHost.FlowDirection = FlowDirection.TopDown;
        _todayHost.WrapContents = false;
        _todayHost.AutoSize = true;
        _todayHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _todayHost.BackColor = Theme.ContentBg;
        _todayHost.Dock = DockStyle.Top;
        _todayHost.Margin = new Padding(0);
        stack.Controls.Add(_todayHost);

        var chatsHeading = new Label
        {
            Text = "Chats",
            Font = Theme.Font(12.5f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoSize = false,
            Height = 26,
            Dock = DockStyle.Top,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0, 10, 0, 4),
        };
        stack.Controls.Add(chatsHeading);
        // Chats search + list dayein panel mein (Muse sidebar
        // wali list yahan hai, rail patli rehti hai).
        _searchHost = new BufferedPanel
        {
            Dock = DockStyle.Top,
            Height = UiLayout.SidebarSearchHeight + 8,
            BackColor = Theme.ContentBg,
            Padding = new Padding(0, 0, 0, 8),
            Margin = new Padding(0),
        };
        Theme.StyleTextBox(_chatSearchBox, size: 10.5f);
        _chatSearchBox.PlaceholderText = "Chats search karo";
        _chatSearchBox.Dock = DockStyle.Fill;
        _chatSearchBox.AccessibleName = "Chats search karo";
        _chatSearchBox.TextChanged += (_, _) =>
        {
            _sidebarChatsSignature = "";
            RefreshSidebarChats();
        };
        _chatSearchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            var q = _chatSearchBox.Text.Trim();
            var first = _host.Shell.ListChats().FirstOrDefault(c =>
                q.Length == 0 || c.Name.Contains(q,
                    StringComparison.OrdinalIgnoreCase));
            if (first is not null) OpenSidebarChat(first.ChatId);
        };
        _searchHost.Controls.Add(_chatSearchBox);
        stack.Controls.Add(_searchHost);
        _sidebarChatsHeading.Visible = false;
        stack.Controls.Add(_sidebarChatsHeading);
        // Chat rows isi host mein banti hain.
        _chatsHost = new BufferedFlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.ContentBg,
            Dock = DockStyle.Top,
            Margin = new Padding(0),
        };
        stack.Controls.Add(_chatsHost);

        scroll.Scroll += (_, _) => scroll.Invalidate(true);
        scroll.HorizontalScroll.Enabled = false;
        scroll.HorizontalScroll.Visible = false;
        scroll.Controls.Add(stack);
        AttachSmoothScroll(scroll);

        // Neeche profile + bara STOP/Dobara ON hamesha saaf.
        var bottom = new BufferedPanel
        {
            Dock = DockStyle.Bottom,
            // Profile + STOP + Dobara ON + hint sab poora fit,
            // normal size button (area E: oversized nahi).
            Height = 178,
            BackColor = Theme.ContentBg,
            Padding = new Padding(UiLayout.RightPanelPadding, 6,
                UiLayout.RightPanelPadding, 10),
        };
        _rightProfile.Font = Theme.Font(10.5f, FontStyle.Bold);
        _rightProfile.ForeColor = Theme.Ink;
        _rightProfile.AutoSize = false;
        _rightProfile.Height = 24;
        _rightProfile.Dock = DockStyle.Top;
        _rightProfile.TextAlign = ContentAlignment.MiddleCenter;
        _rightProfile.BackColor = Theme.ContentBg;
        _rightProfile.Cursor = Cursors.Hand;
        _rightProfile.Click += (_, _) =>
            OpenSettingsModal("general");
        _stopButton.Text = "STOP";
        _stopButton.IconKind = "stop";
        _stopButton.Fill = Theme.Danger;
        _stopButton.FillHover = Color.FromArgb(185, 28, 28);
        _stopButton.Height = UiLayout.StopButtonHeight;
        _stopButton.Font = Theme.Font(14f, FontStyle.Bold);
        _stopButton.Dock = DockStyle.Top;
        _stopButton.Margin = new Padding(0, 6, 0, 6);
        _stopButton.Click += (_, _) => EmergencyStop();
        _reenableButton.Text = "Dobara ON Karo";
        _reenableButton.Fill = Theme.Success;
        _reenableButton.FillHover = Color.FromArgb(21, 128, 61);
        _reenableButton.Height = UiLayout.PrimaryButtonHeight;
        _reenableButton.Dock = DockStyle.Top;
        _reenableButton.Margin = new Padding(0);
        _reenableButton.Click += (_, _) =>
        {
            _host.Stop.ReEnableLocal();
            RefreshUi();
        };
        var hint = new Label
        {
            // Chhoti line: Kharcha dayein se kata nahi, floating
            // gol button ke neeche bhi nahi chhupta.
            Text = $"v{AppVersion.Current} · Kharcha: 0 · " +
                   "Ctrl+Alt+Shift+S",
            Font = Theme.Font(8.5f),
            ForeColor = Theme.Muted,
            Dock = DockStyle.Top,
            Height = 22,
            TextAlign = ContentAlignment.MiddleCenter,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0, 6, 0, 0),
        };
        _sidebarHint = hint;
        bottom.Controls.Add(hint);
        bottom.Controls.Add(_reenableButton);
        bottom.Controls.Add(_stopButton);
        bottom.Controls.Add(_rightProfile);

        panel.Controls.Add(scroll);
        panel.Controls.Add(bottom);
        panel.Controls.Add(topStrip);
        return panel;
    }

    private BufferedFlowLayoutPanel _chatsHost = new();

    /// <summary>Dayein panel ki Today list + status: ruka kaam,
    /// schedules aur haal hi ke kaam tartib se. Har row asal page
    /// kholti hai.</summary>
    private void RefreshRightPanel()
    {
        try
        {
            var stopped = _host.Stop.IsStopped;
            var login = _host.LoginSnapshot();
            var status = stopped ? "STOP mode — sab band hai"
                : !login.LoggedIn ? "Login nahi hai"
                : _host.Relay.IsConnected
                    ? "Online hai — Muse se jura hua"
                    : _host.IsPaired
                        ? "Pair hai, relay offline hai"
                        : "Abhi pair nahi hai";
            if (_rightStatus.Text != status)
                _rightStatus.Text = status;
            var profile = login.LoggedIn
                ? login.MaskedEmail : "Login nahi hai";
            if (_rightProfile.Text != profile)
                _rightProfile.Text = profile;
            if (_profileLabel.Text != profile)
                _profileLabel.Text = profile;
            if (_railStopButton is not null)
            {
                var icon = stopped ? "check" : "stop";
                if (_railStopButton.IconKind != icon)
                {
                    _railStopButton.IconKind = icon;
                    _railStopButton.IconColor = stopped
                        ? Theme.Success : Theme.Danger;
                    _railStopButton.Invalidate();
                }
                _toolTip.SetToolTip(_railStopButton, stopped
                    ? "Dobara ON Karo" : "STOP — sab band karo");
            }
            foreach (var (id, tab) in _rightTabs)
            {
                var variant = id == _currentSection
                    ? "secondary" : "ghost";
                if (tab.Variant != variant)
                {
                    tab.Variant = variant;
                    tab.Invalidate();
                }
            }

            var rows = new List<(string Title, string Detail,
                string Section)>();
            foreach (var t in _host.Tasks.Paused().Take(4))
                rows.Add((t.Title,
                    $"Ruka kaam — step {t.CurrentStepIndex + 1}" +
                    $"/{t.Steps.Count}", "kaam"));
            foreach (var x in _host.Shell.ListSchedules().Take(4))
                rows.Add((x.Title,
                    $"{x.Kind} {x.TimePkt} PKT", "chats"));
            // ReadTail string[] deta hai; array par .Reverse() naye
            // compiler mein Span wale void method se bind ho jata hai
            // (CS1579). AsEnumerable() se LINQ wala Reverse pakka hai.
            // Asal kaam ke naam + waqt, ek jaisay lagataar kaam
            // ek row mein gin kar (v0.9.4 video: Today mein sirf
            // "Ek kaam kiya / Haal hi mein hua" repeat hota tha).
            var recent = _host.ActivityLog.RecentWork(14)
                .Select(w => (w.PlainText, w.TimePkt, w.Ok))
                .ToList();
            foreach (var g in PlainActivity
                         .GroupConsecutive(recent))
            {
                rows.Add((PlainActivity.WithCount(g.Text, g.Count),
                    g.Time.Length > 0 ? g.Time : "Haal hi mein hua",
                    "log"));
                if (rows.Count >= 6) break;
            }
            if (rows.Count == 0)
                rows.Add(("Abhi koi kaam nahi hai",
                    "Chat mein kaam batayen", "chats"));
            var signature = string.Join("|", rows.Select(r =>
                r.Title + ":" + r.Detail + ":" + r.Section));
            if (signature == _todaySignature) return;
            _todaySignature = signature;
            _todayHost.SuspendLayout();
            ClearDispose(_todayHost);
            var scale = DeviceDpi / 96.0;
            // Padding + scrollbar dono ghatao: Today row dayein
            // se kati nahi (area E saboot).
            var width = Math.Max(160, _rightPanel.Width -
                (int)Math.Round(
                    UiLayout.RightPanelPadding * 2 * scale) -
                SystemInformation.VerticalScrollBarWidth);
            foreach (var (title, detail, section) in rows)
            {
                var row = new BufferedPanel
                {
                    Width = width,
                    Height = (int)Math.Round(46 * scale),
                    BackColor = Theme.ContentBg,
                    Margin = new Padding(0, 0, 0, 4),
                    Cursor = Cursors.Hand,
                };
                var t = new Label
                {
                    Text = title,
                    Font = Theme.Font(10.5f, FontStyle.Bold),
                    ForeColor = Theme.Ink,
                    AutoSize = false,
                    Dock = DockStyle.Top,
                    Height = (int)Math.Round(26 * scale),
                    BackColor = Theme.ContentBg,
                };
                t.AutoEllipsis = true;
                var d = new Label
                {
                    Text = detail,
                    Font = Theme.Font(9.5f),
                    ForeColor = Theme.Muted,
                    AutoSize = false,
                    Dock = DockStyle.Top,
                    Height = (int)Math.Round(20 * scale),
                    BackColor = Theme.ContentBg,
                };
                d.AutoEllipsis = true;
                row.Controls.Add(d);
                row.Controls.Add(t);
                var target = section;
                row.Click += (_, _) => ShowSection(target);
                t.Click += (_, _) => ShowSection(target);
                d.Click += (_, _) => ShowSection(target);
                _todayHost.Controls.Add(row);
            }
            _todayHost.ResumeLayout();
        }
        catch { /* right panel fail ho to app chalti rahe */ }
    }

    // ---------- v0.9.0 Settings modal (Muse web jaisa) ----------

    private void BuildSettingsModal()
    {
        _settingsOverlay = new BufferedPanel
        {
            BackColor = Color.FromArgb(120, 22, 33, 58),
            Visible = false,
        };
        _settingsCard = new CardPanel
        {
            BackColor = Theme.CardBg,
            Padding = new Padding(0),
            Margin = new Padding(0),
        };
        var layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            BackColor = Theme.CardBg,
            Margin = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(
            SizeType.Absolute, UiLayout.SettingsListWidth));
        layout.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));

        var left = new BufferedPanel
        {
            Dock = DockStyle.Fill,
            // Halki indigo satah: Settings pheeka safed nahi.
            BackColor = Theme.SlateBg,
            Padding = new Padding(12, 14, 10, 12),
        };
        var heading = new Label
        {
            Text = "Settings",
            Font = Theme.Font(15f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoSize = false,
            Height = 32,
            Dock = DockStyle.Top,
            BackColor = Theme.SlateBg,
            Margin = new Padding(4, 0, 0, 8),
        };
        var menuHost = new BufferedFlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Theme.SlateBg,
            Padding = new Padding(0, 2, 0, 0),
        };
        menuHost.HorizontalScroll.Enabled = false;
        menuHost.HorizontalScroll.Visible = false;
        foreach (var (id, label, icon, _) in
                 UiLayout.SettingsMenuItems)
        {
            var btn = new SettingsMenuButton(id, icon, label)
            {
                Width = UiLayout.SettingsListWidth - 40,
                Height = UiLayout.SettingsMenuRowHeight,
                BackColor = Theme.SlateBg,
            };
            var itemId = id;
            btn.Click += (_, _) => SelectSettingsItem(itemId);
            _settingsMenu[id] = btn;
            menuHost.Controls.Add(btn);
        }
        var logout = new SettingsMenuButton("logout", "logout",
            "Log out")
        {
            Width = UiLayout.SettingsListWidth - 40,
            Height = UiLayout.SettingsMenuRowHeight,
            BackColor = Theme.SlateBg,
            Dock = DockStyle.Bottom,
        };
        _settingsLogout = logout;
        logout.Click += (_, _) =>
        {
            CloseSettingsModal();
            MessageBox.Show(this, _host.LogoutLocal(),
                "PC Agent Login");
            ShowSection("login");
            RefreshUi();
        };
        AttachSmoothScroll(menuHost);
        left.Controls.Add(menuHost);
        left.Controls.Add(logout);
        left.Controls.Add(heading);

        var right = new BufferedPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.CardBg,
        };
        var rightHeader = new BufferedPanel
        {
            Dock = DockStyle.Top,
            Height = 52,
            BackColor = Theme.CardBg,
            Padding = new Padding(20, 8, 12, 0),
        };
        _settingsTitle.Font = Theme.Font(15f, FontStyle.Bold);
        _settingsTitle.ForeColor = Theme.Ink;
        _settingsTitle.AutoSize = false;
        _settingsTitle.Dock = DockStyle.Fill;
        _settingsTitle.BackColor = Theme.CardBg;
        var close = new RailButton("close", "close",
            "Settings band karo")
        {
            Width = 40,
            Height = 40,
            Dock = DockStyle.Right,
        };
        _toolTip.SetToolTip(close, "Band karo");
        close.Click += (_, _) => CloseSettingsModal();
        rightHeader.Controls.Add(_settingsTitle);
        rightHeader.Controls.Add(close);
        _settingsContent = new BufferedPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.ContentBg,
        };
        right.Controls.Add(_settingsContent);
        right.Controls.Add(rightHeader);

        layout.Controls.Add(left, 0, 0);
        layout.Controls.Add(right, 1, 0);
        _settingsCard.Controls.Add(layout);
        _settingsOverlay.Controls.Add(_settingsCard);
        _settingsOverlay.Click += (_, _) => CloseSettingsModal();
        Controls.Add(_settingsOverlay);
        LayoutSettingsModal();
    }

    private void LayoutSettingsModal()
    {
        if (!_settingsBuilt) return;
        var scale = DeviceDpi / 96.0;
        _settingsOverlay.Bounds = ClientRectangle;
        var (w, h) = UiLayout.SettingsModalSizeFor(
            ClientSize.Width, ClientSize.Height, scale);
        var wp = (int)Math.Round(w * scale);
        var hp = (int)Math.Round(h * scale);
        _settingsCard.Bounds = new Rectangle(
            Math.Max(0, (ClientSize.Width - wp) / 2),
            Math.Max(0, (ClientSize.Height - hp) / 2), wp, hp);
        foreach (var btn in _settingsMenu.Values)
        {
            btn.Width = (int)Math.Round(
                (UiLayout.SettingsListWidth - 40) * scale);
            btn.Height = (int)Math.Round(
                UiLayout.SettingsMenuRowHeight * scale);
        }
        if (_settingsLogout is not null)
        {
            _settingsLogout.Width = (int)Math.Round(
                (UiLayout.SettingsListWidth - 40) * scale);
            _settingsLogout.Height = (int)Math.Round(
                UiLayout.SettingsMenuRowHeight * scale);
        }
    }

    private void OpenSettingsModal(string itemId)
    {
        // v0.9.3: modal pehle click par banta hai.
        if (!_settingsBuilt)
        {
            using var logicalBuild = new Theme.LogicalBuildScope();
            BuildSettingsModal();
            _settingsBuilt = true;
            if (_treeScaled)
                ScaleControl(_settingsOverlay, _appliedScale);
        }
        SelectSettingsItem(itemId);
        LayoutSettingsModal();
        _settingsOverlay.Visible = true;
        _settingsOverlay.BringToFront();
        _settingsOverlay.Refresh();
    }

    private void CloseSettingsModal()
    {
        if (!_settingsOverlay.Visible) return;
        // Modal mein laga page wapas cache/host mein: maujooda
        // section hai to host mein, warna host se bahar cache.
        if (_modalSection is { } id &&
            _sections.TryGetValue(id, out var page))
        {
            _settingsContent.Controls.Remove(page);
            if (id == _currentSection)
            {
                page.Dock = DockStyle.Fill;
                _sectionHost.Controls.Add(page);
            }
        }
        _modalSection = null;
        _settingsOverlay.Visible = false;
        // Page wapas center mein: grids center chauraai par.
        ApplyResponsive(force: true);
        RefreshUi();
    }

    private void SelectSettingsItem(string itemId)
    {
        var item = UiLayout.SettingsMenuItems
            .FirstOrDefault(m => m.Id == itemId);
        if (item.Id is null) item = UiLayout.SettingsMenuItems[0];
        _settingsItem = item.Id;
        _settingsTitle.Text = item.Label;
        foreach (var (key, btn) in _settingsMenu)
        {
            btn.Selected = key == item.Id;
            btn.Invalidate();
        }
        // Purana modal page wapas rakho.
        if (_modalSection is { } oldId &&
            _sections.TryGetValue(oldId, out var oldPage))
        {
            _settingsContent.Controls.Remove(oldPage);
            if (oldId == _currentSection)
            {
                oldPage.Dock = DockStyle.Fill;
                _sectionHost.Controls.Add(oldPage);
            }
        }
        _modalSection = null;
        ClearDispose(_settingsContent);
        if (item.Section.Length > 0 &&
            TryEnsureSection(item.Section, out _) &&
            _sections.TryGetValue(item.Section, out var page))
        {
            if (page.Parent == _sectionHost)
                _sectionHost.Controls.Remove(page);
            page.Dock = DockStyle.Fill;
            page.Visible = true;
            _settingsContent.Controls.Add(page);
            _modalSection = item.Section;
            // Grids modal ki asal chauraai par bichhao, center
            // wali par nahi — wahi dayein kata karti thi.
            _settingsOverlay.PerformLayout();
            page.PerformLayout();
            ApplyResponsive(force: true,
                UiLayout.SettingsStackLogical(ClientSize.Width,
                    ClientSize.Height, DeviceDpi / 96.0));
            RefreshUi(item.Section);
            return;
        }
        // Khaas panel (Browser/Wallet/Help/Legal) logical banta
        // hai, phir ek dafa scale — pehle bina scale ke lagta tha,
        // heading kata aur button patli lakeer ban jate thay
        // (v0.9.4 video).
        Panel special;
        using (new Theme.LogicalBuildScope())
            special = BuildSettingsSpecialPanel(item.Id);
        if (_treeScaled)
            ScaleControl(special, _appliedScale);
        special.HorizontalScroll.Enabled = false;
        special.HorizontalScroll.Visible = false;
        _settingsContent.Controls.Add(special);
        special.PerformLayout();
        if (special.Controls.Count > 0)
        {
            var avail = special.ClientSize.Width -
                Theme.Px(this, 40);
            if (avail > 200)
                special.Controls[0].MaximumSize =
                    new Size(avail, 0);
        }
        AttachSmoothScroll(special);
        special.Invalidate(true);
    }

    /// <summary>Modal ke khaas panels (Browser/Wallet/Help/Legal):
    /// asal maloomat + asal button, fake kuch nahi.</summary>
    private Panel BuildSettingsSpecialPanel(string itemId)
    {
        var panel = new BufferedPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Theme.ContentBg,
            Padding = new Padding(24),
        };
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.ContentBg, Margin = new Padding(0),
        };
        stack.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        panel.Controls.Add(stack);
        switch (itemId)
        {
            case "browser":
            {
                var card = Card(stack, "Browser",
                    "Agent aap ke Chrome mein kaam kar sakti hai, " +
                    "login/password kabhi nahi dalegi", "browser");
                var chrome = Primary("Chrome kholo",
                    variant: "secondary", icon: "chrome");
                chrome.Click += async (_, _) =>
                    await QuickActionAsync("chrome");
                Row(card, chrome);
                var ijazat = Primary("Chrome/web ijazat dekho",
                    variant: "secondary", icon: "ijazat");
                ijazat.Click += (_, _) =>
                    SelectSettingsItem("permissions");
                Row(card, ijazat);
                break;
            }
            case "wallet":
            {
                var card = Card(stack, "Wallet",
                    "Kharcha: 0 — koi token, subscription ya " +
                    "payment nahi. Payment agent kabhi nahi karegi",
                    "wallet");
                var update = Primary("Update Check Karo",
                    variant: "secondary", icon: "update");
                update.Click += async (_, _) =>
                    await CheckUpdateAsync();
                Row(card, update);
                break;
            }
            case "help":
            {
                var card = Card(stack, "Help & support",
                    "Masla ho to yahan se check karein", "help");
                var health = Primary("PC Health dekho",
                    variant: "secondary", icon: "health");
                health.Click += (_, _) =>
                {
                    CloseSettingsModal();
                    ShowSection("health");
                };
                Row(card, health);
                var khyal = Primary("PC ka khyal dekho",
                    variant: "secondary", icon: "khyal");
                khyal.Click += (_, _) =>
                {
                    CloseSettingsModal();
                    ShowSection("khyal");
                };
                Row(card, khyal);
                var log = Primary("Activity Log dekho",
                    variant: "secondary", icon: "log");
                log.Click += (_, _) =>
                {
                    CloseSettingsModal();
                    ShowSection("log");
                };
                Row(card, log);
                break;
            }
            default: // legal
            {
                var card = Card(stack, "Legal info",
                    $"PC Agent v{AppVersion.Current} — sirf aap " +
                    "ke apne PC ke liye. Agent ghalat/ghair-qanooni " +
                    "kaam, blackmail, kisi ka account login, Page " +
                    "access dena, password/OTP dalna aur payment " +
                    "kabhi nahi karegi.", "legal");
                var ijazat = Primary("Ijazat aur mana-kaam dekho",
                    variant: "secondary", icon: "ijazat");
                ijazat.Click += (_, _) =>
                    SelectSettingsItem("permissions");
                Row(card, ijazat);
                break;
            }
        }
        return panel;
    }


    /// <summary>Smooth wheel scroll: ek notch = 72 logical px,
    /// beech walay card (Settings GPU) par rukna asaan. Pehle
    /// halka scroll bhi top se seedha bottom jump karta tha.
    /// Multiline textbox/list apna scroll rakhti hai; combo/
    /// number par wheel page scroll kare, value na badle.</summary>
    private void AttachSmoothScroll(ScrollableControl host)
    {
        void Hook(Control c)
        {
            if (!_wheelHooked.Add(c)) return;
            c.MouseWheel += (_, e) =>
            {
                if (c is ListBox ||
                    c is TextBox { Multiline: true }) return;
                var steps = e.Delta / 120f;
                if (Math.Abs(steps) < 0.01f) return;
                var stepPx = Theme.Px(this,
                    UiLayout.ScrollStepLogical);
                var maxY = Math.Max(0,
                    host.DisplayRectangle.Height -
                    host.ClientSize.Height);
                var y = Math.Clamp(
                    -host.AutoScrollPosition.Y -
                    (int)Math.Round(steps * stepPx), 0, maxY);
                host.AutoScrollPosition = new Point(0, y);
                if (e is HandledMouseEventArgs handled)
                    handled.Handled = true;
            };
            foreach (Control child in c.Controls) Hook(child);
        }
        Hook(host);
    }

    private Panel BuildContent()
    {
        var content = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg };

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = UiLayout.HeaderHeight,
            BackColor = Theme.ContentBg,
            ColumnCount = 2,
            Padding = new Padding(20, 6, 20, 8),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.CardBorder);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        // v0.9.0 Muse web header: gol back button + chat naam
        // wala gol pill, neeche chhoti subtitle.
        var titles = new BufferedFlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Dock = DockStyle.Fill,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0),
            Padding = new Padding(0, 8, 0, 0),
        };
        var back = new RailButton("back", "back", "Wapas")
        {
            Width = 40,
            Height = 40,
            Margin = new Padding(0, 0, 8, 0),
        };
        _toolTip.SetToolTip(back, "Wapas");
        back.Click += (_, _) =>
        {
            if (_navHistory.Count == 0) return;
            var prev = _navHistory[^1];
            _navHistory.RemoveAt(_navHistory.Count - 1);
            _goingBack = true;
            try { ShowSection(prev); }
            finally { _goingBack = false; }
        };
        titles.Controls.Add(back);
        var pill = new BufferedPanel
        {
            Height = UiLayout.HeaderPillHeight,
            Width = 300,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0, 2, 0, 0),
            Padding = new Padding(44, 0, 16, 0),
        };
        pill.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Theme.Erase(g, pill);
            var sc = Theme.Scale(pill);
            var rect = new Rectangle(0, 0, pill.Width - 1,
                pill.Height - 1);
            using var path = Theme.Rounded(rect,
                pill.Height / 2);
            using (var brush = new SolidBrush(Theme.CardBg))
                g.FillPath(brush, path);
            using (var pen = new Pen(Theme.CardBorder))
                g.DrawPath(pen, path);
            var icon = (float)(18 * sc);
            Icons.Draw(g, "menu",
                new RectangleF((float)(16 * sc),
                    (pill.Height - icon) / 2f, icon, icon),
                Theme.Muted, (float)(1.8 * sc));
        };
        _sectionTitle.Font = Theme.Font(12.5f, FontStyle.Bold);
        _sectionTitle.ForeColor = Theme.Ink;
        _sectionTitle.AutoSize = false;
        _sectionTitle.Dock = DockStyle.Fill;
        _sectionTitle.TextAlign = ContentAlignment.MiddleLeft;
        _sectionTitle.AutoEllipsis = true;
        _sectionTitle.BackColor = Theme.CardBg;
        _sectionTitle.Margin = new Padding(0);
        pill.Controls.Add(_sectionTitle);
        titles.Controls.Add(pill);
        _sectionSubtitle.Font = Theme.Font(10f);
        _sectionSubtitle.ForeColor = Theme.Muted;
        _sectionSubtitle.AutoSize = false;
        _sectionSubtitle.Width = 420;
        _sectionSubtitle.Height = UiLayout.HeaderSubtitleHeight;
        _sectionSubtitle.TextAlign = ContentAlignment.MiddleLeft;
        _sectionSubtitle.AutoEllipsis = true;
        _sectionSubtitle.BackColor = Theme.ContentBg;
        _sectionSubtitle.Margin = new Padding(12, 10, 0, 0);
        titles.Controls.Add(_sectionSubtitle);
        var chips = new BufferedFlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.ContentBg,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Margin = new Padding(16, 14, 0, 0),
        };
        chips.Controls.Add(_chipPair);
        chips.Controls.Add(_chipRelay);
        chips.Controls.Add(_chipLogin);
        chips.Controls.Add(_chipStop);
        _headerChips = chips;
        header.Controls.Add(titles, 0, 0);
        header.Controls.Add(chips, 1, 0);

        // Update banner (hidden until an update is found)
        _updateBanner.Dock = DockStyle.Top;
        _updateBanner.BackColor = Theme.WarningBg;
        _updateBanner.Padding = new Padding(UiLayout.ContentPadding, 10, UiLayout.ContentPadding, 10);
        _updateBanner.Height = Theme.Px(this, 84);
        _updateBanner.Visible = false;
        _updateLabel.ForeColor = Theme.WarningInk;
        _updateLabel.Dock = DockStyle.Fill;
        var updateNow = new RoundedButton
        {
            Text = "Abhi Update Karo (one-tap)",
            Dock = DockStyle.Right,
            Width = 240,
        };
        _updateNowButton = updateNow;
        _updateBanner.Resize += (_, _) => updateNow.Width =
            Math.Clamp(_updateBanner.ClientSize.Width * 2 / 5,
                Theme.Px(this, 170), Theme.Px(this, 240));
        updateNow.Click += async (_, _) => await UpdateNowAsync();
        _updateBanner.Controls.Add(updateNow);
        _updateBanner.Controls.Add(_updateLabel);

        var host = new BufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg, Name = "sectionHost" };
        content.Controls.Add(host);
        content.Controls.Add(_updateBanner);
        content.Controls.Add(header);
        _sectionHost = host;
        _header = header;
        return content;
    }

    private Panel _sectionHost = new();

    /// <summary>Login/Settings subtitle yahin se (Core ki purani OTP
    /// wali line kabhi nazar na aye).</summary>
    private static string PageSubtitleLocal(string id) => id switch
    {
        "login" => "Gmail+password se login karein, phir chat ka kaam hoga",
        "settings" => "Connection, permission aur startup",
        "home" => "PC ki halat, jaldi kaam aur haal hi mein kiye gaye kaam",
        _ => UiLayout.PageSubtitle(id),
    };

    private void ResetConfirmChanged(object? sender, EventArgs e)
    {
        if (_resetButton is not null)
            _resetButton.Enabled = _resetConfirm.Checked;
    }

    private void ChatsSelectionChanged(object? sender, EventArgs e)
    {
        if (_chatsList.SelectedItem is string line &&
            line.Contains('|'))
        {
            _selectedChatId = line.Split('|')[0].Trim();
            _threadSignature = "";
            RefreshChatThread();
        }
    }

    // ---------- v0.8.0 Muse sidebar chats ----------

    private void OpenSidebarChat(string chatId)
    {
        _selectedChatId = chatId;
        _threadSignature = "";
        _sidebarChatsSignature = "";
        ShowSection("chats");
        RefreshUi();
    }

    /// <summary>Sidebar chats list tartib se (main pehle, phir
    /// dictionary), search filter ke saath. Sirf tabdeeli par
    /// dobara banti hai; har row asal chat kholti hai, right-click
    /// par rename/archive (main chat archive nahi hoti).</summary>
    private void RefreshSidebarChats()
    {
        try
        {
            var q = _chatSearchBox.Text.Trim();
            var chats = _host.Shell.ListChats()
                .Where(c => q.Length == 0 || c.Name.Contains(q,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            var signature = q + "|" + (_selectedChatId ?? "") + "|" +
                string.Join(",", chats.Select(c =>
                    c.ChatId + ":" + c.Name + ":" + c.IsMain));
            if (signature == _sidebarChatsSignature) return;
            _sidebarChatsSignature = signature;
            // v0.9.0: chats list dayein panel mein hai.
            _sidebarChatsHeading.Visible = false;
            foreach (var old in _chatsHost.Controls
                         .OfType<SidebarChatRow>().ToList())
            {
                _chatsHost.Controls.Remove(old);
                old.Dispose();
            }
            var scale = DeviceDpi / 96.0;
            var width = Math.Max(160, _rightPanel.Width -
                (int)Math.Round(40 * scale));
            if (chats.Count == 0)
            {
                var none = new Label
                {
                    Text = "Koi chat nahi mili",
                    Font = Theme.Font(9.5f),
                    ForeColor = Theme.Muted,
                    AutoSize = false,
                    Width = width,
                    Height = (int)Math.Round(
                        UiLayout.SidebarChatRowHeight * scale),
                    Padding = new Padding(14, 8, 0, 0),
                    BackColor = Theme.ContentBg,
                    Tag = "sidebar-chat-none",
                };
                _chatsHost.Controls.Add(none);
                return;
            }
            foreach (var none in _chatsHost.Controls.OfType<Label>()
                         .Where(l => (l.Tag as string) ==
                             "sidebar-chat-none").ToList())
            {
                _chatsHost.Controls.Remove(none);
                none.Dispose();
            }
            foreach (var chat in chats)
            {
                var row = new SidebarChatRow(chat.ChatId, chat.Name,
                    chat.IsMain)
                {
                    Width = width,
                    Height = (int)Math.Round(
                        UiLayout.SidebarChatRowHeight * scale),
                    Selected = chat.ChatId == CurrentChatId(),
                };
                _toolTip.SetToolTip(row, chat.Name);
                var id = chat.ChatId;
                row.Click += (_, _) => OpenSidebarChat(id);
                var menu = new ContextMenuStrip();
                menu.Items.Add("Chat kholo", null,
                    (_, _) => OpenSidebarChat(id));
                menu.Items.Add("Naam badlo", null,
                    (_, _) => RenameChatDialog(id));
                if (!chat.IsMain)
                    menu.Items.Add("Archive karo", null, (_, _) =>
                    {
                        try
                        {
                            _host.Shell.ArchiveChat(id);
                            if (_selectedChatId == id)
                                _selectedChatId = null;
                            _sidebarChatsSignature = "";
                            _threadSignature = "";
                            RefreshUi();
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(this, ex.Message,
                                "PC Agent Chat");
                        }
                    });
                row.ContextMenuStrip = menu;
                _chatsHost.Controls.Add(row);
            }
        }
        catch { /* sidebar list fail ho to app chalti rahe */ }
    }

    private void RenameChatDialog(string chatId)
    {
        var chat = _host.Shell.ListChats(includeArchived: true)
            .FirstOrDefault(c => c.ChatId == chatId);
        if (chat is null) return;
        var dlgScale = DeviceDpi / 96.0;
        int DPx(int v) => (int)Math.Round(v * dlgScale);
        using var dlg = new Form
        {
            Text = "Chat ka naam badlo",
            Width = DPx(420), Height = DPx(190),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false,
            BackColor = Theme.ContentBg,
            Font = Theme.Font(10.5f),
        };
        var box = new TextBox
        {
            Text = chat.Name, Dock = DockStyle.Top,
            Height = DPx(UiLayout.InputHeight),
            Margin = new Padding(DPx(16)),
        };
        Theme.StyleTextBox(box);
        var ok = new RoundedButton
        {
            Text = "Save Karo", Dock = DockStyle.Bottom,
            Height = DPx(UiLayout.SecondaryButtonHeight),
            DialogResult = DialogResult.OK,
        };
        dlg.Controls.Add(box);
        dlg.Controls.Add(ok);
        dlg.AcceptButton = ok;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var name = box.Text.Trim();
        if (name.Length == 0) return;
        try
        {
            _host.Shell.RenameChat(chatId, name);
            _sidebarChatsSignature = "";
            RefreshUi();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "PC Agent Chat");
        }
    }

    private void ProactiveChanged(object? sender, EventArgs e) =>
        _host.StartupGuard.TryRun(() =>
            _host.Shell.ConfigureProactiveLocal(
                _proactiveEnabled.Checked,
                _host.Shell.Proactive.QuietStartPkt,
                _host.Shell.Proactive.QuietEndPkt),
            "proactive_toggle");

    /// <summary>Page switch — v0.6.0 rendering architecture.
    /// Wajah (user video v0.5.3): saaray 11 pages ek hi host mein
    /// hidden pare thay; har layout/paint un sab ko chhoota tha,
    /// refresh timer beech mein UI rebuild karta tha, is liye
    /// click par kai second khali safed dabay, purana page
    /// jhalakta, header title overlap hota tha.
    /// Naya tareeqa: host mein ek waqt mein SIRF ek page hota hai
    /// (baaki cache mein, host se bahar, dispose nahi). Switch
    /// ek hi SuspendLayout mein hota hai: nav selection + header
    /// title/subtitle + purana page remove + naya page add — sab
    /// ek saath, beech ki koi halat paint hi nahi hoti. Data
    /// prebuild mein pehle se tayyar hota hai; switch ke dauran
    /// refresh band, baad mein ek deferred refresh sirf badli
    /// hui values likhta hai.</summary>
    private void ShowSection(string id)
    {
        // Settings hamesha Muse web walay modal mein khulta hai.
        if (id == "settings")
        {
            OpenSettingsModal("general");
            return;
        }
        if (_settingsOverlay.Visible) CloseSettingsModal();
        // Tez clicks: aakhri click jeetay, beech wala switch
        // aadha na rahe.
        if (_switching)
        {
            _pendingSection = id;
            return;
        }
        if (id == _currentSection &&
            _sections.TryGetValue(id, out var already) &&
            already.Parent == _sectionHost)
            return;
        _switching = true;
        try
        {
            // Page tayyar karo PEHLE (aam tor par prebuilt, foran).
            // Fail ho to maujooda page, header aur nav bilkul
            // waisay hi rehte hain — rollback ki zaroorat hi nahi,
            // kyun ke abhi kuch badla hi nahi.
            if (!TryEnsureSection(id, out _) ||
                !_sections.TryGetValue(id, out var shown))
            {
                MessageBox.Show(this,
                    StartupGuard.RomanUrduCrashMessage(
                        "prebuild", appStillRunning: true) +
                    "\n\nIsi option par dobara click karke phir " +
                    "koshish kar sakte hain.",
                    "PC Agent", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }
            // Atomic switch: sab tabdeeli ek SuspendLayout mein,
            // paint sirf aakhir mein ek dafa.
            _sectionHost.SuspendLayout();
            _header.SuspendLayout();
            _sidebar.SuspendLayout();
            try
            {
                foreach (var (key, btn) in _nav)
                    btn.Selected = key == id;
                foreach (var item in UiLayout.RailItems)
                    if (_rail.TryGetValue(item.Id, out var railBtn))
                    {
                        railBtn.Selected =
                            item.Section == id &&
                            item.Id is not ("search" or "goals");
                        railBtn.Invalidate();
                    }
                if (!_goingBack && _currentSection != id &&
                    _navHistory.LastOrDefault() != _currentSection)
                    _navHistory.Add(_currentSection);
                // Header title ek hi label hai; title+subtitle
                // ek saath badalte hain, paint baad mein ek dafa —
                // purana title naye par kabhi nahi charhta.
                _sectionTitle.Text = id == "chats"
                    ? CurrentChatName()
                    : NavItems.First(n => n.Id == id).Title;
                _sectionSubtitle.Text = PageSubtitleLocal(id);
                // Purana page host se bahar, cache mein mehfooz
                // (scroll jagah yaad rakh kar, dispose nahi).
                foreach (var old in _sectionHost.Controls
                             .Cast<Control>().ToArray())
                {
                    if (old is Panel oldPage)
                        _scrollPositions[_currentSection] =
                            oldPage.AutoScrollPosition;
                    _sectionHost.Controls.Remove(old);
                }
                shown.Dock = DockStyle.Fill;
                shown.Visible = true;
                _sectionHost.Controls.Add(shown);
                _currentSection = id;
                if (id == "home")
                    ScrollPageToTop(id);
                else if (_scrollPositions.TryGetValue(id, out var pos))
                {
                    try
                    {
                        shown.AutoScrollPosition =
                            new Point(-pos.X, -pos.Y);
                    }
                    catch { /* scroll jagah na mile to upar se */ }
                }
            }
            finally
            {
                _sidebar.ResumeLayout(false);
                _header.ResumeLayout(false);
                _sectionHost.ResumeLayout(true);
            }
            // Ek hi synchronous paint har hisse ka — naya page
            // pehli nazar mein poora, khali dabay kabhi nahi.
            // v0.9.4: layout pehle mukammal, phir poora page
            // invalidate — purana ghost/overlap nahi rehta.
            shown.PerformLayout();
            // v0.9.6 speed: pehle teen synchronous Refresh()
            // har click par poora page+header+sidebar dobara
            // paint karte thay — click jawab sust tha. Ab sirf
            // invalidate; WinForms ek hi paint mein sab dikhata
            // hai, ghost bhi nahi rehta (poora invalidate hai).
            shown.Invalidate(true);
            _sectionHost.Invalidate(true);
            _header.Invalidate(true);
            _sidebar.Invalidate(true);
        }
        finally { _switching = false; }
        if (_pendingSection is { } next && next != _currentSection)
        {
            _pendingSection = null;
            ShowSection(next);
            return;
        }
        _pendingSection = null;
        // Data refresh switch ke BAAD, deferred: pehli paint
        // tayyar data ke saath ho chuki, ab sirf badli values.
        QueueDeferredRefresh();
        if (id == "login")
            BeginInvoke(() =>
            {
                // Login page khulte hi password khane par cursor
                // (Gmail pehle se likhi hoti hai).
                if (_host.Login.IsConfigured &&
                    !_host.LoginSnapshot().LoggedIn)
                {
                    _loginPwBox.Focus();
                    _loginPwBox.SelectionStart =
                        _loginPwBox.TextLength;
                }
                else if (!_host.Login.IsConfigured)
                    _setupEmailBox.Focus();
            });
        if (id == "khyal" && !_careFolderReportFetched)
            _ = RefreshCareFolderReportAsync();
    }

    /// <summary>Dynamic host saaf karo purane controls dispose
    /// karke (GDI leak na ho, audit P1).</summary>
    private void ClearDispose(Control host)
    {
        var old = host.Controls.Cast<Control>().ToArray();
        host.Controls.Clear();
        foreach (var control in old)
        {
            foreach (var inner in AllControls(control))
                _wheelHooked.Remove(inner);
            _wheelHooked.Remove(control);
            try { control.Dispose(); } catch { }
        }
    }

    private void ScrollPageToTop(string id)
    {
        if (!_sections.TryGetValue(id, out var page)) return;
        try
        {
            page.AutoScrollPosition = Point.Empty;
            page.VerticalScroll.Value = page.VerticalScroll.Minimum;
            page.HorizontalScroll.Value = page.HorizontalScroll.Minimum;
        }
        catch { /* scroll set na ho to page waisa hi rehne do */ }
    }

    // ---------- v0.3.2 responsive auto-fit ----------
    // Koi bhi screen size/resolution/scaling ho, app khud set ho jati
    // hai: chhoti window par icon-only sidebar (label tooltip mein),
    // darmiyani/bari par poora sidebar, ultrawide par content cap
    // centered, tiles 2x2 -> ek row, form label upar/neeche.
    private int _lastResponsiveKey;

    private void FitWindowToScreen()
    {
        try
        {
            var wa = Screen.FromControl(this).WorkingArea;
            Width = Math.Min(Width, Math.Max(620, wa.Width - 24));
            Height = Math.Min(Height, Math.Max(520, wa.Height - 24));
            Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
            Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);
        }
        catch { /* screen maloom na ho to default size rehne do */ }
    }

    private void ApplyResponsive(bool force = false,
        int? stackLogicalOverride = null)
    {
        if (_applyingResponsive || ClientSize.Width <= 0 ||
            _sidebar.Width == 0) return;
        var scale = DeviceDpi / 96.0;
        Theme.AppScale = scale;
        var key = ClientSize.Width * 100000 + ClientSize.Height * 10 + DeviceDpi;
        if (!force && key == _lastResponsiveKey) return;
        _lastResponsiveKey = key;
        _applyingResponsive = true;
        try
        {
            var r = UiLayout.ResponsiveFor(ClientSize.Width, scale);
            int Px(int logical) => (int)Math.Round(logical * scale);
            MinimumSize = new Size(620, 540);
            SuspendLayout();
            // v0.9.0 Muse web shell: patli rail hamesha, dayein
            // panel sirf chauri window par, darmiyan baaki jagah.
            var shell = UiLayout.ShellLayoutFor(
                ClientSize.Width, scale);
            _sidebar.Width = Px(shell.RailLogical);
            // Rail fit: brand + 10 label walay button + STOP/
            // Settings sab height ke andar, Settings icon
            // poora nazar aye (area E saboot).
            var railFit = UiLayout.RailFit(ClientSize.Height,
                scale);
            _brand.Height = Px(railFit.BrandHeight);
            _brandLogo.Size = new Size(Px(34), Px(34));
            _brandLogo.Location = new Point(
                Math.Max(0, (Px(shell.RailLogical) - Px(34)) / 2),
                Px(9));
            _navHost.Padding = new Padding(Px(4), Px(4),
                Px(4), 0);
            foreach (var btn in _rail.Values)
            {
                btn.Width = Px(UiLayout.RailButtonSize);
                btn.Height = Px(railFit.ButtonHeight);
                btn.Margin = new Padding(0, Px(2), 0, Px(2));
                btn.Invalidate();
            }
            if (_railStopButton is not null)
            {
                _railStopButton.Width =
                    Px(UiLayout.RailButtonSize);
                _railStopButton.Height =
                    Px(railFit.ButtonHeight);
                _railStopButton.Margin =
                    new Padding(0, Px(2), 0, Px(2));
            }
            _sidebarBottom.Height = Px(railFit.BottomHeight);
            _sidebarBottom.Padding = new Padding(Px(4), Px(4),
                Px(4), Px(8));
            _rightPanel.Visible = shell.RightPanelVisible;
            if (shell.RightPanelVisible)
                _rightPanel.Width = Px(shell.RightPanelLogical);
            _searchHost.Visible = true;
            _sidebarChatsHeading.Visible = false;
            foreach (var row in _chatsHost.Controls
                         .OfType<SidebarChatRow>())
            {
                row.Width = Math.Max(Px(160),
                    _rightPanel.Width -
                    Px(UiLayout.RightPanelPadding * 2) -
                    SystemInformation.VerticalScrollBarWidth);
                row.Height = Px(UiLayout.SidebarChatRowHeight);
            }
            _stopButton.Height = Px(UiLayout.StopButtonHeight);
            _reenableButton.Height =
                Px(UiLayout.PrimaryButtonHeight);
            _headerChips.Visible = r.HeaderChipsVisible &&
                shell.CenterLogical >= 760;
            // Subtitle sirf bohat chauri jagah par — warna pill
            // + chips ke saath overlap/kata hota tha.
            _sectionSubtitle.Visible =
                shell.CenterLogical >= 1080;
            _header.Height = Px(UiLayout.HeaderHeight);
            LayoutSettingsModal();
            _todaySignature = "";
            foreach (var list in AllControls(this).OfType<ListBox>())
                if (list.ItemHeight != Px(UiLayout.ListItemHeight))
                    list.ItemHeight = Px(UiLayout.ListItemHeight);
            // Grids asal stack chauraai par (center ya Settings
            // modal), puranay 260-sidebar farz par nahi.
            var stackLogical = stackLogicalOverride ??
                UiLayout.CenterStackLogical(ClientSize.Width,
                    scale);
            foreach (var (grid, items, maxCols, kind) in _responsiveGrids)
            {
                var cols = kind switch
                {
                    "tiles" => UiLayout.TileColumnsFor(
                        stackLogical, items.Length),
                    "quick" => UiLayout.QuickColumnsFor(
                        stackLogical),
                    "live" => UiLayout.LiveMetricColumns(
                        stackLogical -
                        UiLayout.CardPadding * 2),
                    _ => UiLayout.ButtonColumnsFor(stackLogical),
                };
                ReflowGrid(grid, items, Math.Min(cols, maxCols));
            }
            foreach (var (row, label, controls) in _formRows)
                ReflowFormRow(row, label, controls,
                    stackLogical < 560);
            _appliedMode = r.Mode;
            // Dynamic rows/bubbles/cards naye scale ki height ke
            // saath dobara banein (signature saaf, refresh timer
            // agle tick par bana dega).
            _stepsSignature = "";
            _timelineSignature = "";
            _taskCardsSignature = "";
            _threadSignature = "";
            _careSolvedSignature = "";
            _closedAppsSignature = "\0";
            _sidebarChatsSignature = "";
            // Content pages ko nayi padding/width par fit karo.
            foreach (var page in _sections.Values)
                if (page.Parent == _sectionHost) page.PerformLayout();
        }
        finally
        {
            try { ResumeLayout(true); } catch { }
            _applyingResponsive = false;
        }
    }

    private static void ReflowGrid(TableLayoutPanel grid,
        Control[] items, int cols)
    {
        if (grid.ColumnCount == cols &&
            grid.RowCount == (items.Length + cols - 1) / cols &&
            grid.GetCellPosition(items[0]).Column == 0 &&
            (items.Length < 2 ||
             grid.GetCellPosition(items[1]).Column == (cols > 1 ? 1 : 0)))
            return;
        grid.SuspendLayout();
        grid.ColumnStyles.Clear();
        grid.RowStyles.Clear();
        grid.ColumnCount = cols;
        grid.RowCount = (items.Length + cols - 1) / cols;
        for (var c = 0; c < cols; c++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,
                100f / cols));
        for (var i = 0; i < grid.RowCount; i++)
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        for (var i = 0; i < items.Length; i++)
            grid.SetCellPosition(items[i],
                new TableLayoutPanelCellPosition(i % cols, i / cols));
        grid.ResumeLayout(true);
    }

    private static void ReflowFormRow(TableLayoutPanel row, Label label,
        Control[] controls, bool stacked)
    {
        var wantCols = stacked ? Math.Max(1, controls.Length)
            : controls.Length + 1;
        if (row.ColumnCount == wantCols) return;
        row.SuspendLayout();
        row.ColumnStyles.Clear();
        row.RowStyles.Clear();
        if (!stacked)
        {
            row.ColumnCount = controls.Length + 1;
            row.RowCount = 1;
            if (controls.Length == 1)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
            }
            else
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            }
            row.SetColumnSpan(label, 1);
            label.Height = Theme.Px(label, UiLayout.InputHeight);
            for (var i = 0; i < controls.Length; i++)
                controls[i].Margin = new Padding(12, 0, 0, 0);
            row.SetCellPosition(label, new TableLayoutPanelCellPosition(0, 0));
            for (var i = 0; i < controls.Length; i++)
                row.SetCellPosition(controls[i],
                    new TableLayoutPanelCellPosition(i + 1, 0));
        }
        else
        {
            // Label upar poori width, control(s) neeche.
            row.ColumnCount = Math.Max(1, controls.Length);
            row.RowCount = 2;
            if (controls.Length == 1)
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            else
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            }
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            row.SetColumnSpan(label, row.ColumnCount);
            row.SetCellPosition(label, new TableLayoutPanelCellPosition(0, 0));
            label.Height = Theme.Px(label, 28);
            for (var i = 0; i < controls.Length; i++)
            {
                controls[i].Margin = new Padding(0, 2, 0, 4);
                row.SetCellPosition(controls[i],
                    new TableLayoutPanelCellPosition(i, 1));
            }
        }
        row.ResumeLayout(true);
    }

    /// <summary>Scrollable section page; cards stack full-width, nothing cut.</summary>
    private (Panel Page, TableLayoutPanel Stack) NewSection(string id)
    {
        var page = new BufferedPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Theme.ContentBg,
            Padding = new Padding(24, 18, 24, 18),
            // v0.6.0: page host mein tab hi jata hai jab woh
            // maujooda page bane; baaki waqt cache mein host se
            // bahar rehta hai (layout/paint use chhoota hi nahi).
            Visible = true,
        };
        // v0.3.1: Dock=Top => stack hamesha page ki poori chauraai
        // leta hai. Purana AutoSize+manual Width stack ko ~200px par
        // sikod deta tha (user screenshot mein saaray card katay).
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0),
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        // Dayein kata kabhi nahi: horizontal scroll band, stack
        // hamesha page ki asal chauraai ke andar (modal mein bhi).
        page.HorizontalScroll.Enabled = false;
        page.HorizontalScroll.Visible = false;
        page.Controls.Add(stack);
        // Har page ke upar rang-daar hero banner (Home par device hero
        // card pehle se hai) — design har page par nazar aaye.
        if (id != "home")
        {
            var (heroIcon, from, to) = id == "login"
                ? ("login", "#E6E8FD", "#E8EBFA")
                : UiLayout.PageHero(id);
            var hero = new PageHero(heroIcon, Theme.C(from), Theme.C(to),
                NavItems.First(n => n.Id == id).Title,
                PageSubtitleLocal(id))
            { Dock = DockStyle.Fill };
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(hero);
        }
        void Fit()
        {
            // Cache mein para page (host se bahar) fit nahi hota;
            // host mein aate hi Resize/VisibleChanged fit karega.
            if (page.Parent is null || page.ClientSize.Width <= 0)
                return;
            // Bohat chauri window par content cap tak centered (page
            // padding barha kar); aam width par poori jagah istemal.
            var scale = DeviceDpi / 96.0;
            var capPx = (int)Math.Round(UiLayout.ContentMaxWidth * scale);
            // Padding page ki apni chauraai se (modal mein page
            // tang hota hai, center wali padding wahan kata
            // karti thi).
            var pageLogical = page.ClientSize.Width / scale;
            var padLogical = pageLogical >= 860 ? 24
                : pageLogical >= 640 ? 16 : 12;
            var padPx = (int)Math.Round(padLogical * scale);
            var side = Math.Max(padPx,
                (page.ClientSize.Width - capPx) / 2);
            var top = (int)Math.Round(18 * scale);
            // Floating gol button neeche-dayein konay mein hota
            // hai: page ke neeche safe jagah taake aakhri card/
            // button us ke neeche na dhake (v0.8.1 screenshot).
            var bottomPad = _host.Settings.FloatingAssistantEnabled
                ? (int)Math.Round(
                    UiLayout.ContentBottomSafePadding * scale)
                : top;
            if (page.Padding.Left != side || page.Padding.Top != top ||
                page.Padding.Bottom != bottomPad)
                page.Padding = new Padding(side, top, side,
                    bottomPad);
            // Stack ki chauraai page ke andar band rakho aur
            // wheel scroll chhota rakho (beech card par ruke).
            var availW = Math.Max(200,
                page.ClientSize.Width - side * 2 -
                SystemInformation.VerticalScrollBarWidth);
            if (stack.MaximumSize.Width != availW)
                stack.MaximumSize = new Size(availW, 0);
            page.VerticalScroll.SmallChange =
                (int)Math.Round(36 * scale);
            page.VerticalScroll.LargeChange = Math.Max(
                (int)Math.Round(200 * scale),
                page.ClientSize.Height * 3 / 5);
            AttachSmoothScroll(page);
            var cardW = stack.Width -
                (int)Math.Round(UiLayout.CardPadding * 2 * scale);
            if (cardW > 200)
                foreach (var label in AllControls(page).OfType<WrapLabel>())
                {
                    // Card heading wali label tang jagah mein hai —
                    // us ki asal chauraai parent se lo, warna height
                    // kam naap kar subtitle kat jata tha (v0.5.1).
                    var parentW = label.Parent?.ClientSize.Width ?? 0;
                    var w = parentW > 80
                        ? Math.Min(cardW, parentW -
                            (int)Math.Round(4 * scale))
                        : cardW;
                    if (w > 60) label.FitWidth(w);
                }
        }
        page.Resize += (_, _) => Fit();
        page.VisibleChanged += (_, _) => { if (page.Visible) Fit(); };
        // Scroll par khali safed hisse/ghost na ayein (v0.9.4
        // video): composited panel scroll ke baad poora repaint.
        page.Scroll += (_, _) => page.Invalidate(true);
        // Host mein add NAHI karna (v0.6.0 single-page host):
        // ShowSection maujooda page ko host mein lata hai.
        _sections[id] = page;
        return (page, stack);
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var inner in AllControls(c)) yield return inner;
        }
    }

    /// <summary>Card: colored icon tile + title + subtitle header,
    /// body content ke hisaab se height (koi khali dead space nahi).</summary>
    private TableLayoutPanel Card(TableLayoutPanel stack, string title,
        string? subtitle = null, string icon = "info", Color? tile = null)
    {
        var card = new CardPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var body = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        // v0.5.1: heading/subtitle WrapLabel hain, height font se
        // banti hai — fixed height par har card ka subtitle neeche
        // se kata tha (video: Kaam ki ijazat, Connection, Kul
        // halat, Login halat... sab).
        var header = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 0, 0, 8),
            MinimumSize = new Size(0, subtitle is null
                ? UiLayout.CardHeaderNoSubHeight
                : UiLayout.CardHeaderHeight),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50f));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        // Har card ka apna rang (tartib se rotate) — Home/
        // Settings pheeke safed/slate nahi (area E saboot).
        var palette = new[]
        {
            (Theme.PrimaryBg, Theme.Primary),
            (Color.FromArgb(204, 251, 241),
                Color.FromArgb(13, 148, 136)),
            (Theme.AmberBg, Theme.Amber),
            (Color.FromArgb(252, 231, 243),
                Color.FromArgb(219, 39, 119)),
            (Theme.SuccessBg, Theme.Success),
            (Color.FromArgb(224, 242, 254),
                Color.FromArgb(2, 132, 199)),
            (Color.FromArgb(237, 233, 254),
                Color.FromArgb(124, 58, 237)),
            (Color.FromArgb(255, 237, 213),
                Color.FromArgb(234, 88, 12)),
        };
        var (palBg, palInk) =
            palette[stack.Controls.Count % palette.Length];
        var tileColor = tile ?? palBg;
        var ink = tile is null ? palInk
            : tile == Theme.SuccessBg ? Theme.Success
            : tile == Theme.DangerBg ? Theme.Danger
            : tile == Theme.AmberBg ? Theme.Amber : palInk;
        card.Accent = ink;
        var iconHost = new BufferedPanel
        {
            Width = UiLayout.CardHeaderIconTile + 14,
            Height = UiLayout.CardHeaderIconTile + 4,
            BackColor = Theme.CardBg,
            Margin = new Padding(0),
        };
        iconHost.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var sc = Theme.Scale(iconHost);
            var r = new Rectangle(0, (int)(2 * sc),
                (int)(UiLayout.CardHeaderIconTile * sc),
                (int)(UiLayout.CardHeaderIconTile * sc));
            using var path = Theme.Rounded(r, (int)(11 * sc));
            using (var b = new SolidBrush(tileColor)) g.FillPath(b, path);
            Icons.Draw(g, icon,
                new RectangleF((float)(9 * sc), (float)(11 * sc),
                    (float)(22 * sc), (float)(22 * sc)), ink,
                (float)(1.9 * sc));
        };
        var texts = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0),
            Dock = DockStyle.Fill,
        };
        texts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        var heading = new WrapLabel(title, 14f, bold: true)
        { Margin = new Padding(0) };
        texts.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        texts.Controls.Add(heading, 0, 0);
        if (subtitle is not null)
        {
            var sub = new WrapLabel(subtitle, 9.5f, muted: true)
            { Margin = new Padding(0) };
            texts.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            texts.Controls.Add(sub, 0, 1);
        }
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.Controls.Add(iconHost, 0, 0);
        header.Controls.Add(texts, 1, 0);
        Row(body, header);
        card.Controls.Add(body);
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(card);
        return body;
    }

    /// <summary>Status tiles ki row (barabar columns). maxCols se
    /// zyada columns kabhi nahi (Khyal tiles tafseel wali hain, tang
    /// tile par text kat jata).</summary>
    private TableLayoutPanel TileRow(TableLayoutPanel stack,
        (string Id, string Label, string Icon)[] tiles,
        Dictionary<string, StatusTile> host, int maxCols = 0)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = tiles.Length,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.ContentBg,
            Margin = new Padding(0, 0, 0, 4),
        };
        for (var i = 0; i < tiles.Length; i++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,
                100f / tiles.Length));
        foreach (var t in tiles)
        {
            var tile = new StatusTile
            {
                IconKind = t.Icon, TileLabel = t.Label, Dock = DockStyle.Fill,
            };
            host[t.Id] = tile;
            grid.Controls.Add(tile);
        }
        _responsiveGrids.Add((grid,
            grid.Controls.Cast<Control>().ToArray(),
            maxCols > 0 ? Math.Min(maxCols, tiles.Length) : tiles.Length,
            "tiles"));
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(grid);
        return grid;
    }

    /// <summary>v0.8.0 Muse settings row: bayein naam + chhoti
    /// tafseel, dayein control, neeche naram line. Har row ka
    /// control asal kaam karta hai, dead row nahi.</summary>
    private Panel SettingRow(string title, string detail,
        Control control, int controlWidth = 0)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 2, 0, 2),
            MinimumSize = new Size(0, UiLayout.SettingsRowHeight),
            Padding = new Padding(0, 8, 0, 8),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
        row.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.CardBorder);
            e.Graphics.DrawLine(pen, 0, row.Height - 1,
                row.Width, row.Height - 1);
        };
        var texts = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg, Margin = new Padding(0),
            Dock = DockStyle.Fill,
        };
        texts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        texts.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        texts.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        texts.Controls.Add(new WrapLabel(title, 11f, bold: true)
            { Margin = new Padding(0) }, 0, 0);
        texts.Controls.Add(new WrapLabel(detail, 9.5f, muted: true)
            { Margin = new Padding(0) }, 0, 1);
        control.Dock = controlWidth > 0
            ? DockStyle.Right : DockStyle.Fill;
        if (controlWidth > 0) control.Width = controlWidth;
        control.Margin = new Padding(12, 4, 0, 4);
        row.Controls.Add(texts, 0, 0);
        row.Controls.Add(control, 1, 0);
        // _formRows mein NAHI: label texts ke andar hai, reflow
        // use bahar kheench dega. Percent columns khud responsive
        // hain, tang screen par bhi kata nahi.
        return row;
    }

    /// <summary>Label bayein, control dayein — saaf form row.
    /// Tang screen par label upar, control neeche (responsive).</summary>
    private Panel FormRow(string label, Control control,
        int controlWidth = 0)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 2, 0, 6),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
        var lab = new Label
        {
            Text = label,
            Font = Theme.Font(10.5f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.CardBg,
        };
        control.Dock = controlWidth > 0 ? DockStyle.Right : DockStyle.Fill;
        if (controlWidth > 0) control.Width = controlWidth;
        control.Margin = new Padding(12, 0, 0, 0);
        row.Controls.Add(lab, 0, 0);
        row.Controls.Add(control, 1, 0);
        _formRows.Add((row, lab, new[] { control }));
        return row;
    }

    /// <summary>Buttons ki row: barabar columns, hierarchy ke saath.</summary>
    private TableLayoutPanel ButtonRow(params RoundedButton[] buttons)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = buttons.Length,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 4, 0, 0),
        };
        for (var i = 0; i < buttons.Length; i++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,
                100f / buttons.Length));
            buttons[i].Dock = DockStyle.Fill;
            buttons[i].Margin = new Padding(i == 0 ? 0 : 6, 0,
                i == buttons.Length - 1 ? 0 : 6, 4);
            row.Controls.Add(buttons[i], i, 0);
        }
        _responsiveGrids.Add((row,
            buttons.Cast<Control>().ToArray(), buttons.Length, "buttons"));
        return row;
    }

    /// <summary>Save/primary button dayein taraf, sahi width.</summary>
    private static Panel RightButton(RoundedButton button)
    {
        // Table host: preferred chauraai button jitni hi, purani
        // chauri jagah card ko modal se bahar nahi dhakelti.
        var host = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 6, 0, 0),
        };
        host.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        button.Width = UiLayout.SaveButtonWidth;
        button.Dock = DockStyle.Right;
        button.Margin = new Padding(0, 2, 0, 2);
        host.Controls.Add(button, 0, 0);
        return host;
    }

    /// <summary>Numbered step header (1-2-3) step cards ke liye.</summary>
    private static Panel StepHeader(int number, string title, string subtitle)
    {
        var host = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 0, 0, 6),
            MinimumSize = new Size(0, UiLayout.StepHeaderHeight),
        };
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46f));
        host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        host.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        host.Controls.Add(new StepBadge { Number = number }, 0, 0);
        var texts = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0),
            Dock = DockStyle.Fill,
        };
        texts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        texts.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        texts.Controls.Add(new WrapLabel(title, 12.5f, bold: true)
            { Margin = new Padding(0) }, 0, 0);
        texts.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        texts.Controls.Add(new WrapLabel(subtitle, 9.5f, muted: true)
            { Margin = new Padding(0) }, 0, 1);
        host.Controls.Add(texts, 1, 0);
        return host;
    }

    private static void Row(TableLayoutPanel body, Control control)
    {
        control.Dock = control is TableLayoutPanel or FlowLayoutPanel
            ? DockStyle.Top : DockStyle.Fill;
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.Controls.Add(control);
    }

    private RoundedButton Primary(string text, Color? fill = null,
        string variant = "primary", string? icon = null)
    {
        var b = new RoundedButton { Text = text, Variant = variant, IconKind = icon };
        if (fill is not null)
        {
            b.Fill = fill.Value;
            b.FillHover = ControlPaint.Dark(fill.Value, 0.08f);
        }
        if (variant is "secondary" or "danger" or "ghost")
        {
            b.Height = UiLayout.SecondaryButtonHeight;
            b.Font = Theme.Font(10.5f, FontStyle.Bold);
        }
        return b;
    }

    private static WrapLabel FieldLabel(string text) =>
        new(text, 10.5f, bold: true) { Margin = new Padding(0, 8, 0, 4) };

    private static CheckBox Check(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        AutoSize = false,
        Height = UiLayout.ToggleHeight,
        Font = Theme.Font(11f),
        ForeColor = Theme.Ink,
        Margin = new Padding(0, 4, 0, 8),
    };

    // ---------- sections (all v0.1.x controls, rewired identically) ----------

    /// <summary>Startup speed: sirf Home pehle banta hai, baaki pages
    /// pehli dafa khulne par (lazy). 11 pages ek saath banana window
    /// ko dair se kholta tha.</summary>
    /// <summary>Home mehfooz banao: fail ho to bhi saada page
    /// lazmi khule (v0.5.3) — khali Home + wajah, baaki pages
    /// side se khul sakte hain. v0.9.3: Home window se pehle
    /// nahi banta, prebuild tartib mein sab se pehle hai.</summary>
    private void BuildHomeSafe()
    {
        try { BuildHome(); }
        catch (Exception ex)
        {
            _host.StartupGuard.RecordError(ex, "build_home",
                safeModeNextLaunch: true);
            try
            {
                var (panel, stack) = NewSection("home");
                var note = new WrapLabel(
                    "Home page banne mein masla aaya: " +
                    StartupGuard.CrashDetailLine(ex, "build_home") +
                    "\nBaaki pages side se khol sakte hain.", 11.5f);
                stack.Controls.Add(note);
            }
            catch { /* window phir bhi khulegi */ }
        }
    }

    /// <summary>Page mehfooz banao (v0.5.2): exception app ko na
    /// giraye. Fail ho to aadha bana page hata do taake click par
    /// dobara try ho sakay; error crash.log mein, agli launch
    /// safe mode mein.</summary>
    private bool TryEnsureSection(string id, out string? error)
    {
        error = null;
        if (_sections.ContainsKey(id)) return true;
        var gridStart = _responsiveGrids.Count;
        var rowStart = _formRows.Count;
        // Building ke dauran maujooda page saaf dikhta rahe: host
        // layout suspend, naya page hidden banta hai, koi khali
        // dabay/overlap paint nahi hota.
        _sectionHost.SuspendLayout();
        try
        {
            using var logicalBuild = new Theme.LogicalBuildScope();
            switch (id)
            {
                case "home": BuildHomeSafe(); break;
                case "pairing": BuildPairing(); break;
                case "login": BuildLogin(); break;
                case "health": BuildHealth(); break;
                case "khyal": BuildKhyal(); break;
                case "ijazat": BuildIjazat(); break;
                case "connectors": BuildConnectors(); break;
                case "security": BuildSecurity(); break;
                case "kaam": BuildKaam(); break;
                case "chats": BuildChats(); break;
                case "settings": BuildSettings(); break;
                case "log": BuildLog(); break;
                case "remotehelp": BuildRemoteHelp(); break;
                default: return true;
            }
            // Baad mein bana page bhi asal DPI par scale ho.
            if (_treeScaled && _sections.TryGetValue(id, out var panel))
            {
                ScaleControl(panel, _appliedScale);
                ApplyResponsiveToNew(panel, gridStart, rowStart);
                // Host se bahar hai, is liye asal host size de kar
                // layout pehle se tayyar rakho — click par sirf
                // add+paint hoga, layout ka bojh nahi.
                if (_sectionHost.ClientSize.Width > 0)
                    panel.Size = _sectionHost.ClientSize;
                panel.PerformLayout();
            }
            return _sections.ContainsKey(id);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            _host.StartupGuard.RecordError(ex, "prebuild:" + id,
                safeModeNextLaunch: true);
            // Aadha bana page rollback: section hatao (controls
            // dispose NAHI — field controls dobara try mein phir
            // istemal honge), responsive registrations bhi wapas.
            if (_sections.TryGetValue(id, out var partial))
            {
                _sections.Remove(id);
                try { _sectionHost.Controls.Remove(partial); }
                catch { }
            }
            if (_responsiveGrids.Count > gridStart)
                _responsiveGrids.RemoveRange(gridStart,
                    _responsiveGrids.Count - gridStart);
            if (_formRows.Count > rowStart)
                _formRows.RemoveRange(rowStart,
                    _formRows.Count - rowStart);
            return false;
        }
        finally { _sectionHost.ResumeLayout(false); }
    }

    /// <summary>Naye bane page ke grids/form-rows ko maujooda screen
    /// ke hisaab se bichhao — poori app ka responsive dobara chalana
    /// purane page ko jhalka deta tha.</summary>
    private void ApplyResponsiveToNew(Panel page, int gridStart,
        int rowStart)
    {
        var scale = DeviceDpi / 96.0;
        var stackLogical = UiLayout.CenterStackLogical(
            ClientSize.Width, scale);
        for (var i = gridStart; i < _responsiveGrids.Count; i++)
        {
            var (grid, items, maxCols, kind) = _responsiveGrids[i];
            var cols = kind switch
            {
                "tiles" => UiLayout.TileColumnsFor(
                    stackLogical, items.Length),
                "quick" => UiLayout.QuickColumnsFor(stackLogical),
                "live" => UiLayout.LiveMetricColumns(
                    stackLogical - UiLayout.CardPadding * 2),
                _ => UiLayout.ButtonColumnsFor(stackLogical),
            };
            ReflowGrid(grid, items, Math.Min(cols, maxCols));
        }
        for (var i = rowStart; i < _formRows.Count; i++)
        {
            var (row, label, controls) = _formRows[i];
            ReflowFormRow(row, label, controls,
                stackLogical < 560);
        }
        foreach (var list in AllControls(page).OfType<ListBox>())
            list.ItemHeight = (int)Math.Round(
                UiLayout.ListItemHeight * scale);
    }

    private void BuildHome()
    {
        var (_, stack) = NewSection("home");

        // Hero device identity card first (TeamViewer/RustDesk pattern):
        // logo, PC naam, online dot, halat chips, version/Kharcha — ek
        // nazar mein sab, crowded bilkul nahi.
        var hero = new Panel
        {
            Height = UiLayout.HeroCardHeight,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 16),
            // Chip ke konay gradient ke bayein rang se milein.
            BackColor = Theme.GradientFrom,
        };
        hero.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Theme.Erase(g, hero);
            var shadow = new Rectangle(0, 3, hero.Width - 1, hero.Height - 3);
            using (var sp = Theme.Rounded(shadow, UiLayout.CardRadius))
            using (var sb = new SolidBrush(Color.FromArgb(16, 22, 33, 58)))
                g.FillPath(sb, sp);
            var rect = new Rectangle(0, 0, hero.Width - 2, hero.Height - 4);
            using var path = Theme.Rounded(rect, UiLayout.CardRadius);
            // Colourful indigo->violet hero (Home pheeka nahi).
            using (var brush = new System.Drawing.Drawing2D.
                       LinearGradientBrush(rect, Theme.GradientFrom,
                           Theme.GradientTo,
                           System.Drawing.Drawing2D.
                               LinearGradientMode.Horizontal))
                g.FillPath(brush, path);
        };
        var heroLogo = new PictureBox
        {
            Image = Logo.CreateBitmapSafe(192),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(72, 72),
            Location = new Point(22, 20),
            BackColor = Color.Transparent,
        };
        _heroDevice.Font = Theme.Font(20f, FontStyle.Bold);
        _heroDevice.ForeColor = Color.White;
        _heroDevice.AutoSize = true;
        _heroDevice.MinimumSize = new Size(0, UiLayout.HeroDeviceHeight);
        _heroDevice.Anchor = AnchorStyles.Top | AnchorStyles.Left |
            AnchorStyles.Right;
        _heroDevice.Location = new Point(112, 18);
        _heroDevice.BackColor = Color.Transparent;
        _heroOnline.Font = Theme.Font(11f, FontStyle.Bold);
        _heroOnline.ForeColor = Theme.Success;
        _heroOnline.AutoSize = true;
        _heroOnline.MinimumSize = new Size(0, UiLayout.HeroOnlineHeight);
        _heroOnline.Anchor = AnchorStyles.Top | AnchorStyles.Left |
            AnchorStyles.Right;
        _heroOnline.Location = new Point(112, 18 + UiLayout.HeroDeviceHeight);
        _heroOnline.BackColor = Color.Transparent;
        _heroMeta.Font = Theme.Font(10f);
        _heroMeta.ForeColor = Color.FromArgb(224, 231, 255);
        _heroMeta.AutoSize = true;
        _heroMeta.MinimumSize = new Size(0, UiLayout.HeroMetaHeight);
        _heroMeta.Anchor = AnchorStyles.Top | AnchorStyles.Left |
            AnchorStyles.Right;
        _heroMeta.Location = new Point(112,
            18 + UiLayout.HeroDeviceHeight + UiLayout.HeroOnlineHeight);
        _heroMeta.BackColor = Color.Transparent;
        var heroChips = new BufferedFlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(110,
                24 + UiLayout.HeroDeviceHeight +
                UiLayout.HeroOnlineHeight + UiLayout.HeroMetaHeight),
        };
        heroChips.Controls.Add(_heroChipPair);
        heroChips.Controls.Add(_heroChipRelay);
        heroChips.Controls.Add(_heroChipLogin);
        hero.Controls.Add(heroLogo);
        hero.Controls.Add(_heroDevice);
        hero.Controls.Add(_heroOnline);
        hero.Controls.Add(_heroMeta);
        hero.Controls.Add(heroChips);
        hero.Resize += (_, _) =>
        {
            heroChips.MaximumSize = new Size(
                Math.Max(Theme.Px(hero, 160),
                    hero.Width - Theme.Px(hero, 132)), 0);
            hero.Height = heroChips.Bottom + Theme.Px(hero, 14);
        };
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(hero);

        // Login nahi hai to wazeh banner: pehle login, phir kaam.
        var banner = Card(stack, "Pehle login karein",
            "Pehle Login page se Gmail+password login karein, phir kaam hoga",
            "alert", Theme.AmberBg);
        _loginBannerCard = banner.Parent;
        var goLogin = Primary("Login Page Kholo", icon: "login");
        goLogin.Click += (_, _) => ShowSection("login");
        Row(banner, goLogin);

        // v0.7.6 live health best design: har cheez ka apna gol
        // card (bara number + apna chhota graph), rang sirf usi
        // card ki halat par. Editing Mode band ki list saaf rows.
        var live = Card(stack, "PC ki live halat",
            "Har 3 second taaza — editing ke doran load zyada ho " +
            "to be-fazool background cheezein band, phir wapas on",
            "health", Theme.SuccessBg);
        var liveGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top, ColumnCount = 5, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
        };
        for (var c = 0; c < 5; c++)
            liveGrid.ColumnStyles.Add(
                new ColumnStyle(SizeType.Percent, 20f));
        var liveCards = new Control[]
            { _liveCpu, _liveRam, _liveDisk, _liveGpu, _liveTemp };
        foreach (var card in liveCards)
        {
            card.Dock = DockStyle.Fill;
            liveGrid.Controls.Add(card);
        }
        _responsiveGrids.Add((liveGrid, liveCards, 5, "live"));
        Row(live, liveGrid);
        Row(live, _editingModeLabel);
        Row(live, _closedAppsHost);
        var restartClosed = Primary(
            "Band ki hui cheezein wapas on karo",
            variant: "secondary", icon: "refresh");
        restartClosed.Click += async (_, _) =>
        {
            _editingModeLabel.Text = await _host
                .RestartClosedAppsAsync(
                    "Aap ne kaha, is liye wapas on kar diya.");
            RefreshLiveHealth();
        };
        Row(live, restartClosed);
        RefreshLiveHealth();

        // v0.7.3 maujooda channel Home par saaf: avatar, naam,
        // counts, aur yahin se channel badalna.
        var homeChannel = Card(stack, "Maujooda channel",
            "Kaam isi channel ke connectors se hoga — galat " +
            "channel ho to yahin se badlein", "plug",
            Theme.PrimaryBg);
        var homeChannelRow = new TableLayoutPanel
        {
            ColumnCount = 2, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
        };
        homeChannelRow.ColumnStyles.Add(
            new ColumnStyle(SizeType.Absolute, 68f));
        homeChannelRow.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        _homeChannelAvatar.Size = new Size(56, 56);
        _homeChannelAvatar.Dock = DockStyle.Top;
        var homeChannelTexts = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Fill, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
        };
        homeChannelTexts.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        Row(homeChannelTexts, _homeChannelLabel);
        Row(homeChannelTexts, _homeChannelCounts);
        homeChannelRow.Controls.Add(_homeChannelAvatar, 0, 0);
        homeChannelRow.Controls.Add(homeChannelTexts, 1, 0);
        Row(homeChannel, homeChannelRow);
        Theme.StyleCombo(_homeChannelCombo);
        _homeChannelCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingChannels) return;
            var channels = _host.Connectors.ListChannels();
            var idx = _homeChannelCombo.SelectedIndex;
            if (idx < 0 || idx >= channels.Count) return;
            SwitchChannelWithWarning(channels[idx],
                msg => _quickStatus.Text = msg);
            RefreshUi();
        };
        Row(homeChannel, FormRow("Channel badlein",
            _homeChannelCombo));
        var goConnectors = Primary("Connectors Page Kholo",
            variant: "secondary", icon: "plug");
        goConnectors.Click += (_, _) => ShowSection("connectors");
        Row(homeChannel, goConnectors);

        // PC ka khyal: kul score + rozana report ki jhalak Home par.
        var careCard = Card(stack, "PC ka khyal",
            "Har cheez ki halat, backup aur rozana report ek jagah",
            "khyal", Theme.SuccessBg);
        Row(careCard, _homeCareScore);
        Row(careCard, _homeCareReport);
        var goKhyal = Primary("Khyal Page Kholo",
            variant: "secondary", icon: "khyal");
        goKhyal.Click += (_, _) => ShowSection("khyal");
        Row(careCard, goKhyal);

        // Quick actions: 4 saaf cards, har ek asal command chalata hai.
        var quick = Card(stack, "Jaldi kaam",
            "Ek click, asal kaam. Bara laal STOP hamesha bayein taraf hai",
            "capcut");
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = UiLayout.QuickActionColumns,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        foreach (var action in UiLayout.QuickActions)
        {
            var btn = new ActionCardButton
            {
                Text = action.Label,
                Subtitle = action.Subtitle,
                IconKind = action.Icon,
                Dock = DockStyle.Fill,
            };
            var id = action.Id;
            btn.Click += async (_, _) => await QuickActionAsync(id);
            grid.Controls.Add(btn);
        }
        _responsiveGrids.Add((grid,
            grid.Controls.Cast<Control>().ToArray(),
            UiLayout.QuickActionColumns, "quick"));
        Row(quick, grid);
        Row(quick, _quickStatus);
        _shotPreview.SizeMode = PictureBoxSizeMode.Zoom;
        _shotPreview.Height = 300;
        _shotPreview.Visible = false;
        _shotPreview.BackColor = Color.FromArgb(15, 23, 42);
        Row(quick, _shotPreview);

        // Haal hi mein kiye gaye kaam: aakhri 10, saade alfaaz, waqt,
        // kamyab (hara) / nakaam (laal). Poora record Activity Log mein.
        var steps = Card(stack, "Haal hi mein kiye gaye kaam",
            "Aakhri kaam saade alfaaz mein, waqt aur nateeje ke saath. " +
            "Rukna ho to bara laal STOP dabayen",
            "clock", Theme.SuccessBg);
        _stepsHost.FlowDirection = FlowDirection.TopDown;
        _stepsHost.WrapContents = false;
        _stepsHost.AutoSize = true;
        _stepsHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _stepsHost.BackColor = Theme.CardBg;
        Row(steps, _stepsHost);
        Row(steps, _homeSummary);
        Row(steps, _statusLabel);
        var checkUpdate = Primary("Update Check Karo",
            variant: "secondary", icon: "refresh");
        checkUpdate.Click += async (_, _) => await CheckUpdateAsync();
        Row(steps, checkUpdate);
    }


    /// <summary>v0.7.6 Home live cards taaza karo (har sample
    /// par): har card apna number/graph/halal rang. Band ki hui
    /// cheezein saaf rows mein, sirf tabdeeli par dobara banti
    /// hain (refresh par screen hilti nahi).</summary>
    private void RefreshLiveHealth()
    {
        if (!_sections.ContainsKey("home")) return;
        var samples = _host.LiveHistory.Snapshot();
        var sample = samples.LastOrDefault();
        var threshold =
            _host.Settings.EditingModeThresholdPercent;
        List<double> Points(Func<LiveHealthSample, double?> pick,
            double max = 100) =>
            samples.Where(s => pick(s).HasValue)
                .Select(s => Math.Clamp(pick(s)!.Value / max, 0, 1))
                .ToList();
        string Pct(double? v) => v is { } x ? $"{x:0}%" : "—";
        if (sample is null)
        {
            foreach (var card in new[]
                     { _liveCpu, _liveRam, _liveDisk, _liveGpu,
                       _liveTemp })
                card.Set("—", "Live halat aa rahi hai...",
                    "unknown", Array.Empty<double>());
        }
        else
        {
            _liveCpu.Set(Pct(sample.CpuPercent),
                sample.EditingRunning
                    ? "Editing chal rahi hai" : "Processor load",
                LiveHealth.MetricState("cpu",
                    sample.CpuPercent, threshold),
                Points(s => s.CpuPercent));
            var ramDetail = sample.RamUsedBytes is { } used &&
                    sample.RamTotalBytes is { } total
                ? $"{used / 1073741824.0:0.0} / " +
                  $"{total / 1073741824.0:0.0} GB istemal"
                : "Memory istemal";
            _liveRam.Set(Pct(sample.RamUsedPercent), ramDetail,
                LiveHealth.MetricState("ram",
                    sample.RamUsedPercent, threshold),
                Points(s => s.RamUsedPercent));
            _liveDisk.Set(Pct(sample.DiskFreePercent),
                "Drive mein khali jagah",
                LiveHealth.MetricState("disk",
                    sample.DiskFreePercent, threshold),
                Points(s => s.DiskFreePercent));
            _liveGpu.Set(Pct(sample.GpuPercent),
                sample.GpuPercent.HasValue
                    ? "Graphics load" : "Sensor maloom nahi",
                LiveHealth.MetricState("gpu",
                    sample.GpuPercent, threshold),
                Points(s => s.GpuPercent));
            _liveTemp.Set(
                sample.CpuTempC is { } temp ? $"{temp:0}°C" : "—",
                sample.CpuTempC.HasValue
                    ? "Processor garmi" : "Sensor maloom nahi",
                LiveHealth.MetricState("temp",
                    sample.CpuTempC, threshold),
                Points(s => s.CpuTempC, max: 110));
        }
        _editingModeLabel.Text = _host.EditingModeStatus;
        RefreshClosedAppRows();
    }

    /// <summary>Band ki hui cheezein khoobsurat rows mein; naam/
    /// wajah badle tab hi dobara banein.</summary>
    private void RefreshClosedAppRows()
    {
        var closed = _host.Settings.EditingModeClosedApps;
        var width = DynamicWidth(_closedAppsHost);
        var signature = width + "|" + string.Join("|",
            closed.Select(a => a.Name + ":" + a.Reason));
        if (signature == _closedAppsSignature) return;
        _closedAppsSignature = signature;
        _closedAppsHost.SuspendLayout();
        try
        {
            foreach (var old in _closedAppsHost.Controls
                         .Cast<Control>().ToArray())
            {
                _closedAppsHost.Controls.Remove(old);
                old.Dispose();
            }
            foreach (var app in closed)
            {
                var row = new ClosedAppRow
                {
                    AppName = app.Name,
                    Reason = app.Reason.Length > 0
                        ? app.Reason
                        : "Load zyada tha, is liye band ki",
                    Width = width,
                };
                _closedAppsHost.Controls.Add(row);
            }
            _closedAppsHost.Visible = closed.Count > 0;
        }
        finally { _closedAppsHost.ResumeLayout(true); }
    }


    private async Task QuickActionAsync(string id)
    {
        if (_quickRunning) return;
        _quickRunning = true;
        try { await QuickActionCoreAsync(id); }
        finally { _quickRunning = false; }
    }

    private async Task QuickActionCoreAsync(string id)
    {
        try
        {
            _quickStatus.Text = "Kaam ho raha hai...";
            ResultObj result;
            switch (id)
            {
                case "capcut":
                    result = await _host.Dispatcher.DispatchAsync(
                        CommandObj.Create("app.open",
                            new { target = "CapCut" }, origin: "local"),
                        local: true);
                    _quickStatus.Text = result.Ok
                        ? "CapCut khul gaya."
                        : "CapCut nahi khula: " + result.Error?.Message;
                    break;
                case "chrome":
                    result = await _host.Dispatcher.DispatchAsync(
                        CommandObj.Create("app.open",
                            new { target = "Chrome" }, origin: "local"),
                        local: true);
                    _quickStatus.Text = result.Ok
                        ? "Chrome khul gaya."
                        : "Chrome nahi khula: " + result.Error?.Message;
                    break;
                case "health":
                    result = await _host.Dispatcher.DispatchAsync(
                        CommandObj.Create("health.status",
                            new { }, origin: "local"),
                        local: true);
                    _quickStatus.Text = result.Ok
                        ? _host.Health.SummaryText()
                        : "Health check nahi hua: " + result.Error?.Message;
                    ShowSection("health");
                    break;
                case "screenshot":
                    result = await _host.Dispatcher.DispatchAsync(
                        CommandObj.Create("screen.screenshot",
                            new { }, origin: "local"),
                        local: true);
                    var b64 = result.Data?["imageBase64"]?.GetValue<string>();
                    if (result.Ok && !string.IsNullOrEmpty(b64))
                    {
                        using var ms = new MemoryStream(
                            Convert.FromBase64String(b64));
                        using var decoded = Image.FromStream(ms);
                        var copy = new Bitmap(decoded);
                        var old = _shotPreview.Image;
                        _shotPreview.Image = copy;
                        old?.Dispose();
                        _shotPreview.Visible = true;
                        _quickStatus.Text = "Screenshot tayyar hai, neeche dekhein.";
                    }
                    else
                    {
                        _quickStatus.Text = "Screenshot nahi hua: " +
                            result.Error?.Message;
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            _quickStatus.Text = "Kaam nahi hua: " + ex.Message;
        }
        RefreshUi();
    }

    private void BuildPairing()
    {
        var (_, stack) = NewSection("pairing");
        TileRow(stack, UiLayout.PairingTiles, _pairingTiles);
        var status = Card(stack, "Pairing halat",
            "Sirf aap ka Muse is PC ko control kar sakta hai",
            "pairing", Theme.SuccessBg);
        Row(status, _pairingLabel);

        var step1 = Card(stack, "Relay code se jorain", null, "wifi");
        Row(step1, StepHeader(1, "Muse se code lein",
            "Chat mein Muse 8 harf ka ek-dafa wala code dega"));
        Row(step1, StepHeader(2, "Code yahan likhein",
            "Code 5 minute mein khatam ho jata hai, sirf ek dafa chalta hai"));
        Theme.StyleTextBox(_relayCodeBox, mono: true, size: 18f);
        _relayCodeBox.PlaceholderText = "XXXX-XXXX";
        _relayCodeBox.CharacterCasing = CharacterCasing.Upper;
        _relayCodeBox.Height = 52;
        _relayCodeBox.TextAlign = HorizontalAlignment.Center;
        Row(step1, _relayCodeBox);
        var pairButton = Primary("Pair Karo", icon: "pairing");
        pairButton.Height = 52;
        pairButton.Click += (_, _) =>
        {
            var message = _host.PairWithRelayCode(_relayCodeBox.Text.Trim());
            MessageBox.Show(this, message, "PC Agent Pairing");
            RefreshUi();
        };
        Row(step1, pairButton);

        var step2 = Card(stack, "Direct code (doosra tareeqa)", null, "login",
            Theme.AmberBg);
        Row(step2, StepHeader(3, "Direct code bana kar Muse ko dein",
            "Agar relay code na mile to yah code chat mein dein"));
        _directCodeLabel.Font = new Font("Consolas", 24f, FontStyle.Bold);
        _directCodeLabel.ForeColor = Theme.PrimaryDark;
        _directCodeLabel.Text = "— — — —";
        _directCodeLabel.Height = UiLayout.DirectCodeHeight;
        _directCodeLabel.TextAlign = ContentAlignment.MiddleCenter;
        _directCodeLabel.BackColor = Theme.SlateBg;
        Row(step2, _directCodeLabel);
        var directButton = Primary("Direct Pairing Code Banao",
            variant: "secondary", icon: "refresh");
        directButton.Click += (_, _) =>
        {
            _directCodeLabel.Text = _host.GenerateDirectPairingCode();
            RefreshUi();
        };
        Row(step2, directButton);

        var danger = Card(stack, "Rishta khatam karna",
            "Unpair ke baad Muse PC control nahi kar sakega",
            "alert", Theme.DangerBg);
        var unpairButton = Primary("Unpair Karo (rishta khatam)",
            variant: "danger", icon: "trash");
        unpairButton.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Pakka unpair karna hai? Muse phir PC control nahi kar sakega.",
                    "PC Agent", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                _host.Unpair();
                RefreshUi();
            }
        };
        Row(danger, unpairButton);
    }

    /// <summary>Password box: masked, show/hide toggle ke saath.</summary>
    private Panel PasswordRow(string label, TextBox box, string placeholder)
    {
        Theme.StyleTextBox(box);
        // v0.10.4: password khana hamesha type ke liye tayyar —
        // enabled, read-only nahi, click par focus+cursor.
        box.Enabled = true;
        box.ReadOnly = false;
        box.TabStop = true;
        box.Cursor = Cursors.IBeam;
        box.UseSystemPasswordChar = true;
        box.MouseDown += (_, _) =>
        {
            if (!box.Focused) box.Focus();
        };
        // Label pehle se bata raha hai — placeholder dohra nahi
        // (v0.5.1 video: password placeholder dohra nazar aata tha).
        box.PlaceholderText = "";
        var show = new CheckBox
        {
            Text = "Dikhayen",
            AutoSize = true,
            Font = Theme.Font(10f),
            ForeColor = Theme.Muted,
            Margin = new Padding(10, 8, 0, 0),
        };
        show.CheckedChanged += (_, _) =>
        {
            box.UseSystemPasswordChar = !show.Checked;
            box.Focus();
            box.SelectionStart = box.TextLength;
        };
        var row = new TableLayoutPanel
        {
            ColumnCount = 3,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 2, 0, 6),
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var lab = new Label
        {
            Text = label,
            Font = Theme.Font(10.5f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = Theme.CardBg,
        };
        lab.Click += (_, _) => box.Focus();
        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(12, 0, 0, 0);
        row.Controls.Add(lab, 0, 0);
        row.Controls.Add(box, 1, 0);
        row.Controls.Add(show, 2, 0);
        _formRows.Add((row, lab, new Control[] { box, show }));
        return row;
    }

    private void BuildLogin()
    {
        var (_, stack) = NewSection("login");
        TileRow(stack, new (string Id, string Label, string Icon)[]
        {
            // Dictionary tartib (v0.6.1).
            ("baqi", "Baqi waqt", "clock"),
            ("email", "Gmail", "mail"),
            ("session", "Login", "login"),
            ("hifazat", "Password", "security"),
        }, _loginTiles);

        var status = Card(stack, "Login halat",
            "Password sirf is PC par is app mein likha jata hai — " +
            "chat mein kabhi nahi", "login", Theme.SuccessBg);
        Row(status, _loginStatusLabel);

        // --- Pehli dafa setup (abhi koi login set nahi) ---
        var setup = Card(stack, "Pehli dafa login banayen", null, "login");
        _setupCard = setup.Parent;
        Row(setup, StepHeader(1, "Apni Gmail likhein",
            "Yahi Gmail aap ki pehchan hogi, sirf is PC par save hogi"));
        Theme.StyleTextBox(_setupEmailBox);
        _setupEmailBox.PlaceholderText = "aapki@gmail.com";
        _setupEmailBox.Text = _host.Settings.LoginEmail;
        Row(setup, FormRow("Gmail", _setupEmailBox));
        Row(setup, StepHeader(2, "Apna password banayen",
            "Kam se kam 8 harf. Yeh password kisi ko na dein, " +
            "chat mein kabhi na likhein"));
        Row(setup, PasswordRow("Password", _setupPwBox, "Naya password"));
        Row(setup, PasswordRow("Password dobara", _setupConfirmBox,
            "Wahi password dobara"));
        var setupBtn = Primary("Login Bana Kar Login Karo", icon: "check");
        setupBtn.Height = 56;
        setupBtn.Click += (_, _) =>
        {
            var msg = _host.SetupLoginLocal(_setupEmailBox.Text,
                _setupPwBox.Text, _setupConfirmBox.Text);
            _setupPwBox.Clear();
            _setupConfirmBox.Clear();
            MessageBox.Show(this, msg, "PC Agent Login");
            RefreshUi();
        };
        Row(setup, setupBtn);

        // --- Login (setup hai, login nahi) ---
        var login = Card(stack, "Login karein", null, "login",
            Theme.SuccessBg);
        _loginCard = login.Parent;
        Row(login, StepHeader(1, "Gmail aur password likhein",
            "Voice par sirf aam kaam hoga, security kaam voice par mana hai"));
        Theme.StyleTextBox(_loginEmailBox);
        _loginEmailBox.PlaceholderText = "aapki@gmail.com";
        _loginEmailBox.Text = _host.Login.ConfiguredEmail.Length > 0
            ? _host.Login.ConfiguredEmail : _host.Settings.LoginEmail;
        Row(login, FormRow("Gmail", _loginEmailBox));
        Row(login, PasswordRow("Password", _loginPwBox, "Apna password"));
        _lockoutLabel.ForeColor = Theme.Danger;
        Row(login, _lockoutLabel);
        _loginButton = Primary("Login Karo", variant: "success",
            icon: "login");
        _loginButton.Height = 56;
        _loginButton.Click += (_, _) =>
        {
            var msg = _host.LoginLocal(_loginEmailBox.Text, _loginPwBox.Text);
            _loginPwBox.Clear();
            MessageBox.Show(this, msg, "PC Agent Login");
            RefreshUi();
        };
        Row(login, _loginButton);

        // --- Login hai: halat + logout ---
        var logged = Card(stack, "Login hai",
            "Chat ka kaam chal sakta hai. Khatam ho to logout kar dein",
            "check", Theme.SuccessBg);
        _loggedInCard = logged.Parent;
        Row(logged, _loginStateLabel);
        var logout = Primary("Logout Karo", variant: "secondary",
            icon: "power");
        logout.Click += (_, _) =>
        {
            MessageBox.Show(this, _host.LogoutLocal(), "PC Agent Login");
            RefreshUi();
        };
        Row(logged, logout);

        // --- Password badlo ---
        var change = Card(stack, "Password badlein",
            "Pehle maujooda password, phir naya password", "security");
        _changePwCard = change.Parent;
        Row(change, PasswordRow("Maujooda password", _curPwBox,
            "Maujooda password"));
        Row(change, PasswordRow("Naya password", _newPwBox, "Naya password"));
        Row(change, PasswordRow("Naya password dobara", _newConfirmBox,
            "Wahi naya password dobara"));
        var changeBtn = Primary("Password Badal Do", variant: "secondary",
            icon: "save");
        changeBtn.Click += (_, _) =>
        {
            var msg = _host.ChangePasswordLocal(_curPwBox.Text,
                _newPwBox.Text, _newConfirmBox.Text);
            _curPwBox.Clear();
            _newPwBox.Clear();
            _newConfirmBox.Clear();
            MessageBox.Show(this, msg, "PC Agent Login");
            RefreshUi();
        };
        Row(change, RightButton(changeBtn));

        // --- Password bhool gaye: sakht warning ke saath reset ---
        var reset = Card(stack, "Password bhool gaye?",
            "Reset sirf is PC par is app se hota hai — chat se reset " +
            "kabhi nahi hota", "alert", Theme.DangerBg);
        _resetCard = reset.Parent;
        Row(reset, new WrapLabel(
            "KHABARDAR: Reset karne se purana login hamesha ke liye " +
            "khatam ho jayega aur naya Gmail+password setup karna " +
            "parega. Chal raha kaam ruk jayega. Yeh sirf tab karein " +
            "jab password waqai yaad na aye.", 11f, bold: true)
        { ForeColor = Theme.Danger });
        _resetConfirm.Text =
            "Mein samajhta hoon: purana login khatam ho jayega, " +
            "naya setup hoga";
        _resetConfirm.AutoSize = false;
        _resetConfirm.Height = UiLayout.ToggleHeight;
        _resetConfirm.Font = Theme.Font(11f);
        _resetConfirm.ForeColor = Theme.Ink;
        _resetButton = Primary("Purana Login Khatam Karo (Reset)",
            variant: "danger", icon: "alert");
        _resetButton.Enabled = false;
        _resetConfirm.CheckedChanged -= ResetConfirmChanged;
        _resetConfirm.CheckedChanged += ResetConfirmChanged;
        Row(reset, _resetConfirm);
        _resetButton.Click += (_, _) =>
        {
            if (MessageBox.Show(this, 
                    "Pakka reset karna hai? Purana login khatam ho " +
                    "jayega aur naya Gmail+password setup karna parega.",
                    "PC Agent Login — Reset", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            var msg = _host.ResetLoginLocal();
            _resetConfirm.Checked = false;
            _setupEmailBox.Clear();
            _loginEmailBox.Clear();
            MessageBox.Show(this, msg, "PC Agent Login");
            RefreshUi();
        };
        Row(reset, _resetButton);
    }

    private void BuildHealth()
    {
        var (_, stack) = NewSection("health");
        TileRow(stack, UiLayout.HealthTiles, _healthTiles);

        var card = Card(stack, "Masla solve + sirf bade khatray par shutdown",
            "Baaki har masla agent solve karegi, PC band nahi hoga",
            "health", Theme.SuccessBg);
        Row(card, _healthLabel);
        var watching = Primary("Mein dekh raha hoon", icon: "eye");
        watching.Click += async (_, _) =>
        {
            MessageBox.Show(this, await _host.RespondHealthLocalAsync("watching"),
                "PC Agent Health");
            RefreshUi();
        };
        var dont = Primary("Band mat karo", variant: "success", icon: "check");
        dont.Click += async (_, _) =>
        {
            MessageBox.Show(this, await _host.RespondHealthLocalAsync("dont_shutdown"),
                "PC Agent Health");
            RefreshUi();
        };
        Row(card, ButtonRow(watching, dont));
        var now = Primary("Abhi band karo (checkpoint karke)",
            variant: "danger", icon: "power");
        _healthShutdownNow = now;
        // v0.10.1: band wala button sirf asal extreme-danger
        // shutdown pending ho tab dikhe; warna chhupa rahe taake
        // kaam beech ghalti se click ho kar dialog na khule.
        now.Visible = _host.Health.State is "alerting" or "countdown";
        now.Click += async (_, _) =>
        {
            if (MessageBox.Show(this, 
                    "Kaam checkpoint karke PC abhi band kar dein?",
                    "PC Agent Health", MessageBoxButtons.YesNo) ==
                DialogResult.Yes)
            {
                MessageBox.Show(this, 
                    await _host.RespondHealthLocalAsync("shutdown_now"),
                    "PC Agent Health");
                RefreshUi();
            }
        };
        Row(card, now);

        var opts = Card(stack, "Health settings",
            "Neeche walay Save button se save hongi", "settings");
        _healthAutoShutdown.Text =
            "Sirf bohat bade khatray par 3 alerts ke baad auto-shutdown";
        _healthAutoShutdown.Checked = _host.Settings.HealthAutoShutdownEnabled;
        Row(opts, _healthAutoShutdown);
        Row(opts, new WrapLabel(
            "Battery khatam ya PC had se zyada garam ho to band " +
            "honay se pehle on honay ka wake schedule lag jayega: " +
            "charger lagne par (BIOS Wake-on-AC ho to) foran on, " +
            "garmi par thanda honay ke baad on. Wake timer " +
            "hibernate se jagata hai; full shutdown se BIOS RTC " +
            "chahiye — na ho to app saaf bata degi. Kaam wahin " +
            "se start hoga jahan ruka tha.", 10.5f, muted: true));
        _healthInterval.Minimum = 1;
        _healthInterval.Maximum = 60;
        _healthInterval.Value = Math.Clamp(
            _host.Settings.HealthAlertIntervalMinutes, 1, 60);
        Theme.StyleNumber(_healthInterval);
        Row(opts, FormRow("Alerts ke darmiyan waqt (minute)",
            _healthInterval, UiLayout.NumberInputWidth));
        _healthCountdown.Minimum = 30;
        _healthCountdown.Maximum = 600;
        _healthCountdown.Value = Math.Clamp(
            _host.Settings.HealthFinalCountdownSeconds, 30, 600);
        Theme.StyleNumber(_healthCountdown);
        Row(opts, FormRow("Aakhri countdown (second)",
            _healthCountdown, UiLayout.NumberInputWidth));
        if (_healthThreshold.Items.Count == 0) _healthThreshold.Items.AddRange(new object[]
        {
            "Sirf bohat bade khatray par",
        });
        _healthThreshold.SelectedIndex = 0;
        _healthThreshold.Enabled = false;
        Theme.StyleCombo(_healthThreshold);
        Row(opts, FormRow("Auto-shutdown kab hoga", _healthThreshold));
        var save = Primary("Health Settings Save Karo", icon: "save");
        save.Click += (_, _) => SaveSettings();
        Row(opts, RightButton(save));
    }

    /// <summary>"Har cheez ka khyal" page: kul score, har cheez ki
    /// tile, check buttons, backup, rozana report, solve kiye gaye
    /// kaam, crash peshkash. Data RefreshCareUi mein Care.Status()
    /// se aata hai (bhaari check sirf button/tick par).</summary>
    private void BuildKhyal()
    {
        var (_, stack) = NewSection("khyal");

        // Crash peshkash: pichli dafa app saaf band nahi hui thi.
        var crash = Card(stack, "App pichli dafa saaf band nahi hui thi",
            "Crash ya bijli gayi hogi. Ruka kaam checkpoint se wahin " +
            "se resume ho sakta hai jahan ruka tha (fresh login ke baad)",
            "alert", Theme.AmberBg);
        _careCrashCard = crash.Parent;
        if (_careCrashCard is not null) _careCrashCard.Visible = false;
        var resume = Primary("Kaam Page Par Resume Karo", icon: "kaam");
        resume.Click += (_, _) =>
        {
            _host.Care.DismissCrashOffer();
            ShowSection("kaam");
            RefreshUi();
        };
        var dismiss = Primary("Peshkash Band Karo",
            variant: "secondary", icon: "check");
        dismiss.Click += (_, _) =>
        {
            _host.Care.DismissCrashOffer();
            RefreshUi();
        };
        Row(crash, ButtonRow(resume, dismiss));

        // Kul score bara card.
        var score = Card(stack, "Kul halat",
            "Har cheez ka score. Jo data na mile woh score mein " +
            "shamil nahi hota, tile par saaf \"maloom nahi\" likha aata hai",
            "khyal", Theme.SuccessBg);
        // Normal size score: 64/100 oversized/kata nahi.
        _careScoreValue.Font = Theme.Font(27f, FontStyle.Bold);
        _careScoreValue.ForeColor = Theme.Primary;
        _careScoreValue.AutoSize = true;
        _careScoreValue.MinimumSize = new Size(0, UiLayout.CareScoreHeight);
        _careScoreValue.Text = "Maloom nahi";
        Row(score, _careScoreValue);
        Row(score, _careScoreWords);
        Row(score, _careScoreMeta);
        Row(score, _careNote);

        // Saari tiles grid (responsive: 3/2/1 columns, kuch kata nahi).
        TileRow(stack, UiLayout.CareTiles, _careTiles, maxCols: 3);
        foreach (var tile in _careTiles.Values)
            tile.Height = UiLayout.CareTileHeight;

        // Abhi check karo (halka) + Gehra check.
        var check = Card(stack, "Abhi check karein",
            "Halka check jaldi hota hai. Gehra check Windows Update " +
            "aur drivers bhi dekhta hai, kuch minute lag sakte hain. " +
            "Masla mile to agent pehle khud safe solve karegi, " +
            "approval wala kaam approval queue mein jayega",
            "refresh");
        _careCheckButton = Primary("Abhi Check Karo", icon: "check");
        _careCheckButton.Click += async (_, _) =>
            await CareCheckAsync(deep: false);
        _careDeepButton = Primary("Gehra Check",
            variant: "secondary", icon: "target");
        _careDeepButton.Click += async (_, _) =>
            await CareCheckAsync(deep: true);
        Row(check, ButtonRow(_careCheckButton, _careDeepButton));
        Row(check, _careCheckStatus);

        // Backup card: folder list + destination + schedule.
        var backup = Card(stack, "Backup",
            "Sirf aap ke chune hue folder copy honge, sirf nayi/badli " +
            "files. Destination se kuch delete kabhi nahi hoga. Jab " +
            "tak aap set na karein, agent khud se copy shuru nahi karegi",
            "save");
        Row(backup, _careFolderReport);
        Row(backup, FieldLabel(
            "Backup walay folder (har line mein ek folder)"));
        Theme.StyleTextBox(_careBackupFolders);
        _careBackupFolders.Multiline = true;
        _careBackupFolders.Height = 96;
        _careBackupFolders.ScrollBars = ScrollBars.Vertical;
        _careBackupFolders.PlaceholderText =
            "Masalan: C:\\Users\\Aap\\Documents";
        Row(backup, _careBackupFolders);
        var browseFolders = Primary("Folder Chuno (list mein add hoga)",
            variant: "secondary", icon: "folder");
        browseFolders.Click += (_, _) => BrowseCareBackupFolder();
        Row(backup, browseFolders);
        Row(backup, FieldLabel(
            "Backup kahan rakhna hai (doosri drive behtar hai)"));
        Theme.StyleTextBox(_careBackupDest);
        _careBackupDest.PlaceholderText = "Masalan: D:\\PC Backup";
        Row(backup, _careBackupDest);
        var browseDest = Primary("Jagah Chuno",
            variant: "secondary", icon: "folder");
        browseDest.Click += (_, _) => BrowseCareBackupDestination();
        Row(backup, browseDest);
        Theme.StyleCombo(_careBackupSchedule);
        if (_careBackupSchedule.Items.Count == 0) _careBackupSchedule.Items.AddRange(new object[]
        {
            // Dictionary tartib (v0.6.1): Hafta pehle, Rozana baad.
            "Hafta (har haftay)", "Rozana (har roz)",
        });
        _careBackupSchedule.SelectedIndex = 1; // default Rozana
        Row(backup, FormRow("Backup kab ho", _careBackupSchedule));
        var saveBackup = Primary("Backup Save Karo", icon: "save");
        saveBackup.Click += (_, _) => SaveCareBackup();
        _careBackupRunButton = Primary("Abhi Backup Karo",
            variant: "success", icon: "refresh");
        _careBackupRunButton.Click += async (_, _) =>
            await RunCareBackupUiAsync();
        _careBackupDisableButton = Primary("Backup Band Karo",
            variant: "danger", icon: "power");
        _careBackupDisableButton.Click += (_, _) =>
        {
            _host.Care.DisableBackupLocal();
            _careBackupSignature = null;
            SetWrap(_careBackupAction,
                "Backup band kar diya gaya hai. Purani backup files " +
                "destination par waisi hi rahengi, kuch delete nahi hua.");
            RefreshUi();
        };
        Row(backup, ButtonRow(saveBackup, _careBackupRunButton,
            _careBackupDisableButton));
        Row(backup, _careBackupState);
        Row(backup, _careBackupAction);

        // Rozana report.
        var report = Card(stack, "Rozana report",
            "Roz subah 6 bajay (PKT) ke baad banti hai",
            "calendar", Theme.SuccessBg);
        Row(report, _careDailyReport);

        // Haal mein solve kiye gaye kaam.
        var solved = Card(stack, "Haal mein solve kiye gaye kaam",
            "Agent ne khud jo maslay solve kiye, un ka record",
            "check", Theme.SuccessBg);
        _careSolvedHost.FlowDirection = FlowDirection.TopDown;
        _careSolvedHost.WrapContents = false;
        _careSolvedHost.AutoSize = true;
        _careSolvedHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _careSolvedHost.BackColor = Theme.CardBg;
        Row(solved, _careSolvedHost);
    }

    private async Task CareCheckAsync(bool deep)
    {
        if (_careCheckRunning) return;
        _careCheckRunning = true;
        SetWrap(_careCheckStatus, deep
            ? "Gehra check ho raha hai, kuch minute lag sakte hain. " +
              "App istemal karte rahein..."
            : "Check ho raha hai...");
        RefreshUi();
        try
        {
            var result = await _host.Dispatcher.DispatchAsync(
                CommandObj.Create("care.check", new { deep },
                    origin: "local",
                    timeoutMs: deep ? 300000 : 180000),
                local: true);
            if (result.Ok)
            {
                var solved = result.Data?["solved"]?.AsArray()
                    .Select(n => n?.GetValue<string>() ?? "")
                    .Where(s => s.Length > 0).ToList() ?? new();
                var approvals = result.Data?["approvalsCreated"]?.AsArray()
                    .Select(n => n?.GetValue<string>() ?? "")
                    .Where(s => s.Length > 0).ToList() ?? new();
                var scoreNode = result.Data?["score"];
                var text = (deep ? "Gehra check" : "Check") +
                    " ho gaya. Kul halat: " +
                    (scoreNode is null ? "maloom nahi"
                        : scoreNode.GetValue<int>() + "/100") +
                    " (" +
                    (result.Data?["scoreWords"]?.GetValue<string>() ??
                     "") + ").";
                text += solved.Count > 0
                    ? " Agent ne khud solve kiya: " +
                      string.Join("; ", solved)
                    : " Khud solve karne wala koi masla nahi mila.";
                if (approvals.Count > 0)
                    text += " Approval queue mein dala: " +
                            string.Join(", ", approvals) +
                            " (Chats / Goals page par approval dein).";
                SetWrap(_careCheckStatus, text);
            }
            else
            {
                SetWrap(_careCheckStatus,
                    "Check nahi ho saka: " + result.Error?.Message);
            }
        }
        catch (Exception ex)
        {
            SetWrap(_careCheckStatus, "Check nahi ho saka: " + ex.Message);
        }
        finally
        {
            _careCheckRunning = false;
            RefreshUi();
            _ = RefreshCareFolderReportAsync();
        }
    }

    private void BrowseCareBackupFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Backup ke liye folder chunein",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var lines = _careBackupFolders.Lines
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (!lines.Contains(dialog.SelectedPath,
                StringComparer.OrdinalIgnoreCase))
            lines.Add(dialog.SelectedPath);
        _careBackupFolders.Text =
            string.Join(Environment.NewLine, lines);
    }

    private void BrowseCareBackupDestination()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Backup kahan rakhna hai, woh jagah chunein",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        var current = _careBackupDest.Text.Trim();
        if (current.Length > 0 && Directory.Exists(current))
            dialog.InitialDirectory = current;
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _careBackupDest.Text = dialog.SelectedPath;
    }

    private void SaveCareBackup()
    {
        var folders = _careBackupFolders.Lines
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var schedule = _careBackupSchedule.SelectedIndex == 0
            ? "hafta" : "rozana";
        var (ok, message) = _host.Care.ConfigureBackupLocal(
            folders, _careBackupDest.Text.Trim(), schedule);
        SetWrap(_careBackupAction, message);
        if (ok) _careBackupSignature = null;
        RefreshUi();
    }

    private async Task RunCareBackupUiAsync()
    {
        if (_careBackupRunning) return;
        _careBackupRunning = true;
        SetWrap(_careBackupAction,
            "Backup ho raha hai, sirf nayi/badli files copy hongi...");
        RefreshUi();
        try
        {
            // Local app se seedha: bari backup dispatcher ki 5-minute
            // hadd se lambi ho sakti hai, adhoori nahi chhorni.
            var (_, message) = await _host.Care.RunBackupAsync();
            SetWrap(_careBackupAction, message);
        }
        catch (Exception ex)
        {
            SetWrap(_careBackupAction,
                "Backup nahi ho saka: " + ex.Message);
        }
        finally
        {
            _careBackupRunning = false;
            RefreshUi();
        }
    }

    private async Task RefreshCareFolderReportAsync()
    {
        if (_careFolderReportRunning) return;
        _careFolderReportRunning = true;
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(
                await _host.Care.FolderReportAsync(),
                JsonUtil.Options);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var parts = new List<string>();
            if (doc.RootElement.TryGetProperty("folders", out var folders))
                foreach (var f in folders.EnumerateArray())
                {
                    string S(string n) => f.TryGetProperty(n, out var v)
                        ? v.GetString() ?? "" : "";
                    parts.Add($"{S("name")}: {S("size")}" +
                        (S("path").Length > 0 ? $" ({S("path")})" : ""));
                }
            var note = doc.RootElement.TryGetProperty("note", out var n)
                ? n.GetString() ?? "" : "";
            SetWrap(_careFolderReport,
                (parts.Count > 0
                    ? string.Join("  |  ", parts) + ". "
                    : "") + note);
            _careFolderReportFetched = true;
        }
        catch (Exception ex)
        {
            SetWrap(_careFolderReport,
                "Documents/Desktop ka size maloom nahi ho saka: " +
                ex.Message);
        }
        finally { _careFolderReportRunning = false; }
    }

    /// <summary>WrapLabel text + height dono set (text badle to
    /// height bhi, warna line kat jati hai).</summary>
    private static void SetWrap(WrapLabel label, string text)
    {
        if (label.Text == text) return;
        label.Text = text;
        if (label.Width > 40) label.FitWidth(label.Width);
    }

    /// <summary>Khyal page + Home care card refresh. Sirf
    /// Care.Status() parhta hai, bhaari check kabhi nahi chalata.</summary>
    private void RefreshCareUi()
    {
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(
                _host.Care.Status(), JsonUtil.Options);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            string S(System.Text.Json.JsonElement el, string name) =>
                el.TryGetProperty(name, out var v) &&
                v.ValueKind == System.Text.Json.JsonValueKind.String
                    ? v.GetString() ?? "" : "";
            bool B(string name) => root.TryGetProperty(name, out var v) &&
                v.ValueKind == System.Text.Json.JsonValueKind.True;
            string Pkt(string? utc) =>
                DateTimeOffset.TryParse(utc, out var at)
                    ? PktTime.Format(at) : "abhi nahi hua";

            var score = root.TryGetProperty("score", out var scoreEl) &&
                        scoreEl.ValueKind ==
                        System.Text.Json.JsonValueKind.Number
                ? scoreEl.GetInt32() : (int?)null;
            var scoreWords = S(root, "scoreWords");
            SetText(_careScoreValue, score is { } sc ? sc + "/100" : "Maloom nahi");
            SetWrap(_careScoreWords, scoreWords);
            SetWrap(_careScoreMeta,
                "Aakhri halka check: " +
                Pkt(S(root, "lastLightCheckUtc")) +
                "  |  Aakhri gehra check: " +
                Pkt(S(root, "lastDeepCheckUtc")));
            SetWrap(_careNote, S(root, "note"));

            if (root.TryGetProperty("tiles", out var tiles))
                foreach (var t in tiles.EnumerateArray())
                {
                    if (!_careTiles.TryGetValue(S(t, "id"), out var tile))
                        continue;
                    var tileLabel = S(t, "label");
                    var tileIcon = S(t, "icon");
                    if (tile.TileLabel != tileLabel)
                        tile.TileLabel = tileLabel;
                    if (tile.IconKind != tileIcon)
                        tile.IconKind = tileIcon;
                    var state = S(t, "status") switch
                    {
                        CareStatus.Theek => "ok",
                        CareStatus.Dhyan => "warn",
                        CareStatus.Masla => "bad",
                        _ => "unknown",
                    };
                    tile.Set(S(t, "value"), state,
                        S(t, "detail"), S(t, "userAction"));
                }

            var stopped = B("stopped");
            if (_careCheckButton is not null)
                SetEnabled(_careCheckButton,
                    !stopped && !_careCheckRunning);
            if (_careDeepButton is not null)
                SetEnabled(_careDeepButton,
                    !stopped && !_careCheckRunning);
            if (_careCrashCard is not null)
                _careCrashCard.Visible = B("crashOfferPending");

            // Backup halat + form (user likh raha ho to form nahi
            // chherna; sirf config badle tab bharta hai).
            if (root.TryGetProperty("backup", out var backup))
            {
                var enabled = backup.TryGetProperty("enabled", out var en) &&
                    en.ValueKind == System.Text.Json.JsonValueKind.True;
                var folders = backup.TryGetProperty("folders", out var fl)
                    ? fl.EnumerateArray()
                        .Select(f => f.GetString() ?? "")
                        .Where(f => f.Length > 0).ToList()
                    : new List<string>();
                var destination = S(backup, "destination");
                var schedule = S(backup, "schedule");
                var signature = enabled + "|" +
                    string.Join(";", folders) + "|" + destination +
                    "|" + schedule;
                var editing = _careBackupFolders.Focused ||
                              _careBackupDest.Focused ||
                              _careBackupSchedule.Focused;
                if (signature != _careBackupSignature && !editing)
                {
                    _careBackupSignature = signature;
                    _careBackupFolders.Text =
                        string.Join(Environment.NewLine, folders);
                    _careBackupDest.Text = destination;
                    _careBackupSchedule.SelectedIndex =
                        schedule == "hafta" ? 0 : 1;
                }
                var lastRun = S(backup, "lastRunUtc");
                var lastResult = S(backup, "lastResult");
                SetWrap(_careBackupState, !enabled
                    ? "Backup abhi set nahi hai. Folder aur jagah chun " +
                      "kar Save karein, phir schedule par khud hoga."
                    : $"Backup ON hai: {folders.Count} folder, " +
                      $"schedule {(schedule == "hafta" ? "hafta" : "rozana")}, " +
                      $"jagah: {destination}. Aakhri backup: " +
                      Pkt(lastRun) +
                      (lastResult.Length > 0 ? " — " + lastResult : ""));
                if (_careBackupRunButton is not null)
                    SetEnabled(_careBackupRunButton,
                        enabled && !stopped && !_careBackupRunning);
                if (_careBackupDisableButton is not null)
                    SetEnabled(_careBackupDisableButton, enabled);
            }

            // Rozana report (Khyal page + Home).
            var reportText = "";
            if (root.TryGetProperty("dailyReport", out var report))
                reportText = S(report, "text");
            var reportShown = reportText.Length > 0
                ? reportText.Replace("\n", Environment.NewLine)
                : "Abhi report nahi bani. Roz subah 6 bajay (PKT) ke " +
                  "baad pehli report banti hai, phir roz wahan milegi.";
            SetWrap(_careDailyReport, reportShown);
            SetWrap(_homeCareScore,
                "Kul halat: " +
                (score is { } hs ? hs + "/100" : "maloom nahi") +
                " — " + scoreWords);
            // Home par report ki chhoti jhalak, poori Khyal page par.
            var reportLines = reportText.Split('\n');
            SetWrap(_homeCareReport, reportText.Length > 0
                ? string.Join(Environment.NewLine,
                      reportLines.Take(4)) +
                  (reportLines.Length > 4
                      ? Environment.NewLine +
                        "Poori report Khyal page par hai."
                      : "")
                : "Rozana report subah 6 bajay (PKT) ke baad banti " +
                  "hai. Khyal page par har cheez ki tile dekhein.");

            // Solve kiye gaye kaam (naya sab se upar).
            var solved = new List<(string Time, string Text)>();
            if (root.TryGetProperty("solvedRecent", out var solvedEl))
                foreach (var e in solvedEl.EnumerateArray())
                    solved.Add((S(e, "timeUtc"), S(e, "text")));
            var solvedSignature = string.Join("\n",
                solved.Select(s => s.Time + "|" + s.Text));
            if (solvedSignature != _careSolvedSignature)
            {
                _careSolvedSignature = solvedSignature;
                _careSolvedHost.SuspendLayout();
                ClearDispose(_careSolvedHost);
                var width = DynamicWidth(_careSolvedHost);
                if (solved.Count == 0)
                {
                    var empty = new WrapLabel(
                        "Abhi tak khud solve karne wala koi masla " +
                        "nahi mila. Masla mile to agent pehle khud " +
                        "safe solve karegi aur yahan likha aayega.",
                        11f, muted: true);
                    empty.FitWidth(width);
                    _careSolvedHost.Controls.Add(empty);
                }
                foreach (var (time, text) in solved.AsEnumerable().Reverse())
                {
                    var label = new WrapLabel(
                        Pkt(time) + " — " + text, 11f);
                    label.FitWidth(width);
                    _careSolvedHost.Controls.Add(label);
                }
                _careSolvedHost.ResumeLayout();
            }
        }
        catch
        {
            // Care status na parha ja sakay to page khali nahi girna
            // chahiye; score par saaf maloom nahi.
            SetText(_careScoreValue, "Maloom nahi");
            SetWrap(_careScoreWords, "Halat maloom nahi");
        }
    }

    /// <summary>Permission center (v0.5.0, user ijazat 2026-12-24):
    /// har kaam ki category toggle ke saath, default sab ON. OFF ho
    /// to woh kaam saaf mana. Ijazat sirf yahin se badalti hai —
    /// remote/chat/voice se kabhi nahi, har tabdeeli log mein.
    /// Hamesha-mana kaam neeche alag card mein, toggle ke baghair.</summary>
    private void BuildIjazat()
    {
        var (_, stack) = NewSection("ijazat");

        var intro = Card(stack, "Aap ki ijazat, aap ki marzi",
            "Jo kaam ON hai wohi agent karegi, jab aap kahein",
            "ijazat");
        Row(intro, new WrapLabel(
            "Neeche har kaam ki ijazat alag ON/OFF kar sakte hain. " +
            "Sab pehle se ON hain, jaisi aap ne ijazat di thi. Koi " +
            "category OFF kar dein to agent woh kaam nahi karegi aur " +
            "saaf wajah batayegi. Sensitive kaam (delete, shutdown, " +
            "backup) par ON honay ke baad bhi pehle fresh login aur " +
            "aap ki approval lazmi hai.", 11f));
        Row(intro, _permissionStatus);

        var cats = Card(stack, "Kaam ki ijazat",
            "Toggle badalte hi save ho jata hai", "check",
            Theme.SuccessBg);
        foreach (var category in PermissionCatalog.AllSorted)
        {
            var toggle = new ToggleSwitch
            {
                Text = category.Label,
                Checked = _host.Settings.IsPermissionEnabled(category.Id),
                Dock = DockStyle.Fill,
            };
            var captured = category;
            toggle.CheckedChanged += (_, _) =>
            {
                if (_syncingPermissions) return;
                _host.SetPermissionLocal(captured.Id, toggle.Checked);
                _permissionStatus.Text = toggle.Checked
                    ? $"\"{captured.Label}\" ki ijazat ON kar di gayi hai."
                    : $"\"{captured.Label}\" ki ijazat OFF kar di gayi hai — " +
                      "agent ab yeh kaam nahi karegi.";
                RefreshUi();
            };
            _permissionToggles[category.Id] = toggle;
            Row(cats, toggle);
            Row(cats, new WrapLabel(category.Description, 10.5f,
                muted: true) { Margin = new Padding(58, 0, 0, 10) });
        }

        // Nayi ijazat khud add karo (user rule 2026-12-24).
        var customPerm = Card(stack, "Meri apni ijazatein",
            "Nayi ijazat yahin se add, edit ya delete karein", "check",
            Theme.PrimaryBg);
        Row(customPerm, _customPermHost);
        Theme.StyleTextBox(_customPermName);
        Theme.StyleTextBox(_customPermDesc);
        Row(customPerm, FormRow("Nayi ijazat ka naam", _customPermName));
        Row(customPerm, FormRow("Tafseel (yeh kaam kya hai)",
            _customPermDesc));
        Row(customPerm, _customPermEnabled);
        var addPerm = Primary("Nayi Ijazat Add Karo", icon: "check");
        addPerm.Click += (_, _) =>
        {
            var ok = _editingCustomPermId is null
                ? _host.AddCustomPermissionLocal(_customPermName.Text,
                      _customPermDesc.Text,
                      _customPermEnabled.Checked) is not null
                : _host.UpdateCustomPermissionLocal(
                      _editingCustomPermId, _customPermName.Text,
                      _customPermDesc.Text, _customPermEnabled.Checked);
            _permissionStatus.Text = ok
                ? "Ijazat save ho gayi hai."
                : "Naam likhein — ek jaisa naam dobara nahi ho sakta.";
            if (ok)
            {
                _editingCustomPermId = null;
                _customPermName.Text = "";
                _customPermDesc.Text = "";
                _customPermEnabled.Checked = true;
            }
            RefreshUi();
        };
        Row(customPerm, RightButton(addPerm));

        // Naya mana-kaam khud add karo.
        var customForbid = Card(stack, "Mere apne mana-kaam",
            "Jo kaam yahan likhenge, agent woh kabhi nahi karegi",
            "alert", Theme.AmberBg);
        Row(customForbid, _customForbidHost);
        Theme.StyleTextBox(_customForbidName);
        Theme.StyleTextBox(_customForbidDesc);
        Theme.StyleTextBox(_customForbidMatch);
        Row(customForbid, FormRow("Mana-kaam ka naam",
            _customForbidName));
        Row(customForbid, FormRow("Tafseel / wajah",
            _customForbidDesc));
        Row(customForbid, FormRow(
            "Kin alfaaz par mana ho (khali = naam hi)",
            _customForbidMatch));
        var addForbid = Primary("Naya Mana-Kaam Add Karo",
            variant: "danger", icon: "alert");
        addForbid.Click += (_, _) =>
        {
            var ok = _editingCustomForbidId is null
                ? _host.AddCustomForbiddenLocal(_customForbidName.Text,
                      _customForbidDesc.Text,
                      _customForbidMatch.Text) is not null
                : _host.UpdateCustomForbiddenLocal(
                      _editingCustomForbidId, _customForbidName.Text,
                      _customForbidDesc.Text, _customForbidMatch.Text);
            _permissionStatus.Text = ok
                ? "Mana-kaam save ho gaya hai."
                : "Naam likhein — ek jaisa naam dobara nahi ho sakta.";
            if (ok)
            {
                _editingCustomForbidId = null;
                _customForbidName.Text = "";
                _customForbidDesc.Text = "";
                _customForbidMatch.Text = "";
            }
            RefreshUi();
        };
        Row(customForbid, RightButton(addForbid));

        var forbidden = Card(stack, "Hamesha mana — toggle se bhi ON nahi",
            "Yeh kaam agent kabhi nahi karegi, chahe koi bhi kahe",
            "alert", Theme.DangerBg);
        foreach (var (_, label, description) in
                 PermissionCatalog.AlwaysForbiddenSorted)
        {
            Row(forbidden, new WrapLabel(label, 11f, bold: true)
                { Margin = new Padding(0, 6, 0, 0) });
            Row(forbidden, new WrapLabel(description, 10.5f,
                muted: true) { Margin = new Padding(0, 0, 0, 8) });
        }
        Row(forbidden, new WrapLabel(
            "Comment reply bhi policy rules ke mutabik hoga: original " +
            "reply, spam/link/ghalat dawa nahi, ek jaisa reply bar bar " +
            "nahi, aur rate limit ke andar.", 10.5f, muted: true));
    }

    /// <summary>Custom ijazat/mana list dobara banao — sirf jab
    /// list badli ho (signature), taake likhte waqt form na ude.</summary>
    private void RefreshCustomIjazatUi()
    {
        var signature = string.Join("|",
            _host.Settings.CustomPermissions.Select(c =>
                c.Id + c.Label + c.Description + c.Enabled)
            .Concat(_host.Settings.CustomForbidden.Select(f =>
                f.Id + f.Label + f.Description + f.MatchText)));
        if (signature == _customIjazatSignature) return;
        _customIjazatSignature = signature;

        _customPermHost.SuspendLayout();
        ClearDispose(_customPermHost);
        _customPermHost.RowStyles.Clear();
        if (_host.Settings.CustomPermissions.Count == 0)
            Row(_customPermHost, new WrapLabel(
                "Abhi koi apni ijazat add nahi hai. Neeche naam aur " +
                "tafseel likh kar add karein.", 10.5f, muted: true));
        foreach (var entry in DictionaryOrder.Sorted(
                     _host.Settings.CustomPermissions, c => c.Label))
        {
            var captured = entry;
            var toggle = new ToggleSwitch
            {
                Text = captured.Label,
                Checked = captured.Enabled,
                Dock = DockStyle.Fill,
            };
            toggle.CheckedChanged += (_, _) =>
            {
                if (_syncingPermissions) return;
                _host.SetPermissionLocal(captured.Id, toggle.Checked);
                RefreshUi();
            };
            Row(_customPermHost, toggle);
            if (captured.Description.Length > 0)
                Row(_customPermHost, new WrapLabel(captured.Description,
                    10.5f, muted: true)
                    { Margin = new Padding(58, 0, 0, 6) });
            var edit = Primary("Edit", variant: "secondary",
                icon: "settings");
            edit.Click += (_, _) =>
            {
                _editingCustomPermId = captured.Id;
                _customPermName.Text = captured.Label;
                _customPermDesc.Text = captured.Description;
                _customPermEnabled.Checked = captured.Enabled;
                _permissionStatus.Text =
                    "Upar naam/tafseel badal kar \"Nayi Ijazat Add " +
                    "Karo\" dabayen — yahi entry update ho jayegi.";
            };
            var delete = Primary("Delete", variant: "danger",
                icon: "trash");
            delete.Click += (_, _) =>
            {
                if (MessageBox.Show(this, 
                        $"\"{captured.Label}\" ijazat delete kar dein?",
                        "PC Agent Ijazat", MessageBoxButtons.YesNo) ==
                    DialogResult.Yes)
                {
                    _host.RemoveCustomPermissionLocal(captured.Id);
                    _permissionStatus.Text = "Ijazat delete ho gayi.";
                    RefreshUi();
                }
            };
            Row(_customPermHost, ButtonRow(edit, delete));
        }
        _customPermHost.ResumeLayout();

        _customForbidHost.SuspendLayout();
        ClearDispose(_customForbidHost);
        _customForbidHost.RowStyles.Clear();
        if (_host.Settings.CustomForbidden.Count == 0)
            Row(_customForbidHost, new WrapLabel(
                "Abhi koi apna mana-kaam add nahi hai. Neeche likh " +
                "kar add karein — woh kaam agent kabhi nahi karegi.",
                10.5f, muted: true));
        foreach (var entry in DictionaryOrder.Sorted(
                     _host.Settings.CustomForbidden, f => f.Label))
        {
            var captured = entry;
            Row(_customForbidHost, new WrapLabel(captured.Label, 11f,
                bold: true) { Margin = new Padding(0, 6, 0, 0) });
            var detail = captured.Description.Length > 0
                ? captured.Description + "  |  " : "";
            detail += "Mana alfaaz: " + captured.MatchText;
            Row(_customForbidHost, new WrapLabel(detail, 10.5f,
                muted: true) { Margin = new Padding(0, 0, 0, 6) });
            var edit = Primary("Edit", variant: "secondary",
                icon: "settings");
            edit.Click += (_, _) =>
            {
                _editingCustomForbidId = captured.Id;
                _customForbidName.Text = captured.Label;
                _customForbidDesc.Text = captured.Description;
                _customForbidMatch.Text = captured.MatchText;
                _permissionStatus.Text =
                    "Upar badal kar \"Naya Mana-Kaam Add Karo\" " +
                    "dabayen — yahi entry update ho jayegi.";
            };
            var delete = Primary("Delete", variant: "danger",
                icon: "trash");
            delete.Click += (_, _) =>
            {
                if (MessageBox.Show(this, 
                        $"\"{captured.Label}\" mana-kaam delete kar dein?",
                        "PC Agent Ijazat", MessageBoxButtons.YesNo) ==
                    DialogResult.Yes)
                {
                    _host.RemoveCustomForbiddenLocal(captured.Id);
                    _permissionStatus.Text = "Mana-kaam delete ho gaya.";
                    RefreshUi();
                }
            };
            Row(_customForbidHost, ButtonRow(edit, delete));
        }
        _customForbidHost.ResumeLayout();
    }


    /// <summary>Connectors page (v0.6.7): Muse ki tarha har
    /// platform ka card — maqsad, free/paid, halat, Connect (browser
    /// khulta hai, login user khud) aur Test button. Agent password/
    /// OTP kabhi nahi dalti; koi secret save nahi hota.</summary>
    private void BuildConnectors()
    {
        var (_, stack) = NewSection("connectors");

        var intro = Card(stack, "Video ke connectors — channel ke hisaab se",
            "Har channel ke apne connectors, naam ke saath",
            "plug");
        Row(intro, new WrapLabel(
            "Pehle channel ka naam likh kar channel banayen, phir " +
            "usi channel ke neeche sab connectors connect karein — " +
            "har channel ka Claude/ChatGPT/Canva/YouTube alag, " +
            "taake galti se kisi doosre channel se kuch na liya " +
            "jaye. Kaam se pehle channel chunna lazmi hai. " +
            "Script, title aur description cloud AI (Claude) se; " +
            "thumbnail ChatGPT se; design Canva se; voice ElevenLabs; " +
            "music Suno/Udio; stock Pexels/Pixabay; edit CapCut; " +
            "upload YouTube/Facebook; save Google Drive. Connect " +
            "dabane par browser khulega — login aap khud karenge, " +
            "agent password/OTP kabhi nahi dalegi. Login ho jaye to " +
            "\"Login ho gaya — tasdeeq karo\" dabayen. Free pehle; " +
            "paid/credits par kharch se pehle approval lazmi hai.",
            11f));
        Row(intro, _connectorPageStatus);

        // Channel card: naam likho, banao/chuno/edit/delete.
        var channelCard = Card(stack, "Channel",
            "Channel ka naam likhna lazmi hai", "plug",
            Theme.PrimaryBg);
        Row(channelCard, _channelStateLabel);
        Theme.StyleTextBox(_channelSearchBox);
        _channelSearchBox.PlaceholderText =
            "Channel search karein (naam ka hissa likhein)";
        _channelSearchBox.TextChanged += (_, _) =>
            RefreshConnectorsUi();
        Row(channelCard, FormRow("Channel search",
            _channelSearchBox));
        _channelCardsHost.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        Row(channelCard, _channelCardsHost);
        Theme.StyleCombo(_channelCombo);
        _channelCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingChannels) return;
            var idx = _channelCombo.SelectedIndex;
            if (idx < 0 || idx >= _visibleChannels.Count) return;
            SwitchChannelWithWarning(_visibleChannels[idx],
                msg => _connectorPageStatus.Text = msg);
            RefreshUi();
        };
        Row(channelCard, FormRow("Channel chunein", _channelCombo));
        Theme.StyleTextBox(_channelNameBox);
        _channelNameBox.PlaceholderText =
            "Channel ka naam likhein (maslan: Mera Channel)";
        Row(channelCard, FormRow("Channel ka naam", _channelNameBox));
        var addChannel = Primary("Naya Channel Banao", icon: "check");
        addChannel.Click += (_, _) =>
        {
            try
            {
                var created = _host.Connectors.CreateChannel(
                    _channelNameBox.Text);
                _host.Connectors.SelectChannel(created.ChannelId);
                _channelNameBox.Text = "";
                _connectorPageStatus.Text = "Channel \"" +
                    created.Name + "\" ban gaya aur chun liya " +
                    "gaya. Ab neeche isi channel ke connectors " +
                    "connect karein (login aap khud).";
            }
            catch (AgentException ex)
            {
                _connectorPageStatus.Text = ex.Message;
            }
            RefreshUi();
        };
        var renameChannel = Primary("Naam Badlo",
            variant: "secondary", icon: "check");
        renameChannel.Click += (_, _) =>
        {
            var channel = SelectedChannel();
            if (channel is null)
            {
                _connectorPageStatus.Text =
                    "Pehle channel chunein, phir naam badlein.";
                return;
            }
            try
            {
                var renamed = _host.Connectors.RenameChannel(
                    channel.ChannelId, _channelNameBox.Text);
                _channelNameBox.Text = "";
                _connectorPageStatus.Text = "Channel ka naam " +
                    "badal kar \"" + renamed.Name + "\" kar diya.";
            }
            catch (AgentException ex)
            {
                _connectorPageStatus.Text = ex.Message;
            }
            RefreshUi();
        };
        Row(channelCard, ButtonRow(addChannel, renameChannel));
        var deleteChannel = Primary("Channel Delete Karo",
            variant: "danger", icon: "trash");
        deleteChannel.Click += (_, _) =>
        {
            var channel = SelectedChannel();
            if (channel is null)
            {
                _connectorPageStatus.Text =
                    "Pehle channel chunein, phir delete karein.";
                return;
            }
            if (MessageBox.Show(this,
                    "Channel \"" + channel.Name + "\" delete kar " +
                    "dein? Is channel ke connectors ki halat bhi " +
                    "saaf ho jayegi (asal accounts se logout aap " +
                    "khud kar sakte hain). Doosre channels ko " +
                    "kuch nahi hoga.",
                    "PC Agent Connectors",
                    MessageBoxButtons.YesNo) != DialogResult.Yes)
                return;
            var (deleted, removed) =
                _host.Connectors.DeleteChannel(channel.ChannelId);
            _connectorPageStatus.Text = deleted
                ? "Channel \"" + channel.Name + "\" delete ho " +
                  "gaya (" + removed + " connector halat saaf)."
                : "Channel nahi mila.";
            RefreshUi();
        };
        Row(channelCard, ButtonRow(deleteChannel));
        // Channel ki voice: AnyVoiceLab free / ElevenLabs paid.
        Row(channelCard, _channelVoiceLabel);
        Theme.StyleCombo(_channelVoiceCombo);
        _channelVoiceCombo.Items.AddRange(new object[]
            { "AnyVoiceLab (free)", "ElevenLabs (paid option)" });
        Row(channelCard, FormRow("Channel ki voice",
            _channelVoiceCombo));
        Theme.StyleTextBox(_channelVoiceNameBox);
        _channelVoiceNameBox.PlaceholderText =
            "Voice ka naam likhein (jo site par select ki)";
        Row(channelCard, FormRow("Voice ka naam",
            _channelVoiceNameBox));
        var saveVoice = Primary("Voice Save Karo",
            variant: "secondary", icon: "check");
        saveVoice.Click += (_, _) =>
        {
            var channel = SelectedChannel();
            if (channel is null)
            {
                _connectorPageStatus.Text =
                    "Pehle channel banayen/chunein, phir us ki " +
                    "voice select hogi.";
                return;
            }
            var platform = _channelVoiceCombo.SelectedIndex == 1
                ? ConnectorPlatforms.ElevenLabs
                : ConnectorPlatforms.AnyVoiceLab;
            var saved = _host.Connectors.SetChannelVoice(
                channel.ChannelId, platform,
                _channelVoiceNameBox.Text);
            _connectorPageStatus.Text = "Channel \"" +
                saved.Name + "\" ki voice save ho gayi: " +
                (platform == ConnectorPlatforms.ElevenLabs
                    ? "ElevenLabs (paid option)"
                    : "AnyVoiceLab (free)") +
                (saved.VoiceName.Length > 0
                    ? " — \"" + saved.VoiceName + "\"" : "") +
                ". Dhyan: AnyVoiceLab free plan par commercial " +
                "use mana hai; monetization ke liye Premium " +
                "ya ElevenLabs paid.";
            RefreshUi();
        };
        Row(channelCard, ButtonRow(saveVoice));

        // v0.7.4 direct voice: script yahan likho/paste karo,
        // button AnyVoiceLab direct page kholega aur script
        // clipboard mein copy-ready hoga (50,000 se zyada ho
        // to hisso mein, har click agla hissa).
        Theme.StyleTextBox(_voiceScriptBox);
        _voiceScriptBox.Multiline = true;
        _voiceScriptBox.ScrollBars = ScrollBars.Vertical;
        _voiceScriptBox.Height = 110;
        _voiceScriptBox.PlaceholderText =
            "Video ki script yahan paste karein — voice isi " +
            "script ke mutabiq banegi, video bhi utni hi bari";
        _voiceScriptBox.TextChanged += (_, _) =>
            UpdateVoiceScriptLabel();
        Row(channelCard, FormRow("Script (voice ke liye)",
            _voiceScriptBox));
        Row(channelCard, _voiceScriptLabel);
        UpdateVoiceScriptLabel();
        var directVoice = Primary(DirectVoice.ButtonLabel,
            icon: "mic");
        directVoice.Click += async (_, _) =>
            await OpenDirectVoiceAsync();
        Row(channelCard, ButtonRow(directVoice));
        Row(channelCard, new WrapLabel(
            DirectVoice.ClipsNoVoiceNote + " Voice download " +
            "karke channel/tarikh folder mein voice.mp3 save " +
            "hogi; CapCut mein voice track pehle, clips voice " +
            "ke hisaab se trim/sync.", 10.5f, muted: true));

        // v0.7.3 calendar/schedule: kis channel ki kis tarikh
        // ko konsi video upload, kitni tayyar/baqi.
        var calendarCard = Card(stack, "Upload calendar",
            "Uploading aaj se 15 din baad; video upload se 10 " +
            "din pehle banna start", "clock", Theme.SuccessBg);
        Row(calendarCard, _calendarLabel);

        foreach (var entry in ConnectorCatalog.All)
        {
            var captured = entry;
            var paid = ZeroCostPolicy.CostsMoney(entry.CostTier);
            var card = Card(stack, entry.Name,
                string.Join(" · ", entry.Purposes.Select(
                    ConnectorPurposes.Label)),
                "plug", paid ? Theme.AmberBg : Theme.SuccessBg);
            Row(card, new WrapLabel(entry.PurposeNote, 11f));
            Row(card, new WrapLabel(
                (paid ? "Kharcha: paid/credits. " : "Kharcha: free. ") +
                entry.CostNote + " Connect tareeqa: " +
                (entry.ConnectMethod ==
                     ConnectorLoginRoutes.DesktopApp
                    ? "PC ki app khulegi."
                    : entry.ConnectMethod ==
                          ConnectorLoginRoutes.ApiKeySecureEntry
                        ? "API key sirf PC par secure entry se."
                        : "browser mein aap khud login karenge."),
                10.5f, muted: true));
            var status = new WrapLabel("", 11f, bold: true);
            _connectorStatus[entry.Platform] = status;
            Row(card, status);
            var accountBox = new TextBox
            {
                PlaceholderText = "Account label (maslan is " +
                    "channel ka Gmail — masked save hoga)",
            };
            Theme.StyleTextBox(accountBox);
            _connectorAccount[entry.Platform] = accountBox;
            Row(card, FormRow("Account label", accountBox));

            var connect = Primary("Connect Karo", icon: "plug");
            connect.Click += async (_, _) =>
            {
                if (SelectedChannel() is null)
                {
                    _connectorPageStatus.Text =
                        "Pehle upar channel ka naam likh kar " +
                        "channel banayen/chunein — bina channel " +
                        "connect nahi hoga.";
                    RefreshUi();
                    return;
                }
                await OpenConnectorAsync(captured);
            };
            var confirm = Primary("Login Ho Gaya — Tasdeeq Karo",
                variant: "secondary", icon: "check");
            confirm.Click += (_, _) =>
            {
                var channel = SelectedChannel();
                if (channel is null)
                {
                    _connectorPageStatus.Text =
                        "Pehle channel banayen/chunein — tasdeeq " +
                        "usi channel ke neeche hogi.";
                    RefreshUi();
                    return;
                }
                _host.Connectors.MarkConnected(captured.Platform,
                    channel,
                    _connectorAccount[captured.Platform].Text);
                _connectorPageStatus.Text = "Channel \"" +
                    channel.Name + "\" mein " + captured.Name +
                    " connect tasdeeq ho gayi. Ab is channel ka " +
                    "kaam yahin se hoga.";
                RefreshUi();
            };
            var test = Primary("Test Karo", variant: "secondary",
                icon: "refresh");
            test.Click += async (_, _) =>
                await TestConnectorAsync(captured);
            var disconnect = Primary("Disconnect",
                variant: "ghost", icon: "trash");
            disconnect.Click += (_, _) =>
            {
                var channel = SelectedChannel();
                if (channel is null)
                {
                    _connectorPageStatus.Text =
                        "Pehle channel chunein.";
                    RefreshUi();
                    return;
                }
                _host.Connectors.MarkDisconnected(captured.Platform,
                    channel);
                _connectorPageStatus.Text = "Channel \"" +
                    channel.Name + "\" mein " + captured.Name +
                    " ki halat saaf kar di. Account se logout " +
                    "browser mein aap khud kar sakte hain.";
                RefreshUi();
            };
            Row(card, ButtonRow(connect, confirm));
            Row(card, ButtonRow(test, disconnect));
        }
        RefreshConnectorsUi();
    }

    /// <summary>v0.7.4 script characters/hisse/duration label.</summary>
    private void UpdateVoiceScriptLabel()
    {
        var script = _voiceScriptBox.Text.Trim();
        var chunks = DirectVoice.SplitScript(script);
        _voiceScriptLabel.Text = script.Length == 0
            ? "Script khali hai — paste karein to characters, " +
              "hisse aur takreeban duration yahan dikhega."
            : "Script: " + script.Length + " characters, " +
              chunks.Count + " hissa/hisse (har hissa " +
              DirectVoice.MaxCharacters + " tak), takreeban " +
              DirectVoice.EstimatedMinutes(script.Length) +
              " minute voice — video bhi script ke mutabiq " +
              "utni hi bari hogi.";
    }

    /// <summary>
    /// v0.7.4 "Voice Banao — Direct Page": isi channel ke
    /// Gmail/profile label note ke saath AnyVoiceLab direct
    /// page kholo (naya channel ho to bhi yahi page), script
    /// ka agla hissa clipboard mein copy karo taake page par
    /// paste ho jaye. Login user khud — agent kuch type
    /// nahi karti.
    /// </summary>
    private async Task OpenDirectVoiceAsync()
    {
        var channel = SelectedChannel();
        if (channel is null)
        {
            _connectorPageStatus.Text =
                "Pehle channel ka naam likh kar channel " +
                "banayen/chunein — voice usi channel ki hogi, " +
                "galat channel se nahi banegi.";
            RefreshUi();
            return;
        }
        var script = _voiceScriptBox.Text.Trim();
        var chunks = DirectVoice.SplitScript(script);
        var hash = script.Length + ":" +
            (script.Length > 0 ? script.GetHashCode() : 0);
        if (hash != _voiceScriptHash)
        {
            _voiceScriptHash = hash;
            _voiceChunkIndex = 0;
        }
        var record = _host.Connectors.List(
                ConnectorPlatforms.AnyVoiceLab,
                channel.ChannelId).FirstOrDefault();
        var plan = DirectVoice.Plan(channel.Name,
            record?.AccountLabelMasked ?? "", channel.VoiceName,
            script);
        var copied = "";
        if (chunks.Count > 0)
        {
            if (_voiceChunkIndex >= chunks.Count)
                _voiceChunkIndex = 0;
            Clipboard.SetText(chunks[_voiceChunkIndex]);
            copied = " Script ka hissa " +
                (_voiceChunkIndex + 1) + "/" + chunks.Count +
                " (" + chunks[_voiceChunkIndex].Length +
                " characters) clipboard mein copy ho gaya — " +
                "page par paste karein" +
                (chunks.Count > 1
                    ? "; agla hissa chahiye to yahi button " +
                      "dobara dabayen." : ".");
            _voiceChunkIndex++;
        }
        var result = await _host.Dispatcher.DispatchAsync(
            CommandObj.Create("app.open",
                new { target = DirectVoice.Url },
                origin: "local"), local: true);
        _connectorPageStatus.Text = (result.Ok
            ? "AnyVoiceLab direct page khul gaya. "
            : "Direct page nahi khula: " +
              result.Error?.Message + " ") +
            plan.AccountNote +
            (plan.VoiceName.Length > 0
                ? " Channel ki select voice: \"" +
                  plan.VoiceName + "\"." : "") +
            copied + " " + plan.TermsNote;
        RefreshUi();
    }

    /// <summary>Connect button: browser (ya CapCut app) kholo.
    /// Login user khud karega — agent kuch type nahi karti.</summary>
    private async Task OpenConnectorAsync(ConnectorCatalogEntry entry)
    {
        try
        {
            _connectorPageStatus.Text = entry.Name +
                " khul raha hai — login aap khud karein, phir wapas " +
                "aa kar tasdeeq dabayen.";
            var target = entry.Platform == ConnectorPlatforms.CapCut
                ? "CapCut" : entry.ConnectUrl;
            var result = await _host.Dispatcher.DispatchAsync(
                CommandObj.Create("app.open", new { target },
                    origin: "local"), local: true);
            _connectorPageStatus.Text = result.Ok
                ? entry.Name + " khul gaya. Login aap khud karein — " +
                  "password/OTP agent kabhi nahi dalegi. Phir " +
                  "\"Login Ho Gaya — Tasdeeq Karo\" dabayen."
                : entry.Name + " nahi khula: " +
                  result.Error?.Message;
        }
        catch (Exception ex)
        {
            _connectorPageStatus.Text =
                entry.Name + " nahi khula: " + ex.Message;
        }
        RefreshUi();
    }

    /// <summary>Test button: halat check karke natija card par.
    /// Connect na ho to saaf wajah; connect ho to page khol kar
    /// user khud dekh sakta hai ke login zinda hai.</summary>
    private async Task TestConnectorAsync(ConnectorCatalogEntry entry)
    {
        var channel = SelectedChannel();
        if (channel is null)
        {
            _connectorPageStatus.Text =
                "Pehle channel banayen/chunein, phir test hoga.";
            RefreshUi();
            return;
        }
        var record = _host.Connectors.List(entry.Platform,
                channel.ChannelId).FirstOrDefault();
        if (record is null || !record.Connected)
        {
            _connectorPageStatus.Text = "Channel \"" + channel.Name +
                "\" mein " + entry.Name + " abhi connect nahi " +
                "hai — pehle yahi channel chun kar Connect dabayen.";
            RefreshUi();
            return;
        }
        _host.Connectors.MarkTested(entry.Platform, channel, true,
            "Connect halat maujood hai; page khol diya hai, login " +
            "zinda hai ya nahi aap dekh lein.");
        await OpenConnectorAsync(entry);
    }


    /// <summary>v0.7.3: channel badalne se pehle saaf warning —
    /// doosre channel par chalta/ruka kaam ho to pehle poochho,
    /// galti se channel badal kar kaam galat jagah na jaye.</summary>
    private bool SwitchChannelWithWarning(ChannelRecord target,
        Action<string> status)
    {
        var active = _host.Connectors.ActiveChannel();
        if (active is not null && string.Equals(active.ChannelId,
                target.ChannelId, StringComparison.OrdinalIgnoreCase))
            return true;
        var busyElsewhere = _host.Tasks.List().Where(t =>
            t.Status is TaskStatuses.Active or TaskStatuses.Paused &&
            t.ChannelId.Length > 0 && !string.Equals(t.ChannelId,
                target.ChannelId,
                StringComparison.OrdinalIgnoreCase)).ToList();
        if (active is not null && busyElsewhere.Count > 0 &&
            MessageBox.Show(this,
                "Dhyan dein: maujooda channel \"" + active.Name +
                "\" hai aur wahan " + busyElsewhere.Count +
                " kaam chal/ruka hua hai. Channel \"" +
                target.Name + "\" par badlein? Naya kaam ab " +
                "sirf \"" + target.Name + "\" ke connectors " +
                "se hoga.",
                "PC Agent — Channel badlein?",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            status("Channel nahi badla — maujooda channel \"" +
                   active.Name + "\" hi hai.");
            return false;
        }
        _host.Connectors.SelectChannel(target.ChannelId);
        status("Dhyan dein: ab channel \"" + target.Name +
               "\" hai — kaam sirf isi channel ke connectors " +
               "se hoga.");
        return true;
    }

    /// <summary>v0.7.3 ek channel card: avatar, naam, counts,
    /// aakhri kaam, Chunein button (chuna hua saaf dikhe).</summary>
    private TableLayoutPanel ChannelCardRow(ChannelSummary summary)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 3, Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = summary.Active ? Theme.PrimaryBg
                : Theme.CardBg,
            Margin = new Padding(0, 3, 0, 3),
            Padding = new Padding(10, 8, 10, 8),
        };
        row.ColumnStyles.Add(
            new ColumnStyle(SizeType.Absolute, 68f));
        row.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        row.ColumnStyles.Add(
            new ColumnStyle(SizeType.Absolute, 170f));
        var avatar = new ChannelAvatar { Size = new Size(56, 56) };
        avatar.BackColor = row.BackColor;
        avatar.SetChannel(summary.Name);
        var texts = new TableLayoutPanel
        {
            ColumnCount = 1, Dock = DockStyle.Fill, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = row.BackColor,
        };
        texts.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        var name = new WrapLabel(
            summary.Name + (summary.Active
                ? "  (chuna hua channel)" : ""), 12.5f, bold: true)
        { BackColor = row.BackColor };
        var counts = new WrapLabel(summary.CountsLine, 10.5f,
            muted: true) { BackColor = row.BackColor };
        var folder = new WrapLabel(
            "Folder: \"" + summary.FolderName +
            "\" (Drive/PC dono jagah yahi naam)", 10f,
            muted: true) { BackColor = row.BackColor };
        Row(texts, name);
        Row(texts, counts);
        Row(texts, folder);
        var pick = Primary(summary.Active
            ? "Chuna Hua Hai" : "Yeh Channel Chunein",
            variant: summary.Active ? "secondary" : "primary",
            icon: "check");
        pick.Enabled = !summary.Active;
        pick.Dock = DockStyle.Fill;
        var channelId = summary.ChannelId;
        pick.Click += (_, _) =>
        {
            var channel = _host.Connectors.GetChannel(channelId);
            if (channel is null) return;
            SwitchChannelWithWarning(channel,
                msg => _connectorPageStatus.Text = msg);
            RefreshUi();
        };
        row.Controls.Add(avatar, 0, 0);
        row.Controls.Add(texts, 1, 0);
        row.Controls.Add(pick, 2, 0);
        return row;
    }

    /// <summary>v0.7.3 Home par maujooda channel taza karo:
    /// avatar, naam, counts, badalne wala dropdown.</summary>
    private void RefreshHomeChannel()
    {
        var channels = _host.Connectors.ListChannels();
        var active = _host.Connectors.ActiveChannel();
        _syncingChannels = true;
        try
        {
            var names = channels.Select(c => c.Name).ToArray();
            var current = _homeChannelCombo.Items.Cast<object>()
                .Select(i => i.ToString() ?? "").ToArray();
            if (!names.SequenceEqual(current))
            {
                _homeChannelCombo.Items.Clear();
                _homeChannelCombo.Items.AddRange(names);
            }
            var index = active is null ? -1
                : channels.FindIndex(c =>
                    c.ChannelId == active.ChannelId);
            if (_homeChannelCombo.SelectedIndex != index)
                _homeChannelCombo.SelectedIndex = index;
        }
        finally { _syncingChannels = false; }
        if (active is null)
        {
            _homeChannelAvatar.SetChannel("Channel");
            SetWrap(_homeChannelLabel, "Abhi koi channel nahi hai");
            SetWrap(_homeChannelCounts,
                "Connectors page par channel ka naam likh kar " +
                "channel banayen — har channel ke connectors " +
                "alag honge.");
            return;
        }
        var summary = _host.Connectors
            .Summaries(_host.Tasks.List())
            .Single(x => x.ChannelId == active.ChannelId);
        _homeChannelAvatar.SetChannel(active.Name);
        SetWrap(_homeChannelLabel, active.Name);
        SetWrap(_homeChannelCounts, summary.CountsLine +
            " · Folder: \"" + summary.FolderName + "\"");
    }

    private ChannelRecord? SelectedChannel() =>
        _host.Connectors.ActiveChannel();

    /// <summary>v0.7.3 calendar view: tarikh ke hisaab se sab
    /// channels ki uploads, tayyar/baqi gintee ke saath.</summary>
    private void RefreshCalendarLabel()
    {
        var today = ChannelSchedule.TodayPkt(
            DateTimeOffset.UtcNow);
        var days = ChannelCalendar.Build(_host.Tasks.List());
        var lines = new List<string>
        {
            "Aaj: " + ChannelSchedule.DateFolderName(today) +
            " · Pehli upload: " + ChannelSchedule.DateFolderName(
                ChannelSchedule.FirstUploadDate(today)) +
            " (production " + ChannelSchedule.DateFolderName(
                ChannelSchedule.ProductionDate(
                    ChannelSchedule.FirstUploadDate(today))) +
            " se)",
            "Folder tartib: Channel Naam/tarikh — video + " +
            "script/title/caption/thumbnail/clips usi mein " +
            "(Drive/PC dono).",
        };
        if (days.Count == 0)
            lines.Add("Abhi koi video schedule nahi hai — " +
                      "pipeline shuru karte hi tarikh yahan " +
                      "aa jayegi.");
        foreach (var day in days.Take(14))
        {
            lines.Add("");
            lines.Add("Upload " + day.UploadDate +
                      " (production " + day.ProductionDate +
                      " se) — tayyar " + day.ReadyCount +
                      ", baqi " + day.RemainingCount);
            foreach (var e in day.Entries)
                lines.Add("  [" + e.AvatarInitial + "] " +
                          e.ChannelName + ": " + e.VideoTitle +
                          " — " + e.StatusLabel + " (" +
                          e.DriveDateFolderPath + ")");
        }
        if (days.Count > 14)
            lines.Add("... aur " + (days.Count - 14) +
                      " din calendar mein hain.");
        SetWrap(_calendarLabel, string.Join("\n", lines));
    }

    private void RefreshConnectorsUi()
    {
        // v0.7.3: search filter + channel cards (avatar/counts/
        // aakhri kaam), sab dictionary tartib mein.
        var summaries = _host.Connectors.Summaries(
            _host.Tasks.List(), _channelSearchBox.Text);
        _visibleChannels = summaries
            .Select(x => _host.Connectors.GetChannel(x.ChannelId)!)
            .ToList();
        var active = _host.Connectors.ActiveChannel();
        _syncingChannels = true;
        try
        {
            var names = summaries.Select(x => x.Name).ToArray();
            var current = _channelCombo.Items.Cast<object>()
                .Select(i => i.ToString() ?? "").ToArray();
            if (!names.SequenceEqual(current))
            {
                _channelCombo.Items.Clear();
                _channelCombo.Items.AddRange(names);
            }
            var index = active is null ? -1
                : summaries.FindIndex(x =>
                    x.ChannelId == active.ChannelId);
            if (_channelCombo.SelectedIndex != index)
                _channelCombo.SelectedIndex = index;
        }
        finally { _syncingChannels = false; }
        var signature = string.Join("|", summaries.Select(x =>
            x.ChannelId + ":" + x.Active + ":" +
            x.ConnectorsConnected + ":" + x.VideoCount + ":" +
            x.CompletedVideoCount + ":" + x.LastWorkAtUtc + ":" +
            x.Name));
        if (signature != _channelCardsSignature)
        {
            _channelCardsSignature = signature;
            _channelCardsHost.SuspendLayout();
            foreach (Control c in _channelCardsHost.Controls)
                c.Dispose();
            _channelCardsHost.Controls.Clear();
            _channelCardsHost.RowStyles.Clear();
            if (summaries.Count == 0)
            {
                var empty = new WrapLabel(
                    _channelSearchBox.Text.Trim().Length > 0
                        ? "Search se koi channel nahi mila — " +
                          "naam check karein ya search saaf karein."
                        : "Abhi koi channel nahi hai — neeche " +
                          "channel ka naam likh kar banayen.",
                    11f, muted: true);
                Row(_channelCardsHost, empty);
            }
            foreach (var summary in summaries)
                Row(_channelCardsHost, ChannelCardRow(summary));
            _channelCardsHost.ResumeLayout();
        }
        var activeSummary = summaries.FirstOrDefault(x => x.Active);
        var stateText = active is null
            ? "Abhi koi channel nahi hai — channel ka naam likh " +
              "kar \"Naya Channel Banao\" dabayen."
            : "Chuna hua channel: \"" + active.Name + "\" — " +
              "neeche sab connectors isi channel ke hain." +
              (activeSummary is null ? ""
                  : " " + activeSummary.CountsLine + ".");
        if (_channelStateLabel.Text != stateText)
            _channelStateLabel.Text = stateText;
        RefreshCalendarLabel();
        if (active is null)
        {
            SetWrap(_channelVoiceLabel,
                "Voice: pehle channel banayen/chunein.");
        }
        else
        {
            SetWrap(_channelVoiceLabel,
                "Channel \"" + active.Name + "\" ki voice: " +
                (active.VoicePlatform ==
                     ConnectorPlatforms.ElevenLabs
                    ? "ElevenLabs (paid option)"
                    : "AnyVoiceLab (free long-form, 50K)") +
                (active.VoiceName.Length > 0
                    ? " — \"" + active.VoiceName + "\"" : "") +
                ". Free plan commercial use mana hai " +
                "(monetization = Premium/ElevenLabs).");
            var voiceIndex = active.VoicePlatform ==
                ConnectorPlatforms.ElevenLabs ? 1 : 0;
            if (!_channelVoiceCombo.Focused &&
                _channelVoiceCombo.SelectedIndex != voiceIndex)
                _channelVoiceCombo.SelectedIndex = voiceIndex;
            if (!_channelVoiceNameBox.Focused &&
                _channelVoiceNameBox.Text != active.VoiceName)
                _channelVoiceNameBox.Text = active.VoiceName;
        }
        if (active is null)
        {
            foreach (var label in _connectorStatus.Values)
            {
                const string none =
                    "○ Pehle channel banayen/chunein";
                if (label.Text != none) label.Text = none;
            }
            return;
        }
        foreach (var status in _host.Connectors.CatalogStatus(active))
        {
            if (!_connectorStatus.TryGetValue(status.Platform,
                    out var label))
                continue;
            var text = status.Connected
                ? "● Connect hai — channel \"" + status.ChannelName +
                  "\"" +
                  (status.AccountLabelMasked.Length > 0
                      ? " (" + status.AccountLabelMasked + ")" : "")
                : "○ Connect nahi hai — channel \"" +
                  status.ChannelName + "\"";
            if (status.LastTestResult.Length > 0)
                text += "  ·  Aakhri test: " + status.LastTestResult;
            if (label.Text != text) label.Text = text;
        }
    }

    private void BuildSecurity()
    {
        var (_, stack) = NewSection("security");
        TileRow(stack, UiLayout.SecurityTiles, _securityTiles);
        var card = Card(stack, "Hifazat ki halat",
            "Firewall aur Defender ON hon to PC mehfooz hai",
            "security", Theme.SuccessBg);
        Row(card, _securityStatusLabel);
        var refresh = Primary("Security Check Karo", icon: "refresh");
        refresh.Click += async (_, _) => await RefreshSecurityAsync();
        var evidence = Primary("Saboot (Evidence) Export Karo",
            variant: "secondary", icon: "file");
        evidence.Click += async (_, _) => await ExportEvidenceAsync();
        Row(card, ButtonRow(refresh, evidence));

        var alerts = Card(stack, "Recent security alerts",
            "Hamlay ki koshishen yahan record hoti hain",
            "bell", Theme.AmberBg);
        Theme.StyleList(_securityList, 170);
        Row(alerts, _securityList);

        var recovery = Card(stack, "Hamlay ke baad recovery checklist",
            "IP ke peeche asal shakhs sirf police/court ISP se maloom kar sakti hai",
            "check");
        _checklistBox.Multiline = true;
        _checklistBox.ReadOnly = true;
        _checklistBox.Height = 190;
        _checklistBox.Font = Theme.Font(10.5f);
        _checklistBox.BorderStyle = BorderStyle.FixedSingle;
        _checklistBox.BackColor = Color.FromArgb(248, 250, 252);
        _checklistBox.ScrollBars = ScrollBars.Vertical;
        _checklistBox.Text = string.Join(Environment.NewLine, RecoveryChecklist.Items) +
            Environment.NewLine + Environment.NewLine +
            "Note: Hack-back ghair-qanooni hai — agent kabhi nahi karega.";
        Row(recovery, _checklistBox);
    }

    private void BuildKaam()
    {
        var (_, stack) = NewSection("kaam");
        var paused = Card(stack, "Ruka hua kaam",
            "Dobara login karne par wahin se shuru hoga jahan ruka tha",
            "pause", Theme.AmberBg);
        _taskCardsHost.FlowDirection = FlowDirection.TopDown;
        _taskCardsHost.WrapContents = false;
        _taskCardsHost.AutoSize = true;
        _taskCardsHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _taskCardsHost.BackColor = Theme.CardBg;
        Row(paused, _taskCardsHost);
        Theme.StyleList(_pausedTasksList, 64);
        Row(paused, _pausedTasksList);
        var deletePaused = Primary("Chuna hua ruka kaam hatao",
            variant: "danger", icon: "trash");
        deletePaused.Click += (_, _) =>
        {
            if (_pausedTasksList.SelectedItem is string line &&
                line.Contains('|'))
            {
                var taskId = line.Split('|')[0].Trim();
                if (MessageBox.Show(this, "Yeh ruka hua kaam hata dein? Checkpoint delete ho jayega.",
                        "PC Agent", MessageBoxButtons.YesNo) == DialogResult.Yes)
                {
                    _host.Tasks.DeleteLocal(taskId);
                    _taskCardsSignature = "";
                    RefreshUi();
                }
            }
        };
        _deletePausedButton = deletePaused;
        Row(paused, deletePaused);

        var ws = Card(stack, "Workspaces",
            "Har project ki alag jagah — kuch mix nahi hota", "folder");
        Theme.StyleList(_workspacesList, 96);
        Row(ws, _workspacesList);
        Theme.StyleTextBox(_workspaceNameBox);
        _workspaceNameBox.PlaceholderText = "Naya workspace naam, misal: YouTube Channel 1";
        Row(ws, _workspaceNameBox);
        var create = Primary("Workspace Banao", icon: "folder");
        create.Click += (_, _) =>
        {
            try
            {
                var created = _host.Workspaces.Create(_workspaceNameBox.Text, "");
                _workspaceNameBox.Clear();
                MessageBox.Show(this, "Workspace ban gaya: " + created.Name, "PC Agent");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "PC Agent"); }
            RefreshUi();
        };
        var switchWs = Primary("Chune hue par jao (Switch)",
            variant: "secondary", icon: "swap");
        switchWs.Click += (_, _) =>
        {
            if (_workspacesList.SelectedItem is string line && line.Contains('|'))
            {
                try { _host.Workspaces.Switch(line.Split('|')[0].Trim()); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "PC Agent"); }
                RefreshUi();
            }
        };
        var archive = Primary("Archive karo", variant: "ghost", icon: "archive");
        archive.Click += (_, _) =>
        {
            if (_workspacesList.SelectedItem is string line && line.Contains('|'))
            {
                try { _host.Workspaces.Archive(line.Split('|')[0].Trim()); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "PC Agent"); }
                RefreshUi();
            }
        };
        Row(ws, ButtonRow(create, switchWs, archive));

        var conn = Card(stack, "Connectors (juri hui platforms)",
            "Password/API key kabhi yahan nahi. Credits se pehle approval lazmi",
            "plug", Theme.SuccessBg);
        Theme.StyleList(_connectorsList, 96);
        Row(conn, _connectorsList);
    }

    private void BuildChats()
    {
        var (page, stack) = NewSection("chats");

        // Clean chat thread + composer (ChatGPT/Claude desktop pattern):
        // bubbles, bara rounded likhne ki jagah, bhejo button. Message is
        // chat ki history mein save hota hai; Muse wahan se parh sakta
        // hai (shell.chatHistory). Brain Muse mein hai, jhoota dawa nahi.
        // v0.7.0 Muse shell chat: beech mein bari thread, neeche
        // gol composer box (+ button, likhne ki jagah, gol send).
        // Message chat history mein save hota hai; Muse parh sakta
        // hai. Brain Muse mein hai, jhoota dawa nahi.
        var thread = Card(stack, "Chat",
            "Message save ho jayega, Muse parh sakega. Rukna ho to STOP",
            "chats");
        _threadHost.FlowDirection = FlowDirection.TopDown;
        _threadHost.WrapContents = false;
        _threadHost.AutoScroll = true;
        _threadHost.Height = 320;
        _threadHost.Scroll += (_, _) =>
            _threadHost.Invalidate(true);
        _threadHost.BackColor = Theme.ContentBg;
        Row(thread, _threadHost);
        var composer = new ComposerPanel
        {
            Height = UiLayout.ComposerHeight,
            Margin = new Padding(0, 10, 0, 0),
        };
        var composerGrid = new TableLayoutPanel
        {
            ColumnCount = 4,
            Dock = DockStyle.Fill,
            BackColor = Theme.CardBg,
            Padding = new Padding(10, 10, 10, 10),
        };
        composerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48f));
        composerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        composerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48f));
        composerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52f));
        var plus = new RoundedButton
        {
            Text = "+",
            Variant = "ghost",
            Radius = 20,
            Font = Theme.Font(16f, FontStyle.Bold),
            Size = new Size(44, 44),
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, 6, 6, 6),
        };
        _toolTip.SetToolTip(plus, "File ka rasta likho");
        plus.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = "File chunein — rasta message mein likha jayega",
            };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _composerBox.Text = (_composerBox.Text + " " +
                    dlg.FileName).Trim();
                _composerBox.Focus();
            }
        };
        Theme.StyleTextBox(_composerBox, size: 11.5f);
        _composerBox.Multiline = true;
        _composerBox.BorderStyle = BorderStyle.None;
        _composerBox.BackColor = Theme.CardBg;
        _composerBox.PlaceholderText = "Yahan kaam likhein...";
        _composerBox.Dock = DockStyle.Fill;
        _composerBox.Margin = new Padding(4, 4, 8, 4);
        _composerBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                SendComposer();
            }
        };
        var send = new RoundedButton
        {
            Text = "",
            IconKind = "send",
            Radius = 22,
            Size = new Size(44, 44),
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, 6, 0, 6),
        };
        _toolTip.SetToolTip(send, "Bhejo (Enter)");
        send.Click += (_, _) => SendComposer();
        // Muse composer jaisa mic: Windows voice typing
        // (Win+H) kholta hai, bolna likha jata hai.
        var mic = new RoundedButton
        {
            Text = "",
            IconKind = "mic",
            Variant = "ghost",
            Radius = 20,
            Size = new Size(44, 44),
            Anchor = AnchorStyles.None,
            Margin = new Padding(0, 6, 6, 6),
        };
        _toolTip.SetToolTip(mic, "Bol kar likho (voice typing)");
        mic.Click += (_, _) =>
        {
            _composerBox.Focus();
            try
            {
                keybd_event(0x5B, 0, 0, UIntPtr.Zero); // Win
                keybd_event(0x48, 0, 0, UIntPtr.Zero); // H
                keybd_event(0x48, 0, 2, UIntPtr.Zero);
                keybd_event(0x5B, 0, 2, UIntPtr.Zero);
            }
            catch
            {
                MessageBox.Show(this,
                    "Voice typing nahi khula. Keyboard par " +
                    "Win+H dabayen.", "PC Agent Chat");
            }
        };
        composerGrid.Controls.Add(plus, 0, 0);
        composerGrid.Controls.Add(_composerBox, 1, 0);
        composerGrid.Controls.Add(mic, 2, 0);
        composerGrid.Controls.Add(send, 3, 0);
        composer.Controls.Add(composerGrid);
        // v0.9.4: composer page ke neeche pin — hamesha nazar
        // aaye (video mein thread ke neeche chhupa tha, send
        // button laal khali box ban gaya tha). Scroll sirf
        // upar wali cards ka hai.
        composer.Dock = DockStyle.Fill;
        composer.Margin = new Padding(0);
        var composerHost = new BufferedPanel
        {
            Dock = DockStyle.Bottom,
            Height = UiLayout.ComposerHeight + 28,
            BackColor = Theme.ContentBg,
            Padding = new Padding(UiLayout.ContentPadding, 8,
                UiLayout.ContentPadding, 16),
            Margin = new Padding(0),
        };
        composerHost.Controls.Add(composer);
        page.Controls.Add(composerHost);

        var card = Card(stack, "Chats, goals aur schedules",
            "Har kaam ki apni chat — kuch mix nahi hota", "target",
            Theme.SuccessBg);
        Row(card, FieldLabel("Chats (chunein to upar thread badal jayega):"));
        Theme.StyleList(_chatsList, 110);
        _chatsList.SelectedIndexChanged -= ChatsSelectionChanged;
        _chatsList.SelectedIndexChanged += ChatsSelectionChanged;
        Row(card, _chatsList);
        var renameChat = Primary("Chat Ka Naam Badlo",
            variant: "secondary", icon: "edit");
        renameChat.Click += (_, _) =>
        {
            var id = CurrentChatId();
            if (id is not null) RenameChatDialog(id);
        };
        var archiveChat = Primary("Chat Archive Karo",
            variant: "secondary", icon: "folder");
        archiveChat.Click += (_, _) =>
        {
            var id = CurrentChatId();
            if (id is null) return;
            try
            {
                _host.Shell.ArchiveChat(id);
                if (_selectedChatId == id) _selectedChatId = null;
                _sidebarChatsSignature = "";
                _threadSignature = "";
                RefreshUi();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "PC Agent Chat");
            }
        };
        Row(card, ButtonRow(renameChat, archiveChat));
        Row(card, FieldLabel("Goals (progress):"));
        Theme.StyleList(_goalsList, 110);
        Row(card, _goalsList);
        Row(card, FieldLabel("Schedules:"));
        Theme.StyleList(_schedulesList, 110);
        Row(card, _schedulesList);
        Row(card, FieldLabel("Pending approvals (exact action likha hai):"));
        Theme.StyleList(_approvalsList, 110);
        Row(card, _approvalsList);
        var approve = Primary("Approve Karo", variant: "success", icon: "check");
        approve.Click += (_, _) => DecideSelectedApproval(true);
        var deny = Primary("Deny Karo", variant: "danger", icon: "alert");
        deny.Click += (_, _) => DecideSelectedApproval(false);
        Row(card, ButtonRow(approve, deny));
        Row(card, FieldLabel("Memory (aap ke rules — sirf yahan se badalte hain):"));
        Theme.StyleList(_memoryList, 120);
        Row(card, _memoryList);
        _proactiveEnabled.Text =
            "Proactive check-in (subah/dopahar/shaam, quiet hours ka khayal)";
        _proactiveEnabled.Checked = _host.Shell.Proactive.Enabled;
        _proactiveEnabled.CheckedChanged -= ProactiveChanged;
        _proactiveEnabled.CheckedChanged += ProactiveChanged;
        Row(card, _proactiveEnabled);
    }

    private void BuildSettings()
    {
        var (_, stack) = NewSection("settings");
        // v0.8.0 Muse-jaisi settings: har setting ek saaf row
        // (naam + tafseel bayein, control dayein), group cards.
        var conn = Card(stack, "Connection",
            "Muse se rabta isi relay se hota hai", "wifi");
        Theme.StyleTextBox(_relayUrlBox);
        _relayUrlBox.Text = _host.Settings.RelayUrl;
        _relayUrlBox.PlaceholderText = "https://...workers.dev";
        Row(conn, SettingRow("Relay URL",
            "PC Agent ka rabta isi address se hota hai",
            _relayUrlBox));
        var goPairing = Primary("Pairing Kholo",
            variant: "secondary", icon: "pairing");
        goPairing.Click += (_, _) => ShowSection("pairing");
        Row(conn, SettingRow("Pairing",
            "Sirf aap ka Muse is PC se jurega", goPairing, 200));
        var goLogin = Primary("Login Kholo",
            variant: "secondary", icon: "login");
        goLogin.Click += (_, _) => ShowSection("login");
        Row(conn, SettingRow("Gmail Login",
            "Kaam login ke baad shuru hota hai", goLogin, 200));

        var perm = Card(stack, "Permission",
            "Sensitive kaam par hamesha pehle approval hoga",
            "security", Theme.AmberBg);
        if (_permissionMode.Items.Count == 0) _permissionMode.Items.AddRange(new object[]
        {
            "Sensitive kaam par pehle approval (ask)",
            "Sensitive kaam par phir bhi approval (normal)",
        });
        _permissionMode.SelectedIndex =
            _host.Settings.NormalizedPermissionMode == "normal" ? 1 : 0;
        Theme.StyleCombo(_permissionMode);
        Row(perm, SettingRow("Permission mode",
            "Sensitive kaam approval ke baghair nahi hoga",
            _permissionMode));
        var goIjazat = Primary("Ijazat Kholo",
            variant: "secondary", icon: "ijazat");
        goIjazat.Click += (_, _) => ShowSection("ijazat");
        Row(perm, SettingRow("Kaam ki ijazat",
            "Kaun sa kaam agent kar sakti hai — aap ki marzi",
            goIjazat, 200));
        var goConnectors = Primary("Connectors Kholo",
            variant: "secondary", icon: "plug");
        goConnectors.Click += (_, _) => ShowSection("connectors");
        Row(perm, SettingRow("Connectors",
            "Har channel ke apne connectors alag", goConnectors, 200));

        var general = Card(stack, "General",
            "Rozana istemal ki settings", "settings");
        _startWithWindows.Text = "";
        _startWithWindows.Checked = _host.Settings.StartWithWindows;
        _startWithWindows.Width = 64;
        Row(general, SettingRow("Windows ke saath start",
            "PC on hote hi agent tayyar milega",
            _startWithWindows, 64));
        _floatingAssistant.Text = "";
        _floatingAssistant.Checked =
            _host.Settings.FloatingAssistantEnabled;
        _floatingAssistant.Width = 64;
        _floatingAssistant.CheckedChanged -=
            FloatingAssistantToggleChanged;
        _floatingAssistant.CheckedChanged +=
            FloatingAssistantToggleChanged;
        Row(general, SettingRow("Floating Assistant",
            "Gol button screen ke konay par hamesha upar",
            _floatingAssistant, 64));
        var goKhyal = Primary("Khyal Kholo",
            variant: "secondary", icon: "khyal");
        goKhyal.Click += (_, _) => ShowSection("khyal");
        Row(general, SettingRow("PC ka khyal",
            "Halat, backup aur rozana report", goKhyal, 200));

        // v0.13.0 CPU/GPU/Auto (Aamir: GPU ho to option mile,
        // GPU par working fast, warna CPU normal).
        var compute = Card(stack, "CPU / GPU — speed pasand",
            "Video/editing GPU ko, chhote kaam CPU ko. Auto " +
            "kaam ki qisam dekh kar chunta hai — bench naap " +
            "abhi nahi hota, speed ka dawa nahi",
            "gpu", Theme.SuccessBg);
        _gpuModeCpu = Primary("CPU", variant: "secondary",
            icon: "cpu");
        _gpuModeGpu = Primary("GPU", icon: "gpu");
        _gpuModeAuto = Primary("Auto (tez wala)",
            variant: "success", icon: "health");
        _gpuModeCpu.Click += async (_, _) =>
            await SetComputeModeAsync(GpuCompute.ModeCpu);
        _gpuModeGpu.Click += async (_, _) =>
            await SetComputeModeAsync(GpuCompute.ModeGpu);
        _gpuModeAuto.Click += async (_, _) =>
            await SetComputeModeAsync(GpuCompute.ModeAuto);
        // v0.13.1: GPU naam lamba hota hai ("Intel(R) UHD
        // Graphics...") — teen barabar columns mein kata tha
        // (screenshot saboot). Ab GPU apni poori chaudi row
        // mein wrap text ke saath, CPU/Auto ek row mein.
        _gpuModeGpu.WrapText = true;
        _gpuModeGpu.Font = Theme.Font(10f, FontStyle.Bold);
        _gpuModeGpu.Height = 52;
        Row(compute, ButtonRow(_gpuModeCpu, _gpuModeAuto));
        Row(compute, _gpuModeGpu);
        Row(compute, _gpuNoteLabel);
        _capcutGpuBtn = Primary(
            "CapCut ko GPU do (high performance)",
            variant: "secondary", icon: "gpu");
        // GPU check honay tak band — bina GPU ke preference
        // lagana bekaar/jhoota dawa tha.
        _capcutGpuBtn.Enabled = false;
        _capcutGpuBtn.WrapText = true;
        _capcutGpuBtn.Height = 52;
        _capcutGpuBtn.Click += async (_, _) =>
        {
            var devices = await _host.Os.GpuDevicesAsync(
                CancellationToken.None);
            if (GpuCompute.Best(devices) is null)
            {
                MessageBox.Show(this,
                    "Is PC par asal GPU nahi mila (Basic/Remote " +
                    "adapter GPU nahi gina jata) — CapCut CPU " +
                    "par normal chalega, preference nahi lagi.",
                    "PC Agent — CapCut GPU");
                await RefreshGpuCardAsync();
                return;
            }
            var (ok, detail) = await _host.Os
                .ResolveAppExeAsync("CapCut",
                    CancellationToken.None) is { } exe
                ? await _host.Os.SetGraphicsPreferenceAsync(
                    exe, GpuCompute.ModeGpu,
                    CancellationToken.None)
                : (false, "CapCut is PC par nahi mila.");
            MessageBox.Show(this, detail + "\n\n" +
                string.Join("\n", GpuCompute.CapCutGuide),
                "PC Agent — CapCut GPU");
        };
        Row(compute, SettingRow("CapCut editing GPU par",
            "Windows ko kaho CapCut GPU par chalaye; CapCut " +
            "dobara kholne par lagega. GPU na ho to button " +
            "band rahega", _capcutGpuBtn, 240));
        _ = RefreshGpuCardAsync();

        var editing = Card(stack, "Editing Mode",
            "Editing ke doran load zyada ho to sirf mehfooz " +
            "background cheezein band hongi. System, browser, " +
            "document aur chat kabhi band nahi hongay",
            "health", Theme.SuccessBg);
        _editingMode.Text = "";
        _editingMode.Checked = _host.Settings.EditingModeEnabled;
        _editingMode.Width = 64;
        Row(editing, SettingRow("Be-fazool cheezein band karo",
            "Editing ke doran load zyada pare to",
            _editingMode, 64));
        _editingThreshold.Minimum = 50;
        _editingThreshold.Maximum = 98;
        _editingThreshold.Value = (decimal)Math.Clamp(
            _host.Settings.EditingModeThresholdPercent, 50, 98);
        Row(editing, SettingRow("Load ki hadd %",
            "Is se zyada load ho to band karna shuru hoga",
            _editingThreshold, 120));
        Theme.StyleTextBox(_editingSafeApps);
        _editingSafeApps.Multiline = true;
        _editingSafeApps.Height = 110;
        _editingSafeApps.ScrollBars = ScrollBars.Vertical;
        _editingSafeApps.Text = string.Join(Environment.NewLine,
            _host.Settings.EditingModeSafeApps);
        Row(editing, SettingRow("Mehfooz list",
            "Har line mein ek process naam — sirf yahi band hongay",
            _editingSafeApps));

        var about = Card(stack, "About",
            "PC Agent ki maloomat", "info");
        var checkUpdate = Primary("Update Check Karo",
            variant: "secondary", icon: "update");
        checkUpdate.Click += async (_, _) =>
            await CheckUpdateAsync();
        Row(about, SettingRow(
            $"PC Agent v{AppVersion.Current}",
            "Kharcha: 0 — koi token ya subscription nahi",
            checkUpdate, 200));

        var save = Primary("Settings Save Karo", icon: "save");
        save.Click += (_, _) => SaveSettings();
        var saveCard = Card(stack, "Save karein",
            "Saari settings ek saath save hongi", "save", Theme.SuccessBg);
        Row(saveCard, RightButton(save));
    }

    private void BuildLog()
    {
        var (_, stack) = NewSection("log");
        var card = Card(stack, "Kya kya hua",
            "Password ya file ka content kabhi log mein nahi aata",
            "log");
        var chips = new BufferedFlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.CardBg,
            Margin = new Padding(0, 0, 0, 6),
        };
        foreach (var (id, label) in UiLayout.LogFilters)
        {
            var chip = new FilterChip
            {
                Text = label,
                Width = Theme.LogicalFromMeasured(this,
                    TextRenderer.MeasureText(label,
                        Theme.Font(10f, FontStyle.Bold)).Width) + 36,
                Active = id == _logFilter,
            };
            var filterId = id;
            chip.Click += (_, _) =>
            {
                _logFilter = filterId;
                foreach (var (k, c) in _logChips)
                {
                    c.Active = k == filterId;
                    c.Invalidate();
                }
                _timelineSignature = "";
                RefreshTimeline();
            };
            _logChips[id] = chip;
            chips.Controls.Add(chip);
        }
        Row(card, chips);
        _timelineHost.FlowDirection = FlowDirection.TopDown;
        _timelineHost.WrapContents = false;
        _timelineHost.AutoSize = true;
        _timelineHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _timelineHost.BackColor = Theme.CardBg;
        Row(card, _timelineHost);

        var raw = Card(stack, "Raw log (technical)",
            "Sirf check karne ke liye", "file");
        _logBox.Multiline = true;
        _logBox.ReadOnly = true;
        _logBox.Height = 260;
        _logBox.Font = new Font("Consolas", 9.5f);
        _logBox.BorderStyle = BorderStyle.FixedSingle;
        _logBox.BackColor = Color.FromArgb(15, 23, 42);
        _logBox.ForeColor = Color.FromArgb(203, 225, 255);
        _logBox.WordWrap = false;
        _logBox.ScrollBars = ScrollBars.Both;
        Row(raw, _logBox);
    }

    /// <summary>v0.13.0 GPU card taaza karo: asal device naam/
    /// VRAM, GPU na ho to button band + wajah, chuni pasand
    /// rang se saaf.</summary>
    private async Task RefreshGpuCardAsync()
    {
        try
        {
            var devices = await _host.Os.GpuDevicesAsync(
                CancellationToken.None);
            var (enabled, text, note) =
                GpuCompute.UiState(devices);
            if (_gpuModeGpu is not null)
            {
                _gpuModeGpu.Enabled = enabled;
                _gpuModeGpu.Text = text;
            }
            if (_capcutGpuBtn is not null)
                _capcutGpuBtn.Enabled = enabled;
            var mode = GpuCompute.NormalizeMode(
                _host.Settings.ComputeMode);
            _gpuNoteLabel.Text =
                $"Abhi pasand: {mode.ToUpperInvariant()}. {note}";
            foreach (var (btn, m) in new[]
            {
                (_gpuModeCpu, GpuCompute.ModeCpu),
                (_gpuModeGpu, GpuCompute.ModeGpu),
                (_gpuModeAuto, GpuCompute.ModeAuto),
            })
                if (btn is not null)
                {
                    btn.Variant = m == mode
                        ? "success" : "secondary";
                    btn.Invalidate();
                }
            // Refresh layout: lamba GPU naam/note anay ke baad
            // height dobara naapo aur parent layout chalao —
            // warna purani height par text kata rehta tha.
            if (_gpuModeGpu is not null &&
                _gpuModeGpu.Width > 60)
                _gpuModeGpu.Height = Math.Max(58,
                    _gpuModeGpu.GetPreferredSize(
                        new Size(_gpuModeGpu.Width, 0)).Height);
            if (_gpuNoteLabel.Width > 60)
                _gpuNoteLabel.FitWidth(_gpuNoteLabel.Width);
            _gpuModeGpu?.Parent?.PerformLayout();
            _gpuNoteLabel.Parent?.PerformLayout();
            _gpuModeGpu?.Invalidate();
            _gpuNoteLabel.Invalidate();
        }
        catch
        {
            _gpuNoteLabel.Text =
                "GPU maloom nahi ho saka — CPU normal chalega.";
            if (_gpuModeGpu is not null)
                _gpuModeGpu.Enabled = false;
            if (_capcutGpuBtn is not null)
                _capcutGpuBtn.Enabled = false;
            _gpuNoteLabel.Parent?.PerformLayout();
        }
    }

    private async Task SetComputeModeAsync(string mode)
    {
        mode = GpuCompute.NormalizeMode(mode);
        _host.Settings.ComputeMode = mode;
        _host.SaveSettings();
        string extra = "";
        if (mode == GpuCompute.ModeCpu)
        {
            // CPU chuna to CapCut preference wapas Auto —
            // warna CapCut GPU par atka rehta tha.
            if (await _host.Os.ResolveAppExeAsync("CapCut",
                    CancellationToken.None) is { } exe)
            {
                var (_, detail) = await _host.Os
                    .SetGraphicsPreferenceAsync(exe,
                        GpuCompute.ModeAuto,
                        CancellationToken.None);
                extra = "\n" + detail;
            }
        }
        else if (_host.Settings.CapCutGpuHighPerf)
        {
            var devices = await _host.Os.GpuDevicesAsync(
                CancellationToken.None);
            if (GpuCompute.Best(devices) is null)
                extra = "\nGPU nahi mila — CapCut CPU par " +
                    "normal chalega, preference nahi lagi.";
            else if (await _host.Os.ResolveAppExeAsync(
                    "CapCut", CancellationToken.None)
                is { } exe)
            {
                var (_, detail) = await _host.Os
                    .SetGraphicsPreferenceAsync(exe,
                        GpuCompute.ModeGpu,
                        CancellationToken.None);
                extra = "\n" + detail;
            }
        }
        await RefreshGpuCardAsync();
        MessageBox.Show(this,
            $"Speed pasand save ho gayi: {mode.ToUpperInvariant()}." +
            extra, "PC Agent — CPU/GPU");
    }

    private void SaveSettings()
    {
        // Sirf bane hue page ki values parho (audit P0): na bana
        // page khali controls se Relay URL/health values mita deta
        // tha.
        if (_sections.ContainsKey("settings"))
        {
            _host.Settings.StartWithWindows =
                _startWithWindows.Checked;
            _host.Settings.FloatingAssistantEnabled =
                _floatingAssistant.Checked;
            _host.Settings.PermissionMode =
                _permissionMode.SelectedIndex == 1
                    ? "normal" : "ask";
            _host.Settings.RelayUrl = _relayUrlBox.Text.Trim();
            _host.Settings.EditingModeEnabled =
                _editingMode.Checked;
            _host.Settings.EditingModeThresholdPercent =
                (double)_editingThreshold.Value;
            _host.Settings.EditingModeSafeApps =
                EditingMode.CleanSafeApps(_editingSafeApps.Text
                    .Split(new[] { '\r', '\n', ',' },
                        StringSplitOptions.RemoveEmptyEntries));
            _editingSafeApps.Text = string.Join(
                Environment.NewLine,
                _host.Settings.EditingModeSafeApps);
        }
        if (_sections.ContainsKey("health"))
        {
            _host.Settings.HealthAutoShutdownEnabled =
                _healthAutoShutdown.Checked;
            _host.Settings.HealthAlertIntervalMinutes =
                (int)_healthInterval.Value;
            _host.Settings.HealthFinalCountdownSeconds =
                (int)_healthCountdown.Value;
        }
        // Critical-extreme-only rule: never "serious".
        _host.Settings.HealthShutdownSeverityThreshold = "critical";
        _host.SaveSettings();
        ApplyFloatingAssistantSetting();
        _host.Relay.Start();
        MessageBox.Show(this, "Settings save ho gayi.", "PC Agent");
        RefreshUi();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == HotkeyId)
            EmergencyStop();
        base.WndProc(ref m);
    }

    private void EmergencyStop()
    {
        if (_host.Stop.IsStopped) return;
        // Ghalti click par foran sab band na ho: pehle tasdeeq.
        // Default jawab "Nahi" hai taake ghalti se Enter dabne
        // par bhi STOP na lage. Tray/hotkey/rail/sidebar sab
        // yahin se guzarte hain, is liye tasdeeq har jagah hai.
        // Owner form tray mein chhupa ho sakta hai, is liye
        // dialog baghair owner ke (hamesha nazar aye).
        var jawab = MessageBox.Show(
            "STOP karne se sab remote commands band ho jayenge, " +
            "login band ho jayega aur chal raha kaam ruk jayega.\n\n" +
            "Dobara ON sirf is PC par app se hoga.\n\n" +
            "Kya aap waqai STOP karna chahte hain?",
            "PC Agent — STOP ki tasdeeq",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (jawab != DialogResult.Yes) return;
        _host.Stop.Stop();
        _tray?.ShowBalloonTip(5000, "PC Agent STOP",
            "Sab remote commands band hain. Dobara ON sirf is PC se hoga.",
            ToolTipIcon.Warning);
        RefreshUi();
    }

    // ---------- v0.7.1 floating assistant ----------

    /// <summary>v0.10.2 status patti banao (ek dafa) aur
    /// hamesha dikhao: kaam/step/gintee/timer upar chhoti
    /// patti mein, kaam wali app dhake nahi.</summary>
    /// <summary>v0.10.3 khud recover: UI exception par modal
    /// dialog nahi. Patti/floating dobara banao, refresh karo,
    /// tray khabar do. Bar bar exception ho to 10s mein ek
    /// dafa hi recover, loop na bane.</summary>
    public void RecoverFromUiException()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { SafeBeginInvoke(RecoverFromUiException); return; }
        var now = DateTime.UtcNow;
        if (now - _lastUiRecover < TimeSpan.FromSeconds(10)) return;
        _lastUiRecover = now;
        try { _statusPill?.Close(); _statusPill?.Dispose(); } catch { }
        _statusPill = null;
        try { _floating?.Close(); _floating?.Dispose(); } catch { }
        _floating = null;
        _host.StartupGuard.TryRun(EnsureStatusPill, "recover_status_pill");
        _host.StartupGuard.TryRun(EnsureFloatingAssistant, "recover_floating");
        try { Invalidate(true); RefreshUi(); } catch { }
        try
        {
            _tray?.ShowBalloonTip(5000, "PC Agent",
                "Ek masla khud theek kar liya hai, kaam jaari hai.",
                ToolTipIcon.Info);
        }
        catch { }
    }

    private void EnsureStatusPill()
    {
        if (_statusPill is null || _statusPill.IsDisposed)
            // v0.10.5 toggle: ON ("Samne dekho") par agent
            // window samne + Kaam page khula, kaam nazar aye;
            // OFF ("Background") par window minimize/peeche,
            // user apne kaam par wapas, agent background
            // mein karta rahe. Baghair toggle window khud
            // samne nahi aati, focus nahi chhinta.
            _statusPill = new StatusPillForm(_host,
                openApp: () =>
                {
                    ShowWindow();
                    ShowSection("kaam");
                },
                sendToBackground: SendWindowToBackground,
                saveSettings: () => _host.SaveSettings());
        _statusPill.ShowPill();
    }

    /// <summary>Gol assistant banao (ek dafa) aur settings ke
    /// mutabik dikhao/chhupao. Login/STOP rules panel ke andar
    /// bhi wahi hain; message main chat mein save hota hai.</summary>
    private void EnsureFloatingAssistant()
    {
        if (_floating is null || _floating.IsDisposed)
        {
            _floating = new FloatingAssistantForm(
                _host,
                openApp: () => ShowWindow(),
                openLogin: () =>
                {
                    ShowWindow();
                    ShowSection("login");
                },
                emergencyStop: EmergencyStop,
                reenable: () =>
                {
                    _host.Stop.ReEnableLocal();
                    RefreshUi();
                },
                hideAssistant: () =>
                    SetFloatingAssistantEnabled(false),
                saveSettings: () => _host.SaveSettings(),
                recentMessages: FloatingRecentMessages,
                sendMessage: SendFloatingMessage);
        }
        ApplyFloatingAssistantSetting();
    }

    private void ApplyFloatingAssistantSetting()
    {
        if (_floating is null || _floating.IsDisposed) return;
        if (_host.Settings.FloatingAssistantEnabled)
            _floating.ShowBubble();
        else
            _floating.HideAssistant();
        _floating.RefreshState();
    }

    private void SetFloatingAssistantEnabled(bool enabled)
    {
        _host.Settings.FloatingAssistantEnabled = enabled;
        _host.SaveSettings();
        if (_sections.ContainsKey("settings") &&
            _floatingAssistant.Checked != enabled)
        {
            _floatingAssistant.CheckedChanged -=
                FloatingAssistantToggleChanged;
            _floatingAssistant.Checked = enabled;
            _floatingAssistant.CheckedChanged +=
                FloatingAssistantToggleChanged;
        }
        if (enabled && _floating is null)
            EnsureFloatingAssistant();
        else
            ApplyFloatingAssistantSetting();
    }

    private void ToggleFloatingAssistant() =>
        SetFloatingAssistantEnabled(
            !_host.Settings.FloatingAssistantEnabled);

    private void FloatingAssistantToggleChanged(
        object? sender, EventArgs e) =>
        SetFloatingAssistantEnabled(_floatingAssistant.Checked);

    private IReadOnlyList<(string Role, string Text, string Time)>
        FloatingRecentMessages()
    {
        var chatId = CurrentChatId();
        if (chatId is null)
            return Array.Empty<(string, string, string)>();
        return _host.Shell.ChatHistory(chatId, 20)
            .Select(m => (m.Role, m.Text,
                DateTimeOffset.TryParse(m.TimeUtc, out var t)
                    ? t.ToLocalTime().ToString("HH:mm") : ""))
            .ToList();
    }

    private void SendFloatingMessage(string text)
    {
        // Login/STOP gate panel pehle hi lagata hai; yahan bhi
        // wahi rule (doosri hifazat): login na ho ya STOP ho to
        // kaam chat mein nahi jayega.
        if (_host.Stop.IsStopped ||
            !_host.LoginSnapshot().LoggedIn)
            throw new InvalidOperationException(
                "Pehle login karein aur STOP band karein, " +
                "phir kaam bhejein.");
        var chatId = CurrentChatId()
            ?? _host.Shell.CreateChat("Main chat").ChatId;
        _host.Shell.PostChatMessage(chatId, "user", text);
        _threadSignature = "";
        RefreshUi();
    }

    /// <summary>Window lazmi saamne (v0.5.2): tray mein chhupi ho,
    /// minimized ho ya peeche ho — double-click par hamesha nazar
    /// aaye. Koi hissa fail ho to baaki phir bhi try hon.</summary>
    private void ShowWindow()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            SafeBeginInvoke(ShowWindow);
            return;
        }
        try { ShowInTaskbar = true; } catch { }
        try { Show(); } catch { }
        try
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
        }
        catch { }
        try
        {
            // Peeche chhupi window ko saamne lane ke liye TopMost
            // ek pal ke liye ON, phir wapas OFF.
            TopMost = true;
            try { BringToFront(); Activate(); }
            finally { TopMost = false; }
            Focus();
        }
        catch { }
    }

    /// <summary>v0.10.5 toggle OFF (Background): agent window
    /// minimize/peeche, user ki app samne wapas. App band
    /// nahi hoti, kaam background mein jaari rehta hai,
    /// patti par toggle phir ON kar sakte hain.</summary>
    private void SendWindowToBackground()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            SafeBeginInvoke(SendWindowToBackground);
            return;
        }
        try
        {
            if (Visible &&
                WindowState != FormWindowState.Minimized)
                WindowState = FormWindowState.Minimized;
        }
        catch { }
    }

    /// <summary>Doosri dafa double-click: maujooda window foran
    /// saamne (Program ka named-event signal yahan aata hai).</summary>
    public void ShowWindowFromSecondLaunch() => ShowWindow();

    /// <summary>Crash ke baad dobara kholne ke liye saaf exit:
    /// tray mein chhupne ke bajaye asal band ho, taake nayi copy
    /// safe mode mein khul sakay.</summary>
    public void RequestExitForRestart()
    {
        _exiting = true;
        try { Close(); } catch { }
    }

    /// <summary>Background event se UI kaam mehfooz: handle na bana
    /// ho ya form band ho raha ho to exception app na giraye.</summary>
    private void SafeBeginInvoke(Action action)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke(() =>
                _host.StartupGuard.TryRun(action, "ui_event"));
        }
        catch { /* band ho rahi hai */ }
    }

    /// <summary>Sirf maujooda (ya switch honay walay) page ka
    /// bhaari refresh — har page ki lists/log har 3 second parhna
    /// UI ko rok kar page switch blank/ghost karta tha (v0.5.1).</summary>
    /// <summary>Event refresh jama karo (v0.6.0): relay/health/
    /// security ke lagataar event ek hi refresh mein badal jayen,
    /// UI bar bar rebuild na ho.</summary>
    private void RequestRefreshUi()
    {
        if (_refreshQueued || IsDisposed) return;
        _refreshQueued = true;
        SafeBeginInvoke(() =>
        {
            _refreshQueued = false;
            RefreshUi();
        });
    }

    /// <summary>Switch ke baad ek deferred refresh (v0.6.0):
    /// pehli paint tayyar data ke saath ho chuki hoti hai, yah
    /// sirf badli hui values likhta hai.</summary>
    private void QueueDeferredRefresh()
    {
        _refreshPending = false;
        SafeBeginInvoke(() => RefreshUi());
    }

    /// <summary>Label text sirf asal tabdeeli par (v0.6.0):
    /// wahi text dobara likhna layout/paint ko be-wajah hilata
    /// tha, scroll ke dauran smear ki ek wajah yahi thi.</summary>
    private static void SetText(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    private static void SetEnabled(Control control, bool enabled)
    {
        if (control.Enabled != enabled) control.Enabled = enabled;
    }

    /// <summary>Dynamic rows ki chauraai: host cache mein ho
    /// (prebuild data tayyar karte waqt) to asal host size se
    /// andaza, taake rows pehli nazar mein sahi chauraai par hon.</summary>
    private int DynamicWidth(Control host)
    {
        var scale = DeviceDpi / 96.0;
        var width = host.ClientSize.Width;
        var result = width > Theme.Px(this, 320) ? width
            : Math.Max(Theme.Px(this, 320),
                _sectionHost.ClientSize.Width -
                (int)Math.Round((48 +
                    UiLayout.CardPadding * 2) * scale));
        // Settings modal khula ho to rows modal chauraai ke
        // andar hi rahein, center wali chauraai kata karti thi.
        if (_settingsOverlay.Visible &&
            _settingsContent.ClientSize.Width > 0)
            result = Math.Min(result,
                _settingsContent.ClientSize.Width -
                Theme.Px(this, 32 +
                    UiLayout.CardPadding * 2));
        return Math.Max(Theme.Px(this, 240), result);
    }

    private void RefreshUi(string? forSection = null)
    {
        // Page switch ke dauran refresh BAND (v0.6.0): beech mein
        // UI rebuild hi khali dabay/overlap ki wajah tha. Switch
        // ke baad deferred refresh khud chalega.
        if (_switching)
        {
            _refreshPending = true;
            return;
        }
        // Refresh fail ho to page-switch aadha na rahe, dialog na
        // aaye: log + agli tick par dobara (audit P1).
        _host.StartupGuard.TryRun(
            () => RefreshUiCore(forSection), "refresh_ui",
            onError: (_, _) =>
            {
                // Aadha rebuild signature ki wajah se hamesha
                // atka na rahe: agli tick dobara try karegi.
                _threadSignature = "";
                _stepsSignature = "";
                _taskCardsSignature = "";
                _timelineSignature = "";
                _customIjazatSignature = "";
                _careSolvedSignature = "";
            });
    }

    private void RefreshUiCore(string? forSection = null)
    {
        if (IsDisposed) return;
        var page = forSection ?? _currentSection;
        var stopped = _host.Stop.IsStopped;
        // Header chips har page par, lekin sirf tabdeeli par paint
        // (ChipLabel.SetState khud guard karta hai).
        _chipPair.SetState(_host.IsPaired ? "Pair hai" : "Pair nahi",
            _host.IsPaired);
        _chipRelay.SetState(_host.Relay.IsConnected ? "Relay online" : "Relay offline",
            _host.Relay.IsConnected, bad: !stopped && !_host.Relay.IsConnected && _host.IsPaired);
        var loginSnap = _host.LoginSnapshot();
        _chipLogin.SetState(loginSnap.LoggedIn ? "Login hai" : "Login nahi",
            loginSnap.LoggedIn);
        var profileText = loginSnap.LoggedIn
            ? loginSnap.MaskedEmail : "Login nahi hai";
        if (_profileLabel.Text != profileText)
            _profileLabel.Text = profileText;
        _chipStop.SetState(stopped ? "STOP mode" : "Agent ON hai",
            !stopped, bad: stopped);
        // Floating assistant ki halat bhi har refresh par taza
        // (STOP laal nishan / login hint foran badle).
        try { _floating?.RefreshState(); } catch { }
        // Chats list + dayein panel hamesha taza (signature
        // guard andar hai).
        RefreshSidebarChats();
        RefreshRightPanel();
        if (_currentSection == "chats")
        {
            var chatName = CurrentChatName();
            if (_sectionTitle.Text != chatName)
                _sectionTitle.Text = chatName;
        }
        SetEnabled(_stopButton, !stopped);
        SetEnabled(_reenableButton, stopped);
        if (_tray is not null)
        {
            var trayText = stopped
                ? "PC Agent — STOP"
                : _host.Relay.IsConnected
                    ? "PC Agent — online (session active)"
                    : "PC Agent";
            if (_tray.Text != trayText) _tray.Text = trayText;
        }
        // Is ke baad SIRF maujooda (ya prebuild honay walay) page
        // ka kaam — baaki pages cache mein hain, unhein chhoona
        // hi nahi (v0.6.0: pehle har refresh saaray pages ke
        // label/tile/list likhta tha).
        if (page == "home")
        {
            var deviceName = _host.Settings.DeviceName.Length > 0
                ? _host.Settings.DeviceName : Environment.MachineName;
            SetText(_heroDevice, deviceName);
            SetText(_heroOnline, stopped
                ? "STOP mode — sab band hai"
                : _host.Relay.IsConnected
                    ? "Online hai — Muse se jura hua"
                    : _host.IsPaired
                        ? "Pair hai, relay offline hai"
                        : "Abhi pair nahi hai");
            var onlineInk = stopped
                ? Color.FromArgb(252, 165, 165)
                : _host.Relay.IsConnected
                    ? Color.FromArgb(134, 239, 172)
                    : Color.FromArgb(253, 224, 71);
            if (_heroOnline.ForeColor != onlineInk)
                _heroOnline.ForeColor = onlineInk;
            SetText(_heroMeta,
                $"PC Agent v{AppVersion.Current}  |  Kharcha: 0  |  " +
                "Sirf aap ke PC ke liye");
            _heroChipPair.SetState(_host.IsPaired ? "Pair hai" : "Pair nahi",
                _host.IsPaired);
            _heroChipRelay.SetState(_host.Relay.IsConnected
                ? "Relay online" : "Relay offline", _host.Relay.IsConnected,
                bad: !stopped && !_host.Relay.IsConnected && _host.IsPaired);
            _heroChipLogin.SetState(loginSnap.LoggedIn
                ? "Login hai" : "Login nahi", loginSnap.LoggedIn);
            RefreshSteps();
            RefreshHomeChannel();
            SetWrap(_homeSummary, stopped
                ? "STOP mode hai — sab remote commands band hain. Dobara ON bayein " +
                  "taraf walay haray button se hoga, sirf is PC se."
                : !loginSnap.LoggedIn
                    ? "Pehle Login page se Gmail+password login karein, phir kaam hoga."
                    : _host.IsPaired
                        ? "Sab tayyar hai. Muse chat mein kaam batayen."
                        : "Pehle Pairing walay page se Muse se jorain.");
            SetWrap(_statusLabel,
                "Kharcha: 0 (koi token/subscription nahi)  |  " +
                $"Halat: {(stopped ? "STOP mode" : "ON hai")}  |  " +
                $"Pairing: {(_host.IsPaired ? "Pair hai" : "Pair nahi hai")}  |  " +
                $"Relay: {_host.Relay.StatusText}  |  " +
                $"Login: {(loginSnap.LoggedIn ? "Login hai" : "Login nahi")}");
            RefreshLoginUi(loginSnap);
            if (_sections.ContainsKey("khyal")) RefreshCareUi();
            else RefreshHomeCareOnly();
        }
        else if (page == "login")
        {
            RefreshLoginUi(loginSnap);
            RefreshTiles();
        }
        else if (page == "pairing")
        {
            SetWrap(_pairingLabel, _host.IsPaired
                ? $"Pair hai: {_host.Settings.ControllerName}  (Device: {_host.Settings.DeviceName})"
                : "Abhi pair nahi hai. Relay code likhein ya direct code bana kar Muse ko dein.");
            RefreshTiles();
        }
        else if (page == "health")
        {
            SetWrap(_healthLabel, _host.Health.SummaryText());
            if (_healthShutdownNow is not null)
                _healthShutdownNow.Visible =
                    _host.Health.State is "alerting" or "countdown";
            RefreshTiles();
        }
        else if (page == "khyal")
        {
            RefreshCareUi();
        }
        else if (page == "ijazat")
        {
            // Ijazat toggles settings se sync (tabdeeli event na chale,
            // aur sirf asal tabdeeli par).
            _syncingPermissions = true;
            try
            {
                foreach (var (id, toggle) in _permissionToggles)
                {
                    var enabled = _host.Settings.IsPermissionEnabled(id);
                    if (toggle.Checked != enabled)
                        toggle.Checked = enabled;
                }
            }
            finally { _syncingPermissions = false; }
            RefreshCustomIjazatUi();
        }
        else if (page == "connectors")
        {
            RefreshConnectorsUi();
        }
        else if (page == "security")
        {
            RefreshTiles();
            // Saaf Roman Urdu khulasa, duplicate jama — raw English
            // technical text yahan nahi (v0.5.1).
            var lines = SecurityAlertSummary.Lines(
                _host.Security.Recent(40));
            FillList(_securityList, lines.Count > 0 ? lines
                : new List<string>
                    { "Abhi koi security alert nahi hai. PC mehfooz hai." });
        }
        else if (page == "kaam")
        {
            RefreshTaskCards();
            var pausedTasks = _host.Tasks.Paused();
            FillList(_pausedTasksList, pausedTasks.Select(t =>
                $"{t.TaskId} | {t.Title} — step {t.CurrentStepIndex + 1}/{t.Steps.Count}" +
                $" ({t.PausedReason})").DefaultIfEmpty(
                "Koi ruka hua kaam nahi hai."));
            // Ruka kaam na ho to khali list + delete button
            // chhupao: card mein bara khali dabba nahi.
            _pausedTasksList.Visible = pausedTasks.Count > 0;
            if (_deletePausedButton is not null)
                _deletePausedButton.Visible =
                    pausedTasks.Count > 0;
            FitListHeight(_pausedTasksList);
            FillList(_workspacesList,
                _host.Workspaces.List(includeArchived: true).Select(w =>
                    $"{w.WorkspaceId} | {w.Name}" +
                    (w.WorkspaceId == _host.Workspaces.ActiveWorkspaceId
                        ? "  (active)" : "") +
                    (w.Archived ? "  (archive)" : "")).DefaultIfEmpty(
                    "Abhi koi workspace nahi hai."));
            FillList(_connectorsList, _host.Connectors.List().Select(c =>
                $"{(c.ChannelName.Length > 0 ? c.ChannelName : "(bina channel)")} | " +
                $"{c.Platform} | {c.Label} | {c.AccountLabelMasked} | " +
                $"{c.LoginRoute} | kharcha: {c.CostTier}").DefaultIfEmpty(
                "Abhi koi connector register nahi hai."));
            FitListHeight(_workspacesList);
            FitListHeight(_connectorsList);
        }
        else if (page == "chats")
        {
            RefreshChatThread();
            FillList(_chatsList, _host.Shell.ListChats().Select(c =>
                $"{c.ChatId} | {c.Name}" + (c.IsMain ? " (main)" : "")));
            FillList(_goalsList, _host.Shell.ListGoals().Select(g =>
                $"{g.Title} — {g.CompletedCount}" +
                (g.TotalCount > 0 ? $"/{g.TotalCount}" : "") +
                (g.NextStep.Length > 0 ? $" | agla: {g.NextStep}" : "") +
                (g.BlockedOn.Length > 0 ? $" | ruka: {g.BlockedOn}" : ""))
                .DefaultIfEmpty("Abhi koi goal nahi hai."));
            FillList(_schedulesList, _host.Shell.ListSchedules().Select(x =>
                $"{x.Title} — {x.Kind} {x.TimePkt} PKT").DefaultIfEmpty(
                "Abhi koi schedule nahi hai."));
            FillList(_approvalsList, _host.Shell.ListApprovals().Select(a =>
                $"{a.ApprovalId} | {a.Action} — {a.Detail}" +
                (a.Sensitive ? " (sensitive)" : "")).DefaultIfEmpty(
                "Koi pending approval nahi hai."));
            FillList(_memoryList, _host.Shell.ListMemory().Select(m =>
                $"{m.Key}: {m.Value}"));
        }
        else if (page == "log")
        {
            RefreshTimeline();
            var tail = _host.ActivityLog.ReadTail(60);
            var text = string.Join(Environment.NewLine, tail);
            if (_logBox.Text != text)
            {
                var atBottom = _logBox.SelectionStart >=
                    _logBox.Text.Length - 2;
                _logBox.Text = text;
                if (atBottom)
                {
                    _logBox.SelectionStart = _logBox.Text.Length;
                    _logBox.ScrollToCaret();
                }
            }
        }
        // settings page: koi periodic data nahi, refresh khali hai.
    }

    /// <summary>List sirf tab dobara bharo jab items badle hon;
    /// selection aur scroll jagah barqarar rahe.</summary>
    /// <summary>List ki height item count ke hisaab se (1 item
    /// par bara khali dabba nahi, zyada par scroll).</summary>
    private void FitListHeight(ListBox list, int maxRows = 4)
    {
        var rows = Math.Clamp(list.Items.Count, 1, maxRows);
        var h = Theme.Px(this, rows * UiLayout.ListItemHeight + 6);
        if (list.Height != h) list.Height = h;
    }

    private static void FillList(ListBox list, IEnumerable<string> items)
    {
        var next = items.ToList();
        if (list.Items.Count == next.Count &&
            list.Items.Cast<string>().SequenceEqual(next))
            return;
        var selected = list.SelectedItem as string;
        var top = list.TopIndex;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var item in next) list.Items.Add(item);
        if (selected is not null)
        {
            var idx = next.IndexOf(selected);
            if (idx >= 0) list.SelectedIndex = idx;
        }
        if (top >= 0 && top < list.Items.Count)
            list.TopIndex = top;
        list.EndUpdate();
    }

    /// <summary>Khyal page abhi bana nahi (prebuild se pehle Home):
    /// Home care card par saaf halat, khali/kata nahi.</summary>
    private void RefreshHomeCareOnly()
    {
        SetWrap(_homeCareScore, "Kul halat: Khyal page par dekhein");
        SetWrap(_homeCareReport,
            "Har cheez ki halat, backup aur rozana report Khyal " +
            "page par hai.");
    }

    private string CurrentChatName()
    {
        try
        {
            var id = CurrentChatId();
            var chat = _host.Shell.ListChats()
                .FirstOrDefault(c => c.ChatId == id);
            return chat?.Name ?? "Chats";
        }
        catch { return "Chats"; }
    }

    private string? CurrentChatId()
    {
        var chats = _host.Shell.ListChats();
        if (_selectedChatId is not null &&
            chats.Any(c => c.ChatId == _selectedChatId))
            return _selectedChatId;
        return chats.FirstOrDefault(c => c.IsMain)?.ChatId
            ?? chats.FirstOrDefault()?.ChatId;
    }

    private void SendComposer()
    {
        var text = _composerBox.Text.Trim();
        if (text.Length == 0) return;
        var chatId = CurrentChatId();
        if (chatId is null)
        {
            MessageBox.Show(this, "Abhi koi chat nahi hai.", "PC Agent Chat");
            return;
        }
        try
        {
            _host.Shell.PostChatMessage(chatId, "user", text);
            _composerBox.Clear();
            _threadSignature = "";
            RefreshChatThread();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "PC Agent Chat"); }
    }

    private void RefreshChatThread()
    {
        var chatId = CurrentChatId();
        if (chatId is null) return;
        var messages = _host.Shell.ChatHistory(chatId, 50);
        var signature = chatId + ":" + messages.Count + ":" +
            (messages.LastOrDefault()?.TimeUtc ?? "");
        if (signature == _threadSignature) return;
        _threadSignature = signature;
        _threadHost.SuspendLayout();
        ClearDispose(_threadHost);
        var width = Math.Max(Theme.Px(this, 320),
            DynamicWidth(_threadHost) - Theme.Px(this, 24));
        if (messages.Count == 0)
        {
            var emptyChat = new WrapLabel(
                "Abhi is chat mein koi message nahi. Neeche likh kar bhejein.",
                11f, muted: true);
            emptyChat.FitWidth(width);
            _threadHost.Controls.Add(emptyChat);
        }
        foreach (var m in messages)
        {
            var time = DateTimeOffset.TryParse(m.TimeUtc, out var t)
                ? t.ToLocalTime().ToString("HH:mm") : "";
            var bubble = new ChatBubble(m.Role, m.Text, time);
            bubble.FitWidth(width);
            _threadHost.Controls.Add(bubble);
            // Muse jaisay message button: Copy har message par,
            // Edit sirf apne (user) message par — edit composer
            // mein wapas lata hai, purana message history mein
            // rehta hai (jhoota badlao nahi).
            var actions = new BufferedFlowLayoutPanel
            {
                FlowDirection = UiLayout.BubbleOnRight(m.Role)
                    ? FlowDirection.RightToLeft
                    : FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Theme.ContentBg,
                Width = width,
                Margin = new Padding(0, 0, 0, 8),
            };
            var copy = new RoundedButton
            {
                Text = "Copy", Variant = "ghost", Radius = 10,
                Height = (int)Math.Round(
                    UiLayout.MessageActionHeight * Theme.AppScale),
                Width = (int)Math.Round(104 * Theme.AppScale),
                Font = Theme.Font(9.5f, FontStyle.Bold),
                Margin = new Padding(2, 0, 2, 0),
            };
            var textCopy = m.Text;
            copy.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(textCopy);
                    copy.Text = "Copy ho gaya";
                }
                catch { copy.Text = "Copy nahi hua"; }
            };
            actions.Controls.Add(copy);
            if (UiLayout.BubbleOnRight(m.Role))
            {
                var edit = new RoundedButton
                {
                    Text = "Edit", Variant = "ghost", Radius = 10,
                    Height = (int)Math.Round(
                        UiLayout.MessageActionHeight * Theme.AppScale),
                    Width = (int)Math.Round(76 * Theme.AppScale),
                    Font = Theme.Font(9.5f, FontStyle.Bold),
                    Margin = new Padding(2, 0, 2, 0),
                };
                edit.Click += (_, _) =>
                {
                    _composerBox.Text = textCopy;
                    _composerBox.Focus();
                    _composerBox.SelectionStart =
                        _composerBox.Text.Length;
                };
                actions.Controls.Add(edit);
            }
            _threadHost.Controls.Add(actions);
        }
        _threadHost.ResumeLayout();
        if (_threadHost.Controls.Count > 0)
            _threadHost.ScrollControlIntoView(
                _threadHost.Controls[_threadHost.Controls.Count - 1]);
    }

    /// <summary>Login page ki halat: setup / login / login-hai forms,
    /// lockout message, Home banner — sab asal halat se.</summary>
    private void RefreshLoginUi(
        (bool LoggedIn, bool Fresh, string MaskedEmail, long RemainingSec) snap)
    {
        var configured = _host.Login.IsConfigured;
        SetWrap(_loginStatusLabel, _host.LoginStatusText);
        // Sirf asal tabdeeli par Visible badlo: har refresh par
        // parent card chhoona password khane ka focus gira
        // sakta tha (v0.10.4).
        void Vis(Control? c, bool v)
        {
            if (c is not null && c.Visible != v) c.Visible = v;
        }
        Vis(_setupCard, !configured);
        Vis(_loginCard, configured && !snap.LoggedIn);
        Vis(_loggedInCard, configured && snap.LoggedIn);
        Vis(_changePwCard, configured && snap.LoggedIn);
        Vis(_resetCard, configured);
        Vis(_loginBannerCard, !snap.LoggedIn);
        var lockout = _host.Login.LockoutUntil;
        var locked = lockout is { } until &&
            until > DateTimeOffset.UtcNow;
        SetWrap(_lockoutLabel, locked
            ? "Bohat zyada ghalat koshishen ho gayi hain. " +
              UiLayout.FormatRemaining(
                  lockout!.Value - DateTimeOffset.UtcNow) +
              " — us ke baad phir login karein."
            : "");
        if (_loginButton is not null)
            SetEnabled(_loginButton, !locked);
        SetWrap(_loginStateLabel, snap.LoggedIn
            ? $"Gmail: {snap.MaskedEmail}  |  Baqi waqt: " +
              UiLayout.FormatRemaining(
                  TimeSpan.FromSeconds(snap.RemainingSec))
            : "");
        if (_loginEmailBox.Text.Length == 0 &&
            _host.Settings.LoginEmail.Length > 0)
            _loginEmailBox.Text = _host.Login.ConfiguredEmail.Length > 0
            ? _host.Login.ConfiguredEmail : _host.Settings.LoginEmail;
    }

    private void RefreshSteps()
    {
        var lines = _host.ActivityLog.ReadTail(10);
        var signature = string.Join("\n", lines);
        if (signature == _stepsSignature) return;
        _stepsSignature = signature;
        _stepsHost.SuspendLayout();
        ClearDispose(_stepsHost);
        var width = DynamicWidth(_stepsHost);
        var entries = new List<(string Text, string Time, bool Ok)>();
        foreach (var line in lines)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var tp)
                    ? tp.GetString() ?? "" : "";
                var ok = root.TryGetProperty("ok", out var okEl) &&
                    okEl.ValueKind == System.Text.Json.JsonValueKind.True;
                var time = "";
                if (root.TryGetProperty("timeUtc", out var tm) &&
                    DateTimeOffset.TryParse(tm.GetString(), out var dto))
                {
                    var local = dto.ToLocalTime();
                    time = local.Date == DateTimeOffset.Now.Date
                        ? local.ToString("HH:mm")
                        : local.ToString("dd/MM HH:mm");
                }
                var label = root.TryGetProperty("label", out var lb)
                    ? lb.GetString() : null;
                entries.Add((PlainActivity.Describe(type, ok, label),
                    time, ok));
            }
            catch { /* kharab line chhor dein */ }
        }
        entries.Reverse(); // sab se naya kaam sab se upar
        if (entries.Count == 0)
            entries.Add(("Abhi koi kaam nahi hua", "", true));
        var grouped = PlainActivity.GroupConsecutive(entries);
        for (var i = 0; i < grouped.Count; i++)
        {
            _stepsHost.Controls.Add(new StepRow
            {
                StepText = PlainActivity.WithCount(
                    grouped[i].Text, grouped[i].Count),
                TimeText = grouped[i].Time,
                Ok = grouped[i].Ok,
                IsLast = i == grouped.Count - 1,
                Width = width,
                Height = Theme.Px(this, UiLayout.StepRowHeight),
                Margin = new Padding(0),
            });
        }
        _stepsHost.ResumeLayout();
    }

    private void RefreshTiles()
    {
        // Health tiles
        var snap = _host.Health.LastSnapshot;
        var findings = _host.Health.Findings;
        var state = _host.Health.State;
        if (_healthTiles.TryGetValue("halat", out var halat))
        {
            if (state is "alerting" or "countdown")
                halat.Set($"Khatra! Alert {_host.Health.AlertCount}/3", "bad");
            else if (findings.Count == 0)
                halat.Set("Theek hai", "ok");
            else
                halat.Set("Solve ho raha hai", "warn");
        }
        if (_healthTiles.TryGetValue("bsod", out var bsod))
        {
            var count = snap?.BsodPatternCountRecent ?? 0;
            bsod.Set(snap is null ? "Check nahi hua"
                : count == 0 ? "Koi nahi" : $"{count} dafa crash",
                snap is null ? "neutral" : count >= 2 ? "warn" : "ok");
        }
        void ProtectionTile(Dictionary<string, StatusTile> host, string id,
            bool? on)
        {
            if (host.TryGetValue(id, out var tile))
                tile.Set(on is null ? "Maloom nahi" : on.Value ? "ON hai" : "OFF hai",
                    on is null ? "neutral" : on.Value ? "ok" : "bad");
        }
        ProtectionTile(_healthTiles, "defender", snap?.DefenderEnabled);
        ProtectionTile(_healthTiles, "firewall", snap?.FirewallEnabled);
        ProtectionTile(_securityTiles, "firewall",
            _securitySnapshot?.FirewallEnabled);
        ProtectionTile(_securityTiles, "defender",
            _securitySnapshot?.DefenderEnabled);
        ProtectionTile(_securityTiles, "realtime",
            _securitySnapshot?.DefenderRealTimeProtection);
        // Pairing tiles: asal halat
        if (_pairingTiles.TryGetValue("pairing", out var pt))
            pt.Set(_host.IsPaired ? "Pair hai" : "Pair nahi",
                _host.IsPaired ? "ok" : "warn");
        if (_pairingTiles.TryGetValue("relay", out var rt))
            rt.Set(_host.Relay.IsConnected ? "Online hai" : "Offline hai",
                _host.Relay.IsConnected ? "ok" : "warn");
        if (_pairingTiles.TryGetValue("hifazat", out var ht))
            ht.Set("Sirf aap", "neutral");
        if (_pairingTiles.TryGetValue("code", out var ct))
            ct.Set("5 minute", "warn");
        // Login tiles: halat + baqi waqt + Gmail + password rule
        var loginSnap = _host.LoginSnapshot();
        if (_loginTiles.TryGetValue("session", out var st))
            st.Set(loginSnap.LoggedIn ? "Login hai" : "Login nahi",
                loginSnap.LoggedIn ? "ok" : "warn");
        if (_loginTiles.TryGetValue("baqi", out var bt))
            bt.Set(loginSnap.LoggedIn
                ? UiLayout.FormatRemaining(
                    TimeSpan.FromSeconds(loginSnap.RemainingSec))
                : "Login nahi", loginSnap.LoggedIn ? "neutral" : "warn");
        if (_loginTiles.TryGetValue("email", out var et))
            et.Set(_host.Login.IsConfigured ? "Set hai" : "Set nahi",
                _host.Login.IsConfigured ? "ok" : "warn");
        if (_loginTiles.TryGetValue("hifazat", out var ot))
            ot.Set("Sirf app mein", "warn");
    }

    private void RefreshTaskCards()
    {
        var paused = _host.Tasks.Paused();
        var signature = string.Join(";", paused.Select(t =>
            t.TaskId + ":" + t.CurrentStepIndex + ":" + t.Steps.Count(s =>
                s.Status == StepStatuses.Done)));
        if (signature == _taskCardsSignature) return;
        _taskCardsSignature = signature;
        _taskCardsHost.SuspendLayout();
        ClearDispose(_taskCardsHost);
        var width = DynamicWidth(_taskCardsHost);
        if (paused.Count == 0)
            _taskCardsHost.Controls.Add(new WrapLabel(
                "Koi ruka hua kaam nahi hai. Sab kaam chal raha hai ya " +
                "complete hai.", 11f, muted: true));
        for (var i = 0; i < paused.Count; i++)
        {
            var t = paused[i];
            var done = t.Steps.Count(s => s.Status == StepStatuses.Done);
            var card = new TaskCard
            {
                TaskTitle = t.Title,
                Detail = $"Step {Math.Min(t.CurrentStepIndex + 1, Math.Max(1, t.Steps.Count))}/{t.Steps.Count}" +
                    (t.PausedReason.Length > 0 ? " — " + t.PausedReason : ""),
                Percent = UiLayout.ProgressPercent(done, t.Steps.Count),
                Width = width,
                Height = Theme.Px(this, UiLayout.TaskCardHeight),
                Margin = new Padding(0, 0, 0, Theme.Px(this, 10)),
            };
            var index = i;
            card.Click += (_, _) =>
            {
                if (index < _pausedTasksList.Items.Count)
                    _pausedTasksList.SelectedIndex = index;
                foreach (var c in _taskCardsHost.Controls.OfType<TaskCard>())
                {
                    c.SelectedCard = c == card;
                    c.Invalidate();
                }
            };
            _taskCardsHost.Controls.Add(card);
        }
        _taskCardsHost.ResumeLayout();
    }

    private void RefreshTimeline()
    {
        var lines = _host.ActivityLog.ReadTail(40);
        var signature = _logFilter + "|" + string.Join("\n", lines);
        if (signature == _timelineSignature) return;
        _timelineSignature = signature;
        _timelineHost.SuspendLayout();
        ClearDispose(_timelineHost);
        var width = DynamicWidth(_timelineHost);
        var entries = new List<(string Text, string Time, bool Ok)>();
        foreach (var line in lines)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var tp)
                    ? tp.GetString() ?? "" : "";
                if (!UiLayout.LogMatches(_logFilter, type)) continue;
                var ok = root.TryGetProperty("ok", out var okEl) &&
                    okEl.ValueKind == System.Text.Json.JsonValueKind.True;
                var time = "";
                if (root.TryGetProperty("timeUtc", out var tm) &&
                    DateTimeOffset.TryParse(tm.GetString(), out var dto))
                    time = dto.ToLocalTime().ToString("HH:mm");
                var label = root.TryGetProperty("label", out var lb)
                    ? lb.GetString() : null;
                entries.Add((PlainActivity.Describe(type, ok, label),
                    time, ok));
            }
            catch { /* kharab line chhor dein */ }
        }
        if (entries.Count == 0)
            entries.Add(("Is filter mein abhi kuch nahi hai", "", true));
        var grouped = PlainActivity.GroupConsecutive(entries);
        for (var i = 0; i < grouped.Count; i++)
            _timelineHost.Controls.Add(new StepRow
            {
                StepText = PlainActivity.WithCount(
                    grouped[i].Text, grouped[i].Count),
                TimeText = grouped[i].Time,
                Ok = grouped[i].Ok,
                IsLast = i == grouped.Count - 1,
                Width = width,
                Height = Theme.Px(this, UiLayout.StepRowHeight),
                Margin = new Padding(0),
            });
        _timelineHost.ResumeLayout();
    }

    private void DecideSelectedApproval(bool approve)
    {
        if (_approvalsList.SelectedItem is string line && line.Contains('|'))
        {
            var approvalId = line.Split('|')[0].Trim();
            try
            {
                var decided = _host.Shell.DecideApproval(approvalId, approve,
                    freshSession: _host.LoginSession.IsFresh(), local: true);
                MessageBox.Show(this, 
                    approve ? "Approve ho gaya: " + decided.Action
                            : "Deny ho gaya: " + decided.Action,
                    "PC Agent Approval");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "PC Agent"); }
            RefreshUi();
        }
    }

    private async Task CheckUpdateAsync(bool silent = false,
        bool backgroundRetry = false)
    {
        if (_updateCheckRunning) return;
        if (!backgroundRetry) _updateBackgroundRetries = 0;
        _updateCheckRunning = true;
        try
        {
            _lastUpdate = await _host.UpdateChecker.CheckAsync(
                AppVersion.Current, forceFresh: !silent);
        }
        catch (Exception ex)
        {
            // Andar ka English error (masalan "Parameter is not
            // valid") user ko kabhi nahi; wajah Roman Urdu mein.
            _lastUpdate = new UpdateCheckResult(
                UpdateState.CheckFailed, AppVersion.Current,
                null, null, null,
                UpdateChecker.RomanUrduFailure(ex) +
                " App thodi dair baad khud dobara koshish karegi.",
                DateTimeOffset.UtcNow, false);
        }
        finally { _updateCheckRunning = false; }

        // UI dikhana check se alag: banner/font ka masla ho to
        // check ka natija jhoota fail nahi banta.
        try
        {
            if (_lastUpdate.State == UpdateState.UpdateAvailable)
            {
                _updateLabel.Text =
                    $"Naya version {_lastUpdate.LatestVersion} available hai " +
                    $"(aap ke paas {AppVersion.Current}).";
                _updateLabel.FitWidth(Theme.Px(this, 560));
                _updateBanner.Height = Theme.Px(this, 84);
                if (_updateNowButton is not null)
                {
                    _updateNowButton.Text =
                        "Abhi Update Karo (one-tap)";
                    _updateNowButton.Enabled = !_updateRunning;
                }
                _updateBanner.Visible = true;
                _updateBanner.BringToFront();
                _updateBanner.Parent?.PerformLayout();
            }
            else
            {
                _updateBanner.Visible = false;
                if (!silent) MessageBox.Show(this, _lastUpdate.Message, "PC Agent Update");
            }
        }
        catch
        {
            try
            {
                if (_lastUpdate.State ==
                    UpdateState.UpdateAvailable)
                {
                    _updateLabel.Text =
                        $"Naya version {_lastUpdate.LatestVersion} " +
                        "available hai.";
                    _updateBanner.Visible = true;
                    _updateBanner.BringToFront();
                }
                else if (!silent)
                {
                    MessageBox.Show(this, _lastUpdate.Message,
                        "PC Agent Update");
                }
            }
            catch { /* banner na dikhe to bhi app na ruke */ }
        }

        // Fail ho to khud dobara: 30 second baad khamosh check.
        // Ek waqt mein sirf ek scheduled retry, loop nahi.
        if (_lastUpdate.State != UpdateState.CheckFailed)
            _updateBackgroundRetries = 0;
        else if (!_updateRetryScheduled && !_exiting &&
                 _updateBackgroundRetries < 3)
        {
            int[] retryDelaysMs = [30_000, 120_000, 300_000];
            int delayMs =
                retryDelaysMs[_updateBackgroundRetries++];
            _updateRetryScheduled = true;
            _ = DelayedAsync(delayMs, async () =>
            {
                _updateRetryScheduled = false;
                await CheckUpdateAsync(silent: true,
                    backgroundRetry: true);
            });
        }
    }

    private async Task UpdateNowAsync()
    {
        if (_updateRunning) return;
        _updateRunning = true;
        try { await UpdateNowCoreAsync(); }
        finally
        {
            _updateRunning = false;
            // v0.9.8: banner kabhi "download ho raha hai" par
            // atka nahi rahega — fail par button dobara chalta
            // hai, label par saaf report hoti hai.
            if (!_exiting && _updateNowButton is not null)
                _updateNowButton.Enabled = true;
        }
    }

    private async Task UpdateNowCoreAsync()
    {
        if (_lastUpdate?.InstallerUrl is null)
        {
            MessageBox.Show(this, "Installer link nahi mila; pehle Update Check karein.",
                "PC Agent Update");
            return;
        }
        try
        {
            _updateBanner.Visible = true;
            _updateBanner.Height = Theme.Px(this, 104);
            if (_updateNowButton is not null)
            {
                _updateNowButton.Enabled = false;
                _updateNowButton.Text = "Download ho raha hai...";
            }
            _updateLabel.Text =
                "Update download ho raha hai...";
            _updateLabel.FitWidth(Theme.Px(this, 560));
            var progress = new Progress<string>(message =>
            {
                _updateLabel.Text = message;
                _updateLabel.FitWidth(Theme.Px(this, 560));
            });
            await _host.DownloadAndLaunchUpdateAsync(
                _lastUpdate.InstallerUrl,
                _lastUpdate.LatestVersion,
                _lastUpdate.InstallerSize,
                _lastUpdate.InstallerSha256,
                progress);
            _updateLabel.Text =
                "Update download mukammal aur verify ho gaya; " +
                "installer khul raha hai...";
            _exiting = true;
            Application.Exit();
        }
        catch (UpdateDownloadException ex)
        {
            // Saaf Roman Urdu report banner par hi; raw English
            // error (masalan DNS) user ko nahi dikhta.
            _updateBanner.Visible = true;
            _updateBanner.Height = Theme.Px(this, 128);
            _updateLabel.Text = ex.Report;
            _updateLabel.FitWidth(Theme.Px(this, 560));
            if (_updateNowButton is not null)
            {
                _updateNowButton.Text = "Dobara Koshish Karo";
                _updateNowButton.Enabled = true;
            }
            MessageBox.Show(this, ex.Report, "PC Agent Update");
        }
        catch (Exception ex)
        {
            var report =
                "Update nahi ho saka. Wajah: " + ex.Message +
                " Internet theek karke \"Dobara Koshish Karo\" " +
                "dabayein. Purana version chal raha hai, koi " +
                "nuqsan nahi hua.";
            _updateBanner.Visible = true;
            _updateBanner.Height = Theme.Px(this, 128);
            _updateLabel.Text = report;
            _updateLabel.FitWidth(Theme.Px(this, 560));
            if (_updateNowButton is not null)
            {
                _updateNowButton.Text = "Dobara Koshish Karo";
                _updateNowButton.Enabled = true;
            }
            MessageBox.Show(this, report, "PC Agent Update");
        }
    }

    private async Task RefreshSecurityAsync()
    {
        try
        {
            var snapshot = await _host.Os.SecurityStatusAsync(CancellationToken.None);
            _securitySnapshot = snapshot;
            string Fmt(bool? v) => v is null ? "maloom nahi" : v.Value ? "ON" : "OFF";
            _securityStatusLabel.Text =
                $"Firewall: {Fmt(snapshot.FirewallEnabled)}  |  " +
                $"Defender: {Fmt(snapshot.DefenderEnabled)}  |  " +
                $"Real-time protection: {Fmt(snapshot.DefenderRealTimeProtection)}";
            await _host.CheckSuspiciousProcessesAsync();
            RefreshUi();
        }
        catch (Exception ex)
        {
            _securityStatusLabel.Text = "Security check fail: " + ex.Message;
        }
    }

    private async Task ExportEvidenceAsync()
    {
        try
        {
            var result = await _host.Dispatcher.DispatchAsync(
                CommandObj.Create("security.evidenceExport",
                    new { includeScreenshot = true }, origin: "local"),
                local: true);
            if (result.Ok)
            {
                var path = result.Data?["path"]?.GetValue<string>();
                var sha = result.Data?["sha256"]?.GetValue<string>();
                MessageBox.Show(this, 
                    $"Saboot export ho gaya:\n{path}\nSHA-256: {sha}\n\n" +
                    "Yeh zip FIA Cyber Crime Wing / platform report ke saath bhej sakte hain.",
                    "PC Agent Evidence");
            }
            else
            {
                MessageBox.Show(this, "Evidence export fail: " + result.Error?.Message,
                    "PC Agent Evidence");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Evidence export fail: " + ex.Message, "PC Agent Evidence");
        }
    }
}
