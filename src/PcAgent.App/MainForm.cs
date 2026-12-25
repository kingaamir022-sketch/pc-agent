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
public sealed class MainForm : Form
{
    private readonly AgentHost _host;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private bool _exiting;
    private UpdateCheckResult? _lastUpdate;

    private readonly Dictionary<string, Panel> _sections = new();
    private readonly Dictionary<string, NavButton> _nav = new();
    private readonly Label _sectionTitle = new();
    private readonly Label _sectionSubtitle = new();
    private readonly ChipLabel _chipPair = new();
    private readonly ChipLabel _chipRelay = new();
    private readonly ChipLabel _chipOtp = new();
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
    private readonly ComboBox _permissionMode = new();
    private readonly TextBox _relayUrlBox = new();
    private readonly Panel _updateBanner = new();
    private readonly WrapLabel _updateLabel = new("", 11.5f, bold: true);
    private readonly WrapLabel _securityStatusLabel = new("Firewall/Defender: check nahi hua", 11f);
    private readonly ListBox _securityList = new();
    private readonly TextBox _checklistBox = new();
    private readonly TextBox _otpEmailBox = new();
    private readonly WrapLabel _otpStatusLabel = new("", 11f);
    private readonly TextBox _otpCodeBox = new();
    private readonly TextBox _smtpHostBox = new();
    private readonly TextBox _smtpFromBox = new();
    private readonly TextBox _smtpUserBox = new();
    private readonly TextBox _smtpPassBox = new();
    private readonly ListBox _pausedTasksList = new();
    private readonly ListBox _workspacesList = new();
    private readonly TextBox _workspaceNameBox = new();
    private readonly ListBox _connectorsList = new();
    private readonly WrapLabel _healthLabel = new("", 11f);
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
    private readonly ChipLabel _heroChipOtp = new();
    private readonly WrapLabel _quickStatus = new("", 11f, bold: true);
    private readonly FlowLayoutPanel _stepsHost = new();
    private string _stepsSignature = "";
    private readonly PictureBox _shotPreview = new();
    private readonly FlowLayoutPanel _threadHost = new();
    private readonly TextBox _composerBox = new();
    private string _threadSignature = "";
    private string? _selectedChatId;
    // Content-side best design: status tiles + timeline/task hosts
    private readonly Dictionary<string, StatusTile> _healthTiles = new();
    private readonly Dictionary<string, StatusTile> _securityTiles = new();
    private readonly Dictionary<string, StatusTile> _pairingTiles = new();
    private readonly Dictionary<string, StatusTile> _otpTiles = new();
    private SecurityStatusSnapshot? _securitySnapshot;
    private readonly FlowLayoutPanel _taskCardsHost = new();
    private string _taskCardsSignature = "";
    private readonly FlowLayoutPanel _timelineHost = new();
    private string _timelineSignature = "";
    private string _logFilter = "sab";
    private readonly Dictionary<string, FilterChip> _logChips = new();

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
        ("otp", "otp", "OTP Session"),
        ("health", "health", "PC Health"),
        ("security", "security", "Security"),
        ("kaam", "kaam", "Kaam"),
        ("chats", "chats", "Chats"),
        ("settings", "settings", "Settings"),
        ("log", "log", "Activity Log"),
    };

    public MainForm(AgentHost host)
    {
        _host = host;
        Text = "PC Agent — apne PC ka control";
        Icon = Logo.CreateIcon(64);
        Width = UiLayout.DefaultWindowWidth;
        Height = UiLayout.DefaultWindowHeight;
        MinimumSize = new Size(UiLayout.MinWindowWidth, UiLayout.MinWindowHeight);
        Font = Theme.Font(11f);
        BackColor = Theme.ContentBg;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;

        Controls.Add(BuildContent());
        Controls.Add(BuildSidebar());

        BuildSections();
        ShowSection("home");

        // Tray
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("PC Agent Kholo", null, (_, _) => ShowWindow());
        trayMenu.Items.Add("STOP", null, (_, _) => EmergencyStop());
        trayMenu.Items.Add("Band Karo (Exit)", null, (_, _) =>
        {
            _exiting = true;
            Close();
        });
        _tray = new NotifyIcon
        {
            Icon = Logo.CreateIcon(32),
            Text = "PC Agent",
            Visible = true,
            ContextMenuStrip = trayMenu,
        };
        _tray.DoubleClick += (_, _) => ShowWindow();

        _host.Health.AlertRaised += alert => BeginInvoke(() =>
        {
            System.Media.SystemSounds.Exclamation.Play();
            ShowWindow();
            ShowSection("health");
            _tray.ShowBalloonTip(15000, "PC Agent Health Alert",
                alert.RomanUrduText, ToolTipIcon.Warning);
            RefreshUi();
        });
        _host.Health.StateChanged += () => BeginInvoke(RefreshUi);
        _host.StateChanged += () => BeginInvoke(RefreshUi);
        _host.Relay.StatusChanged += () => BeginInvoke(RefreshUi);
        _host.Security.EventRecorded += ev =>
        {
            if (ev.Severity == "high")
            {
                BeginInvoke(() =>
                {
                    var alert = SecurityAlertBuilder.Build(ev);
                    _tray.ShowBalloonTip(10000, "PC Agent Security Alert",
                        alert.RomanUrduText, ToolTipIcon.Warning);
                    RefreshUi();
                });
            }
        };

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 3000 };
        _refreshTimer.Tick += (_, _) => RefreshUi();
        _refreshTimer.Start();

        Load += (_, _) =>
        {
            RegisterHotKey(Handle, HotkeyId, 0x0002 | 0x0001 | 0x0004, (uint)Keys.S);
            RefreshUi();
            _ = CheckUpdateAsync(silent: true);
            _ = RefreshSecurityAsync();
        };
        FormClosing += (_, e) =>
        {
            if (!_exiting)
            {
                e.Cancel = true;
                Hide();
                _tray.ShowBalloonTip(3000, "PC Agent",
                    "PC Agent tray mein chal raha hai. STOP ke liye Ctrl+Alt+Shift+S.",
                    ToolTipIcon.Info);
            }
        };
        FormClosed += (_, _) =>
        {
            UnregisterHotKey(Handle, HotkeyId);
            _tray.Visible = false;
            _tray.Dispose();
        };
    }

    // ---------- layout scaffolding ----------

    private Panel BuildSidebar()
    {
        var sidebar = new Panel
        {
            Dock = DockStyle.Left,
            Width = UiLayout.SidebarWidth,
        };
        sidebar.Paint += (_, e) =>
        {
            using var grad = new LinearGradientBrush(sidebar.ClientRectangle,
                Theme.SidebarTop, Theme.SidebarBottom, LinearGradientMode.Vertical);
            e.Graphics.FillRectangle(grad, sidebar.ClientRectangle);
        };

        var brand = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = Color.Transparent };
        var logo = new PictureBox
        {
            Image = Logo.CreateBitmap(128),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(52, 52),
            Location = new Point(20, 24),
            BackColor = Color.Transparent,
        };
        var title = new Label
        {
            Text = "PC Agent",
            Font = Theme.Font(18f, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(84, 24),
            BackColor = Color.Transparent,
        };
        var sub = new Label
        {
            Text = "apne PC ka control",
            Font = Theme.Font(9.5f),
            ForeColor = Color.FromArgb(165, 200, 240),
            AutoSize = true,
            Location = new Point(86, 54),
            BackColor = Color.Transparent,
        };
        brand.Controls.Add(logo);
        brand.Controls.Add(title);
        brand.Controls.Add(sub);

        var navHost = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 12, 0, 0),
        };
        foreach (var (id, icon, label) in NavItems)
        {
            var btn = new NavButton(id, icon, label)
            {
                Width = UiLayout.SidebarWidth - 24,
            };
            btn.Click += (_, _) => ShowSection(id);
            _nav[id] = btn;
            navHost.Controls.Add(btn);
        }

        var bottom = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 176,
            BackColor = Color.Transparent,
            Padding = new Padding(16, 8, 16, 16),
        };
        _stopButton.Text = "STOP";
        _stopButton.IconKind = "stop";
        _stopButton.Fill = Theme.Danger;
        _stopButton.FillHover = Color.FromArgb(185, 28, 28);
        _stopButton.Height = UiLayout.StopButtonHeight;
        _stopButton.Font = Theme.Font(16f, FontStyle.Bold);
        _stopButton.Dock = DockStyle.Top;
        _stopButton.Click += (_, _) => EmergencyStop();
        _reenableButton.Text = "Dobara ON Karo";
        _reenableButton.Fill = Theme.Success;
        _reenableButton.FillHover = Color.FromArgb(21, 128, 61);
        _reenableButton.Dock = DockStyle.Top;
        _reenableButton.Click += (_, _) =>
        {
            _host.Stop.ReEnableLocal();
            RefreshUi();
        };
        var hint = new Label
        {
            Text = "Sab band karo · Ctrl+Alt+Shift+S\n" +
                   $"v{AppVersion.Current} · Kharcha: 0",
            Font = Theme.Font(9f),
            ForeColor = Color.FromArgb(165, 200, 240),
            Dock = DockStyle.Top,
            Height = 40,
            TextAlign = ContentAlignment.TopCenter,
            BackColor = Color.Transparent,
        };
        bottom.Controls.Add(hint);
        bottom.Controls.Add(_reenableButton);
        bottom.Controls.Add(_stopButton);

        sidebar.Controls.Add(navHost);
        sidebar.Controls.Add(bottom);
        sidebar.Controls.Add(brand);
        return sidebar;
    }

    private Panel BuildContent()
    {
        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg };

        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = UiLayout.HeaderHeight + 18,
            BackColor = Color.White,
            Padding = new Padding(UiLayout.ContentPadding, 14, UiLayout.ContentPadding, 10),
        };
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.CardBorder);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };
        _sectionTitle.Font = Theme.Font(21f, FontStyle.Bold);
        _sectionTitle.ForeColor = Theme.Ink;
        _sectionTitle.AutoSize = true;
        _sectionTitle.Location = new Point(UiLayout.ContentPadding, 14);
        header.Controls.Add(_sectionTitle);
        _sectionSubtitle.Font = Theme.Font(10f);
        _sectionSubtitle.ForeColor = Theme.Muted;
        _sectionSubtitle.AutoSize = true;
        _sectionSubtitle.Location = new Point(UiLayout.ContentPadding + 2, 52);
        header.Controls.Add(_sectionSubtitle);
        var chips = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 12, 0, 0),
        };
        chips.Controls.Add(_chipPair);
        chips.Controls.Add(_chipRelay);
        chips.Controls.Add(_chipOtp);
        chips.Controls.Add(_chipStop);
        header.Controls.Add(chips);

        // Update banner (hidden until an update is found)
        _updateBanner.Dock = DockStyle.Top;
        _updateBanner.BackColor = Theme.WarningBg;
        _updateBanner.Padding = new Padding(UiLayout.ContentPadding, 10, UiLayout.ContentPadding, 10);
        _updateBanner.Height = 78;
        _updateBanner.Visible = false;
        _updateLabel.ForeColor = Theme.WarningInk;
        _updateLabel.Dock = DockStyle.Left;
        _updateLabel.Width = 560;
        var updateNow = new RoundedButton
        {
            Text = "Abhi Update Karo (one-tap)",
            Dock = DockStyle.Right,
            Width = 280,
        };
        updateNow.Click += async (_, _) => await UpdateNowAsync();
        _updateBanner.Controls.Add(updateNow);
        _updateBanner.Controls.Add(_updateLabel);

        var host = new Panel { Dock = DockStyle.Fill, BackColor = Theme.ContentBg, Name = "sectionHost" };
        content.Controls.Add(host);
        content.Controls.Add(_updateBanner);
        content.Controls.Add(header);
        _sectionHost = host;
        return content;
    }

    private Panel _sectionHost = new();

    private void ShowSection(string id)
    {
        foreach (var (key, panel) in _sections)
            panel.Visible = key == id;
        foreach (var (key, btn) in _nav)
        {
            btn.Selected = key == id;
            btn.Invalidate();
        }
        _sectionTitle.Text = NavItems.First(n => n.Id == id).Title;
        _sectionSubtitle.Text = UiLayout.PageSubtitle(id);
    }

    /// <summary>Scrollable section page; cards stack full-width, nothing cut.</summary>
    private (Panel Page, TableLayoutPanel Stack) NewSection(string id)
    {
        var page = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Theme.ContentBg,
            Padding = new Padding(UiLayout.ContentPadding, 24, UiLayout.ContentPadding, 24),
            Visible = false,
        };
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        page.Controls.Add(stack);
        // Har page ke upar rang-daar hero banner (Home par device hero
        // card pehle se hai) — design har page par nazar aaye.
        if (id != "home")
        {
            var (heroIcon, from, to) = UiLayout.PageHero(id);
            var hero = new PageHero(heroIcon, Theme.C(from), Theme.C(to),
                NavItems.First(n => n.Id == id).Title,
                UiLayout.PageSubtitle(id))
            { Dock = DockStyle.Fill };
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(hero);
        }
        void Fit()
        {
            var avail = page.ClientSize.Width - page.Padding.Horizontal;
            if (avail > 200)
            {
                var w = UiLayout.CenteredContentWidth(avail);
                stack.Width = w;
                stack.Location = new Point(
                    page.Padding.Left + Math.Max(0, (avail - w) / 2),
                    page.Padding.Top);
            }
            foreach (var label in page.Controls.OfType<Control>()
                         .SelectMany(AllControls).OfType<WrapLabel>())
            {
                var cardW = stack.Width - UiLayout.CardPadding * 2;
                if (cardW > 200) label.FitWidth(cardW);
            }
        }
        page.Resize += (_, _) => Fit();
        page.VisibleChanged += (_, _) => { if (page.Visible) Fit(); };
        _sections[id] = page;
        _sectionHost.Controls.Add(page);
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
            BackColor = Color.Transparent,
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        var header = new Panel
        {
            Height = subtitle is null ? 44 : 56,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 10),
        };
        var tileColor = tile ?? Theme.PrimaryBg;
        var ink = tile is null ? Theme.Primary
            : tile == Theme.SuccessBg ? Theme.Success
            : tile == Theme.DangerBg ? Theme.Danger
            : tile == Theme.AmberBg ? Theme.Amber : Theme.Primary;
        card.Accent = ink;
        header.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 2, UiLayout.CardHeaderIconTile,
                UiLayout.CardHeaderIconTile);
            using var path = Theme.Rounded(r, 11);
            using (var b = new SolidBrush(tileColor)) g.FillPath(b, path);
            Icons.Draw(g, icon, new RectangleF(9, 11, 22, 22), ink, 1.9f);
        };
        var heading = new Label
        {
            Text = title,
            Font = Theme.Font(14f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoSize = true,
            Location = new Point(54, subtitle is null ? 9 : 2),
            BackColor = Color.Transparent,
        };
        header.Controls.Add(heading);
        if (subtitle is not null)
        {
            var sub = new Label
            {
                Text = subtitle,
                Font = Theme.Font(9.5f),
                ForeColor = Theme.Muted,
                AutoSize = false,
                Location = new Point(54, 30),
                Height = 24,
                BackColor = Color.Transparent,
            };
            header.Resize += (_, _) => sub.Width =
                Math.Max(120, header.Width - 58);
            header.Controls.Add(sub);
        }
        Row(body, header);
        card.Controls.Add(body);
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(card);
        return body;
    }

    /// <summary>Status tiles ki row (barabar columns).</summary>
    private TableLayoutPanel TileRow(TableLayoutPanel stack,
        (string Id, string Label, string Icon)[] tiles,
        Dictionary<string, StatusTile> host)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = tiles.Length,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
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
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(grid);
        return grid;
    }

    /// <summary>Label bayein, control dayein — saaf form row.</summary>
    private static Panel FormRow(string label, Control control,
        int controlWidth = 0)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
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
            BackColor = Color.Transparent,
        };
        control.Dock = controlWidth > 0 ? DockStyle.Right : DockStyle.Fill;
        if (controlWidth > 0) control.Width = controlWidth;
        control.Margin = new Padding(12, 0, 0, 0);
        row.Controls.Add(lab, 0, 0);
        row.Controls.Add(control, 1, 0);
        return row;
    }

    /// <summary>Buttons ki row: barabar columns, hierarchy ke saath.</summary>
    private static TableLayoutPanel ButtonRow(params RoundedButton[] buttons)
    {
        var row = new TableLayoutPanel
        {
            ColumnCount = buttons.Length,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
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
        return row;
    }

    /// <summary>Save/primary button dayein taraf, sahi width.</summary>
    private static Panel RightButton(RoundedButton button)
    {
        var host = new Panel
        {
            Height = button.Height + 8,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 6, 0, 0),
        };
        button.Width = UiLayout.SaveButtonWidth;
        button.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        host.Resize += (_, _) => button.Location =
            new Point(Math.Max(0, host.Width - button.Width), 4);
        host.Controls.Add(button);
        return host;
    }

    /// <summary>Numbered step header (1-2-3) step cards ke liye.</summary>
    private static Panel StepHeader(int number, string title, string subtitle)
    {
        var host = new Panel
        {
            Height = 52, BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 6),
        };
        host.Controls.Add(new StepBadge
        {
            Number = number, Location = new Point(0, 6),
        });
        host.Controls.Add(new Label
        {
            Text = title, Font = Theme.Font(12.5f, FontStyle.Bold),
            ForeColor = Theme.Ink, AutoSize = true,
            Location = new Point(46, 4), BackColor = Color.Transparent,
        });
        var sub = new Label
        {
            Text = subtitle, Font = Theme.Font(9.5f),
            ForeColor = Theme.Muted, AutoSize = false,
            Location = new Point(46, 28), Height = 22,
            BackColor = Color.Transparent,
        };
        host.Resize += (_, _) => sub.Width = Math.Max(120, host.Width - 50);
        host.Controls.Add(sub);
        return host;
    }

    private static void Row(TableLayoutPanel body, Control control)
    {
        control.Dock = DockStyle.Fill;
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
            b.Height = UiLayout.SecondaryButtonHeight;
        return b;
    }

    private static WrapLabel FieldLabel(string text) =>
        new(text, 10.5f, bold: true) { Margin = new Padding(0, 8, 0, 4) };

    private static CheckBox Check(string text, bool isChecked) => new()
    {
        Text = text,
        Checked = isChecked,
        AutoSize = false,
        Height = 34,
        Font = Theme.Font(11f),
        ForeColor = Theme.Ink,
        Margin = new Padding(0, 4, 0, 8),
    };

    // ---------- sections (all v0.1.x controls, rewired identically) ----------

    private void BuildSections()
    {
        BuildHome();
        BuildPairing();
        BuildOtp();
        BuildHealth();
        BuildSecurity();
        BuildKaam();
        BuildChats();
        BuildSettings();
        BuildLog();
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
            BackColor = Color.Transparent,
        };
        hero.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, hero.Width - 2, hero.Height - 2);
            using var path = Theme.Rounded(rect, UiLayout.CardRadius);
            using var grad = new System.Drawing.Drawing2D.LinearGradientBrush(
                rect, Theme.SidebarTop, Theme.SidebarBottom,
                System.Drawing.Drawing2D.LinearGradientMode.ForwardDiagonal);
            g.FillPath(grad, path);
        };
        var heroLogo = new PictureBox
        {
            Image = Logo.CreateBitmap(192),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(84, 84),
            Location = new Point(24, 24),
            BackColor = Color.Transparent,
        };
        _heroDevice.Font = Theme.Font(22f, FontStyle.Bold);
        _heroDevice.ForeColor = Color.White;
        _heroDevice.AutoSize = true;
        _heroDevice.Location = new Point(128, 26);
        _heroDevice.BackColor = Color.Transparent;
        _heroOnline.Font = Theme.Font(11.5f, FontStyle.Bold);
        _heroOnline.ForeColor = Color.FromArgb(134, 239, 172);
        _heroOnline.AutoSize = true;
        _heroOnline.Location = new Point(128, 66);
        _heroOnline.BackColor = Color.Transparent;
        _heroMeta.Font = Theme.Font(10f);
        _heroMeta.ForeColor = Color.FromArgb(165, 200, 240);
        _heroMeta.AutoSize = true;
        _heroMeta.Location = new Point(128, 92);
        _heroMeta.BackColor = Color.Transparent;
        var heroChips = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(124, 122),
        };
        heroChips.Controls.Add(_heroChipPair);
        heroChips.Controls.Add(_heroChipRelay);
        heroChips.Controls.Add(_heroChipOtp);
        hero.Controls.Add(heroLogo);
        hero.Controls.Add(_heroDevice);
        hero.Controls.Add(_heroOnline);
        hero.Controls.Add(_heroMeta);
        hero.Controls.Add(heroChips);
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(hero);

        // Quick actions: 4 saaf cards, har ek asal command chalata hai.
        var quick = Card(stack, "Jaldi kaam",
            "Ek click, asal kaam. Bara laal STOP hamesha bayein taraf hai",
            "capcut");
        var grid = new TableLayoutPanel
        {
            ColumnCount = UiLayout.QuickActionColumns,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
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
        Row(quick, grid);
        Row(quick, _quickStatus);
        _shotPreview.SizeMode = PictureBoxSizeMode.Zoom;
        _shotPreview.Height = 300;
        _shotPreview.Visible = false;
        _shotPreview.BackColor = Color.FromArgb(15, 23, 42);
        Row(quick, _shotPreview);

        // Live step list, saade alfaaz mein (desktop-agent pattern).
        var steps = Card(stack, "Abhi kya ho raha hai",
            "Har kaam saade alfaaz mein. Rukna ho to bara laal STOP dabayen",
            "clock", Theme.SuccessBg);
        _stepsHost.FlowDirection = FlowDirection.TopDown;
        _stepsHost.WrapContents = false;
        _stepsHost.AutoSize = true;
        _stepsHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _stepsHost.BackColor = Color.Transparent;
        Row(steps, _stepsHost);
        Row(steps, _homeSummary);
        Row(steps, _statusLabel);
        var checkUpdate = Primary("Update Check Karo",
            variant: "secondary", icon: "refresh");
        checkUpdate.Click += async (_, _) => await CheckUpdateAsync();
        Row(steps, checkUpdate);
    }

    private async Task QuickActionAsync(string id)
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
                        _shotPreview.Image?.Dispose();
                        _shotPreview.Image = Image.FromStream(ms);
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
            MessageBox.Show(message, "PC Agent Pairing");
            RefreshUi();
        };
        Row(step1, pairButton);

        var step2 = Card(stack, "Direct code (doosra tareeqa)", null, "otp",
            Theme.AmberBg);
        Row(step2, StepHeader(3, "Direct code bana kar Muse ko dein",
            "Agar relay code na mile to yah code chat mein dein"));
        _directCodeLabel.Font = new Font("Consolas", 24f, FontStyle.Bold);
        _directCodeLabel.ForeColor = Theme.PrimaryDark;
        _directCodeLabel.Text = "— — — —";
        _directCodeLabel.Height = 48;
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
            if (MessageBox.Show("Pakka unpair karna hai? Muse phir PC control nahi kar sakega.",
                    "PC Agent", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                _host.Unpair();
                RefreshUi();
            }
        };
        Row(danger, unpairButton);
    }

    private void BuildOtp()
    {
        var (_, stack) = NewSection("otp");
        TileRow(stack, UiLayout.OtpTiles, _otpTiles);

        var step1 = Card(stack, "Email set karein", null, "mail");
        Row(step1, StepHeader(1, "Apni email likhein",
            "OTP code isi email par aayega. Email sirf is PC se badalti hai"));
        Theme.StyleTextBox(_otpEmailBox);
        _otpEmailBox.Text = _host.Settings.OtpEmail;
        _otpEmailBox.PlaceholderText = "aapki@email.com";
        Row(step1, _otpEmailBox);
        var saveOtpEmail = Primary("Email Save Karo", variant: "secondary",
            icon: "save");
        saveOtpEmail.Click += (_, _) =>
        {
            MessageBox.Show(_host.SaveOtpEmailLocal(_otpEmailBox.Text), "PC Agent OTP");
            RefreshUi();
        };
        Row(step1, RightButton(saveOtpEmail));

        var step2 = Card(stack, "Code mangwayen aur verify karein", null,
            "otp", Theme.SuccessBg);
        Row(step2, StepHeader(2, "OTP email par bhejein",
            "Voice par sirf aam kaam hoga, security kaam voice par mana hai"));
        Row(step2, _otpStatusLabel);
        var requestOtp = Primary("OTP Email Par Bhejo", icon: "mail");
        requestOtp.Click += async (_, _) =>
        {
            MessageBox.Show(await _host.RequestOtpAsync(), "PC Agent OTP");
            RefreshUi();
        };
        Row(step2, requestOtp);
        Row(step2, StepHeader(3, "6-digit code yahan likhein",
            "Code sirf is screen mein likhein — chat mein kabhi nahi"));
        Theme.StyleTextBox(_otpCodeBox, mono: true, size: 22f);
        _otpCodeBox.PlaceholderText = "123456";
        _otpCodeBox.MaxLength = 6;
        _otpCodeBox.Height = 56;
        _otpCodeBox.TextAlign = HorizontalAlignment.Center;
        Row(step2, _otpCodeBox);
        var verifyOtp = Primary("OTP Verify Karo", variant: "success",
            icon: "check");
        verifyOtp.Height = 56;
        verifyOtp.Click += (_, _) =>
        {
            MessageBox.Show(_host.VerifyOtpLocal(_otpCodeBox.Text), "PC Agent OTP");
            _otpCodeBox.Clear();
            RefreshUi();
        };
        Row(step2, verifyOtp);
        var revokeSession = Primary("Session Band Karo (Logout)",
            variant: "ghost", icon: "power");
        revokeSession.Click += (_, _) =>
        {
            _host.RevokeOtpSessionLocal("User ne app se session band kiya (logout).");
            RefreshUi();
        };
        Row(step2, revokeSession);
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
            MessageBox.Show(await _host.RespondHealthLocalAsync("watching"),
                "PC Agent Health");
            RefreshUi();
        };
        var dont = Primary("Band mat karo", variant: "success", icon: "check");
        dont.Click += async (_, _) =>
        {
            MessageBox.Show(await _host.RespondHealthLocalAsync("dont_shutdown"),
                "PC Agent Health");
            RefreshUi();
        };
        Row(card, ButtonRow(watching, dont));
        var now = Primary("Abhi band karo (checkpoint karke)",
            variant: "danger", icon: "power");
        now.Click += async (_, _) =>
        {
            if (MessageBox.Show(
                    "Kaam checkpoint karke PC abhi band kar dein?",
                    "PC Agent Health", MessageBoxButtons.YesNo) ==
                DialogResult.Yes)
            {
                MessageBox.Show(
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
        _healthInterval.Minimum = 1;
        _healthInterval.Maximum = 60;
        _healthInterval.Value = _host.Settings.HealthAlertIntervalMinutes;
        _healthInterval.Height = UiLayout.InputHeight;
        _healthInterval.Font = Theme.Font(11f);
        Row(opts, FormRow("Alerts ke darmiyan waqt (minute)",
            _healthInterval, UiLayout.NumberInputWidth));
        _healthCountdown.Minimum = 30;
        _healthCountdown.Maximum = 600;
        _healthCountdown.Value = _host.Settings.HealthFinalCountdownSeconds;
        _healthCountdown.Height = UiLayout.InputHeight;
        _healthCountdown.Font = Theme.Font(11f);
        Row(opts, FormRow("Aakhri countdown (second)",
            _healthCountdown, UiLayout.NumberInputWidth));
        _healthThreshold.DropDownStyle = ComboBoxStyle.DropDownList;
        _healthThreshold.Items.AddRange(new object[]
        {
            "critical — sirf bohat bade khatray par",
        });
        _healthThreshold.SelectedIndex = 0;
        _healthThreshold.Enabled = false;
        _healthThreshold.Height = UiLayout.InputHeight;
        _healthThreshold.Font = Theme.Font(11f);
        Row(opts, FormRow("Auto-shutdown kab hoga", _healthThreshold));
        var save = Primary("Health Settings Save Karo", icon: "save");
        save.Click += (_, _) => SaveSettings();
        Row(opts, RightButton(save));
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
            "Naya OTP verify hone par wahin se shuru hoga jahan ruka tha",
            "pause", Theme.AmberBg);
        _taskCardsHost.FlowDirection = FlowDirection.TopDown;
        _taskCardsHost.WrapContents = false;
        _taskCardsHost.AutoSize = true;
        _taskCardsHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _taskCardsHost.BackColor = Color.Transparent;
        Row(paused, _taskCardsHost);
        Theme.StyleList(_pausedTasksList, 96);
        Row(paused, _pausedTasksList);
        var deletePaused = Primary("Chuna hua ruka kaam hatao",
            variant: "danger", icon: "trash");
        deletePaused.Click += (_, _) =>
        {
            if (_pausedTasksList.SelectedItem is string line &&
                line.Contains('|'))
            {
                var taskId = line.Split('|')[0].Trim();
                if (MessageBox.Show("Yeh ruka hua kaam hata dein? Checkpoint delete ho jayega.",
                        "PC Agent", MessageBoxButtons.YesNo) == DialogResult.Yes)
                {
                    _host.Tasks.DeleteLocal(taskId);
                    _taskCardsSignature = "";
                    RefreshUi();
                }
            }
        };
        Row(paused, deletePaused);

        var ws = Card(stack, "Workspaces",
            "Har project ki alag jagah — kuch mix nahi hota", "folder");
        Theme.StyleList(_workspacesList, 130);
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
                MessageBox.Show("Workspace ban gaya: " + created.Name, "PC Agent");
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent"); }
            RefreshUi();
        };
        var switchWs = Primary("Chune hue par jao (Switch)",
            variant: "secondary", icon: "swap");
        switchWs.Click += (_, _) =>
        {
            if (_workspacesList.SelectedItem is string line && line.Contains('|'))
            {
                try { _host.Workspaces.Switch(line.Split('|')[0].Trim()); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent"); }
                RefreshUi();
            }
        };
        var archive = Primary("Archive karo", variant: "ghost", icon: "archive");
        archive.Click += (_, _) =>
        {
            if (_workspacesList.SelectedItem is string line && line.Contains('|'))
            {
                try { _host.Workspaces.Archive(line.Split('|')[0].Trim()); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent"); }
                RefreshUi();
            }
        };
        Row(ws, ButtonRow(create, switchWs, archive));

        var conn = Card(stack, "Connectors (juri hui platforms)",
            "Password/API key kabhi yahan nahi. Credits se pehle approval lazmi",
            "plug", Theme.SuccessBg);
        Theme.StyleList(_connectorsList, 130);
        Row(conn, _connectorsList);
    }

    private void BuildChats()
    {
        var (_, stack) = NewSection("chats");

        // Clean chat thread + composer (ChatGPT/Claude desktop pattern):
        // bubbles, bara rounded likhne ki jagah, bhejo button. Message is
        // chat ki history mein save hota hai; Muse wahan se parh sakta
        // hai (shell.chatHistory). Brain Muse mein hai, jhoota dawa nahi.
        var thread = Card(stack, "Chat",
            "Message save ho jayega, Muse parh sakega. Rukna ho to STOP",
            "chats");
        _threadHost.FlowDirection = FlowDirection.TopDown;
        _threadHost.WrapContents = false;
        _threadHost.AutoScroll = true;
        _threadHost.Height = 340;
        _threadHost.BackColor = Color.Transparent;
        Row(thread, _threadHost);
        var composer = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 8, 0, 0),
        };
        composer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        composer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150f));
        Theme.StyleTextBox(_composerBox, size: 11.5f);
        _composerBox.Multiline = true;
        _composerBox.Height = UiLayout.ComposerHeight;
        _composerBox.PlaceholderText = "Yahan kaam likhein... (Enter = bhejo)";
        _composerBox.Dock = DockStyle.Fill;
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
            Text = "Bhejo",
            IconKind = "send",
            Height = UiLayout.ComposerHeight,
            Dock = DockStyle.Fill,
            Margin = new Padding(12, 0, 0, 0),
        };
        send.Click += (_, _) => SendComposer();
        composer.Controls.Add(_composerBox, 0, 0);
        composer.Controls.Add(send, 1, 0);
        Row(thread, composer);

        var card = Card(stack, "Chats, goals aur schedules",
            "Har kaam ki apni chat — kuch mix nahi hota", "target",
            Theme.SuccessBg);
        Row(card, FieldLabel("Chats (chunein to upar thread badal jayega):"));
        Theme.StyleList(_chatsList, 110);
        _chatsList.SelectedIndexChanged += (_, _) =>
        {
            if (_chatsList.SelectedItem is string line && line.Contains('|'))
            {
                _selectedChatId = line.Split('|')[0].Trim();
                _threadSignature = "";
                RefreshChatThread();
            }
        };
        Row(card, _chatsList);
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
        _proactiveEnabled.CheckedChanged += (_, _) =>
            _host.Shell.ConfigureProactiveLocal(_proactiveEnabled.Checked,
                _host.Shell.Proactive.QuietStartPkt,
                _host.Shell.Proactive.QuietEndPkt);
        Row(card, _proactiveEnabled);
    }

    private void BuildSettings()
    {
        var (_, stack) = NewSection("settings");
        var conn = Card(stack, "Connection",
            "Muse se rabta isi relay se hota hai", "wifi");
        Theme.StyleTextBox(_relayUrlBox);
        _relayUrlBox.Text = _host.Settings.RelayUrl;
        _relayUrlBox.PlaceholderText = "https://...workers.dev";
        Row(conn, FormRow("Relay URL", _relayUrlBox));

        var perm = Card(stack, "Permission",
            "Sensitive kaam par hamesha pehle approval hoga",
            "security", Theme.AmberBg);
        _permissionMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _permissionMode.Items.AddRange(new object[]
        {
            "ask — sensitive kaam par pehle approval",
            "normal — sensitive kaam par phir bhi approval",
        });
        _permissionMode.SelectedIndex =
            _host.Settings.NormalizedPermissionMode == "normal" ? 1 : 0;
        _permissionMode.Height = UiLayout.InputHeight;
        _permissionMode.Font = Theme.Font(11f);
        Row(perm, FormRow("Permission mode", _permissionMode));

        var startup = Card(stack, "Startup",
            "PC on hote hi agent tayyar milega", "power", Theme.SuccessBg);
        _startWithWindows.Text = "Windows ke saath khud start ho";
        _startWithWindows.Checked = _host.Settings.StartWithWindows;
        Row(startup, _startWithWindows);

        var smtp = Card(stack, "Direct mode OTP email (SMTP)",
            "Relay mode mein zaroorat nahi, sirf direct mode ke liye", "mail");
        Theme.StyleTextBox(_smtpHostBox);
        _smtpHostBox.Text = _host.Settings.SmtpHost;
        _smtpHostBox.PlaceholderText = "smtp.gmail.com";
        Row(smtp, FormRow("SMTP host", _smtpHostBox));
        Theme.StyleTextBox(_smtpFromBox);
        _smtpFromBox.Text = _host.Settings.SmtpFrom;
        Row(smtp, FormRow("SMTP from email", _smtpFromBox));
        Theme.StyleTextBox(_smtpUserBox);
        _smtpUserBox.Text = _host.Settings.SmtpUsername;
        Row(smtp, FormRow("SMTP username", _smtpUserBox));
        Theme.StyleTextBox(_smtpPassBox);
        _smtpPassBox.UseSystemPasswordChar = true;
        _smtpPassBox.PlaceholderText = "Khali chhorein to purana rahega";
        Row(smtp, FormRow("SMTP password / app-password", _smtpPassBox));

        var save = Primary("Settings Save Karo", icon: "save");
        save.Height = 54;
        save.Click += (_, _) => SaveSettings();
        var saveCard = Card(stack, "Save karein",
            "Saari settings ek saath save hongi", "save", Theme.SuccessBg);
        Row(saveCard, RightButton(save));
    }

    private void BuildLog()
    {
        var (_, stack) = NewSection("log");
        var card = Card(stack, "Kya kya hua",
            "Password, OTP ya file ka content kabhi log mein nahi aata",
            "log");
        var chips = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 6),
        };
        foreach (var (id, label) in UiLayout.LogFilters)
        {
            var chip = new FilterChip
            {
                Text = label,
                Width = TextRenderer.MeasureText(label,
                    Theme.Font(10f, FontStyle.Bold)).Width + 36,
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
        _timelineHost.BackColor = Color.Transparent;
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
        _logBox.ScrollBars = ScrollBars.Vertical;
        Row(raw, _logBox);
    }

    private void SaveSettings()
    {
        _host.Settings.StartWithWindows = _startWithWindows.Checked;
        _host.Settings.PermissionMode = _permissionMode.SelectedIndex == 1 ? "normal" : "ask";
        _host.Settings.RelayUrl = _relayUrlBox.Text.Trim();
        _host.Settings.SmtpHost = _smtpHostBox.Text.Trim();
        _host.Settings.SmtpFrom = _smtpFromBox.Text.Trim();
        _host.Settings.SmtpUsername = _smtpUserBox.Text.Trim();
        _host.Settings.HealthAutoShutdownEnabled = _healthAutoShutdown.Checked;
        _host.Settings.HealthAlertIntervalMinutes = (int)_healthInterval.Value;
        _host.Settings.HealthFinalCountdownSeconds = (int)_healthCountdown.Value;
        // Critical-extreme-only rule: never "serious".
        _host.Settings.HealthShutdownSeverityThreshold = "critical";
        if (_smtpPassBox.Text.Length > 0)
        {
            _host.SaveSmtpPasswordLocal(_smtpPassBox.Text);
            _smtpPassBox.Clear();
        }
        _host.SaveSettings();
        _host.Relay.Start();
        MessageBox.Show("Settings save ho gayi.", "PC Agent");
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
        _host.Stop.Stop();
        _tray.ShowBalloonTip(5000, "PC Agent STOP",
            "Sab remote commands band hain. Dobara ON sirf is PC se hoga.",
            ToolTipIcon.Warning);
        RefreshUi();
    }

    private void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void RefreshUi()
    {
        if (IsDisposed) return;
        var stopped = _host.Stop.IsStopped;
        _chipPair.SetState(_host.IsPaired ? "Pair hai" : "Pair nahi",
            _host.IsPaired);
        _chipRelay.SetState(_host.Relay.IsConnected ? "Relay online" : "Relay offline",
            _host.Relay.IsConnected, bad: !stopped && !_host.Relay.IsConnected && _host.IsPaired);
        _chipOtp.SetState(_host.OtpSession.IsVerified() ? "OTP session khula" : "OTP session band",
            _host.OtpSession.IsVerified());
        _chipStop.SetState(stopped ? "STOP mode" : "Agent ON hai",
            !stopped, bad: stopped);
        var deviceName = _host.Settings.DeviceName.Length > 0
            ? _host.Settings.DeviceName : Environment.MachineName;
        _heroDevice.Text = deviceName;
        _heroOnline.Text = stopped
            ? "STOP mode — sab band hai"
            : _host.Relay.IsConnected
                ? "Online hai — Muse se jura hua"
                : _host.IsPaired
                    ? "Pair hai, relay offline hai"
                    : "Abhi pair nahi hai";
        _heroOnline.ForeColor = stopped
            ? Color.FromArgb(252, 165, 165)
            : _host.Relay.IsConnected
                ? Color.FromArgb(134, 239, 172)
                : Color.FromArgb(253, 224, 71);
        _heroMeta.Text = $"PC Agent v{AppVersion.Current}  |  Kharcha: 0  |  " +
            "Sirf aap ke PC ke liye";
        _heroChipPair.SetState(_host.IsPaired ? "Pair hai" : "Pair nahi",
            _host.IsPaired);
        _heroChipRelay.SetState(_host.Relay.IsConnected
            ? "Relay online" : "Relay offline", _host.Relay.IsConnected,
            bad: !stopped && !_host.Relay.IsConnected && _host.IsPaired);
        _heroChipOtp.SetState(_host.OtpSession.IsVerified()
            ? "OTP session khula" : "OTP session band",
            _host.OtpSession.IsVerified());
        RefreshSteps();
        RefreshChatThread();
        _homeSummary.Text = stopped
            ? "STOP mode hai — sab remote commands band hain. Dobara ON bayein " +
              "taraf walay haray button se hoga, sirf is PC se."
            : _host.IsPaired
                ? "Sab tayyar hai. Muse chat mein kaam batayen — pehle OTP session " +
                  "khula hona chahiye (OTP Session walay page se)."
                : "Pehle Pairing walay page se Muse se jorain, phir OTP session kholain.";
        _statusLabel.Text =
            "Kharcha: 0 (koi token/subscription nahi)  |  " +
            $"Halat: {(stopped ? "STOP mode" : "ON hai")}  |  " +
            $"Pairing: {(_host.IsPaired ? "Pair hai" : "Pair nahi hai")}  |  " +
            $"Relay: {_host.Relay.StatusText}  |  " +
            $"OTP Session: {(_host.OtpSession.IsVerified() ? "Khula hai" : "Band hai")}";
        _otpStatusLabel.Text = _host.OtpStatusText;
        _healthLabel.Text = _host.Health.SummaryText();
        RefreshTiles();
        RefreshTaskCards();
        RefreshTimeline();
        _pairingLabel.Text = _host.IsPaired
            ? $"Pair hai: {_host.Settings.ControllerName}  (Device: {_host.Settings.DeviceName})"
            : "Abhi pair nahi hai. Relay code likhein ya direct code bana kar Muse ko dein.";
        _stopButton.Enabled = !stopped;
        _reenableButton.Enabled = stopped;
        _tray.Text = stopped
            ? "PC Agent — STOP"
            : _host.Relay.IsConnected
                ? "PC Agent — online (session active)"
                : "PC Agent";
        var tail = _host.ActivityLog.ReadTail(60);
        var text = string.Join(Environment.NewLine, tail);
        if (_logBox.Text != text)
        {
            _logBox.Text = text;
            _logBox.SelectionStart = _logBox.Text.Length;
            _logBox.ScrollToCaret();
        }
        _pausedTasksList.BeginUpdate();
        _pausedTasksList.Items.Clear();
        foreach (var t in _host.Tasks.Paused())
            _pausedTasksList.Items.Add(
                $"{t.TaskId} | {t.Title} — step {t.CurrentStepIndex + 1}/{t.Steps.Count}" +
                $" ({t.PausedReason})");
        if (_pausedTasksList.Items.Count == 0)
            _pausedTasksList.Items.Add("Koi ruka hua kaam nahi hai.");
        _pausedTasksList.EndUpdate();
        _workspacesList.BeginUpdate();
        _workspacesList.Items.Clear();
        foreach (var w in _host.Workspaces.List(includeArchived: true))
            _workspacesList.Items.Add(
                $"{w.WorkspaceId} | {w.Name}" +
                (w.WorkspaceId == _host.Workspaces.ActiveWorkspaceId ? "  (active)" : "") +
                (w.Archived ? "  (archive)" : ""));
        if (_workspacesList.Items.Count == 0)
            _workspacesList.Items.Add("Abhi koi workspace nahi hai.");
        _workspacesList.EndUpdate();
        _connectorsList.BeginUpdate();
        _connectorsList.Items.Clear();
        foreach (var c in _host.Connectors.List())
            _connectorsList.Items.Add(
                $"{c.Platform} | {c.Label} | {c.AccountLabelMasked} | " +
                $"{c.LoginRoute} | kharcha: {c.CostTier}");
        if (_connectorsList.Items.Count == 0)
            _connectorsList.Items.Add("Abhi koi connector register nahi hai.");
        _connectorsList.EndUpdate();
        _chatsList.BeginUpdate();
        _chatsList.Items.Clear();
        foreach (var c in _host.Shell.ListChats())
            _chatsList.Items.Add($"{c.ChatId} | {c.Name}" +
                (c.IsMain ? " (main)" : ""));
        _chatsList.EndUpdate();
        _goalsList.BeginUpdate();
        _goalsList.Items.Clear();
        foreach (var g in _host.Shell.ListGoals())
            _goalsList.Items.Add(
                $"{g.Title} — {g.CompletedCount}" +
                (g.TotalCount > 0 ? $"/{g.TotalCount}" : "") +
                (g.NextStep.Length > 0 ? $" | agla: {g.NextStep}" : "") +
                (g.BlockedOn.Length > 0 ? $" | ruka: {g.BlockedOn}" : ""));
        if (_goalsList.Items.Count == 0)
            _goalsList.Items.Add("Abhi koi goal nahi hai.");
        _goalsList.EndUpdate();
        _schedulesList.BeginUpdate();
        _schedulesList.Items.Clear();
        foreach (var s in _host.Shell.ListSchedules())
            _schedulesList.Items.Add(
                $"{s.Title} — {s.Kind} {s.TimePkt} PKT");
        if (_schedulesList.Items.Count == 0)
            _schedulesList.Items.Add("Abhi koi schedule nahi hai.");
        _schedulesList.EndUpdate();
        _approvalsList.BeginUpdate();
        _approvalsList.Items.Clear();
        foreach (var a in _host.Shell.ListApprovals())
            _approvalsList.Items.Add(
                $"{a.ApprovalId} | {a.Action} — {a.Detail}" +
                (a.Sensitive ? " (sensitive)" : ""));
        if (_approvalsList.Items.Count == 0)
            _approvalsList.Items.Add("Koi pending approval nahi hai.");
        _approvalsList.EndUpdate();
        _memoryList.BeginUpdate();
        _memoryList.Items.Clear();
        foreach (var m in _host.Shell.ListMemory())
            _memoryList.Items.Add($"{m.Key}: {m.Value}");
        _memoryList.EndUpdate();
        var events = _host.Security.Recent(20);
        _securityList.BeginUpdate();
        _securityList.Items.Clear();
        foreach (var ev in events)
            _securityList.Items.Add(
                $"{ev.TimePkt} [{ev.Severity}] {ev.Category}" +
                (ev.SourceIp is null ? "" : $" IP {ev.SourceIp}") + $" — {ev.Detail}");
        _securityList.EndUpdate();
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
            MessageBox.Show("Abhi koi chat nahi hai.", "PC Agent Chat");
            return;
        }
        try
        {
            _host.Shell.PostChatMessage(chatId, "user", text);
            _composerBox.Clear();
            _threadSignature = "";
            RefreshChatThread();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent Chat"); }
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
        _threadHost.Controls.Clear();
        var width = Math.Max(320, _threadHost.ClientSize.Width - 24);
        if (messages.Count == 0)
        {
            _threadHost.Controls.Add(new WrapLabel(
                "Abhi is chat mein koi message nahi. Neeche likh kar bhejein.",
                11f, muted: true));
        }
        foreach (var m in messages)
        {
            var time = DateTimeOffset.TryParse(m.TimeUtc, out var t)
                ? t.ToLocalTime().ToString("HH:mm") : "";
            var bubble = new ChatBubble(m.Role, m.Text, time);
            bubble.FitWidth(width);
            _threadHost.Controls.Add(bubble);
        }
        _threadHost.ResumeLayout();
        if (_threadHost.Controls.Count > 0)
            _threadHost.ScrollControlIntoView(
                _threadHost.Controls[_threadHost.Controls.Count - 1]);
    }

    private void RefreshSteps()
    {
        var lines = _host.ActivityLog.ReadTail(UiLayout.MaxLiveSteps);
        var signature = string.Join("\n", lines);
        if (signature == _stepsSignature) return;
        _stepsSignature = signature;
        _stepsHost.SuspendLayout();
        _stepsHost.Controls.Clear();
        var width = Math.Max(320, _stepsHost.ClientSize.Width);
        if (width <= 320 && _stepsHost.Parent is not null)
            width = Math.Max(320, _stepsHost.Parent.ClientSize.Width -
                UiLayout.CardPadding * 2);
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
                    time = dto.ToLocalTime().ToString("HH:mm");
                entries.Add((PlainActivity.Describe(type, ok), time, ok));
            }
            catch { /* kharab line chhor dein */ }
        }
        if (entries.Count == 0)
            entries.Add(("Abhi koi kaam nahi hua", "", true));
        for (var i = 0; i < entries.Count; i++)
        {
            _stepsHost.Controls.Add(new StepRow
            {
                StepText = entries[i].Text,
                TimeText = entries[i].Time,
                Ok = entries[i].Ok,
                IsLast = i == entries.Count - 1,
                Width = width,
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
        // OTP tiles: session + baqi waqt + email + code rule
        var verified = _host.OtpSession.IsVerified();
        if (_otpTiles.TryGetValue("session", out var st))
            st.Set(verified ? "Khula hai" : "Band hai",
                verified ? "ok" : "warn");
        if (_otpTiles.TryGetValue("baqi", out var bt))
            bt.Set(verified && _host.OtpSession.ExpiresAt is { } exp
                ? UiLayout.FormatRemaining(exp - DateTimeOffset.UtcNow)
                : "—", verified ? "neutral" : "warn");
        if (_otpTiles.TryGetValue("email", out var et))
            et.Set(_host.Settings.OtpEmail.Length > 0 ? "Set hai" : "Set nahi",
                _host.Settings.OtpEmail.Length > 0 ? "ok" : "warn");
        if (_otpTiles.TryGetValue("code", out var ot))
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
        _taskCardsHost.Controls.Clear();
        var width = Math.Max(320, _taskCardsHost.ClientSize.Width);
        if (width <= 320 && _taskCardsHost.Parent is not null)
            width = Math.Max(320, _taskCardsHost.Parent.ClientSize.Width -
                UiLayout.CardPadding * 2);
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
        _timelineHost.Controls.Clear();
        var width = Math.Max(320, _timelineHost.ClientSize.Width);
        if (width <= 320 && _timelineHost.Parent is not null)
            width = Math.Max(320, _timelineHost.Parent.ClientSize.Width -
                UiLayout.CardPadding * 2);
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
                entries.Add((PlainActivity.Describe(type, ok), time, ok));
            }
            catch { /* kharab line chhor dein */ }
        }
        if (entries.Count == 0)
            entries.Add(("Is filter mein abhi kuch nahi hai", "", true));
        for (var i = 0; i < entries.Count; i++)
            _timelineHost.Controls.Add(new StepRow
            {
                StepText = entries[i].Text,
                TimeText = entries[i].Time,
                Ok = entries[i].Ok,
                IsLast = i == entries.Count - 1,
                Width = width,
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
                    freshSession: _host.OtpSession.IsFresh(), local: true);
                MessageBox.Show(
                    approve ? "Approve ho gaya: " + decided.Action
                            : "Deny ho gaya: " + decided.Action,
                    "PC Agent Approval");
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent"); }
            RefreshUi();
        }
    }

    private async Task CheckUpdateAsync(bool silent = false)
    {
        try
        {
            _lastUpdate = await _host.UpdateChecker.CheckAsync(
                AppVersion.Current, forceFresh: !silent);
            if (_lastUpdate.State == UpdateState.UpdateAvailable)
            {
                _updateLabel.Text =
                    $"Naya version {_lastUpdate.LatestVersion} available hai " +
                    $"(aap ke paas {AppVersion.Current}).";
                _updateLabel.FitWidth(560);
                _updateBanner.Visible = true;
            }
            else
            {
                _updateBanner.Visible = false;
                if (!silent) MessageBox.Show(_lastUpdate.Message, "PC Agent Update");
            }
        }
        catch (Exception ex)
        {
            if (!silent)
                MessageBox.Show("Update check fail: " + ex.Message, "PC Agent Update");
        }
    }

    private async Task UpdateNowAsync()
    {
        if (_lastUpdate?.InstallerUrl is null)
        {
            MessageBox.Show("Installer link nahi mila; pehle Update Check karein.",
                "PC Agent Update");
            return;
        }
        try
        {
            _updateLabel.Text = "Update download ho raha hai...";
            await _host.DownloadAndLaunchUpdateAsync(_lastUpdate.InstallerUrl);
            _exiting = true;
            Application.Exit();
        }
        catch (Exception ex)
        {
            MessageBox.Show("Update download fail: " + ex.Message, "PC Agent Update");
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
                MessageBox.Show(
                    $"Saboot export ho gaya:\n{path}\nSHA-256: {sha}\n\n" +
                    "Yeh zip FIA Cyber Crime Wing / platform report ke saath bhej sakte hain.",
                    "PC Agent Evidence");
            }
            else
            {
                MessageBox.Show("Evidence export fail: " + result.Error?.Message,
                    "PC Agent Evidence");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Evidence export fail: " + ex.Message, "PC Agent Evidence");
        }
    }
}
