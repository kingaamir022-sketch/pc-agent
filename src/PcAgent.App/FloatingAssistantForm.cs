using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// v0.7.1 floating assistant (user: "jasy facebook mein assistant
/// show hota hy wasy hi mery pc par aye"): Facebook chat-head
/// jaisa gol button screen ke konay par hamesha upar (TopMost),
/// drag se jagah badle aur jagah settings mein yaad rahe, click
/// par chhoti Muse-jaisi chat panel (gol composer, status chip,
/// STOP button), panel band = wapas gol button. Right-click menu:
/// App kholo, Assistant chhupao, STOP.
/// Login/STOP rules wahi: login na ho to panel login page ki
/// taraf ishara karta hai aur kaam bhejna band; STOP par gol
/// button par laal nishan aur kaam band. Dobara ON sirf is PC
/// se (yeh panel bhi local hai), us ke baad login lazmi.
/// 150% scaling auto-fit: har size DeviceDpi se scale, panel
/// chhoti screen par screen ke hisaab se chhota, kuch kata nahi.
/// </summary>
internal sealed class FloatingAssistantForm : Form
{
    private readonly AgentHost _host;
    private readonly Action _openApp;
    private readonly Action _openLogin;
    private readonly Action _emergencyStop;
    private readonly Action _reenable;
    private readonly Action _hideAssistant;
    private readonly Action _saveSettings;
    private readonly Func<IReadOnlyList<(string Role, string Text,
        string Time)>> _recentMessages;
    private readonly Action<string> _sendMessage;

    private bool _panelOpen;
    private Point _bubbleLocation;
    private bool _bubblePlaced;
    private FloatingAssistant.State _state =
        FloatingAssistant.State.LoginNeeded;
    private string _threadSignature = "";

    // Drag (gol button aur panel header dono se)
    private bool _mouseDown;
    private bool _dragging;
    private Point _dragStartCursor;
    private Point _dragStartForm;

    private readonly ToolTip _toolTip = new();
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _menuHide = new();
    private readonly ToolStripMenuItem _menuStop = new();

    // Panel controls
    private readonly Panel _panel = new();
    private readonly PictureBox _logo = new();
    private readonly Label _title = new();
    private readonly ChipLabel _chip = new();
    private readonly RoundedButton _closeButton = new();
    private readonly BufferedFlowLayoutPanel _thread = new();
    private readonly WrapLabel _hint = new("", 10.5f, muted: true);
    private readonly RoundedButton _loginButton = new();
    private readonly ComposerPanel _composer = new();
    private readonly TextBox _composerBox = new();
    private readonly RoundedButton _sendButton = new();
    private readonly RoundedButton _stopButton = new();
    private readonly RoundedButton _openAppButton = new();
    // v0.7.3 maujooda channel panel par saaf + yahin se badlo.
    private readonly ChannelAvatar _channelAvatar = new();
    private readonly Label _channelLabel = new();
    private readonly ComboBox _channelCombo = new();
    private bool _syncingChannel;
    private string _channelSignature = "";

    public FloatingAssistantForm(
        AgentHost host,
        Action openApp,
        Action openLogin,
        Action emergencyStop,
        Action reenable,
        Action hideAssistant,
        Action saveSettings,
        Func<IReadOnlyList<(string Role, string Text, string Time)>>
            recentMessages,
        Action<string> sendMessage)
    {
        _host = host;
        _openApp = openApp;
        _openLogin = openLogin;
        _emergencyStop = emergencyStop;
        _reenable = reenable;
        _hideAssistant = hideAssistant;
        _saveSettings = saveSettings;
        _recentMessages = recentMessages;
        _sendMessage = sendMessage;

        Text = "PC Agent Assistant";
        try { Icon = Logo.CreateIcon(64); } catch { }
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true; // hamesha upar, Facebook chat-head ki tarah
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None; // manual DPI scale (v0.4.1)
        DoubleBuffered = true;
        // v0.9.9: logo poora gol neela daira hai, peeche kaala/
        // safed background nahi. Form ka rang neelay kinare jaisa
        // taake gol kinare par kaali/safed jhalak na aye. Panel
        // apna rang Dock Fill se khud lagata hai.
        BackColor = Color.FromArgb(37, 99, 235);
        Font = Theme.Font(11f);
        StartPosition = FormStartPosition.Manual;
        Cursor = Cursors.Hand;

        BuildPanel();
        Controls.Add(_panel);
        _panel.Visible = false;

        // Right-click menu (user tartib): App kholo, Assistant
        // chhupao, STOP. STOP halat mein teesra item "Dobara ON
        // Karo" ban jata hai (sirf is PC se).
        _menu.Items.Add(FloatingAssistant.MenuItems[0], null,
            (_, _) => _openApp());
        _menuHide.Text = FloatingAssistant.MenuItems[1];
        _menuHide.Click += (_, _) => _hideAssistant();
        _menu.Items.Add(_menuHide);
        _menuStop.Text = FloatingAssistant.MenuItems[2];
        _menuStop.Click += (_, _) =>
        {
            if (_host.Stop.IsStopped) _reenable();
            else _emergencyStop();
            RefreshState();
        };
        _menu.Items.Add(_menuStop);
        ContextMenuStrip = _menu;

        MouseDown += OnDragMouseDown;
        MouseMove += OnDragMouseMove;
        MouseUp += OnDragMouseUp;
        DpiChanged += (_, _) =>
        {
            // Doosri screen / scaling badle: size naye DPI ke
            // hisaab se, jagah screen ke andar clamp.
            ApplyModeSize();
            ClampOnScreen();
            Invalidate(true);
        };
        FormClosed += (_, _) =>
        {
            try { _toolTip.Dispose(); } catch { }
            try { _menu.Dispose(); } catch { }
        };
    }

    /// <summary>Assistant dikhao bina focus chheene: user jo kaam
    /// kar raha hai woh na ruke. Panel khulne par focus milega.</summary>
    protected override bool ShowWithoutActivation => !_panelOpen;

    // v0.10.4: gol button WS_EX_NOACTIVATE — keyboard focus
    // kabhi nahi chheenega (password type rukta tha). Panel
    // khulne par style hata kar Activate, band par wapas.
    private const int WsExNoActivate = 0x08000000;
    private const int GwlExStyle = -20;
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(
        IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(
        IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            if (!_panelOpen)
            {
                cp.ExStyle |= WsExNoActivate;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
            }
            return cp;
        }
    }

    private void SetNoActivate(bool noActivate)
    {
        try
        {
            if (!IsHandleCreated) return;
            var style = GetWindowLongPtr(Handle, GwlExStyle).ToInt64();
            var next = noActivate
                ? style | WsExNoActivate
                : style & ~WsExNoActivate;
            if (next != style)
                SetWindowLongPtr(Handle, GwlExStyle,
                    new IntPtr(next));
        }
        catch { }
    }

    private double ScaleFactor =>
        Math.Clamp(DeviceDpi / 96.0, 0.75, 3.0);
    private int Px(double logical) =>
        (int)Math.Ceiling(logical * ScaleFactor);

    // ---------------- panel banana ----------------

    private void BuildPanel()
    {
        _panel.BackColor = Theme.ContentBg;
        _panel.Dock = DockStyle.Fill;

        _logo.Image = Logo.CreateBitmapSafe(128);
        _logo.SizeMode = PictureBoxSizeMode.Zoom;
        _logo.BackColor = Color.Transparent;
        _title.Text = "PC Agent";
        _title.Font = Theme.Font(13f, FontStyle.Bold);
        _title.ForeColor = Theme.Ink;
        _title.BackColor = Theme.ContentBg;
        _title.AutoSize = false;
        _closeButton.Text = "×";
        _closeButton.Variant = "ghost";
        _closeButton.Radius = 18;
        _closeButton.Font = Theme.Font(14f, FontStyle.Bold);
        _closeButton.Margin = Padding.Empty;
        _toolTip.SetToolTip(_closeButton,
            "Panel band karo (gol button wapas aayega)");
        _closeButton.Click += (_, _) => ClosePanel();

        _thread.FlowDirection = FlowDirection.TopDown;
        _thread.WrapContents = false;
        _thread.AutoScroll = true;
        _thread.BackColor = Theme.ContentBg;
        _thread.Padding = new Padding(2, 2, 2, 2);

        _hint.BackColor = Theme.ContentBg;
        _hint.Margin = Padding.Empty;

        _loginButton.Text = "Login page kholo";
        _loginButton.Margin = Padding.Empty;
        _loginButton.Click += (_, _) => _openLogin();

        // Gol composer (Muse jaisa): likhne ki jagah + gol send.
        var composerGrid = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Fill,
            BackColor = Theme.CardBg,
            Padding = new Padding(12, 8, 8, 8),
        };
        composerGrid.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));
        composerGrid.ColumnStyles.Add(
            new ColumnStyle(SizeType.Absolute, 52f));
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
                SendFromPanel();
            }
        };
        _sendButton.Text = "";
        _sendButton.IconKind = "send";
        _sendButton.Radius = 22;
        _sendButton.Dock = DockStyle.Fill;
        _sendButton.Margin = new Padding(0, 6, 0, 6);
        _toolTip.SetToolTip(_sendButton, "Bhejo (Enter)");
        _sendButton.Click += (_, _) => SendFromPanel();
        composerGrid.Controls.Add(_composerBox, 0, 0);
        composerGrid.Controls.Add(_sendButton, 1, 0);
        _composer.Controls.Add(composerGrid);
        _composer.Margin = Padding.Empty;

        _stopButton.Text = "STOP";
        _stopButton.IconKind = "stop";
        _stopButton.Fill = Theme.Danger;
        _stopButton.FillHover = Color.FromArgb(185, 28, 28);
        _stopButton.Font = Theme.Font(13f, FontStyle.Bold);
        _stopButton.Margin = Padding.Empty;
        _stopButton.Click += (_, _) =>
        {
            if (_host.Stop.IsStopped) _reenable();
            else _emergencyStop();
            RefreshState();
        };

        _channelAvatar.BackColor = Theme.ContentBg;
        _channelAvatar.Margin = Padding.Empty;
        _channelLabel.Text = "Channel:";
        _channelLabel.Font = Theme.Font(10.5f, FontStyle.Bold);
        _channelLabel.ForeColor = Theme.Ink;
        _channelLabel.BackColor = Theme.ContentBg;
        _channelLabel.AutoSize = false;
        Theme.StyleCombo(_channelCombo);
        _channelCombo.Margin = Padding.Empty;
        _channelCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingChannel) return;
            var channels = _host.Connectors.ListChannels();
            var idx = _channelCombo.SelectedIndex;
            if (idx < 0 || idx >= channels.Count) return;
            var target = channels[idx];
            var active = _host.Connectors.ActiveChannel();
            if (active is not null && active.ChannelId ==
                    target.ChannelId) return;
            var busyElsewhere = _host.Tasks.List().Count(t =>
                t.Status is TaskStatuses.Active or
                    TaskStatuses.Paused &&
                t.ChannelId.Length > 0 &&
                t.ChannelId != target.ChannelId);
            if (active is not null && busyElsewhere > 0 &&
                MessageBox.Show(this,
                    "Dhyan dein: maujooda channel \"" +
                    active.Name + "\" hai aur wahan " +
                    busyElsewhere + " kaam chal/ruka hua hai. " +
                    "Channel \"" + target.Name +
                    "\" par badlein? Naya kaam sirf isi " +
                    "channel ke connectors se hoga.",
                    "PC Agent — Channel badlein?",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                _channelSignature = "";
                RefreshState();
                return;
            }
            _host.Connectors.SelectChannel(target.ChannelId);
            _channelSignature = "";
            RefreshState();
        };

        _openAppButton.Text = "App kholo";
        _openAppButton.Variant = "secondary";
        _openAppButton.Margin = Padding.Empty;
        _openAppButton.Click += (_, _) => _openApp();

        _panel.Controls.Add(_logo);
        _panel.Controls.Add(_title);
        _panel.Controls.Add(_chip);
        _panel.Controls.Add(_closeButton);
        _panel.Controls.Add(_thread);
        _panel.Controls.Add(_hint);
        _panel.Controls.Add(_loginButton);
        _panel.Controls.Add(_composer);
        _panel.Controls.Add(_stopButton);
        _panel.Controls.Add(_openAppButton);
        _panel.Controls.Add(_channelAvatar);
        _panel.Controls.Add(_channelLabel);
        _panel.Controls.Add(_channelCombo);

        // Panel header drag se panel bhi hilta hai (jagah yaad
        // gol button ki rehti hai, panel usi ke paas khulta hai).
        foreach (var c in new Control[] { _panel, _logo, _title })
        {
            c.MouseDown += OnDragMouseDown;
            c.MouseMove += OnDragMouseMove;
            c.MouseUp += OnDragMouseUp;
        }
    }

    /// <summary>Panel ke hisse maujooda size/DPI par bichhao.
    /// Thread beech ki jagah leta hai; hint/login row sirf jab
    /// zarurat ho. Kuch kata nahi: har height font se barhi.</summary>
    private void LayoutPanel()
    {
        if (!_panelOpen) return;
        var pad = Px(16);
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        var headerH = Px(FloatingAssistant.PanelHeaderHeight);
        var composerH = Px(FloatingAssistant.PanelComposerHeight);
        var stopH = Px(FloatingAssistant.PanelStopRowHeight);
        var showLogin = _state ==
            FloatingAssistant.State.LoginNeeded;
        var hintH = Px(44);
        var loginH = showLogin ? Px(48) : 0;

        _logo.Bounds = new Rectangle(pad, Px(12), Px(40), Px(40));
        _closeButton.Bounds = new Rectangle(
            w - pad - Px(40), Px(12), Px(40), Px(40));
        _chip.Location = new Point(pad + Px(52), Px(38));
        _title.Bounds = new Rectangle(pad + Px(52), Px(8),
            Math.Max(Px(80), w - pad * 2 - Px(52) - Px(44)), Px(30));

        var bottom = h - pad;
        // Neeche wali row: App kholo (bayein) + STOP (dayein).
        var stopW = (w - pad * 2 - Px(10)) * 55 / 100;
        _openAppButton.Bounds = new Rectangle(pad, bottom - stopH,
            w - pad * 2 - stopW - Px(10), stopH);
        _stopButton.Bounds = new Rectangle(
            w - pad - stopW, bottom - stopH, stopW, stopH);
        bottom -= stopH + Px(10);
        _composer.Bounds = new Rectangle(pad, bottom - composerH,
            w - pad * 2, composerH);
        bottom -= composerH + Px(8);
        if (showLogin)
        {
            _loginButton.Bounds = new Rectangle(pad,
                bottom - loginH, w - pad * 2, loginH);
            bottom -= loginH + Px(8);
        }
        _loginButton.Visible = showLogin;
        _hint.FitWidth(w - pad * 2);
        var hintHeight = Math.Max(hintH, _hint.Height);
        _hint.Bounds = new Rectangle(pad, bottom - hintHeight,
            w - pad * 2, hintHeight);
        bottom -= hintHeight + Px(6);
        // Channel row: avatar + "Channel:" + badalne wala
        // dropdown — maujooda channel hamesha saaf dikhe.
        var channelRowH = Px(52);
        _channelAvatar.Bounds = new Rectangle(pad, headerH,
            Px(44), Px(44));
        _channelLabel.Bounds = new Rectangle(pad + Px(52),
            headerH + Px(8), Px(72), Px(30));
        _channelCombo.Bounds = new Rectangle(pad + Px(128),
            headerH + Px(4),
            Math.Max(Px(120), w - pad * 2 - Px(128)), Px(40));
        _thread.Bounds = new Rectangle(pad,
            headerH + channelRowH, w - pad * 2, Math.Max(Px(
                FloatingAssistant.PanelMinThreadHeight),
                bottom - headerH - channelRowH));
        RefreshThread();
    }

    // ---------------- halat / thread ----------------

    /// <summary>MainForm har refresh par bulata hai: STOP/login
    /// halat, chip, hint, composer on/off, menu label, gol
    /// button ka nishan — sab asal halat se, sirf tabdeeli par
    /// paint.</summary>
    public void RefreshState()
    {
        if (IsDisposed) return;
        var stopped = _host.Stop.IsStopped;
        var loggedIn = _host.LoginSnapshot().LoggedIn;
        var state = FloatingAssistant.StateFor(stopped, loggedIn);
        var changed = state != _state;
        _state = state;
        _chip.SetState(FloatingAssistant.StatusText(state),
            ok: state == FloatingAssistant.State.Ready,
            bad: state == FloatingAssistant.State.Stopped);
        var hint = FloatingAssistant.HintText(state);
        if (_hint.Text != hint) _hint.Text = hint;
        var canSend = FloatingAssistant.CanSend(state);
        if (_composerBox.Enabled != canSend)
            _composerBox.Enabled = canSend;
        if (_sendButton.Enabled != canSend)
            _sendButton.Enabled = canSend;
        _composerBox.PlaceholderText = state switch
        {
            FloatingAssistant.State.Stopped =>
                "STOP mode hai — kaam band hai",
            FloatingAssistant.State.LoginNeeded =>
                "Pehle login karein, phir kaam likhein",
            _ => "Yahan kaam likhein...",
        };
        if (stopped)
        {
            _stopButton.Text = FloatingAssistant.MenuReenableLabel;
            _stopButton.IconKind = "power";
            _stopButton.Fill = Theme.Success;
            _stopButton.FillHover = Color.FromArgb(21, 128, 61);
            _menuStop.Text = FloatingAssistant.MenuReenableLabel;
        }
        else
        {
            _stopButton.Text = "STOP";
            _stopButton.IconKind = "stop";
            _stopButton.Fill = Theme.Danger;
            _stopButton.FillHover = Color.FromArgb(185, 28, 28);
            _menuStop.Text = FloatingAssistant.MenuItems[2];
        }
        _toolTip.SetToolTip(this, state switch
        {
            FloatingAssistant.State.Stopped =>
                "PC Agent — STOP mode. Click: panel kholo",
            FloatingAssistant.State.LoginNeeded =>
                "PC Agent — login nahi hai. Click: panel kholo",
            _ => "PC Agent — click: kaam likho, drag: jagah badlo",
        });
        RefreshChannelRow();
        if (changed && _panelOpen) LayoutPanel();
        else if (_panelOpen) RefreshThread();
        if (!_panelOpen) Invalidate();
    }

    /// <summary>v0.7.3 panel par maujooda channel: avatar +
    /// dropdown dictionary tartib mein, sirf tabdeeli par.</summary>
    private void RefreshChannelRow()
    {
        var channels = _host.Connectors.ListChannels();
        var active = _host.Connectors.ActiveChannel();
        var signature = string.Join(",", channels.Select(
            c => c.ChannelId + ":" + c.Name)) + "|" +
            (active?.ChannelId ?? "");
        if (signature == _channelSignature) return;
        _channelSignature = signature;
        _channelAvatar.SetChannel(active?.Name ?? "Channel");
        _syncingChannel = true;
        try
        {
            _channelCombo.Items.Clear();
            _channelCombo.Items.AddRange(
                channels.Select(c => c.Name).ToArray());
            _channelCombo.SelectedIndex = active is null ? -1
                : channels.FindIndex(c =>
                    c.ChannelId == active.ChannelId);
            _channelCombo.Enabled = channels.Count > 0;
            if (channels.Count == 0)
                _channelCombo.Text = "Pehle channel banayen";
        }
        finally { _syncingChannel = false; }
        _toolTip.SetToolTip(_channelCombo, active is null
            ? "Connectors page par channel banayen"
            : "Maujooda channel: " + active.Name +
              " — badalna ho to yahin se chunein");
    }

    private void RefreshThread()
    {
        if (!_panelOpen || IsDisposed) return;
        IReadOnlyList<(string Role, string Text, string Time)>
            messages;
        try { messages = _recentMessages(); }
        catch { return; }
        var signature = messages.Count + ":" +
            (messages.Count > 0
                ? messages[^1].Time + messages[^1].Text.Length
                : "") + ":" + _thread.Width;
        if (signature == _threadSignature) return;
        _threadSignature = signature;
        _thread.SuspendLayout();
        foreach (Control c in _thread.Controls) c.Dispose();
        _thread.Controls.Clear();
        var width = Math.Max(Px(240), _thread.Width - Px(24));
        if (messages.Count == 0)
        {
            var empty = new WrapLabel(
                "Abhi koi message nahi. Neeche kaam likh kar " +
                "bhejein.", 10.5f, muted: true);
            empty.BackColor = Theme.ContentBg;
            empty.FitWidth(width);
            _thread.Controls.Add(empty);
        }
        foreach (var m in messages)
        {
            var bubble = new ChatBubble(m.Role, m.Text, m.Time);
            bubble.FitWidth(width);
            _thread.Controls.Add(bubble);
        }
        _thread.ResumeLayout();
        if (_thread.Controls.Count > 0)
            _thread.ScrollControlIntoView(
                _thread.Controls[_thread.Controls.Count - 1]);
    }

    private void SendFromPanel()
    {
        if (!FloatingAssistant.CanSend(_state)) return;
        var text = _composerBox.Text.Trim();
        if (text.Length == 0) return;
        try
        {
            _sendMessage(text);
            _composerBox.Clear();
            _threadSignature = "";
            RefreshThread();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "PC Agent Assistant");
        }
    }

    // ---------------- kholna / band / jagah ----------------

    /// <summary>Gol button dikhao: yaad rakhi jagah par, na ho
    /// to neeche-dayein konay mein; screen se bahar ho to andar
    /// clamp (monitor badalne par gum nahi hoga).</summary>
    public void ShowBubble()
    {
        if (IsDisposed) return;
        _panelOpen = false;
        _panel.Visible = false;
        var bubblePx = Px(FloatingAssistant.BubbleSize);
        var work = WorkingAreaForSavedPosition();
        if (!_bubblePlaced)
        {
            var sx = _host.Settings.FloatingAssistantX;
            var sy = _host.Settings.FloatingAssistantY;
            _bubbleLocation = sx >= 0 && sy >= 0
                ? new Point(sx, sy)
                : DefaultBubbleLocation(work, bubblePx);
            _bubblePlaced = true;
        }
        var (x, y) = FloatingAssistant.ClampToWorkArea(
            _bubbleLocation.X, _bubbleLocation.Y,
            bubblePx, bubblePx,
            work.X, work.Y, work.Width, work.Height);
        _bubbleLocation = new Point(x, y);
        Size = new Size(bubblePx, bubblePx);
        Location = _bubbleLocation;
        ApplyRegion();
        RefreshState();
        SetNoActivate(true);
        if (!Visible) Show();
        if (!TopMost) TopMost = true;
        Invalidate();
    }

    public void HideAssistant()
    {
        _panelOpen = false;
        _panel.Visible = false;
        Hide();
    }

    private void OpenPanel()
    {
        _panelOpen = true;
        var work = Screen.FromPoint(_bubbleLocation).WorkingArea;
        var (pw, ph) = FloatingAssistant.PanelSizeFor(
            work.Width, work.Height, ScaleFactor);
        var (x, y) = FloatingAssistant.PanelPosition(
            _bubbleLocation.X, _bubbleLocation.Y,
            Px(FloatingAssistant.BubbleSize), pw, ph,
            Px(FloatingAssistant.PanelGap),
            work.X, work.Y, work.Width, work.Height);
        Size = new Size(pw, ph);
        Location = new Point(x, y);
        _panel.Visible = true;
        ApplyRegion();
        RefreshState();
        LayoutPanel();
        SetNoActivate(false);
        try { Activate(); } catch { }
        if (FloatingAssistant.CanSend(_state))
            _composerBox.Focus();
    }

    private void ClosePanel()
    {
        // Panel band = wapas gol button, apni yaad rakhi jagah par.
        ShowBubble();
    }

    private void ApplyModeSize()
    {
        if (_panelOpen) OpenPanel();
        else ShowBubble();
    }

    private Rectangle WorkingAreaForSavedPosition()
    {
        var sx = _host.Settings.FloatingAssistantX;
        var sy = _host.Settings.FloatingAssistantY;
        if (sx >= 0 && sy >= 0)
        {
            var point = new Point(sx, sy);
            foreach (var screen in Screen.AllScreens)
                if (screen.WorkingArea.Contains(point))
                    return screen.WorkingArea;
        }
        return Screen.PrimaryScreen?.WorkingArea
            ?? new Rectangle(0, 0, 1280, 720);
    }

    private Point DefaultBubbleLocation(Rectangle work, int bubblePx)
    {
        var (x, y) = FloatingAssistant.DefaultPosition(
            work.X, work.Y, work.Width, work.Height, bubblePx,
            Px(FloatingAssistant.EdgeMargin));
        return new Point(x, y);
    }

    private void ClampOnScreen()
    {
        var work = Screen.FromControl(this).WorkingArea;
        var (x, y) = FloatingAssistant.ClampToWorkArea(
            Location.X, Location.Y, Width, Height,
            work.X, work.Y, work.Width, work.Height);
        Location = new Point(x, y);
        if (!_panelOpen) _bubbleLocation = Location;
    }

    private void SaveBubblePosition()
    {
        _host.Settings.FloatingAssistantX = _bubbleLocation.X;
        _host.Settings.FloatingAssistantY = _bubbleLocation.Y;
        _saveSettings();
    }

    /// <summary>Gol button gol hi dikhe, panel gol konon wala —
    /// region se, taake peeche ki screen saaf nazar aye.</summary>
    private void ApplyRegion()
    {
        try
        {
            using var path = _panelOpen
                ? Theme.Rounded(new Rectangle(0, 0, Width, Height),
                    Px(FloatingAssistant.PanelRadius))
                : CirclePath(Width, Height);
            Region = new Region(path);
        }
        catch { Region = null; }
    }

    private static GraphicsPath CirclePath(int w, int h)
    {
        var path = new GraphicsPath();
        path.AddEllipse(0, 0, Math.Max(1, w - 1),
            Math.Max(1, h - 1));
        return path;
    }

    // ---------------- drag / click ----------------

    private void OnDragMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _mouseDown = true;
        _dragging = false;
        _dragStartCursor = Cursor.Position;
        _dragStartForm = Location;
    }

    private void OnDragMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_mouseDown || e.Button != MouseButtons.Left) return;
        var dx = Cursor.Position.X - _dragStartCursor.X;
        var dy = Cursor.Position.Y - _dragStartCursor.Y;
        if (!_dragging && FloatingAssistant.IsDrag(dx, dy,
                Px(FloatingAssistant.DragThresholdPx)))
            _dragging = true;
        if (_dragging)
            Location = new Point(_dragStartForm.X + dx,
                _dragStartForm.Y + dy);
    }

    private void OnDragMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || !_mouseDown) return;
        _mouseDown = false;
        if (_dragging)
        {
            _dragging = false;
            ClampOnScreen();
            if (!_panelOpen)
            {
                // Nayi jagah yaad rakho (settings mein save).
                _bubbleLocation = Location;
                SaveBubblePosition();
            }
            return;
        }
        // Click (drag nahi): gol button par panel khule, panel
        // header par kuch nahi (band karne ke liye × hai).
        if (!_panelOpen) OpenPanel();
    }

    // ---------------- gol button paint ----------------

    protected override void OnPaint(PaintEventArgs e)
    {
        try { PaintBubble(e); } catch { }
    }

    private void PaintBubble(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_panelOpen) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var size = Math.Min(Width, Height);
        // v0.9.6 user screenshot: peeche safed gol satah aur
        // andar chhota logo tha — neeli circle poori gol nazar
        // nahi aati thi. Ab koi safed background nahi: logo
        // poori gol jagah bhar kar, kinare tak, kata nahi.
        try
        {
            using var logo = Logo.CreateBitmapSafe(256);
            g.DrawImage(logo, 0, 0, size, size);
        }
        catch { }
        if (_state == FloatingAssistant.State.Stopped)
            using (var pen = new Pen(Theme.Danger,
                       Math.Max(2f, Px(3))))
                g.DrawEllipse(pen, Px(2), Px(2),
                    size - Px(5), size - Px(5));
        // Neeche-dayein halat ka chhota nishan circle ke andar:
        // STOP laal, login peela, tayyar hara — safed kinara nahi.
        var dot = Px(14);
        var dotX = size - dot - Px(6);
        var dotY = size - dot - Px(6);
        using (var fill = new SolidBrush(Theme.C(
                   FloatingAssistant.DotColor(_state))))
            g.FillEllipse(fill, dotX, dotY, dot, dot);
        if (_state == FloatingAssistant.State.Stopped)
            TextRenderer.DrawText(g, "!",
                Theme.Font(9f, FontStyle.Bold),
                new Rectangle(dotX, dotY, dot, dot), Color.White,
                TextFormatFlags.HorizontalCenter |
                TextFormatFlags.VerticalCenter);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ApplyRegion();
        if (_panelOpen) LayoutPanel();
    }
}
