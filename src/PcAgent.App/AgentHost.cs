using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Glue: settings, DPAPI secrets, device identity, dispatcher, security
/// monitor, relay + loopback transports, pairing flows, updates.
/// Data lives in %AppData%\PcAgent. Secrets never touch settings.json/logs.
/// </summary>
public sealed class AgentHost : IDisposable
{
    public string DataDir { get; }
    public AgentSettings Settings { get; private set; }
    public DeviceIdentity Identity { get; }
    public string DeviceId => Identity.DeviceId;
    public bool IsPaired => _sharedSecret is not null;
    public string? DeviceToken { get; private set; }
    public EmergencyStopState Stop { get; } = new();
    public SecurityMonitor Security { get; }
    public ActivityLog ActivityLog { get; }
    public CommandDispatcher Dispatcher { get; }
    public WindowsOsLayer Os { get; } = new();
    public RelayClient Relay { get; }
    public LoopbackServer Loopback { get; }
    public UpdateChecker UpdateChecker { get; } = new();
    public PairingSession Pairing { get; } = new();
    /// <summary>Email-OTP verified session (chat gate). Starts unverified.</summary>
    public OtpSessionState OtpSession { get; } = new();
    /// <summary>Direct-mode OTP service (owner SMTP). Relay mode verifies
    /// through the relay instead; both enforce the same rules.</summary>
    public OtpService Otp { get; }
    /// <summary>Durable task checkpoints (DPAPI-protected at rest).</summary>
    public TaskCheckpointManager Tasks { get; }
    public WorkspaceManager Workspaces { get; }
    public ConnectorRegistry Connectors { get; }
    /// <summary>Health monitor: solve-first; shutdown only extreme danger.</summary>
    public HealthMonitor Health { get; }
    /// <summary>Muse-like shell (chats/memory/goals/schedules/
    /// proactive/approvals). Brain stays in Muse via relay.</summary>
    public ShellManager Shell { get; }
    private readonly CancellationTokenSource _healthLoopCts = new();
    /// <summary>Last OTP status line for the UI (never contains a code).</summary>
    public string OtpStatusText { get; private set; } =
        "OTP session band hai. Chat ka kaam OTP verify ke baad shuru hoga.";

    private byte[]? _sharedSecret;
    private readonly EnvelopeProcessor _envelopeProcessor;
    private string? _directPairingCode;

    public event Action? StateChanged;

    private string SettingsPath => Path.Combine(DataDir, "settings.json");
    private string SecretPath => Path.Combine(DataDir, "shared-secret.bin");
    private string TokenPath => Path.Combine(DataDir, "device-token.bin");
    private string RsaPath => Path.Combine(DataDir, "device-rsa.bin");
    private string SmtpPasswordPath => Path.Combine(DataDir, "smtp-password.bin");

    public AgentHost()
    {
        DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcAgent");
        Directory.CreateDirectory(DataDir);
        Settings = AgentSettings.Load(SettingsPath);
        if (string.IsNullOrWhiteSpace(Settings.DeviceId))
            Settings.DeviceId = Guid.NewGuid().ToString();
        if (string.IsNullOrWhiteSpace(Settings.DeviceName))
            Settings.DeviceName = Environment.MachineName;
        Settings.Save(SettingsPath);

        Identity = LoadOrCreateIdentity(Settings.DeviceId);
        var secret = DpapiStore.LoadProtected(SecretPath);
        if (secret is { Length: 32 }) _sharedSecret = secret;
        var token = DpapiStore.LoadProtected(TokenPath);
        if (token is not null) DeviceToken = System.Text.Encoding.UTF8.GetString(token);
        if (IsPaired) Pairing.MarkPairedFromStorage();

        ActivityLog = new ActivityLog(Path.Combine(DataDir, "activity.jsonl"));
        Security = new SecurityMonitor(
            new SecurityLog(Path.Combine(DataDir, "security.jsonl")));
        var smtpSender = new SmtpEmailSender(() => Settings, LoadSmtpPassword);
        Otp = new OtpService(
            smtpSender,
            () => Settings.OtpEmail,
            OtpSession,
            logEvent: (evt, detail) =>
                Security.Record(evt, evt.Contains("fail") || evt.Contains("burned")
                    ? "medium" : "info", null, null, detail));
        Tasks = new TaskCheckpointManager(
            new ProtectedJsonStore<TaskStoreDocument>(
                Path.Combine(DataDir, "tasks.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect),
            logEvent: (evt, detail) =>
                Security.Record(evt, "info", null, null, detail));
        Workspaces = new WorkspaceManager(
            new ProtectedJsonStore<WorkspaceStoreDocument>(
                Path.Combine(DataDir, "workspaces.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect),
            DataDir,
            logEvent: (evt, detail) =>
                Security.Record(evt, "info", null, null, detail));
        Connectors = new ConnectorRegistry(
            new ProtectedJsonStore<ConnectorStoreDocument>(
                Path.Combine(DataDir, "connectors.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect),
            logEvent: (evt, detail) =>
                Security.Record(evt, "info", null, null, detail));
        Shell = new ShellManager(
            new ProtectedJsonStore<ShellStoreDocument>(
                Path.Combine(DataDir, "shell.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect),
            DataDir);
        var dispatcherOptions = new DispatcherOptions
        {
            Shell = Shell,
            Tasks = Tasks,
            Workspaces = Workspaces,
            Connectors = Connectors,
            Os = Os,
            Settings = () => Settings,
            IsPaired = () => IsPaired,
            DeviceName = Settings.DeviceName,
            Stop = Stop,
            Session = OtpSession,
            Log = ActivityLog,
            Security = Security,
            EvidenceDirectory = Path.Combine(DataDir, "evidence"),
        };
        Health = CommandDispatcher.CreateDefaultHealth(dispatcherOptions,
            email: smtpSender,
            stateStore: new ProtectedJsonStore<HealthStateDocument>(
                Path.Combine(DataDir, "health.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect));
        dispatcherOptions.Health = Health;
        Dispatcher = new CommandDispatcher(dispatcherOptions);
        // Crash/restart recovery: interrupted active tasks pause at their
        // checkpoint; resume needs a fresh OTP. (Session expiry alone
        // never pauses a running approved task.)
        Tasks.RecoverInterrupted();
        _envelopeProcessor = new EnvelopeProcessor(
            Dispatcher, () => _sharedSecret, DeviceId);
        Relay = new RelayClient(this);
        Loopback = new LoopbackServer(this);
        Stop.Changed += stopped =>
        {
            // Emergency STOP halts immediately, pauses running tasks at the
            // current step, and kills any verified OTP session.
            if (stopped)
            {
                Tasks.PauseActive("emergency_stop");
                RevokeOtpSessionLocal("STOP dabane par OTP session band kar diya gaya.");
            }
            StateChanged?.Invoke();
        };
    }

    private DeviceIdentity LoadOrCreateIdentity(string deviceId)
    {
        var rsa = RSA.Create(2048);
        var stored = DpapiStore.LoadProtected(RsaPath);
        if (stored is not null)
        {
            try { rsa.ImportPkcs8PrivateKey(stored, out _); }
            catch { /* corrupt key: regenerate below */ }
            return new DeviceIdentity(deviceId, rsa);
        }
        DpapiStore.SaveProtected(RsaPath, rsa.ExportPkcs8PrivateKey());
        return new DeviceIdentity(deviceId, rsa);
    }

    public void StartTransports()
    {
        // Boot rule: agent auto-starts on boot/login (default ON) and
        // re-checks PC health FIRST. Still critical = alert + resume
        // blocked; safe = shutdown reason + paused tasks shown, resume
        // after fresh OTP at the exact step.
        ApplyStartWithWindows(Settings.StartWithWindows);
        _ = BootCheckThenStartAsync();
    }

    private async Task BootCheckThenStartAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(
                TimeSpan.FromSeconds(90));
            await Health.BootCheckAsync(cts.Token);
        }
        catch (Exception ex)
        {
            Security.Record("health_boot_check_failed", "medium", null, null,
                "Boot health check fail: " + ex.Message);
        }
        StateChanged?.Invoke();
        try { Loopback.Start(); }
        catch (Exception ex)
        {
            Security.Record("transport_error", "medium", null, null,
                "Loopback server start nahi hua: " + ex.Message);
        }
        Relay.Start();
        _ = HealthLoopAsync(_healthLoopCts.Token);
    }

    /// <summary>Periodic health evaluation + alert/countdown timing.</summary>
    private async Task HealthLoopAsync(CancellationToken ct)
    {
        int tick = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                await Health.TickAsync(ct);
                if (++tick % 12 == 0) // sensor check every ~60 seconds
                {
                    await Health.CheckOnceAsync(ct);
                    foreach (var due in Shell.TickSchedules())
                        Security.Record("schedule_due", "info", null, null,
                            $"Schedule ka waqt ho gaya: {due.Title} " +
                            "(sirf approved scope chalega).");
                    var summary = Shell.BuildProactiveSummary(
                        Health.SummaryText(), Tasks.Paused().Count,
                        Tasks.List().Count(task => task.ReportQueued));
                    if (Shell.ShouldSendProactive(summary, Stop.IsStopped))
                    {
                        Shell.PostChatMessage("main", "assistant", summary);
                        Security.Record("proactive_checkin", "info", null,
                            null, "Proactive check-in main chat mein bheja gaya.");
                    }
                }
                StateChanged?.Invoke();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Security.Record("health_loop_error", "medium", null, null,
                    "Health loop error: " + ex.Message);
            }
        }
    }

    /// <summary>Local health response (app buttons = physical presence).</summary>
    public async Task<string> RespondHealthLocalAsync(string response)
    {
        try
        {
            var result = await Health.RespondAsync(response,
                CommandOrigin.Local, verifiedSession: true, local: true);
            StateChanged?.Invoke();
            return result.Message;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ---------------- pairing ----------------

    /// <summary>Relay flow: user typed the code Muse showed; claim via relay.</summary>
    public string PairWithRelayCode(string code)
    {
        if (string.IsNullOrWhiteSpace(Settings.RelayUrl))
            return "Pehle Settings mein Relay URL likh kar Save karein.";
        if (!Pairing.BeginClaim(code))
        {
            Security.FailedPairing(null, "App mein ghalat format ka pairing code likha gaya.");
            return "Code ghalat lag raha hai — XXXX-XXXX format mein dobara likhein.";
        }
        Relay.ClaimWithCode(code);
        StateChanged?.Invoke();
        return "Code bhej diya hai, pairing ka intezar karein...";
    }

    /// <summary>
    /// Direct flow: app generates + displays a code; user gives it to Muse;
    /// controller POSTs {code, payload} to loopback /pair.
    /// </summary>
    public string GenerateDirectPairingCode()
    {
        var chars = new char[8];
        for (int i = 0; i < chars.Length; i++)
            chars[i] = PairingSession.Alphabet[
                RandomNumberGenerator.GetInt32(PairingSession.Alphabet.Length)];
        _directPairingCode = new string(chars);
        Pairing.BeginClaim(_directPairingCode);
        StateChanged?.Invoke();
        return PairingSession.FormatCode(_directPairingCode);
    }

    public string? CurrentDirectCode =>
        _directPairingCode is null ? null : PairingSession.FormatCode(_directPairingCode);

    /// <summary>Relay pairing_payload arrived; decrypt with the typed code.</summary>
    public (string EnvelopeJson, string Signature)? AcceptPairingPayload(
        PairingPayloadWire wire, string? sourceIp)
    {
        Pairing.MarkClaimed();
        var data = Pairing.AcceptPayload(wire);
        if (data is null)
        {
            Security.FailedPairing(sourceIp,
                "Pairing payload decrypt nahi hua (ghalat code ya kharab data).");
            StateChanged?.Invoke();
            return null;
        }
        StorePairingSecret(data);
        return BuildHello();
    }

    /// <summary>Direct /pair: code must match the one shown in the app.</summary>
    public (string EnvelopeJson, string Signature)? AcceptDirectPairing(
        string code, PairingPayloadWire wire, string? sourceIp)
    {
        var normalized = PairingCrypto.NormalizeCode(code);
        if (_directPairingCode is null ||
            !CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(normalized.PadRight(8)),
                System.Text.Encoding.ASCII.GetBytes(_directPairingCode.PadRight(8))))
        {
            Security.FailedPairing(sourceIp,
                "Direct pairing code app wale code se match nahi hua.");
            return null;
        }
        var data = Pairing.AcceptPayload(wire);
        if (data is null)
        {
            Security.FailedPairing(sourceIp, "Direct pairing payload decrypt nahi hua.");
            _directPairingCode = null;
            StateChanged?.Invoke();
            return null;
        }
        _directPairingCode = null; // single use
        StorePairingSecret(data);
        return BuildHello();
    }

    private void StorePairingSecret(PairingPayloadData data)
    {
        _sharedSecret = Convert.FromBase64String(data.SharedSecret);
        DpapiStore.SaveProtected(SecretPath, _sharedSecret);
        Settings.ControllerName = data.ControllerName;
        Settings.Save(SettingsPath);
        Security.Record("paired", "info", null, data.ControllerName,
            "Pairing mukammal ho gayi.");
        StateChanged?.Invoke();
    }

    /// <summary>Device hello: encrypted envelope (kind "result") + RSA signature.</summary>
    public (string EnvelopeJson, string Signature) BuildHello()
    {
        var hello = new
        {
            deviceId = DeviceId,
            deviceName = Settings.DeviceName,
            appVersion = AppVersion.Current,
            publicKey = Identity.PublicKeyB64,
        };
        var envelope = EnvelopeCrypto.Encrypt("result", Guid.NewGuid().ToString(),
            DeviceId, JsonSerializer.Serialize(hello, JsonUtil.Options), _sharedSecret!);
        return (EnvelopeCrypto.Serialize(envelope), Identity.SignHello());
    }

    public void StoreDeviceToken(string token)
    {
        DeviceToken = token;
        DpapiStore.SaveProtected(TokenPath, System.Text.Encoding.UTF8.GetBytes(token));
    }

    /// <summary>Local unpair: deletes stored secret + token. Relay record is controller-side.</summary>
    public void Unpair()
    {
        _sharedSecret = null;
        DeviceToken = null;
        _directPairingCode = null;
        try { File.Delete(SecretPath); } catch { }
        try { File.Delete(TokenPath); } catch { }
        Pairing.Unpair();
        Tasks.PauseActive("unpair");
        Otp.RevokeSession("Unpair par OTP session band kar diya gaya.");
        Relay.Stop();
        Security.Record("unpaired", "info", null, null, "User ne app se unpair kiya.");
        StateChanged?.Invoke();
    }

    // ---------------- command intake ----------------

    /// <summary>Shared by relay + loopback. Records auth failures in security log.</summary>
    public async Task<string?> HandleEnvelopeJsonAsync(string envelopeJson,
        string? sourceIp, CancellationToken ct)
    {
        var (resultJson, error) = await _envelopeProcessor.HandleAsync(envelopeJson, ct);
        if (error is not null)
        {
            switch (error)
            {
                case "wrong_device":
                    Security.UnknownDevice(sourceIp, TryReadDeviceId(envelopeJson));
                    break;
                case "decrypt_failed":
                case "not_paired":
                    Security.AuthFailure(sourceIp,
                        "Command envelope verify nahi hua (" + error + "), reject kar diya.");
                    break;
                case "duplicate_envelope":
                case "stale_timestamp":
                    Security.AuthFailure(sourceIp,
                        "Replay/purana envelope reject hua (" + error + ").");
                    break;
            }
        }
        return resultJson;
    }

    private static string? TryReadDeviceId(string envelopeJson)
    {
        try
        {
            var root = JsonDocument.Parse(envelopeJson).RootElement;
            return root.TryGetProperty("deviceId", out var d) ? d.GetString() : null;
        }
        catch { return null; }
    }

    // ---------------- email OTP session ----------------
    // OTP email is set ONLY here (local UI). Verification is ONLY here
    // (local UI). No remote command can read/change the email or verify.

    private string? LoadSmtpPassword()
    {
        var bytes = DpapiStore.LoadProtected(SmtpPasswordPath);
        return bytes is null ? null : System.Text.Encoding.UTF8.GetString(bytes);
    }

    public void SaveSmtpPasswordLocal(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            try { File.Delete(SmtpPasswordPath); } catch { }
            return;
        }
        DpapiStore.SaveProtected(SmtpPasswordPath,
            System.Text.Encoding.UTF8.GetBytes(password));
    }

    /// <summary>Local UI only: set/change the one OTP email address.</summary>
    public string SaveOtpEmailLocal(string email)
    {
        var clean = EmailUtil.Normalize(email);
        if (clean.Length > 0 && !EmailUtil.IsValid(clean))
            return "Email theek nahi lag rahi. Sahi email likh kar save karein.";
        Settings.OtpEmail = clean;
        Settings.Save(SettingsPath);
        // Any old session was verified against the old address: kill it.
        RevokeOtpSessionLocal("OTP email badalne par purana session band kar diya gaya.");
        Relay.RegisterOtpEmail();
        Security.Record("otp_email_registered", "info", null, null,
            clean.Length == 0
                ? "OTP email hata diya gaya (app se)."
                : "OTP email app se set hua: " + EmailUtil.Mask(clean));
        OtpStatusText = clean.Length == 0
            ? "OTP email set nahi hai. Chat ka kaam band rahega."
            : "OTP email save ho gayi: " + EmailUtil.Mask(clean);
        StateChanged?.Invoke();
        return OtpStatusText;
    }

    /// <summary>Ask for an OTP email (relay provider, else owner SMTP).</summary>
    public async Task<string> RequestOtpAsync()
    {
        if (Relay.IsConnected)
        {
            Relay.RequestOtp();
            OtpStatusText = "OTP manga hai, email check karein...";
            StateChanged?.Invoke();
            return OtpStatusText;
        }
        var result = await Otp.IssueAsync();
        OtpStatusText = result.Message;
        StateChanged?.Invoke();
        return OtpStatusText;
    }

    /// <summary>Local UI only: verify the code the user read from email.</summary>
    public string VerifyOtpLocal(string code)
    {
        if (Relay.IsConnected)
        {
            Relay.VerifyOtp(code);
            OtpStatusText = "Code check ho raha hai...";
            StateChanged?.Invoke();
            return OtpStatusText;
        }
        var result = Otp.VerifyLocal(code);
        OtpStatusText = result.Message;
        StateChanged?.Invoke();
        return OtpStatusText;
    }

    /// <summary>Relay confirmed a verified session; mirror it locally.</summary>
    public void ApplyRelayOtpSession(string? sessionId, DateTimeOffset verifiedAt,
        DateTimeOffset expiresAt, DateTimeOffset freshUntil, string maskedEmail)
    {
        OtpSession.MarkVerified(sessionId ?? Guid.NewGuid().ToString(),
            verifiedAt, expiresAt, freshUntil, maskedEmail);
        OtpStatusText = "OTP theek hai ✔ Chat session 30 minute ke liye khul gaya hai.";
        Security.Record("otp_verified", "info", null, null,
            "OTP verify ho gaya (relay); chat session khul gaya.");
        StateChanged?.Invoke();
    }

    public void OnRelayOtpMessage(string statusText, bool isError)
    {
        OtpStatusText = statusText;
        Security.Record(isError ? "otp_verify_failed" : "otp_issued",
            isError ? "medium" : "info", null, null, statusText);
        StateChanged?.Invoke();
    }

    /// <summary>Logout/STOP: kill the session locally and at the relay.</summary>
    public void RevokeOtpSessionLocal(string reason)
    {
        // Explicit logout/STOP/email-change pauses running tasks.
        // Natural session expiry does NOT pause an approved running task:
        // it completes inside its scope (user correction 2026-12-24).
        Tasks.PauseActive("session_revoked");
        bool wasVerified = OtpSession.IsVerified();
        Otp.RevokeSession(reason);
        Relay.RevokeOtpSession();
        if (wasVerified)
            OtpStatusText = "OTP session band kar diya gaya hai.";
        StateChanged?.Invoke();
    }

    // ---------------- settings / startup / update ----------------

    public void SaveSettings()
    {
        Settings.Save(SettingsPath);
        ApplyStartWithWindows(Settings.StartWithWindows);
        StateChanged?.Invoke();
    }

    public void ApplyStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run");
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? Application.ExecutablePath;
                key.SetValue("PcAgent", $"\"{exe}\" --tray");
            }
            else key.DeleteValue("PcAgent", throwOnMissingValue: false);
        }
        catch { /* registry failure must not crash settings save */ }
    }

    /// <summary>One-tap update: download installer asset, launch it, exit.</summary>
    public async Task<string> DownloadAndLaunchUpdateAsync(string installerUrl)
    {
        var dest = Path.Combine(Path.GetTempPath(), "PcAgent-Setup.exe");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PcAgent/" + AppVersion.Current);
        var bytes = await http.GetByteArrayAsync(installerUrl);
        await File.WriteAllBytesAsync(dest, bytes);
        Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true });
        return dest;
    }

    /// <summary>Heuristic sweep; records labelled-heuristic events only.</summary>
    public async Task CheckSuspiciousProcessesAsync()
    {
        foreach (var (info, reason) in await Os.FindSuspiciousProcessesAsync(
                     CancellationToken.None))
            Security.SuspiciousProcess(info, reason);
    }

    public void Dispose()
    {
        _healthLoopCts.Cancel();
        Relay.Dispose();
        Loopback.Dispose();
        Identity.Dispose();
    }
}
