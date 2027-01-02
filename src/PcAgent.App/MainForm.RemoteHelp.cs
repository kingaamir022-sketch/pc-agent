using System.Text.Json.Nodes;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Remote Help page: do hisay.
/// 1) "Madad lo" (host / team member): code banao, code sirf bharosay
///    walay ko do, consent screen par ijazat do, banner se kabhi bhi
///    band karo, har action ka log yahin dekho.
/// 2) "Madad karo" (controller / Aamir): code likh kar join karo,
///    host ki ijazat ke baad screen dekho, click/type/shell/app se
///    poora laptop theek karo. Password/OTP host khud likhega,
///    admin/UAC ijazat host apne laptop par dega.
/// </summary>
public sealed partial class MainForm
{
    private RemoteHelpHostClient? _helpHost;
    private RemoteHelpControllerClient? _helpController;
    private RemoteHelpBannerForm? _helpBanner;
    private bool _helpWired;

    private readonly WrapLabel _helpHostStatus = new("", 11f);
    private readonly WrapLabel _helpCodeLabel = new("", 20f, bold: true);
    private readonly WrapLabel _helpControllerStatus = new("", 11f);
    private readonly WrapLabel _helpResultLabel = new("", 10.5f);
    private TextBox? _helpRelayBox;
    private TextBox? _helpJoinCodeBox;
    private TextBox? _helpNameBox;
    private TextBox? _helpTypeBox;
    private TextBox? _helpShellBox;
    private TextBox? _helpAppBox;
    private CheckBox? _helpShellElevated;
    private CheckBox? _helpAutoScreen;
    private PictureBox? _helpScreen;
    private ListBox? _helpLogList;
    private System.Windows.Forms.Timer? _helpPollTimer;
    private bool _helpScreenBusy;
    private (int ImageW, int ImageH, int RegionW, int RegionH,
        int OriginX, int OriginY)? _helpShotMeta;

    private void BuildRemoteHelp()
    {
        WireRemoteHelp();
        var (_, stack) = NewSection("remotehelp");

        // ---------- Madad lo (host) ----------
        var hostCard = Card(stack, "Madad lo — apna laptop theek karwana hai",
            "Code banao, sirf bharosay walay ko do, ijazat aap ki screen se hogi",
            icon: "pairing", tile: Theme.Primary);
        Row(hostCard, new WrapLabel(
            "Jis par bharosa hai woh aap ke laptop ka poora control " +
            "karke driver, settings, apps, files aur network theek " +
            "kar sakega — lekin sirf aap ki ijazat ke baad. Code " +
            "dena ijazat nahi hai: pehle aap ki screen par saaf " +
            "likha ayega woh kya kar sakega, aap \"Ijazat do\" dabayen " +
            "tab hi control milega. Session ke doran upar banner " +
            "hamesha nazar ayega aur \"Band karo\" se kabhi bhi band " +
            "kar sakte hain. Password/OTP aap khud likhenge, admin " +
            "(UAC) ijazat bhi aap apne laptop par denge. Har action " +
            "ka record neeche log mein banta rahega.", 11f));
        Row(hostCard, new WrapLabel(
            RemoteHelpPolicy.ConsentWarning, 11f, bold: true));
        _helpRelayBox = new TextBox
        {
            Text = _host.Settings.RelayUrl,
            PlaceholderText = "https://...workers.dev",
        };
        Theme.StyleTextBox(_helpRelayBox);
        Row(hostCard, FormRow("Relay URL (ek dafa)", _helpRelayBox));
        Row(hostCard, _helpCodeLabel);
        Row(hostCard, _helpHostStatus);
        var makeCode = Primary("Madad ka code banao", icon: "pairing");
        makeCode.Click += async (_, _) =>
        {
            SaveHelpRelayUrl();
            _helpHostStatus.Text = await _helpHost!.StartAsync(
                _helpRelayBox!.Text);
            RefreshRemoteHelpPage();
        };
        var stopHelp = Primary("Band karo", variant: "danger");
        stopHelp.Click += async (_, _) =>
        {
            await _helpHost!.StopAsync("host_stop");
            RefreshRemoteHelpPage();
        };
        Row(hostCard, ButtonRow(makeCode, stopHelp));
        _helpLogList = new ListBox();
        Theme.StyleList(_helpLogList, 140);
        Row(hostCard, FieldLabel("Remote Help log (har action ka record)"));
        Row(hostCard, _helpLogList);

        // ---------- Madad karo (controller) ----------
        var controlCard = Card(stack,
            "Madad karo — team member ka laptop theek karo",
            "Code likho, host ki ijazat ka intezar karo, phir full control",
            icon: "kaam", tile: Theme.Success);
        _helpJoinCodeBox = new TextBox
        {
            PlaceholderText = "ABCD-EFGH",
        };
        Theme.StyleTextBox(_helpJoinCodeBox, mono: true);
        Row(controlCard, FormRow("Host ka code", _helpJoinCodeBox));
        _helpNameBox = new TextBox { Text = "Aamir" };
        Theme.StyleTextBox(_helpNameBox);
        Row(controlCard, FormRow("Aap ka naam (consent screen par)",
            _helpNameBox));
        Row(controlCard, _helpControllerStatus);
        var join = Primary("Join karo", icon: "pairing");
        join.Click += async (_, _) =>
        {
            SaveHelpRelayUrl();
            _helpControllerStatus.Text =
                await _helpController!.JoinAsync(
                    _helpRelayBox!.Text, _helpJoinCodeBox!.Text,
                    _helpNameBox!.Text, _host.Settings.DeviceName);
            RefreshRemoteHelpPage();
        };
        var endSession = Primary("Session band karo",
            variant: "danger");
        endSession.Click += async (_, _) =>
        {
            _helpControllerStatus.Text =
                await _helpController!.EndAsync();
            RefreshRemoteHelpPage();
        };
        Row(controlCard, ButtonRow(join, endSession));

        _helpScreen = new PictureBox
        {
            Height = 360,
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Theme.SlateBg,
            BorderStyle = BorderStyle.FixedSingle,
            Cursor = Cursors.Cross,
        };
        _helpScreen.MouseClick += async (_, e) =>
            await HelpScreenClickAsync(e);
        Row(controlCard, FieldLabel(
            "Host ki screen (tasveer par click = wahan click, " +
            "right click = right click)"));
        Row(controlCard, _helpScreen);
        var shot = Primary("Screen dekho", variant: "secondary");
        shot.Click += async (_, _) => await HelpScreenshotAsync();
        _helpAutoScreen = Check("Har 2 second screen taaza karo", false);
        Row(controlCard, ButtonRow(shot));
        Row(controlCard, _helpAutoScreen);

        _helpTypeBox = new TextBox
        {
            PlaceholderText = "Host ke laptop par likhne wala text",
        };
        Theme.StyleTextBox(_helpTypeBox);
        Row(controlCard, FormRow("Text likho", _helpTypeBox));
        var typeBtn = Primary("Likho", variant: "secondary");
        typeBtn.Click += async (_, _) =>
        {
            if (_helpTypeBox!.Text.Length == 0) return;
            await HelpSendAsync(CommandTypes.KeyboardType,
                new JsonObject { ["text"] = _helpTypeBox.Text });
        };
        var enterBtn = Primary("Enter", variant: "secondary");
        enterBtn.Click += async (_, _) => await HelpSendAsync(
            CommandTypes.KeyboardKey,
            new JsonObject { ["key"] = "enter" });
        var escBtn = Primary("Esc", variant: "secondary");
        escBtn.Click += async (_, _) => await HelpSendAsync(
            CommandTypes.KeyboardKey,
            new JsonObject { ["key"] = "escape" });
        var tabBtn = Primary("Tab", variant: "secondary");
        tabBtn.Click += async (_, _) => await HelpSendAsync(
            CommandTypes.KeyboardKey,
            new JsonObject { ["key"] = "tab" });
        Row(controlCard, ButtonRow(typeBtn, enterBtn, escBtn, tabBtn));

        _helpAppBox = new TextBox
        {
            PlaceholderText = "App/installer ka naam ya path",
        };
        Theme.StyleTextBox(_helpAppBox);
        Row(controlCard, FormRow("App kholo", _helpAppBox));
        var appBtn = Primary("Kholo", variant: "secondary");
        appBtn.Click += async (_, _) =>
        {
            if (_helpAppBox!.Text.Trim().Length == 0) return;
            await HelpSendAsync(CommandTypes.AppOpen,
                new JsonObject
                {
                    ["target"] = _helpAppBox.Text.Trim(),
                    ["elevated"] = _helpShellElevated?.Checked == true,
                });
        };
        Row(controlCard, ButtonRow(appBtn));

        _helpShellBox = new TextBox
        {
            PlaceholderText =
                "PowerShell command (driver/settings/network theek karne ke liye)",
            Multiline = true,
            Height = 64,
        };
        Theme.StyleTextBox(_helpShellBox, mono: true);
        Row(controlCard, FormRow("Command chalao", _helpShellBox));
        _helpShellElevated = Check(
            "Admin haq se chalao (UAC ijazat host apne laptop par dega)",
            false);
        Row(controlCard, _helpShellElevated);
        var shellBtn = Primary("Command chalao", variant: "secondary");
        shellBtn.Click += async (_, _) =>
        {
            if (_helpShellBox!.Text.Trim().Length == 0) return;
            await HelpSendAsync(CommandTypes.ShellRun,
                new JsonObject
                {
                    ["shell"] = "powershell",
                    ["script"] = _helpShellBox.Text,
                    ["elevated"] =
                        _helpShellElevated?.Checked == true,
                }, timeoutSec: 180);
        };
        Row(controlCard, ButtonRow(shellBtn));
        Row(controlCard, _helpResultLabel);
        Row(controlCard, new WrapLabel(
            "Mana kaam: host ka password/OTP likhna, payment, aur " +
            "koi bhi ghalat kaam kabhi nahi hoga. Sensitive kaam " +
            "(delete, restart, admin) par host apne laptop par " +
            "ijazat dega.", 10.5f, muted: true));

        // Page dobara bane (rollback retry) to purana timer band.
        _helpPollTimer?.Stop();
        _helpPollTimer?.Dispose();
        _helpPollTimer = new System.Windows.Forms.Timer
        {
            Interval = 2000,
        };
        _helpPollTimer.Tick += async (_, _) =>
        {
            if (_helpController is { State: "consent_pending" })
            {
                _helpControllerStatus.Text =
                    await _helpController.PollStateAsync();
                if (_helpController.IsActive)
                    await HelpScreenshotAsync();
            }
            else if (_helpController is { IsActive: true } &&
                     _helpAutoScreen?.Checked == true)
            {
                await HelpScreenshotAsync();
            }
            RefreshRemoteHelpPage();
        };
        _helpPollTimer.Start();
        RefreshRemoteHelpPage();
    }

    private void WireRemoteHelp()
    {
        if (_helpWired) return;
        _helpWired = true;
        _helpHost = new RemoteHelpHostClient(_host);
        _helpController = new RemoteHelpControllerClient();
        _helpHost.StateChanged += () =>
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(RefreshRemoteHelpPage);
        };
        _helpHost.ConsentRequested += () =>
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(async () => await ShowHelpConsentAsync());
        };
        _host.RemoteHelp.StateChanged += () =>
        {
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(RefreshRemoteHelpPage);
        };
        // Sensitive/admin kaam ki host ijazat prompt. Dispatcher
        // thread yahan rukta hai; prompt UI thread par khulta hai;
        // jawab na aye to dispatcher khud mana kar deta hai.
        _host.RemoteHelpApproval = (command, reason) =>
        {
            var completion = new TaskCompletionSource<bool>();
            void Show()
            {
                try
                {
                    // App tray mein chhupi ho to bhi prompt samne aye.
                    if (WindowState == FormWindowState.Minimized)
                        WindowState = FormWindowState.Normal;
                    this.Show();
                    BringToFront();
                    Activate();
                    using var prompt =
                        RemoteHelpPromptForm.SensitiveApproval(
                            _host.RemoteHelp.Session.ControllerName,
                            RemoteHelpPolicy.ApprovalText(
                                command, reason));
                    prompt.ShowDialog(this);
                    completion.TrySetResult(prompt.Approved);
                }
                catch
                {
                    completion.TrySetResult(false);
                }
            }
            if (IsHandleCreated && !IsDisposed)
                BeginInvoke(Show);
            else
                completion.TrySetResult(false);
            return completion.Task;
        };
    }

    private async Task ShowHelpConsentAsync()
    {
        // Consent screen sab se samne: app samne lao, phir modal.
        try
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            Show();
            BringToFront();
            Activate();
        }
        catch { }
        using var prompt = RemoteHelpPromptForm.Consent(
            _host.RemoteHelp.Session);
        prompt.ShowDialog(this);
        if (prompt.Approved)
            await _helpHost!.GrantConsentAsync();
        else
            await _helpHost!.RejectConsentAsync();
        RefreshRemoteHelpPage();
    }

    private void SaveHelpRelayUrl()
    {
        var url = _helpRelayBox?.Text.Trim() ?? "";
        if (url.Length > 0 &&
            !string.Equals(url, _host.Settings.RelayUrl,
                StringComparison.OrdinalIgnoreCase))
        {
            _host.Settings.RelayUrl = url;
            _host.SaveSettings();
        }
    }

    private void RefreshRemoteHelpPage()
    {
        if (IsDisposed) return;
        var session = _host.RemoteHelp.Session;
        _helpCodeLabel.Text = session.State ==
                RemoteHelpState.WaitingJoin &&
            session.Code is not null
            ? "Code: " + session.Code
            : "";
        if (_helpHost is not null &&
            _helpHostStatus.Text != _helpHost.StatusText)
            _helpHostStatus.Text = _helpHost.StatusText;
        if (_helpController is not null &&
            _helpControllerStatus.Text != _helpController.StatusText)
            _helpControllerStatus.Text = _helpController.StatusText;

        // Banner: sirf Active session mein, hamesha nazar.
        if (session.State == RemoteHelpState.Active)
        {
            _helpBanner ??= new RemoteHelpBannerForm(_host,
                async () =>
                {
                    await _helpHost!.StopAsync("host_stop");
                    RefreshRemoteHelpPage();
                });
            _helpBanner.RefreshBanner();
        }
        else if (_helpBanner is not null)
        {
            _helpBanner.CloseBanner();
            _helpBanner.Dispose();
            _helpBanner = null;
        }

        if (_helpLogList is not null)
        {
            var lines = _host.RemoteHelp.Log.ReadTail(50);
            _helpLogList.BeginUpdate();
            _helpLogList.Items.Clear();
            foreach (var line in lines)
                _helpLogList.Items.Add(HelpLogLine(line));
            if (_helpLogList.Items.Count > 0)
                _helpLogList.TopIndex = _helpLogList.Items.Count - 1;
            _helpLogList.EndUpdate();
        }
    }

    private static string HelpLogLine(string json)
    {
        try
        {
            var node = JsonNode.Parse(json) as JsonObject;
            if (node is null) return json;
            string S(string key) =>
                node[key]?.GetValue<string>() ?? "";
            var time = S("timeUtc");
            if (DateTimeOffset.TryParse(time, out var at))
                time = at.ToLocalTime().ToString("HH:mm:ss");
            var what = S("commandType") is { Length: > 0 } type
                ? type
                : S("event");
            var ok = node["ok"] is JsonValue v &&
                     v.TryGetValue<bool>(out var b)
                ? b ? " ✔" : " ✖"
                : "";
            var detail = S("detail");
            return time + "  " + what + ok +
                   (detail.Length > 0 ? " — " + detail : "");
        }
        catch { return json; }
    }

    private async Task HelpSendAsync(string type, JsonObject parameters,
        int timeoutSec = 60)
    {
        if (_helpController is null) return;
        if (!_helpController.IsActive)
        {
            _helpControllerStatus.Text =
                await _helpController.PollStateAsync();
            if (!_helpController.IsActive)
            {
                _helpResultLabel.Text =
                    "Host ki ijazat abhi nahi mili, command nahi gaya.";
                return;
            }
        }
        _helpResultLabel.Text = "Command ja raha hai: " + type + " …";
        var result = await _helpController.SendCommandAsync(
            type, parameters, timeoutSec: timeoutSec);
        _helpResultLabel.Text = HelpResultText(type, result);
        if (result.Ok && type != CommandTypes.Screenshot)
            await HelpScreenshotAsync();
    }

    private static string HelpResultText(string type, ResultObj result)
    {
        if (!result.Ok)
            return "Nahi hua (" + (result.Error?.Code ?? "?") + "): " +
                   (result.Error?.Message ?? "");
        var data = result.Data as JsonObject;
        if (type == CommandTypes.ShellRun && data is not null)
        {
            var stdout = data["stdout"]?.GetValue<string>() ?? "";
            var stderr = data["stderr"]?.GetValue<string>() ?? "";
            var exit = data["exitCode"]?.GetValue<int>() ?? 0;
            var text = (stdout + stderr).Trim();
            if (text.Length > 1200) text = text[..1200] + "…";
            return "Command ho gaya (exit " + exit + ")" +
                   (text.Length > 0 ? ":\n" + text : ".");
        }
        return "Ho gaya: " + type;
    }

    private async Task HelpScreenshotAsync()
    {
        if (_helpController is null || _helpScreenBusy ||
            !_helpController.IsActive || _helpScreen is null)
            return;
        _helpScreenBusy = true;
        try
        {
            var result = await _helpController.SendCommandAsync(
                CommandTypes.Screenshot,
                new JsonObject
                {
                    ["maxWidth"] = 1280,
                    ["quality"] = 65,
                }, timeoutSec: 30);
            if (!result.Ok || result.Data is not JsonObject data)
            {
                _helpResultLabel.Text =
                    HelpResultText(CommandTypes.Screenshot, result);
                return;
            }
            var base64 = data["imageBase64"]?.GetValue<string>();
            if (string.IsNullOrEmpty(base64)) return;
            var bytes = Convert.FromBase64String(base64);
            using var stream = new MemoryStream(bytes);
            var image = Image.FromStream(stream);
            var old = _helpScreen.Image;
            _helpScreen.Image = image;
            old?.Dispose();
            int I(string key) => data[key]?.GetValue<int>() ?? 0;
            _helpShotMeta = (I("width"), I("height"),
                I("regionWidth"), I("regionHeight"),
                I("originX"), I("originY"));
        }
        catch (Exception ex)
        {
            _helpResultLabel.Text = "Screen nahi ayi: " + ex.Message;
        }
        finally { _helpScreenBusy = false; }
    }

    private async Task HelpScreenClickAsync(MouseEventArgs e)
    {
        if (_helpScreen?.Image is null || _helpShotMeta is null)
            return;
        var (imageW, imageH, regionW, regionH, originX, originY) =
            _helpShotMeta.Value;
        if (imageW <= 0 || imageH <= 0) return;
        // PictureBox Zoom: tasveer beech mein, kinare khali.
        var box = _helpScreen.ClientSize;
        var scale = Math.Min((double)box.Width / imageW,
            (double)box.Height / imageH);
        var shownW = imageW * scale;
        var shownH = imageH * scale;
        var offsetX = (box.Width - shownW) / 2;
        var offsetY = (box.Height - shownH) / 2;
        var imageX = (e.X - offsetX) / scale;
        var imageY = (e.Y - offsetY) / scale;
        if (imageX < 0 || imageY < 0 ||
            imageX > imageW || imageY > imageH)
            return;
        await HelpSendAsync(CommandTypes.MouseClick, new JsonObject
        {
            ["imageX"] = (int)Math.Round(imageX),
            ["imageY"] = (int)Math.Round(imageY),
            ["imageWidth"] = imageW,
            ["imageHeight"] = imageH,
            ["regionWidth"] = regionW,
            ["regionHeight"] = regionH,
            ["originX"] = originX,
            ["originY"] = originY,
            ["button"] = e.Button == MouseButtons.Right
                ? "right" : "left",
            ["count"] = 1,
        });
    }
}
