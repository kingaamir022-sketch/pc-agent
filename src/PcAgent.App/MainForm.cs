using System.Runtime.InteropServices;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Beginner-friendly main window (Roman Urdu + English), tray icon,
/// emergency STOP + Ctrl+Alt+Shift+S hotkey, pairing, settings, update,
/// security section. Closing the window minimizes to tray.
/// </summary>
public sealed class MainForm : Form
{
    private readonly AgentHost _host;
    private readonly NotifyIcon _tray;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private bool _exiting;
    private UpdateCheckResult? _lastUpdate;

    private readonly Label _statusLabel = new();
    private readonly Label _pairingLabel = new();
    private readonly TextBox _relayCodeBox = new();
    private readonly Label _directCodeLabel = new();
    private readonly Button _stopButton = new();
    private readonly Button _reenableButton = new();
    private readonly TextBox _logBox = new();
    private readonly CheckBox _startWithWindows = new();
    private readonly ComboBox _permissionMode = new();
    private readonly TextBox _relayUrlBox = new();
    private readonly Panel _updateBanner = new();
    private readonly Label _updateLabel = new();
    private readonly Label _securityStatusLabel = new();
    private readonly ListBox _securityList = new();
    private readonly TextBox _checklistBox = new();
    private readonly TextBox _otpEmailBox = new();
    private readonly Label _otpStatusLabel = new();
    private readonly TextBox _otpCodeBox = new();
    private readonly TextBox _smtpHostBox = new();
    private readonly TextBox _smtpFromBox = new();
    private readonly TextBox _smtpUserBox = new();
    private readonly TextBox _smtpPassBox = new();
    private readonly ListBox _pausedTasksList = new();
    private readonly ListBox _workspacesList = new();
    private readonly TextBox _workspaceNameBox = new();
    private readonly ListBox _connectorsList = new();
    private readonly Label _healthLabel = new();
    private readonly CheckBox _healthAutoShutdown = new();
    private readonly NumericUpDown _healthInterval = new();
    private readonly NumericUpDown _healthCountdown = new();
    private readonly ComboBox _healthThreshold = new();
    private readonly ListBox _chatsList = new();
    private readonly ListBox _goalsList = new();
    private readonly ListBox _schedulesList = new();
    private readonly ListBox _approvalsList = new();
    private readonly ListBox _memoryList = new();
    private readonly CheckBox _proactiveEnabled = new();

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private const int HotkeyId = 0x5043; // "PC"
    private const int WmHotkey = 0x0312;

    public MainForm(AgentHost host)
    {
        _host = host;
        Text = "PC Agent — apne PC ka control";
        Width = 760;
        Height = 900;
        MinimumSize = new Size(640, 640);
        Font = new Font("Segoe UI", 11f);
        StartPosition = FormStartPosition.CenterScreen;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            AutoScroll = true,
            Padding = new Padding(16),
        };
        Controls.Add(root);

        void Add(Control control)
        {
            control.Dock = DockStyle.Top;
            control.Margin = new Padding(0, 4, 0, 4);
            root.Controls.Add(control);
        }
        Label Heading(string text) => new()
        {
            Text = text,
            Font = new Font("Segoe UI", 15f, FontStyle.Bold),
            AutoSize = true,
            Padding = new Padding(0, 12, 0, 2),
        };
        Button BigButton(string text, Color? back = null)
        {
            var b = new Button
            {
                Text = text,
                Height = 52,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            };
            if (back is not null)
            {
                b.BackColor = back.Value;
                b.ForeColor = Color.White;
                b.FlatStyle = FlatStyle.Flat;
            }
            return b;
        }

        // Header + status
        Add(new Label
        {
            Text = $"PC Agent v{AppVersion.Current}",
            Font = new Font("Segoe UI", 20f, FontStyle.Bold),
            AutoSize = true,
        });
        _statusLabel.AutoSize = true;
        Add(_statusLabel);

        // Update banner (hidden until an update is found)
        _updateBanner.BackColor = Color.FromArgb(255, 243, 205);
        _updateBanner.Height = 96;
        _updateBanner.Visible = false;
        _updateLabel.Dock = DockStyle.Top;
        _updateLabel.AutoSize = true;
        _updateLabel.Padding = new Padding(8);
        var updateNow = BigButton("Abhi Update Karo (one-tap)");
        updateNow.Dock = DockStyle.Bottom;
        updateNow.Click += async (_, _) => await UpdateNowAsync();
        _updateBanner.Controls.Add(updateNow);
        _updateBanner.Controls.Add(_updateLabel);
        Add(_updateBanner);
        var checkUpdate = BigButton("Update Check Karo");
        checkUpdate.Click += async (_, _) => await CheckUpdateAsync();
        Add(checkUpdate);

        // Emergency stop
        Add(Heading("Emergency Stop"));
        _stopButton.Text = "⛔ STOP — Sab Band Karo  (Ctrl+Alt+Shift+S)";
        _stopButton.Height = 72;
        _stopButton.Font = new Font("Segoe UI", 16f, FontStyle.Bold);
        _stopButton.BackColor = Color.FromArgb(198, 40, 40);
        _stopButton.ForeColor = Color.White;
        _stopButton.FlatStyle = FlatStyle.Flat;
        _stopButton.Click += (_, _) => EmergencyStop();
        Add(_stopButton);
        _reenableButton.Text = "Dobara ON Karo (sirf is PC se)";
        _reenableButton.Height = 52;
        _reenableButton.Font = new Font("Segoe UI", 13f, FontStyle.Bold);
        _reenableButton.BackColor = Color.FromArgb(46, 125, 50);
        _reenableButton.ForeColor = Color.White;
        _reenableButton.FlatStyle = FlatStyle.Flat;
        _reenableButton.Click += (_, _) =>
        {
            _host.Stop.ReEnableLocal();
            RefreshUi();
        };
        Add(_reenableButton);

        // Pairing
        Add(Heading("Pairing (Muse se jorna)"));
        _pairingLabel.AutoSize = true;
        Add(_pairingLabel);
        Add(new Label
        {
            Text = "Relay code (Muse ne diya ho to yahan likhein):",
            AutoSize = true,
        });
        _relayCodeBox.Font = new Font("Consolas", 16f);
        _relayCodeBox.PlaceholderText = "XXXX-XXXX";
        _relayCodeBox.CharacterCasing = CharacterCasing.Upper;
        Add(_relayCodeBox);
        var pairButton = BigButton("Pair Karo");
        pairButton.Click += (_, _) =>
        {
            var message = _host.PairWithRelayCode(_relayCodeBox.Text.Trim());
            MessageBox.Show(message, "PC Agent Pairing");
            RefreshUi();
        };
        Add(pairButton);
        Add(new Label
        {
            Text = "Direct code (yeh code bana kar Muse ko dein):",
            AutoSize = true,
        });
        _directCodeLabel.Font = new Font("Consolas", 20f, FontStyle.Bold);
        _directCodeLabel.AutoSize = true;
        _directCodeLabel.Text = "— — — —";
        Add(_directCodeLabel);
        var directButton = BigButton("Direct Pairing Code Banao");
        directButton.Click += (_, _) =>
        {
            _directCodeLabel.Text = _host.GenerateDirectPairingCode();
            RefreshUi();
        };
        Add(directButton);
        var unpairButton = BigButton("Unpair Karo (rishta khatam)");
        unpairButton.Click += (_, _) =>
        {
            if (MessageBox.Show("Pakka unpair karna hai? Muse phir PC control nahi kar sakega.",
                    "PC Agent", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                _host.Unpair();
                RefreshUi();
            }
        };
        Add(unpairButton);

        // Email OTP session (chat gate). Email set + code entry ONLY here.
        Add(Heading("Email OTP — Chat Session"));
        Add(new Label
        {
            Text = "Chat ka kaam email OTP verify ke baad shuru hoga. Voice par " +
                   "sirf aam kaam hoga, security/sensitive kaam voice par mana hai. " +
                   "OTP code sirf is screen mein likhein — chat mein kabhi nahi.",
            AutoSize = true,
        });
        Add(new Label { Text = "Meri email (OTP isi par aayega):", AutoSize = true });
        _otpEmailBox.Text = _host.Settings.OtpEmail;
        _otpEmailBox.PlaceholderText = "aapki@email.com";
        Add(_otpEmailBox);
        var saveOtpEmail = BigButton("Email Save Karo (sirf is PC se)");
        saveOtpEmail.Click += (_, _) =>
        {
            MessageBox.Show(_host.SaveOtpEmailLocal(_otpEmailBox.Text), "PC Agent OTP");
            RefreshUi();
        };
        Add(saveOtpEmail);
        _otpStatusLabel.AutoSize = true;
        Add(_otpStatusLabel);
        var requestOtp = BigButton("OTP Email Par Bhejo");
        requestOtp.Click += async (_, _) =>
        {
            MessageBox.Show(await _host.RequestOtpAsync(), "PC Agent OTP");
            RefreshUi();
        };
        Add(requestOtp);
        Add(new Label { Text = "Email wala 6-digit code yahan likhein:", AutoSize = true });
        _otpCodeBox.Font = new Font("Consolas", 20f, FontStyle.Bold);
        _otpCodeBox.PlaceholderText = "123456";
        _otpCodeBox.MaxLength = 6;
        Add(_otpCodeBox);
        var verifyOtp = BigButton("OTP Verify Karo", Color.FromArgb(46, 125, 50));
        verifyOtp.Click += (_, _) =>
        {
            MessageBox.Show(_host.VerifyOtpLocal(_otpCodeBox.Text), "PC Agent OTP");
            _otpCodeBox.Clear();
            RefreshUi();
        };
        Add(verifyOtp);
        var revokeSession = BigButton("Session Band Karo (Logout)");
        revokeSession.Click += (_, _) =>
        {
            _host.RevokeOtpSessionLocal("User ne app se session band kiya (logout).");
            RefreshUi();
        };
        Add(revokeSession);

        // Settings
        Add(Heading("Settings"));
        _startWithWindows.Text = "Windows ke saath khud start ho (Start with Windows)";
        _startWithWindows.AutoSize = true;
        _startWithWindows.Checked = _host.Settings.StartWithWindows;
        Add(_startWithWindows);
        Add(new Label { Text = "Permission mode:", AutoSize = true });
        _permissionMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _permissionMode.Items.AddRange(new object[]
        {
            "ask — sensitive kaam par pehle approval",
            "normal — sensitive kaam par phir bhi approval",
        });
        _permissionMode.SelectedIndex =
            _host.Settings.NormalizedPermissionMode == "normal" ? 1 : 0;
        Add(_permissionMode);
        Add(new Label { Text = "Relay URL:", AutoSize = true });
        _relayUrlBox.Text = _host.Settings.RelayUrl;
        _relayUrlBox.PlaceholderText = "https://...workers.dev";
        Add(_relayUrlBox);
        Add(new Label
        {
            Text = "Direct mode OTP email (SMTP) — relay mode mein zaroorat nahi:",
            AutoSize = true,
        });
        Add(new Label { Text = "SMTP host:", AutoSize = true });
        _smtpHostBox.Text = _host.Settings.SmtpHost;
        _smtpHostBox.PlaceholderText = "smtp.gmail.com";
        Add(_smtpHostBox);
        Add(new Label { Text = "SMTP from email:", AutoSize = true });
        _smtpFromBox.Text = _host.Settings.SmtpFrom;
        Add(_smtpFromBox);
        Add(new Label { Text = "SMTP username:", AutoSize = true });
        _smtpUserBox.Text = _host.Settings.SmtpUsername;
        Add(_smtpUserBox);
        Add(new Label
        {
            Text = "SMTP password/app-password (khali chhorein to purana rahega):",
            AutoSize = true,
        });
        _smtpPassBox.UseSystemPasswordChar = true;
        Add(_smtpPassBox);
        var saveSettings = BigButton("Settings Save Karo");
        saveSettings.Click += (_, _) =>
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
        };
        Add(saveSettings);

        // Health monitor: solve problems; shutdown only extreme danger.
        Add(Heading("PC Health — Masla Solve + Sirf Bade Khatray Par Shutdown"));
        Add(new Label
        {
            Text = "Auto-shutdown sirf bohat bade khatray par hoga (active " +
                   "malware/intrusion, CPU had se zyada garam): 3 alerts, " +
                   "jawab na mile to countdown ke baad kaam checkpoint " +
                   "karke PC band. Baaki har masla — serious bhi (blue " +
                   "screen history, disk warning, RAM/CPU zyada, Defender/" +
                   "Firewall band) — agent solve karne ki koshish karegi, " +
                   "alert degi, PC band nahi hoga aur kaam chalega.",
            AutoSize = true,
        });
        _healthLabel.AutoSize = true;
        Add(_healthLabel);
        var healthWatching = BigButton("Mein dekh raha hoon (shutdown cancel)");
        healthWatching.Click += async (_, _) =>
        {
            MessageBox.Show(await _host.RespondHealthLocalAsync("watching"),
                "PC Agent Health");
            RefreshUi();
        };
        Add(healthWatching);
        var healthDont = BigButton("Band mat karo (shutdown cancel)",
            Color.FromArgb(46, 125, 50));
        healthDont.Click += async (_, _) =>
        {
            MessageBox.Show(await _host.RespondHealthLocalAsync("dont_shutdown"),
                "PC Agent Health");
            RefreshUi();
        };
        Add(healthDont);
        var healthNow = BigButton("Abhi band karo (checkpoint karke)",
            Color.FromArgb(198, 40, 40));
        healthNow.Click += async (_, _) =>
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
        Add(healthNow);
        _healthAutoShutdown.Text =
            "Sirf bohat bade khatray par 3 alerts ke baad auto-shutdown ON";
        _healthAutoShutdown.AutoSize = true;
        _healthAutoShutdown.Checked = _host.Settings.HealthAutoShutdownEnabled;
        Add(_healthAutoShutdown);
        Add(new Label { Text = "Alerts ke darmiyan waqt (minute):", AutoSize = true });
        _healthInterval.Minimum = 1;
        _healthInterval.Maximum = 60;
        _healthInterval.Value = _host.Settings.HealthAlertIntervalMinutes;
        Add(_healthInterval);
        Add(new Label { Text = "Aakhri countdown (second):", AutoSize = true });
        _healthCountdown.Minimum = 30;
        _healthCountdown.Maximum = 600;
        _healthCountdown.Value = _host.Settings.HealthFinalCountdownSeconds;
        Add(_healthCountdown);
        Add(new Label
        {
            Text = "Auto-shutdown sirf critical bade khatray par hota hai:",
            AutoSize = true,
        });
        _healthThreshold.DropDownStyle = ComboBoxStyle.DropDownList;
        _healthThreshold.Items.AddRange(new object[]
        {
            "critical — sirf bohat bade khatray par (serious par kabhi nahi)",
        });
        _healthThreshold.SelectedIndex = 0;
        _healthThreshold.Enabled = false;
        Add(_healthThreshold);

        // Security
        Add(Heading("Security (hifazat)"));
        _securityStatusLabel.AutoSize = true;
        _securityStatusLabel.Text = "Firewall/Defender: check nahi hua";
        Add(_securityStatusLabel);
        var securityRefresh = BigButton("Security Check Karo");
        securityRefresh.Click += async (_, _) => await RefreshSecurityAsync();
        Add(securityRefresh);
        Add(new Label { Text = "Recent security alerts:", AutoSize = true });
        _securityList.Height = 140;
        Add(_securityList);
        var evidenceButton = BigButton("Saboot (Evidence) Export Karo");
        evidenceButton.Click += async (_, _) => await ExportEvidenceAsync();
        Add(evidenceButton);
        Add(new Label
        {
            Text = "Hamlay ke baad recovery checklist:",
            AutoSize = true,
        });
        _checklistBox.Multiline = true;
        _checklistBox.ReadOnly = true;
        _checklistBox.Height = 170;
        _checklistBox.Text = string.Join(Environment.NewLine, RecoveryChecklist.Items) +
            Environment.NewLine + Environment.NewLine +
            "Note: IP ke peeche asal shakhs sirf police/court ISP se maloom kar sakti hai. " +
            "Hack-back ghair-qanooni hai — agent kabhi nahi karega.";
        Add(_checklistBox);


        // Ruka hua kaam (paused task checkpoints) + Workspaces + Connectors
        Add(Heading("Ruka Hua Kaam (paused tasks)"));
        Add(new Label
        {
            Text = "Chal raha approved kaam (misal video edit) OTP session expire " +
                   "hone par bhi complete hoga. Ruka hua kaam naya OTP verify " +
                   "hone par wahin se shuru hoga jahan ruka tha — shuru se nahi.",
            AutoSize = true,
        });
        _pausedTasksList.Height = 120;
        Add(_pausedTasksList);
        var deletePaused = BigButton("Chuna Hua Ruka Kaam Hatao");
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
                    RefreshUi();
                }
            }
        };
        Add(deletePaused);

        Add(Heading("Workspaces (har kaam ki alag jagah)"));
        Add(new Label
        {
            Text = "Har project ka apna workspace: apni files, apna checkpoint, " +
                   "apne allowed connectors. Ek workspace ka kaam doosre mein nahi jata.",
            AutoSize = true,
        });
        _workspacesList.Height = 120;
        Add(_workspacesList);
        Add(new Label { Text = "Naya workspace naam:", AutoSize = true });
        _workspaceNameBox.PlaceholderText = "misal: YouTube Channel 1";
        Add(_workspaceNameBox);
        var createWorkspace = BigButton("Workspace Banao");
        createWorkspace.Click += (_, _) =>
        {
            try
            {
                var ws = _host.Workspaces.Create(_workspaceNameBox.Text, "");
                _workspaceNameBox.Clear();
                MessageBox.Show("Workspace ban gaya: " + ws.Name, "PC Agent");
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent"); }
            RefreshUi();
        };
        Add(createWorkspace);
        var switchWorkspace = BigButton("Chune Hue Workspace Par Jao (Switch)");
        switchWorkspace.Click += (_, _) =>
        {
            if (_workspacesList.SelectedItem is string line && line.Contains('|'))
            {
                try { _host.Workspaces.Switch(line.Split('|')[0].Trim()); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent"); }
                RefreshUi();
            }
        };
        Add(switchWorkspace);
        var archiveWorkspace = BigButton("Chuna Hua Workspace Archive Karo");
        archiveWorkspace.Click += (_, _) =>
        {
            if (_workspacesList.SelectedItem is string line && line.Contains('|'))
            {
                try { _host.Workspaces.Archive(line.Split('|')[0].Trim()); }
                catch (Exception ex) { MessageBox.Show(ex.Message, "PC Agent"); }
                RefreshUi();
            }
        };
        Add(archiveWorkspace);

        Add(Heading("Connectors (juri hui platforms)"));
        Add(new Label
        {
            Text = "Claude, ChatGPT, ElevenLabs, CapCut, YouTube, Facebook waghera. " +
                   "Yahan sirf label/platform/masked account dikhta hai — password " +
                   "ya API key kabhi yahan ya chat mein nahi. Credits kharch se " +
                   "pehle approval lazmi hai.",
            AutoSize = true,
        });
        _connectorsList.Height = 120;
        Add(_connectorsList);

        // Muse-like shell: chats, goals, schedules, approvals, memory.
        // (Brain Muse mein rehta hai relay se; yeh app haath + shell hai.)
        Add(Heading("Chats / Goals / Schedules (Muse jaisa shell)"));
        Add(new Label
        {
            Text = "Har kaam ki apni named chat, apni history — kuch mix nahi " +
                   "hota. Goals mein progress count, schedules PKT time par, " +
                   "aur approvals yahan card ki tarah ayenge.",
            AutoSize = true,
        });
        Add(new Label { Text = "Chats:", AutoSize = true });
        _chatsList.Height = 100;
        Add(_chatsList);
        Add(new Label { Text = "Goals (progress):", AutoSize = true });
        _goalsList.Height = 100;
        Add(_goalsList);
        Add(new Label { Text = "Schedules:", AutoSize = true });
        _schedulesList.Height = 100;
        Add(_schedulesList);
        Add(new Label { Text = "Pending approvals (exact action likha hai):", AutoSize = true });
        _approvalsList.Height = 100;
        Add(_approvalsList);
        var approveButton = BigButton("Approve Karo (chuna hua)",
            Color.FromArgb(46, 125, 50));
        approveButton.Click += (_, _) => DecideSelectedApproval(true);
        Add(approveButton);
        var denyButton = BigButton("Deny Karo (chuna hua)",
            Color.FromArgb(198, 40, 40));
        denyButton.Click += (_, _) => DecideSelectedApproval(false);
        Add(denyButton);
        Add(new Label { Text = "Memory (aap ke rules — sirf yahan se badalte hain):", AutoSize = true });
        _memoryList.Height = 110;
        Add(_memoryList);
        _proactiveEnabled.Text =
            "Proactive check-in ON (subah/dopahar/shaam, quiet hours ka khayal)";
        _proactiveEnabled.AutoSize = true;
        _proactiveEnabled.Checked = _host.Shell.Proactive.Enabled;
        _proactiveEnabled.CheckedChanged += (_, _) =>
            _host.Shell.ConfigureProactiveLocal(_proactiveEnabled.Checked,
                _host.Shell.Proactive.QuietStartPkt,
                _host.Shell.Proactive.QuietEndPkt);
        Add(_proactiveEnabled);

        // Activity log
        Add(Heading("Activity Log (kya kya hua)"));
        _logBox.Multiline = true;
        _logBox.ReadOnly = true;
        _logBox.Height = 220;
        _logBox.Font = new Font("Consolas", 9f);
        _logBox.ScrollBars = ScrollBars.Vertical;
        Add(_logBox);

        // Tray
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("PC Agent Kholo", null, (_, _) => ShowWindow());
        trayMenu.Items.Add("⛔ STOP", null, (_, _) => EmergencyStop());
        trayMenu.Items.Add("Band Karo (Exit)", null, (_, _) =>
        {
            _exiting = true;
            Close();
        });
        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "PC Agent",
            Visible = true,
            ContextMenuStrip = trayMenu,
        };
        _tray.DoubleClick += (_, _) => ShowWindow();

        _host.Health.AlertRaised += alert => BeginInvoke(() =>
        {
            System.Media.SystemSounds.Exclamation.Play();
            ShowWindow();
            _tray.ShowBalloonTip(15000, "⚠️ PC Agent Health Alert",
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
                    _tray.ShowBalloonTip(10000, "⚠️ PC Agent Security Alert",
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
            // Ctrl+Alt+Shift+S global emergency stop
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

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && m.WParam.ToInt32() == HotkeyId)
            EmergencyStop();
        base.WndProc(ref m);
    }

    private void EmergencyStop()
    {
        _host.Stop.Stop();
        _tray.ShowBalloonTip(5000, "⛔ PC Agent STOP",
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
        _statusLabel.Text =
            "Kharcha: 0 (koi token/subscription nahi)  |  " +
            $"Halat: {(stopped ? "⛔ STOP mode" : "ON hai")}  |  " +
            $"Pairing: {(_host.IsPaired ? "Pair hai ✔" : "Pair nahi hai")}  |  " +
            $"Relay: {_host.Relay.StatusText}  |  " +
            $"OTP Session: {(_host.OtpSession.IsVerified() ? "Khula hai ✔" : "Band hai")}";
        _otpStatusLabel.Text = _host.OtpStatusText;
        _healthLabel.Text = _host.Health.SummaryText();
        _pairingLabel.Text = _host.IsPaired
            ? $"Pair hai: {_host.Settings.ControllerName}  (Device: {_host.Settings.DeviceName})"
            : "Abhi pair nahi hai. Relay code likhein ya direct code bana kar Muse ko dein.";
        _stopButton.Enabled = !stopped;
        _reenableButton.Enabled = stopped;
        _tray.Text = stopped
            ? "PC Agent — ⛔ STOP"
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
                (w.WorkspaceId == _host.Workspaces.ActiveWorkspaceId ? "  ← active" : "") +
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
            string Fmt(bool? v) => v is null ? "maloom nahi" : v.Value ? "ON ✔" : "OFF ⚠️";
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
