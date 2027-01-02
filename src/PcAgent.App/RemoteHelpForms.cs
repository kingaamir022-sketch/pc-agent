using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Remote Help banner: session ke doran host ki screen ke upar
/// hamesha nazar ata hai — kaun control kar raha hai, kitni der se,
/// aakhri action kya tha, aur bara "Band karo" button. Chhupa
/// control bilkul nahi: banner band karne ka matlab session band
/// karna hai, banner chhupana mumkin nahi.
/// </summary>
internal sealed class RemoteHelpBannerForm : Form
{
    private readonly AgentHost _host;
    private readonly Func<Task> _stop;
    private readonly Label _label = new();
    private readonly Button _stopButton = new();
    private readonly System.Windows.Forms.Timer _timer = new()
        { Interval = 500 };
    private bool _allowClose;

    public RemoteHelpBannerForm(AgentHost host, Func<Task> stop)
    {
        _host = host;
        _stop = stop;
        Text = "Remote Help — control chal raha hai";
        try { Icon = Logo.CreateIcon(32); } catch { }
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Theme.Danger;
        StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen?.WorkingArea
                   ?? new Rectangle(0, 0, 1280, 800);
        var scale = DeviceDpi / 96.0;
        Width = Math.Min(area.Width, (int)(860 * scale));
        Height = (int)(54 * scale);
        Location = new Point(
            area.Left + (area.Width - Width) / 2, area.Top);

        _label.ForeColor = Color.White;
        _label.Font = Theme.Font(11.5f, FontStyle.Bold);
        _label.AutoSize = false;
        _label.TextAlign = ContentAlignment.MiddleLeft;
        _label.Dock = DockStyle.Fill;
        _label.Padding = new Padding((int)(14 * scale), 0, 0, 0);

        _stopButton.Text = "Band karo";
        _stopButton.AccessibleName = "Remote Help band karo";
        _stopButton.Font = Theme.Font(12f, FontStyle.Bold);
        _stopButton.ForeColor = Theme.Danger;
        _stopButton.BackColor = Color.White;
        _stopButton.FlatStyle = FlatStyle.Flat;
        _stopButton.FlatAppearance.BorderSize = 0;
        _stopButton.Dock = DockStyle.Right;
        _stopButton.Width = (int)(150 * scale);
        _stopButton.Cursor = Cursors.Hand;
        _stopButton.Click += async (_, _) => await _stop();

        Controls.Add(_label);
        Controls.Add(_stopButton);
        _timer.Tick += (_, _) => RefreshBanner();
        FormClosing += (_, e) =>
        {
            // Banner chhupana mana hai; band karna hai to session
            // band karo (Band karo button wahi karta hai).
            if (!_allowClose &&
                _host.RemoteHelp.Session.State ==
                    RemoteHelpState.Active)
                e.Cancel = true;
        };
        FormClosed += (_, _) =>
        {
            try { _timer.Stop(); _timer.Dispose(); } catch { }
        };
        RefreshBanner();
        _timer.Start();
    }

    public void RefreshBanner()
    {
        var session = _host.RemoteHelp.Session;
        if (session.State != RemoteHelpState.Active)
        {
            _allowClose = true;
            if (Visible) Hide();
            return;
        }
        var elapsed = session.ConsentAt is { } at
            ? DateTimeOffset.UtcNow - at
            : TimeSpan.Zero;
        var last = session.LastAction.Length > 0
            ? " • Aakhri action: " + session.LastAction
            : "";
        _label.Text =
            session.ControllerName +
            " aap ke laptop ko control kar raha hai • " +
            $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}" +
            last;
        if (!Visible) Show();
        TopMost = true;
    }

    public void CloseBanner()
    {
        _allowClose = true;
        try { Close(); } catch { }
    }
}

/// <summary>
/// Consent screen (host ki ijazat) aur sensitive-kaam approval
/// prompt: saaf alfaaz, bara haan/na, waqt khatam to mana.
/// Password/OTP yahan kabhi nahi manga jata.
/// </summary>
internal sealed class RemoteHelpPromptForm : Form
{
    private readonly System.Windows.Forms.Timer _timer = new()
        { Interval = 500 };
    private readonly Label _countdown = new();
    private readonly DateTimeOffset _deadline;
    private readonly string _timeoutText;

    public bool Approved { get; private set; }

    private RemoteHelpPromptForm(string title, string body,
        string approveText, string rejectText, TimeSpan timeout,
        string timeoutText)
    {
        _deadline = DateTimeOffset.UtcNow + timeout;
        _timeoutText = timeoutText;
        Text = title;
        try { Icon = Logo.CreateIcon(32); } catch { }
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        ShowInTaskbar = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.ContentBg;
        Font = Theme.Font(11f);
        StartPosition = FormStartPosition.CenterScreen;
        var scale = DeviceDpi / 96.0;
        Width = (int)(560 * scale);
        // Body lambi ho sakti hai (scope + mana + warning): height
        // text ke hisaab se, screen se zyada kabhi nahi, aur stack
        // scrollable taake button kabhi katay nahi.
        var bodyLines = body.Split('\n')
            .Sum(line => Math.Max(1,
                (int)Math.Ceiling(line.Length / 58.0)));
        var wanted = (int)((240 + bodyLines * 21) * scale);
        var area = Screen.PrimaryScreen?.WorkingArea
                   ?? new Rectangle(0, 0, 1280, 800);
        Height = Math.Min(Math.Max((int)(520 * scale), wanted),
            (int)(area.Height * 0.94));

        var stack = new TableLayoutPanel
        {
            ColumnCount = 1,
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding((int)(20 * scale)),
            BackColor = Theme.ContentBg,
        };
        stack.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 100f));

        var titleLabel = new Label
        {
            Text = title,
            Font = Theme.Font(16f, FontStyle.Bold),
            ForeColor = Theme.Ink,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, (int)(10 * scale)),
        };
        var bodyLabel = new Label
        {
            Text = body,
            Font = Theme.Font(11.5f),
            ForeColor = Theme.Ink,
            AutoSize = true,
            MaximumSize = new Size((int)(500 * scale), 0),
            Margin = new Padding(0, 0, 0, (int)(10 * scale)),
        };
        _countdown.Font = Theme.Font(10.5f, FontStyle.Bold);
        _countdown.ForeColor = Theme.Danger;
        _countdown.AutoSize = true;
        _countdown.Margin = new Padding(0, 0, 0, (int)(14 * scale));

        var buttons = new TableLayoutPanel
        {
            ColumnCount = 2,
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = Theme.ContentBg,
        };
        buttons.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 50f));
        buttons.ColumnStyles.Add(
            new ColumnStyle(SizeType.Percent, 50f));

        var approve = new Button
        {
            Text = approveText,
            AccessibleName = approveText,
            Font = Theme.Font(13f, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Theme.Success,
            FlatStyle = FlatStyle.Flat,
            Height = (int)(54 * scale),
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, (int)(6 * scale), 0),
            Cursor = Cursors.Hand,
        };
        approve.FlatAppearance.BorderSize = 0;
        approve.Click += (_, _) =>
        {
            Approved = true;
            DialogResult = DialogResult.Yes;
            Close();
        };
        var reject = new Button
        {
            Text = rejectText,
            AccessibleName = rejectText,
            Font = Theme.Font(13f, FontStyle.Bold),
            ForeColor = Color.White,
            BackColor = Theme.Danger,
            FlatStyle = FlatStyle.Flat,
            Height = (int)(54 * scale),
            Dock = DockStyle.Fill,
            Margin = new Padding((int)(6 * scale), 0, 0, 0),
            Cursor = Cursors.Hand,
        };
        reject.FlatAppearance.BorderSize = 0;
        reject.Click += (_, _) =>
        {
            Approved = false;
            DialogResult = DialogResult.No;
            Close();
        };
        buttons.Controls.Add(approve, 0, 0);
        buttons.Controls.Add(reject, 1, 0);

        stack.Controls.Add(titleLabel);
        stack.Controls.Add(bodyLabel);
        stack.Controls.Add(_countdown);
        stack.Controls.Add(buttons);
        Controls.Add(stack);

        _timer.Tick += (_, _) => RefreshCountdown();
        FormClosed += (_, _) =>
        {
            try { _timer.Stop(); _timer.Dispose(); } catch { }
        };
        RefreshCountdown();
        _timer.Start();
    }

    private void RefreshCountdown()
    {
        var left = _deadline - DateTimeOffset.UtcNow;
        if (left <= TimeSpan.Zero)
        {
            Approved = false;
            DialogResult = DialogResult.No;
            Close();
            return;
        }
        _countdown.Text = _timeoutText + " (" +
            $"{(int)left.TotalMinutes:00}:{left.Seconds:00}" + ")";
    }

    /// <summary>Host ki consent screen: kaun, kya kar sakega, kya
    /// kabhi nahi, tasdeeqi nishan, scam warning.</summary>
    public static RemoteHelpPromptForm Consent(
        RemoteHelpSession session)
    {
        var who = session.ControllerName +
            (session.ControllerDeviceName.Length > 0
                ? " (" + session.ControllerDeviceName + ")"
                : "");
        var body =
            who + " aap ke laptop ka control mang raha hai.\n\n" +
            "Ijazat dein to woh:\n" +
            string.Join("\n", RemoteHelpPolicy.ConsentScopeLines
                .Select(l => "• " + l)) +
            "\n\nWoh kabhi nahi karega:\n" +
            string.Join("\n", RemoteHelpPolicy.ConsentNeverLines
                .Select(l => "• " + l)) +
            "\n\nTasdeeqi nishan: " + session.Fingerprint +
            " (phone par mila lein)\n\n" +
            RemoteHelpPolicy.ConsentWarning;
        var left = session.ConsentExpiresAt is { } expiry
            ? expiry - DateTimeOffset.UtcNow
            : RemoteHelpLimits.ConsentTtl;
        if (left < TimeSpan.FromSeconds(5))
            left = TimeSpan.FromSeconds(5);
        return new RemoteHelpPromptForm(
            "Remote Help — ijazat dein?",
            body, "Ijazat do", "Nahi, band karo", left,
            "Jawab na diya to ijazat nahi milegi");
    }

    /// <summary>Sensitive/admin kaam ki host ijazat.</summary>
    public static RemoteHelpPromptForm SensitiveApproval(
        string controllerName, string detail)
    {
        return new RemoteHelpPromptForm(
            "Remote Help — is kaam ki ijazat?",
            controllerName + " yah kaam karna chahta hai:\n\n" +
            detail +
            "\n\nIjazat dein to sirf yah ek kaam hoga. " +
            "Password/OTP aap khud likhenge, woh kabhi nahi likhega.",
            "Haan, kar do", "Nahi",
            RemoteHelpLimits.ApprovalTimeout,
            "Jawab na diya to kaam nahi hoga");
    }
}
