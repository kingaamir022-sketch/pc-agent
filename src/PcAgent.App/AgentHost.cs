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
    /// <summary>Crash guard: startup/crash log + safe-mode faisla.</summary>
    public StartupGuard StartupGuard { get; }
    /// <summary>Pichli launch crash hui thi to is launch mein sirf
    /// Home; prebuild/care/health band (v0.5.2).</summary>
    public bool SafeMode { get; }
    public AgentSettings Settings { get; private set; }
    public DeviceIdentity Identity { get; }
    public string DeviceId => Identity.DeviceId;
    public bool IsPaired => _sharedSecret is not null;
    public string? DeviceToken { get; private set; }
    /// <summary>STOP halat settings mein save hoti hai: restart/update ke
    /// baad bhi STOP rahega, khud ON kabhi nahi hoga. Dobara ON sirf
    /// is PC par app se (local UI).</summary>
    public EmergencyStopState Stop { get; }
    public SecurityMonitor Security { get; }
    public ActivityLog ActivityLog { get; }
    public CommandDispatcher Dispatcher { get; }
    /// <summary>v0.10.2 status patti + timer ka tracker:
    /// dispatcher isi mein kaam/step/gintee likhta hai, patti
    /// isi ka snapshot dikhati hai.</summary>
    public WorkStatusTracker WorkStatus { get; } = new();
    public WindowsOsLayer Os { get; } = new();
    public RelayClient Relay { get; }
    public LoopbackServer Loopback { get; }
    public UpdateChecker UpdateChecker { get; } = new();
    public PairingSession Pairing { get; } = new();
    /// <summary>Gmail+password login session (chat gate). Starts logged
    /// out; login sirf is PC par app UI se hota hai.</summary>
    public LoginSessionState LoginSession { get; } = new();
    /// <summary>Local login service: credential DPAPI-protected login.bin
    /// mein (hash+salt, password kabhi save nahi hota).</summary>
    public LoginService Login { get; }
    /// <summary>Durable task checkpoints (DPAPI-protected at rest).</summary>
    public TaskCheckpointManager Tasks { get; }
    public WorkspaceManager Workspaces { get; }
    public ConnectorRegistry Connectors { get; }
    /// <summary>Health monitor: solve-first; shutdown only extreme danger.</summary>
    public HealthMonitor Health { get; }
    /// <summary>"Har cheez ka khyal" guardian: halat dashboard, waqt
    /// par check, safe solve khud, backup, rozana report. State
    /// DPAPI-protected care.bin mein.</summary>
    public CareManager Care { get; }
    /// <summary>Muse-like shell (chats/memory/goals/schedules/
    /// proactive/approvals). Brain stays in Muse via relay.</summary>
    public ShellManager Shell { get; }
    /// <summary>Remote Help host session (team member ki madad):
    /// code + consent screen + banner + log. Secret sirf memory
    /// mein; app band = session band.</summary>
    public RemoteHelpHostManager RemoteHelp { get; }
    /// <summary>Sensitive/admin kaam par host ijazat prompt (UI
    /// lagata hai). Na ho to dispatcher mana kar deta hai.</summary>
    public Func<CommandObj, string, Task<bool>>? RemoteHelpApproval
    { get; set; }
    private readonly CancellationTokenSource _healthLoopCts = new();
    /// <summary>v0.7.5 live health history (Home strip + graph).</summary>
    public LiveHealthHistory LiveHistory { get; } = new();
    /// <summary>Editing Mode ki aakhri halat saade alfaaz mein
    /// (Home par saaf dikhti hai: kya band kiya, kyun).</summary>
    public string EditingModeStatus { get; private set; } =
        "Editing Mode tayyar hai.";
    public event Action? LiveHealthChanged;
    private Task? _careTickTask;
    /// <summary>Last login status line for the UI (password kabhi nahi).</summary>
    public string LoginStatusText { get; private set; } =
        "Login nahi hai. Chat ka kaam Login page se Gmail+password " +
        "login ke baad shuru hoga.";

    private byte[]? _sharedSecret;
    private readonly EnvelopeProcessor _envelopeProcessor;
    private string? _directPairingCode;

    public event Action? StateChanged;

    private string SettingsPath => Path.Combine(DataDir, "settings.json");
    private string SecretPath => Path.Combine(DataDir, "shared-secret.bin");
    private string TokenPath => Path.Combine(DataDir, "device-token.bin");
    private string RsaPath => Path.Combine(DataDir, "device-rsa.bin");

    private readonly StartupTiming? _timing;

    public AgentHost(bool safeMode = false,
        StartupGuard? startupGuard = null,
        StartupTiming? timing = null)
    {
        _timing = timing;
        SafeMode = safeMode;
        DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcAgent");
        try { Directory.CreateDirectory(DataDir); } catch { }
        StartupGuard = startupGuard ?? new StartupGuard(DataDir);
        // Har step startup.log mein (v0.5.3): crash ho to aakhri
        // step hi jagah bata dega. Har hissa apne andar mehfooz hai
        // (kharab file .bak, DPAPI fail par default) taake window
        // lazmi khule.
        StartupGuard.Step("host_settings");
        Settings = AgentSettings.Load(SettingsPath);
        var settingsChanged = false;
        if (string.IsNullOrWhiteSpace(Settings.DeviceId))
        {
            Settings.DeviceId = Guid.NewGuid().ToString();
            settingsChanged = true;
        }
        if (string.IsNullOrWhiteSpace(Settings.DeviceName))
        {
            Settings.DeviceName = Environment.MachineName;
            settingsChanged = true;
        }
        // v0.9.3: har launch par settings file dobara likhna
        // startup ke raaste mein fazool disk kaam tha.
        if (settingsChanged) Settings.Save(SettingsPath);
        _timing?.Mark("host_settings_done");
        // STOP restart/update ke baad bhi barqarar: halat settings se
        // aati hai aur har tabdeeli wahin save hoti hai.
        Stop = new EmergencyStopState(Settings.EmergencyStopped,
            persist: v =>
            {
                Settings.EmergencyStopped = v;
                if (!Settings.Save(SettingsPath))
                    StartupGuard.RecordError(
                        new IOException(
                            "STOP halat save nahi ho saki"),
                        "stop_persist");
            });

        StartupGuard.Step("host_identity");
        Identity = LoadOrCreateIdentity(Settings.DeviceId);
        StartupGuard.Step("host_pairing_secret");
        var secret = LoadProtectedOrQuarantine(SecretPath);
        if (secret is { Length: 32 }) _sharedSecret = secret;
        var token = LoadProtectedOrQuarantine(TokenPath);
        if (token is not null) DeviceToken = System.Text.Encoding.UTF8.GetString(token);
        if (IsPaired) Pairing.MarkPairedFromStorage();

        _timing?.Mark("host_identity_done");
        StartupGuard.Step("host_logs");
        ActivityLog = new ActivityLog(Path.Combine(DataDir, "activity.jsonl"));
        Security = new SecurityMonitor(
            new SecurityLog(Path.Combine(DataDir, "security.jsonl")));
        _timing?.Mark("host_logs_done");
        StartupGuard.Step("host_login");
        Login = new LoginService(
            new ProtectedJsonStore<LoginCredentialDocument>(
                Path.Combine(DataDir, "login.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect),
            LoginSession,
            () => DateTimeOffset.UtcNow,
            (evt, detail) =>
                Security.Record(evt, evt.Contains("fail") ||
                    evt.Contains("lock") ? "medium" : "info",
                    null, null, detail),
            // Startup par STOP ON ho to mehfooz session revoke:
            // STOP + login ek saath wali halat muwafiq nahi thi.
            emergencyStopped: Stop.IsStopped);
        // Session persist nakami status mein dikhe (khamosh nahi).
        Login.PersistStatusChanged += () =>
        {
            if (Login.SessionPersistFailed)
                LoginStatusText = Login.PersistStatusText;
            try { StateChanged?.Invoke(); } catch { }
        };
        if (LoginSession.IsLoggedIn())
            LoginStatusText =
                "Login hai ✔ Mehfooz session wapas aa gaya hai, " +
                "dobara login ki zarurat nahi. Sensitive kaam par " +
                "password dobara lagega.";
        else if (Login.IsConfigured)
            LoginStatusText =
                "Login set hai (" + Login.MaskedEmail + "), lekin " +
                "session khatam hai. Login page par wahi Gmail aur " +
                "apna password likhein.";
        if (Stop.IsStopped)
            LoginStatusText +=
                " STOP mode ON hai — update/restart se STOP khud " +
                "nahi badla. Kaam ke liye pehle Dobara ON karein.";
        if (Login.SessionPersistFailed)
            LoginStatusText += " " + Login.PersistStatusText;
        StartupGuard.Step("host_stores");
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
        _timing?.Mark("host_stores_done");
        StartupGuard.Step("host_shell");
        Shell = new ShellManager(
            new ProtectedJsonStore<ShellStoreDocument>(
                Path.Combine(DataDir, "shell.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect),
            DataDir);
        RemoteHelp = new RemoteHelpHostManager(
            new RemoteHelpLog(Path.Combine(DataDir, "remote-help.jsonl")));
        var dispatcherOptions = new DispatcherOptions
        {
            RemoteHelp = RemoteHelp,
            RemoteHelpApproval = (command, reason) =>
                RemoteHelpApproval?.Invoke(command, reason) ??
                Task.FromResult(false),
            Shell = Shell,
            Tasks = Tasks,
            Workspaces = Workspaces,
            Connectors = Connectors,
            Os = Os,
            Settings = () => Settings,
            SaveSettings = () => SaveSettings(),
            IsPaired = () => IsPaired,
            DeviceName = Settings.DeviceName,
            Stop = Stop,
            Session = LoginSession,
            Log = ActivityLog,
            Security = Security,
            EvidenceDirectory = Path.Combine(DataDir, "evidence"),
            // Comment reply duplicate/rate: sirf hash+waqt save hota
            // hai, reply text kabhi nahi.
            WorkStatus = WorkStatus,
            CommentGuard = new CommentReplyGuard(
                storePath: Path.Combine(DataDir, "comment-replies.json")),
        };
        // Health alert email band hai (SMTP hata diya gaya): email null.
        _timing?.Mark("host_shell_done");
        StartupGuard.Step("host_health_care");
        Health = CommandDispatcher.CreateDefaultHealth(dispatcherOptions,
            email: null,
            stateStore: new ProtectedJsonStore<HealthStateDocument>(
                Path.Combine(DataDir, "health.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect));
        dispatcherOptions.Health = Health;
        Care = CommandDispatcher.CreateDefaultCare(dispatcherOptions,
            stateStore: new ProtectedJsonStore<CareStateDocument>(
                Path.Combine(DataDir, "care.bin"),
                DpapiStore.Protect, DpapiStore.Unprotect));
        dispatcherOptions.Care = Care;
        _timing?.Mark("host_health_care_done");
        StartupGuard.Step("host_dispatcher");
        Dispatcher = new CommandDispatcher(dispatcherOptions);
        _timing?.Mark("host_dispatcher_done");
        // Startup speed: crash recovery + khyal startup note window
        // khulne ke baad background mein (StartTransports), ctor mein
        // disk ka bhaari kaam UI ko na rokay.
        _envelopeProcessor = new EnvelopeProcessor(
            Dispatcher, () => _sharedSecret, DeviceId);
        StartupGuard.Step("host_transports_create");
        Relay = new RelayClient(this);
        // Sliding renewal (asal kaam par session barha) relay ko
        // bhi batao: pehle sirf disk par expiry barhti thi, relay
        // purani expiry par loggedIn=false dikha deta tha jabke
        // PC par login zinda tha. Fresh expiry alag jati hai,
        // renewal par fresh nahi barhta.
        LoginSession.Renewed += _ => SendLoginStatusToRelay();
        Loopback = new LoopbackServer(this);
        StartupGuard.Step("host_ready");
        Stop.Changed += stopped =>
        {
            // Emergency STOP halts immediately, pauses running tasks at
            // the current step, and logs the login session out. STOP
            // settings mein save ho chuka hota hai (persist callback),
            // is liye restart/update ke baad bhi STOP hi rahega.
            if (stopped)
            {
                // STOP = Remote Help bhi foran band (chhupa control
                // kabhi nahi; dobara madad = naya code + nayi ijazat).
                RemoteHelp.End("emergency_stop");
                Tasks.PauseActive("emergency_stop");
                Login.Logout("STOP dabane par login band kar diya gaya.");
                LoginStatusText =
                    "STOP mode hai. Dobara ON karke Login page se " +
                    "phir login karein.";
            }
            if (!stopped)
                LoginStatusText = LoginSession.IsLoggedIn()
                    ? "Dobara ON ho gaya. Login hai, kaam chal sakta hai."
                    : "Dobara ON ho gaya. Ab Login page se login karein" +
                      (Login.IsConfigured
                          ? " (set Gmail: " + Login.MaskedEmail + ")."
                          : ".");
            WorkStatus.SetExternal(stopped, offline: false);
            SendLoginStatusToRelay();
            StateChanged?.Invoke();
        };
    }

    /// <summary>DPAPI file parho; file hai lekin khul nahi rahi
    /// (kharab/DPAPI fail) to .bak mein mehfooz karke null do —
    /// app khule, pairing/login dobara ho jayega (v0.5.3).</summary>
    private byte[]? LoadProtectedOrQuarantine(string path)
    {
        var data = DpapiStore.LoadProtected(path);
        if (data is null && File.Exists(path) &&
            new FileInfo(path).Length > 0)
        {
            var bak = StartupGuard.QuarantineFile(path);
            StartupGuard.RecordError(new InvalidOperationException(
                Path.GetFileName(path) + " khul nahi saki, " +
                (bak is null ? "hata bhi nahi saki" : ".bak mein rakh di")),
                "host_dpapi_quarantine");
        }
        return data;
    }

    private DeviceIdentity LoadOrCreateIdentity(string deviceId)
    {
        // v0.9.3 fast open: pehle RSA.Create(2048) HAR launch par
        // nayi key banata tha (keygen mehnga kaam hai) phir stored
        // key import hoti thi — nayi key fazool banti thi. Ab
        // stored key khali RSA mein import hoti hai; keygen sirf
        // tab jab asal mein nayi pehchan banani ho.
        var stored = LoadProtectedOrQuarantine(RsaPath);
        if (stored is not null)
        {
            var existing = RSA.Create();
            try
            {
                existing.ImportPkcs8PrivateKey(stored, out _);
                return new DeviceIdentity(deviceId, existing);
            }
            catch
            {
                // Kharab key: .bak mein rakh kar nayi banao.
                StartupGuard.QuarantineFile(RsaPath);
                existing.Dispose();
            }
        }
        var rsa = RSA.Create(2048);
        // DPAPI save fail ho to bhi app khule: is dafa ki pehchan
        // memory mein rahegi, agli dafa phir koshish hogi.
        StartupGuard.TryRun(
            () => DpapiStore.SaveProtected(RsaPath,
                rsa.ExportPkcs8PrivateKey()),
            "host_identity_save");
        return new DeviceIdentity(deviceId, rsa);
    }

    public void StartTransports()
    {
        // Boot rule: agent auto-starts on boot/login (default ON) and
        // re-checks PC health FIRST. Still critical = alert + resume
        // blocked; safe = shutdown reason + paused tasks shown, resume
        // after fresh login at the exact step.
        // v0.9.3: registry likhna window khulne ke raaste mein
        // nahi — background mein ho jayega.
        _ = Task.Run(() => StartupGuard.TryRun(
            () => ApplyStartWithWindows(Settings.StartWithWindows),
            "start_with_windows"));
        _ = BootCheckThenStartAsync();
    }

    private async Task BootCheckThenStartAsync()
    {
        // Startup speed: relay/loopback pehle foran shuru, health
        // boot check background mein saath chale — network/health
        // wait window ya online honay ko na rokay. Boot rule waisa
        // hi: masla ho to alert, resume fresh login ke baad.
        StartupGuard.Step("loopback_start");
        try { Loopback.Start(); }
        catch (Exception ex)
        {
            Security.Record("transport_error", "medium", null, null,
                "Loopback server start nahi hua: " + ex.Message);
        }
        StartupGuard.Step("relay_start");
        StartupGuard.TryRun(() => Relay.Start(), "relay_start");
        _ = Task.Run(() =>
        {
            // Crash/restart recovery: interrupted tasks checkpoint
            // par pause; resume fresh login ke baad.
            StartupGuard.TryRun(() => Tasks.RecoverInterrupted(),
                "task_recovery");
            // Safe mode mein care bilkul band: sirf Home khulna hai.
            if (!SafeMode)
                StartupGuard.TryRun(() => Care.NoteStartup(),
                    "care_note_startup");
            try { StateChanged?.Invoke(); } catch { }
        });
        if (SafeMode)
        {
            // Bhaari health/care loop safe mode mein nahi chalega.
            // Relay/loopback chal rahe hain taake rabta bana rahe.
            try { StateChanged?.Invoke(); } catch { }
            return;
        }
        try
        {
            using var cts = new CancellationTokenSource(
                TimeSpan.FromSeconds(90));
            // Sakht deadline: boot check phanse to bhi health/care
            // loop lazmi shuru hon (audit).
            var boot = Health.BootCheckAsync(cts.Token);
            if (await Task.WhenAny(boot,
                    Task.Delay(TimeSpan.FromSeconds(95)))
                    != boot)
                Security.Record("health_boot_check_timeout",
                    "medium", null, null,
                    "Boot health check waqt par mukammal nahi hua.");
            else
                await boot;
        }
        catch (Exception ex)
        {
            Security.Record("health_boot_check_failed", "medium", null, null,
                "Boot health check fail: " + ex.Message);
        }
        try { StateChanged?.Invoke(); } catch { }
        _ = HealthLoopAsync(_healthLoopCts.Token);
        _ = LiveHealthLoopAsync(_healthLoopCts.Token);
        // Khyal guardian foran pehla tick: check/backup/report jo
        // due hai woh shuru ho jaye (STOP par TickAsync khud rukta hai).
        _careTickTask = CareTickGuardedAsync(_healthLoopCts.Token);
    }

    /// <summary>Care tick health loop ko roke baghair: gehra check
    /// kuch minute le sakta hai, health alerts us dauraan bhi
    /// chalte rehne chahiyein. Ek waqt mein ek hi tick.</summary>
    private async Task CareTickGuardedAsync(CancellationToken ct)
    {
        try
        {
            await Care.TickAsync(ct);
            try { StateChanged?.Invoke(); } catch { }
        }
        catch (OperationCanceledException) { /* band ho raha hai */ }
        catch (Exception ex)
        {
            Security.Record("care_tick_error", "medium", null, null,
                "Care tick error: " + ex.Message);
        }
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
                    // Har minute khyal tick (halka check har ghante,
                    // gehra roz, backup schedule par, rozana report).
                    if (_careTickTask is null || _careTickTask.IsCompleted)
                        _careTickTask = CareTickGuardedAsync(ct);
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
        Login.Logout("Unpair par login band kar diya gaya.");
        LoginStatusText = "Login nahi hai (unpair ho gaya).";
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

    // ---------------- Gmail+password login (local only) ----------------
    // Setup/login/logout/reset/password-change SIRF is PC par app UI se.
    // Password/hash relay, loopback, chat ya log mein kabhi nahi jata;
    // relay ko sirf login halat (loggedIn/fresh/maskedEmail/expiry) jati hai.

    /// <summary>Login snapshot ke fields (Snapshot() se parhay hue).</summary>
    public (bool LoggedIn, bool Fresh, string MaskedEmail, long RemainingSec)
        LoginSnapshot()
    {
        try
        {
            using var doc = JsonDocument.Parse(
                JsonSerializer.Serialize(LoginSession.Snapshot(), JsonUtil.Options));
            var r = doc.RootElement;
            bool B(string n) => r.TryGetProperty(n, out var v) &&
                v.ValueKind == JsonValueKind.True;
            string S(string n) => r.TryGetProperty(n, out var v)
                ? v.GetString() ?? "" : "";
            long L(string n) => r.TryGetProperty(n, out var v) &&
                v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
            var masked = S("maskedEmail");
            if (masked.Length == 0) masked = Login.MaskedEmail ?? "";
            return (B("loggedIn"), B("fresh"), masked, L("remainingSec"));
        }
        catch
        {
            return (LoginSession.IsLoggedIn(), LoginSession.IsFresh(),
                Login.MaskedEmail ?? "", 0);
        }
    }

    /// <summary>Relay ko sirf login halat bhejo (password/hash kabhi nahi).
    /// Session expiry aur fresh expiry ALAG alag jati hain taake
    /// relay fresh ko session ke 15 ghante tak true na dikhaye.</summary>
    public void SendLoginStatusToRelay()
    {
        var (loggedIn, fresh, masked, _) = LoginSnapshot();
        var expiresAtMs = loggedIn && LoginSession.ExpiresAt is { } exp
            ? exp.ToUnixTimeMilliseconds() : 0;
        var freshUntilMs = loggedIn && LoginSession.FreshUntil is { } fu
            ? fu.ToUnixTimeMilliseconds() : 0;
        Relay.SendLoginStatus(loggedIn, fresh, masked,
            expiresAtMs, freshUntilMs);
    }

    private string ApplyLoginResult(LoginResult result, string? email = null,
        bool clearEmail = false)
    {
        LoginStatusText = result.Message;
        if (result.Ok)
        {
            if (clearEmail)
            {
                Settings.LoginEmail = "";
                Settings.Save(SettingsPath);
            }
            else if (!string.IsNullOrWhiteSpace(email))
            {
                Settings.LoginEmail = EmailUtil.Normalize(email);
                Settings.Save(SettingsPath);
            }
            SendLoginStatusToRelay();
        }
        StateChanged?.Invoke();
        return LoginStatusText;
    }

    /// <summary>Local UI only: pehli dafa Gmail+password set karo.</summary>
    public string SetupLoginLocal(string email, string password, string confirm) =>
        ApplyLoginResult(Login.SetupLocal(email, password, confirm), email);

    /// <summary>Local UI only: Gmail+password se login.</summary>
    public string LoginLocal(string email, string password) =>
        ApplyLoginResult(Login.LoginLocal(email, password), email);

    /// <summary>Local UI only: logout (chal raha kaam pause ho jayega).</summary>
    public string LogoutLocal(string reason =
        "User ne app se logout kiya.")
    {
        Tasks.PauseActive("session_revoked");
        Login.Logout(reason); // Core: void
        LoginStatusText =
            "Logout ho gaya. Chat ka kaam dobara login ke baad hoga.";
        SendLoginStatusToRelay();
        StateChanged?.Invoke();
        return LoginStatusText;
    }

    /// <summary>Local UI only: password bhool gaye to purana login
    /// khatam karke naya setup. Chat se reset kabhi nahi hota.</summary>
    public string ResetLoginLocal()
    {
        Tasks.PauseActive("session_revoked");
        return ApplyLoginResult(Login.ResetLocal(), clearEmail: true);
    }

    /// <summary>Local UI only: maujooda password de kar naya password.</summary>
    public string ChangePasswordLocal(string current, string next,
        string confirm) =>
        ApplyLoginResult(Login.ChangePasswordLocal(current, next, confirm));

    // ---------------- settings / startup / update ----------------

    public void SaveSettings()
    {
        Settings.Save(SettingsPath);
        ApplyStartWithWindows(Settings.StartWithWindows);
        StateChanged?.Invoke();
    }

    /// <summary>Permission center: ijazat sirf is PC par app ke Ijazat
    /// page se badalti hai (remote/chat/voice se kabhi nahi). Har
    /// tabdeeli settings mein save + activity/security log mein.</summary>
    public bool SetPermissionLocal(string categoryId, bool enabled)
    {
        var category = PermissionCatalog.Find(categoryId);
        if (category is null) return false;
        if (Settings.IsPermissionEnabled(categoryId) == enabled)
            return true;
        Settings.SetPermission(categoryId, enabled);
        Settings.Save(SettingsPath);
        ActivityLog.Append(Guid.NewGuid().ToString(),
            CommandTypes.PermissionSet, true, null, 0,
            category: categoryId + ":" + (enabled ? "on" : "off"),
            origin: "local");
        Security.Record("permission_changed", "info", null, null,
            $"Ijazat '{category.Label}' {(enabled ? "ON" : "OFF")} ki gayi (app se).");
        StateChanged?.Invoke();
        return true;
    }

    private void LogPermissionChange(string action, string label)
    {
        Settings.Save(SettingsPath);
        ActivityLog.Append(Guid.NewGuid().ToString(),
            CommandTypes.PermissionSet, true, null, 0,
            category: action, origin: "local");
        Security.Record("permission_changed", "info", null, null,
            $"Ijazat page: {action} '{label}' (app se).");
        StateChanged?.Invoke();
    }

    /// <summary>Nayi custom ijazat (sirf app se, log ke saath).</summary>
    public CustomPermission? AddCustomPermissionLocal(
        string label, string description, bool enabled)
    {
        var entry = Settings.AddCustomPermission(label, description,
            enabled);
        if (entry is not null)
            LogPermissionChange("custom_permission_added", entry.Label);
        return entry;
    }

    public bool UpdateCustomPermissionLocal(string id, string label,
        string description, bool enabled)
    {
        if (!Settings.UpdateCustomPermission(id, label, description,
                enabled))
            return false;
        LogPermissionChange("custom_permission_edited", label.Trim());
        return true;
    }

    public bool RemoveCustomPermissionLocal(string id)
    {
        var label = Settings.CustomPermissions
            .FirstOrDefault(c => c.Id == id)?.Label ?? id;
        if (!Settings.RemoveCustomPermission(id)) return false;
        LogPermissionChange("custom_permission_removed", label);
        return true;
    }

    /// <summary>Naya custom mana-kaam (sirf app se, log ke saath).</summary>
    public CustomForbidden? AddCustomForbiddenLocal(
        string label, string description, string matchText)
    {
        var entry = Settings.AddCustomForbidden(label, description,
            matchText);
        if (entry is not null)
            LogPermissionChange("custom_forbidden_added", entry.Label);
        return entry;
    }

    public bool UpdateCustomForbiddenLocal(string id, string label,
        string description, string matchText)
    {
        if (!Settings.UpdateCustomForbidden(id, label, description,
                matchText))
            return false;
        LogPermissionChange("custom_forbidden_edited", label.Trim());
        return true;
    }

    public bool RemoveCustomForbiddenLocal(string id)
    {
        var label = Settings.CustomForbidden
            .FirstOrDefault(f => f.Id == id)?.Label ?? id;
        if (!Settings.RemoveCustomForbidden(id)) return false;
        LogPermissionChange("custom_forbidden_removed", label);
        return true;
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

    /// <summary>
    /// One-tap update (v0.9.8): DNS/network fail par khud
    /// dobara koshish backoff se, aadha download mehfooz +
    /// resume, size/SHA-256/MZ verify ke baad hi installer
    /// chalta hai. Fail par saaf Roman Urdu report
    /// (UpdateDownloadException) — raw English error nahi.
    /// </summary>
    public async Task<string> DownloadAndLaunchUpdateAsync(
        string installerUrl,
        string? version = null,
        long? expectedSize = null,
        string? expectedSha256 = null,
        IProgress<string>? progress = null)
    {
        var safeVersion = string.IsNullOrWhiteSpace(version)
            ? "latest"
            : new string(version.Trim()
                .Where(c => char.IsLetterOrDigit(c) ||
                            c is '.' or '-' or '_')
                .ToArray());
        if (safeVersion.Length == 0) safeVersion = "latest";
        // Har version ki apni pakki jagah: aadha download
        // app band/khulne par bhi wahi se resume hota hai.
        var dest = Path.Combine(Path.GetTempPath(),
            "PcAgent-Update",
            $"PC-Agent-{safeVersion}-Setup.exe");
        var started = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var downloader = new UpdateDownloader();
            var result = await downloader.DownloadAsync(
                installerUrl, dest, expectedSize,
                expectedSha256,
                progress is null
                    ? null
                    : new Progress<UpdateDownloadProgress>(
                        p => progress.Report(p.Message)));
            ActivityLog.Append(
                Guid.NewGuid().ToString("N")[..8],
                "update.download", ok: true, errorCode: null,
                started.ElapsedMilliseconds,
                origin: "local",
                label: $"Update {safeVersion} download verify");
            if (Process.Start(new ProcessStartInfo(result.Path)
                    { UseShellExecute = true }) is null)
                throw new InvalidOperationException(
                    "Installer chal nahi saka.");
            return result.Path;
        }
        catch (Exception ex)
        {
            ActivityLog.Append(
                Guid.NewGuid().ToString("N")[..8],
                "update.download", ok: false,
                errorCode: ex is UpdateDownloadException
                    ? "update_download_failed"
                    : "update_launch_failed",
                started.ElapsedMilliseconds,
                origin: "local",
                label: $"Update {safeVersion} download fail");
            throw;
        }
    }

    /// <summary>Heuristic sweep; records labelled-heuristic events only.</summary>
    public async Task CheckSuspiciousProcessesAsync()
    {
        foreach (var (info, reason) in await Os.FindSuspiciousProcessesAsync(
                     CancellationToken.None))
            Security.SuspiciousProcess(info, reason);
    }


    /// <summary>v0.7.5: har 3 second live sample, Home strip update,
    /// Editing Mode faisla. STOP par kuch band/on nahi hota (sirf
    /// halat dikhti hai). Har band/on action log hota hai.</summary>
    private async Task LiveHealthLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var sample = await Os.LiveHealthAsync(ct);
                LiveHistory.Add(sample);
                if (!Stop.IsStopped)
                    await EditingModeTickAsync(sample, ct);
                try { LiveHealthChanged?.Invoke(); } catch { }
            }
            catch (OperationCanceledException) { return; }
            catch { /* ek sample fail ho to loop na ruke */ }
            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(LiveHealth.SampleSeconds),
                    ct);
            }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task EditingModeTickAsync(
        LiveHealthSample sample, CancellationToken ct)
    {
        var threshold = Settings.EditingModeThresholdPercent;
        var plan = EditingMode.Decide(
            Settings.EditingModeEnabled, sample,
            LiveHistory.ConsecutiveHigh(threshold), threshold,
            sample.EditingRunning &&
                sample.PeakLoadPercent >= threshold
                ? await Os.RunningAppsAsync(ct)
                : new List<RunningAppInfo>(),
            Settings.EditingModeSafeApps,
            Settings.EditingModeClosedApps.Count);
        if (plan.Close.Count > 0)
        {
            var closedNames = new List<string>();
            foreach (var app in plan.Close)
            {
                if (Settings.EditingModeClosedApps.Any(a =>
                        string.Equals(a.Name, app.Name,
                            StringComparison.OrdinalIgnoreCase)))
                    continue;
                try
                {
                    await Os.CloseAppAsync(app.Pid, ct);
                    Settings.EditingModeClosedApps.Add(
                        new EditingClosedApp
                        {
                            Name = app.Name,
                            ExePath = app.ExePath,
                            ClosedAtUtc =
                                DateTimeOffset.UtcNow.ToString("o"),
                            Reason = plan.ReasonUrdu,
                        });
                    closedNames.Add(app.Name);
                    ActivityLog.Append(
                        Guid.NewGuid().ToString("N"),
                        "editing.close", true, null, 0,
                        category: "editing_mode", origin: "local",
                        label: app.Name + " band kiya (load zyada)");
                }
                catch (Exception ex)
                {
                    ActivityLog.Append(
                        Guid.NewGuid().ToString("N"),
                        "editing.close", false, "os_error", 0,
                        category: "editing_mode", origin: "local",
                        label: app.Name + " band nahi hua: " +
                            ex.Message);
                }
            }
            if (closedNames.Count > 0)
            {
                SaveSettings();
                EditingModeStatus = plan.ReasonUrdu + " Band: " +
                    string.Join(", ", closedNames) +
                    ". Load normal ya editing khatam honay par " +
                    "wapas on kar dunga.";
            }
        }
        else if (plan.RestartClosed &&
                 Settings.EditingModeClosedApps.Count > 0)
        {
            await RestartClosedAppsAsync(plan.ReasonUrdu, ct);
        }
        else if (Settings.EditingModeClosedApps.Count > 0)
        {
            EditingModeStatus = "Band ki hui cheezein: " +
                string.Join(", ",
                    Settings.EditingModeClosedApps.Select(a =>
                        a.Name)) +
                " — load normal ya editing khatam honay par " +
                "wapas on hongi.";
        }
        else if (sample.EditingRunning)
        {
            EditingModeStatus =
                $"Editing chal rahi hai ({sample.EditingApp}), " +
                $"load {sample.PeakLoadPercent:0}% — " +
                LiveHealth.LoadLevelUrdu(LiveHealth.LoadLevel(
                    sample.PeakLoadPercent, threshold)) + ".";
        }
        else
        {
            EditingModeStatus = Settings.EditingModeEnabled
                ? "Editing Mode tayyar hai. Editing ke doran load " +
                  $"{threshold:0}% se zyada ho to be-fazool " +
                  "background cheezein band kar dunga."
                : "Editing Mode band hai (Settings se on karein).";
        }
    }

    /// <summary>Band ki hui cheezein wapas on karo (zarurat par /
    /// kaam khatam par / Home button se).</summary>
    public async Task<string> RestartClosedAppsAsync(
        string reason, CancellationToken ct = default)
    {
        var names = new List<string>();
        foreach (var app in Settings.EditingModeClosedApps.ToList())
        {
            try
            {
                await Os.StartAppAsync(app.ExePath, ct);
                names.Add(app.Name);
                Settings.EditingModeClosedApps.Remove(app);
                ActivityLog.Append(Guid.NewGuid().ToString("N"),
                    "editing.restart", true, null, 0,
                    category: "editing_mode", origin: "local",
                    label: app.Name + " wapas on kiya");
            }
            catch (Exception ex)
            {
                ActivityLog.Append(Guid.NewGuid().ToString("N"),
                    "editing.restart", false, "os_error", 0,
                    category: "editing_mode", origin: "local",
                    label: app.Name + " wapas on nahi hua: " +
                        ex.Message);
            }
        }
        SaveSettings();
        EditingModeStatus = names.Count > 0
            ? reason + " Wapas on: " + string.Join(", ", names) + "."
            : reason;
        try { LiveHealthChanged?.Invoke(); } catch { }
        return EditingModeStatus;
    }

    public void Dispose()
    {
        // Saaf exit ka nishan: agli start par crash ki peshkash
        // nahi aayegi. Crash/bijli par Dispose chalta hi nahi.
        try { Care.MarkCleanExit(); } catch { /* exit na ruke */ }
        try { _healthLoopCts.Cancel(); } catch { }
        try { Relay.Dispose(); } catch { }
        try { Loopback.Dispose(); } catch { }
        try { Identity.Dispose(); } catch { }
    }
}
