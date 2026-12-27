using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// PC health monitor + 3-alert auto-shutdown (user rule 2026-12-24):
/// "agr pc par koi khrabi yah koi problem mehsos ho gi to mujko pehly
/// 3 dafa alrt milyga agr mein ny koi respons na dya to pc ko auto hi
/// shut down kardyga."
///
/// Severity discipline (user rule 2026-12-24, amended same day: "auto
/// shut down jab hi ho jab pc bhut hi bada khatra ho, agr koi problem
/// milti hy to usy solve kardy"): auto-shutdown ONLY for extreme danger
/// — active malware/intrusion in progress, critical overheating that can
/// damage hardware, or an equivalent immediate-damage threat
/// (HealthFinding.ShutdownEligible). Every other problem — serious ones
/// included (repeated BSOD history, disk SMART warning, high RAM/CPU,
/// Defender/firewall off, failed services, ...) — NEVER shuts the PC
/// down: alert the user, attempt the safe auto-repairs automatically,
/// report what was fixed / what needs approval, work continues.
/// Extreme danger enters the flow: 3 alerts (default 5 minutes apart, app
/// popup+sound, controller/chat payload, email if configured), then a
/// 2-minute visible countdown, then a safe shutdown. Any user response
/// cancels; voice alone can never cancel a security shutdown (voice
/// rule) but may request status.
///
/// Boot rule (user, 2026-12-24): after an auto-shutdown, when the PC is
/// turned on again the agent auto-starts, re-checks health FIRST (still
/// critical = alert + no resume into danger), shows the shutdown reason
/// + paused task(s) in Roman Urdu, and work resumes from the durable
/// checkpoint at the exact step after a fresh Gmail login.
/// </summary>
public static class HealthSeverities
{
    public const string Info = "info";
    public const string Warning = "warning";
    public const string Serious = "serious";
    public const string Critical = "critical";

    public static int Rank(string? severity) => severity switch
    {
        Critical => 3,
        Serious => 2,
        Warning => 1,
        _ => 0,
    };

    public static string Name(int rank) => rank switch
    {
        >= 3 => Critical,
        2 => Serious,
        1 => Warning,
        _ => Info,
    };
}

/// <summary>Raw sensor snapshot from the OS layer. Every field is nullable:
/// "sensor nahi mila" must never be treated as a fault.</summary>
public sealed record HealthSignalSnapshot(
    double? CpuTempC = null,
    double? CpuLoadPercent = null,
    double? CpuLoadSustainedMinutes = null,
    double? RamUsedPercent = null,
    double? DiskFreePercent = null,
    long? DiskFreeBytes = null,
    bool? DiskSmartFailurePredicted = null,
    double? BatteryPercent = null,
    bool? BatteryCritical = null,
    bool? BatteryCharging = null,
    bool? FirewallEnabled = null,
    bool? DefenderEnabled = null,
    bool? DefenderRealTimeProtection = null,
    bool ActiveMalwareDetected = false,
    bool ActiveIntrusionDetected = false,
    int CriticalEventCountRecent = 0,
    int BsodPatternCountRecent = 0,
    int UnauthorizedLoginAttemptsRecent = 0,
    string Detail = "");

public sealed record HealthFinding(
    string Code, string Severity, bool Emergency, string RomanUrduDetail)
{
    /// <summary>Extreme danger only: emergency + critical (active
    /// malware/intrusion, critical overheating, protection off during an
    /// attack, mass unauthorized attempts). A merely critical finding
    /// (disk SMART, BSOD pattern) is solve+alert, never shutdown.</summary>
    public bool ShutdownEligible =>
        Emergency && Severity == HealthSeverities.Critical;
}

/// <summary>Pure severity evaluation (thresholds from local settings).</summary>
public static class HealthEvaluator
{
    public static List<HealthFinding> Evaluate(
        HealthSignalSnapshot s, AgentSettings settings)
    {
        var findings = new List<HealthFinding>();
        void Add(string code, string severity, bool emergency, string detail) =>
            findings.Add(new HealthFinding(code, severity, emergency, detail));

        // CPU temperature: the classic hardware-killer.
        if (s.CpuTempC is { } temp)
        {
            if (temp >= settings.HealthCpuTempCriticalC)
                Add("cpu_overheat_critical", HealthSeverities.Critical, true,
                    $"CPU bohat garam hai ({temp:0}°C). Hardware kharab ho sakta hai.");
            else if (temp >= settings.HealthCpuTempSeriousC)
                Add("cpu_overheat_serious", HealthSeverities.Serious, false,
                    $"CPU zyada garam hai ({temp:0}°C). Fan/cooling check karein.");
            else if (temp >= settings.HealthCpuTempWarningC)
                Add("cpu_hot", HealthSeverities.Warning, false,
                    $"CPU garam chal raha hai ({temp:0}°C).");
        }
        // Sustained CPU load alone is a warning, never a shutdown reason.
        if (s.CpuLoadPercent is { } load && load >= 95 &&
            (s.CpuLoadSustainedMinutes ?? 0) >= 15)
            Add("cpu_load_sustained", HealthSeverities.Warning, false,
                $"CPU {load:0}% par musalsal chal raha hai.");
        if (s.RamUsedPercent is { } ram)
        {
            if (ram >= 98)
                Add("ram_pressure_serious", HealthSeverities.Serious, false,
                    $"RAM taqreeban full hai ({ram:0}%). PC hang/crash ho sakta hai.");
            else if (ram >= 90)
                Add("ram_pressure", HealthSeverities.Warning, false,
                    $"RAM zyada bhari hui hai ({ram:0}%).");
        }
        // Disk: SMART failure prediction = failure imminent.
        if (s.DiskSmartFailurePredicted == true)
            Add("disk_failure_imminent", HealthSeverities.Critical, false,
                "Disk kharab honay wali hai (SMART failure prediction). " +
                "Data ka backup foran karein.");
        if (s.DiskFreePercent is { } freePct)
        {
            if (freePct <= settings.HealthDiskFreeCriticalPercent)
                Add("disk_free_critical", HealthSeverities.Serious, false,
                    $"Disk mein jagah taqreeban khatam hai ({freePct:0.0}% free).");
            else if (freePct <= 10)
                Add("disk_free_low", HealthSeverities.Warning, false,
                    $"Disk mein jagah kam reh gayi hai ({freePct:0.0}% free).");
        }
        if ((s.BatteryCritical == true ||
             (s.BatteryPercent is { } batt &&
              batt <= settings.HealthBatteryCriticalPercent)) &&
            s.BatteryCharging != true)
            // v0.7.6: battery khatam + charger nahi = zyada khatra
            // (achanak band, data kharab) — sirf tab mehfooz band +
            // wake schedule. Charger laga ho to khatra nahi.
            Add("battery_critical", HealthSeverities.Critical, true,
                "Battery khatam honay wali hai aur charger nahi laga. " +
                "PC achanak band ho kar data kharab kar sakta hai — " +
                "kaam checkpoint karke mehfooz band hoga, charger " +
                "lagne/wake schedule par dobara on hoga.");
        else if (s.BatteryPercent is { } battWarn && battWarn <= 15)
            Add("battery_low", HealthSeverities.Warning, false,
                $"Battery kam hai ({battWarn:0}%).");

        bool protectionOff = s.FirewallEnabled == false ||
                             s.DefenderEnabled == false ||
                             s.DefenderRealTimeProtection == false;
        bool attackSigns = s.ActiveIntrusionDetected || s.ActiveMalwareDetected ||
                           s.UnauthorizedLoginAttemptsRecent >= 10;
        if (s.ActiveMalwareDetected)
            Add("active_malware", HealthSeverities.Critical, true,
                "PC par active malware/virus ke asaar mile hain.");
        if (s.ActiveIntrusionDetected)
            Add("active_intrusion", HealthSeverities.Critical, true,
                "PC par ghair-majaz dakhlay (intrusion) ke asaar mile hain.");
        if (protectionOff && attackSigns)
            Add("protection_disabled_during_attack", HealthSeverities.Critical, true,
                "Firewall/Defender band hai aur hamlay ke asaar bhi hain.");
        else if (protectionOff)
            Add("protection_disabled", HealthSeverities.Warning, false,
                "Firewall ya Defender band hai. Windows Security se ON karein.");

        if (s.UnauthorizedLoginAttemptsRecent >= 20)
            Add("unauthorized_login_attempts", HealthSeverities.Critical, true,
                $"Bar bar ghair-majaz login/pairing koshishen ho rahi hain " +
                $"({s.UnauthorizedLoginAttemptsRecent}).");
        else if (s.UnauthorizedLoginAttemptsRecent >= 10)
            Add("unauthorized_login_attempts", HealthSeverities.Serious, false,
                $"Ghair-majaz login/pairing koshishen zyada ho gayi hain " +
                $"({s.UnauthorizedLoginAttemptsRecent}).");
        else if (s.UnauthorizedLoginAttemptsRecent >= 3)
            Add("unauthorized_login_attempts", HealthSeverities.Warning, false,
                $"Kuch ghair-majaz login/pairing koshishen record hui hain " +
                $"({s.UnauthorizedLoginAttemptsRecent}).");

        if (s.BsodPatternCountRecent >= 3)
            Add("bsod_pattern", HealthSeverities.Critical, false,
                "PC bar bar crash (blue screen) ho raha hai.");
        else if (s.BsodPatternCountRecent >= 2)
            Add("bsod_pattern", HealthSeverities.Serious, false,
                "PC do dafa crash (blue screen) ho chuka hai.");
        else if (s.CriticalEventCountRecent >= 10)
            Add("critical_events", HealthSeverities.Serious, false,
                "Windows mein bar bar critical errors aa rahe hain " +
                $"({s.CriticalEventCountRecent}).");
        else if (s.CriticalEventCountRecent >= 5)
            Add("critical_events", HealthSeverities.Warning, false,
                $"Windows mein critical errors record hue hain " +
                $"({s.CriticalEventCountRecent}).");

        return findings
            .OrderByDescending(f => HealthSeverities.Rank(f.Severity))
            .ThenBy(f => f.Code, DictionaryOrder.Comparer)
            .ToList();
    }
}

/// <summary>One health alert (app popup+sound, chat payload, email).</summary>
public sealed record HealthAlert(
    string IncidentId,
    int AlertNumber,
    int TotalAlerts,
    string Severity,
    bool Emergency,
    IReadOnlyList<HealthFinding> Findings,
    string RomanUrduText,
    string TimeUtc,
    string TimePkt,
    string? NextAlertAtUtc,
    string? CountdownEndsAtUtc,
    long SecondsUntilShutdown,
    IReadOnlyList<string> ResponseOptions,
    // v0.10.1: true sirf asal extreme-danger shutdown flow par.
    // Critical errors jaisi ghair-extreme khabar par false — app
    // window samne la kar kaam beech focus nahi cheenegi.
    bool ShutdownFlow = false)
{
    public object Structured() => new
    {
        incidentId = IncidentId,
        alertNumber = AlertNumber,
        totalAlerts = TotalAlerts,
        severity = Severity,
        emergency = Emergency,
        findings = Findings.Select(f => new
        {
            code = f.Code, severity = f.Severity,
            emergency = f.Emergency, detail = f.RomanUrduDetail,
        }).ToList(),
        romanUrduText = RomanUrduText,
        timeUtc = TimeUtc,
        timePkt = TimePkt,
        nextAlertAtUtc = NextAlertAtUtc,
        countdownEndsAtUtc = CountdownEndsAtUtc,
        secondsUntilShutdown = SecondsUntilShutdown,
        shutdownFlow = ShutdownFlow,
        responseOptions = ResponseOptions,
    };
}

/// <summary>Alert delivery sink. App: popup+sound. Tests: recorder.
/// Controller/chat delivery is the structured payload in ping/health.status.</summary>
public interface IHealthAlertSink
{
    Task SendAsync(HealthAlert alert, CancellationToken ct = default);
}

public sealed class DelegateHealthAlertSink : IHealthAlertSink
{
    private readonly Func<HealthAlert, CancellationToken, Task> _send;
    public DelegateHealthAlertSink(
        Func<HealthAlert, CancellationToken, Task> send) => _send = send;
    public Task SendAsync(HealthAlert alert, CancellationToken ct = default) =>
        _send(alert, ct);
}

/// <summary>Email for health alerts (owner SMTP in app). Fail-closed when
/// unconfigured; alert still goes to app + chat payload.</summary>
public interface IHealthAlertEmailSender
{
    bool IsConfigured { get; }
    Task SendHealthAlertAsync(string toEmail, string subject, string body,
        CancellationToken ct = default);
}

/// <summary>v0.7.6 wake schedule plan: band honay se pehle on
/// honay ka waqt. Battery = charger lagte hi on (BIOS Wake-on-AC
/// ijazat de to) + wake-check timer; garmi = thanda honay ke
/// hisaab se cooldown ke baad wake timer. Wake timer Windows
/// hibernate/sleep se jagata hai; full shutdown (S5) se sirf
/// BIOS RTC alarm jagata hai — jahan ijazat na ho saaf note.</summary>
public sealed record WakePlan(
    string Kind, DateTimeOffset WakeAtUtc, string NoteUrdu);

public sealed record WakeScheduleResult(
    bool Set, string Mode, string NoteUrdu);

public static class WakePlanner
{
    public static WakePlan? Plan(
        IReadOnlyList<HealthFinding> findings,
        AgentSettings settings, DateTimeOffset now)
    {
        if (!settings.HealthWakeScheduleEnabled) return null;
        if (findings.Any(f => f.Code == "battery_critical"))
            return new WakePlan("battery",
                now + TimeSpan.FromMinutes(Math.Clamp(
                    settings.HealthBatteryWakeCheckMinutes, 10, 240)),
                "Battery ki wajah se band ho raha hai. Charger " +
                "lagte hi on honay ke liye BIOS Wake-on-AC chahiye; " +
                "saath wake-check schedule bhi laga diya jayega. " +
                "Kaam wahin se start hoga jahan ruka tha.");
        if (findings.Any(f => f.Code == "cpu_overheat_critical"))
            return new WakePlan("heat",
                now + TimeSpan.FromMinutes(Math.Clamp(
                    settings.HealthHeatCooldownMinutes, 15, 240)),
                "Garam honay ki wajah se band ho raha hai. Thanda " +
                "honay ke hisaab se wake schedule laga diya jayega; " +
                "on honay par pehle health check hoga, phir kaam " +
                "wahin se start hoga jahan ruka tha.");
        return null;
    }
}

/// <summary>Side effects of the safe-shutdown sequence (mockable).</summary>
public sealed class HealthShutdownActions
{
    /// <summary>Pause/checkpoint all running tasks; returns paused records.</summary>
    public Func<string, Task<List<TaskRecord>>>? CheckpointRunningTasksAsync { get; init; }
    /// <summary>Non-emergency only: bounded wait for a running video
    /// edit/pipeline to complete/export. True = completed in time.</summary>
    public Func<TimeSpan, CancellationToken, Task<bool>>? WaitForVideoTasksAsync { get; init; }
    /// <summary>Emergency only: isolate network; returns adapter names
    /// disabled so boot can restore exactly those.</summary>
    public Func<CancellationToken, Task<List<string>>>? IsolateNetworkAsync { get; init; }
    public Func<IReadOnlyList<string>, CancellationToken, Task>? RestoreNetworkAsync { get; init; }
    /// <summary>Best-effort graceful app close; returns apps closed.</summary>
    public Func<CancellationToken, Task<int>>? GracefulCloseAppsAsync { get; init; }
    /// <summary>Evidence export; returns zip path or null.</summary>
    public Func<string, Task<string?>>? ExportEvidenceAsync { get; init; }
    /// <summary>The actual OS shutdown (mocked in tests).</summary>
    public Func<CancellationToken, Task>? ShutdownAsync { get; init; }
    /// <summary>v0.7.6: band honay se pehle wake schedule lagao
    /// (Windows wake timer). Nateeja saaf: set hua ya BIOS note.</summary>
    public Func<WakePlan, CancellationToken,
        Task<WakeScheduleResult>>? ScheduleWakeAsync { get; init; }
    /// <summary>Hibernate (wake timer isi se jagata hai). True =
    /// hibernate hukum qabool; false = available nahi, shutdown.</summary>
    public Func<CancellationToken, Task<bool>>? HibernateAsync
    { get; init; }
}

/// <summary>Persisted boot/shutdown state (DPAPI-protected on Windows).</summary>
public sealed class HealthStateDocument
{
    [JsonPropertyName("lastShutdownReason")] public string LastShutdownReason { get; set; } = "";
    [JsonPropertyName("lastShutdownSeverity")] public string LastShutdownSeverity { get; set; } = "";
    [JsonPropertyName("lastShutdownAtUtc")] public string? LastShutdownAtUtc { get; set; }
    [JsonPropertyName("lastShutdownFindingCodes")] public List<string> LastShutdownFindingCodes { get; set; } = new();
    [JsonPropertyName("pausedTaskIdsAtShutdown")] public List<string> PausedTaskIdsAtShutdown { get; set; } = new();
    [JsonPropertyName("completedReportTaskIdsAtShutdown")] public List<string> CompletedReportTaskIdsAtShutdown { get; set; } = new();
    [JsonPropertyName("isolatedAdapters")] public List<string> IsolatedAdapters { get; set; } = new();
    [JsonPropertyName("bootHealthCheckedAtUtc")] public string? BootHealthCheckedAtUtc { get; set; }
    [JsonPropertyName("bootHealthSafe")] public bool? BootHealthSafe { get; set; }
    [JsonPropertyName("bootAlertText")] public string BootAlertText { get; set; } = "";
    [JsonPropertyName("repairLog")] public List<string> RepairLog { get; set; } = new();
    [JsonPropertyName("pendingRepairApprovals")] public List<string> PendingRepairApprovals { get; set; } = new();
    [JsonPropertyName("lastRepairResult")] public string LastRepairResult { get; set; } = "";
    [JsonPropertyName("wakeKind")] public string WakeKind { get; set; } = "";
    [JsonPropertyName("wakeAtUtc")] public string? WakeAtUtc { get; set; }
    [JsonPropertyName("wakeSet")] public bool WakeSet { get; set; }
    [JsonPropertyName("wakeMode")] public string WakeMode { get; set; } = "";
    [JsonPropertyName("wakeNote")] public string WakeNote { get; set; } = "";
}

public sealed class HealthMonitorOptions
{
    public required Func<AgentSettings> Settings { get; init; }
    public required Func<CancellationToken, Task<HealthSignalSnapshot>> ReadSignalsAsync { get; init; }
    public HealthShutdownActions Actions { get; init; } = new();
    public IHealthAlertSink? AlertSink { get; init; }
    public IHealthAlertEmailSender? EmailSender { get; init; }
    public SecurityMonitor? Security { get; init; }
    public ProtectedJsonStore<HealthStateDocument>? StateStore { get; init; }
    public Func<DateTimeOffset>? Clock { get; init; }
    /// <summary>Repair action runner (OS layer; mocked in tests).</summary>
    public Func<string, CancellationToken, Task<HealthRepairActionResult>>?
        RunRepairAsync { get; init; }
    /// <summary>Block attacker IPs from recent security events.</summary>
    public Func<CancellationToken, Task<int>>? BlockAttackerIpsAsync { get; init; }
    /// <summary>Delay abstraction so tests simulate time (video wait).</summary>
    public Func<TimeSpan, CancellationToken, Task>? DelayAsync { get; init; }
}

public sealed record HealthResponseResult(
    bool Accepted, bool Cancelled, bool ShutdownStarted, string Message);

/// <summary>
/// Health state machine. Deterministic under a simulated clock:
/// CheckOnceAsync evaluates sensors; TickAsync advances alert/countdown
/// timing. The app drives both from a background loop.
/// </summary>
public sealed class HealthMonitor
{
    public const int TotalAlerts = 3;
    public static readonly IReadOnlyList<string> ResponseOptions = new[]
    {
        "Mein dekh raha hoon", "Band mat karo", "Abhi band karo",
    };

    private readonly HealthMonitorOptions _opt;
    private readonly Func<DateTimeOffset> _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string _state = "normal"; // normal|alerting|countdown|shutting_down|shutdown_done
    private string _incidentId = "";
    private string _incidentKey = "";
    private List<HealthFinding> _findings = new();
    private int _alertCount;
    private DateTimeOffset? _nextAlertAt;
    private DateTimeOffset? _countdownEndsAt;
    private HealthAlert? _lastAlert;
    private HealthSignalSnapshot? _lastSnapshot;
    private DateTimeOffset? _lastCheckAt;
    private readonly Dictionary<string, DateTimeOffset> _alertCooldownUntil = new();
    private readonly Dictionary<string, int> _cooldownSeverityRank = new();
    private bool _bootBlocked;
    private string _bootAlertText = "";
    private List<HealthRepairPlanItem> _repairPlan = new();
    private readonly List<string> _repairLog = new();
    private string _lastRepairResult = "";

    /// <summary>Raised for every alert (app popup+sound subscribes).</summary>
    public event Action<HealthAlert>? AlertRaised;
    /// <summary>Raised on any state change (app refresh).</summary>
    public event Action? StateChanged;

    public HealthMonitor(HealthMonitorOptions options)
    {
        _opt = options;
        _clock = options.Clock ?? (() => DateTimeOffset.UtcNow);
    }

    private AgentSettings Settings => _opt.Settings();
    private DateTimeOffset Now => _clock();
    public bool BootBlocked => _bootBlocked;
    public string State => _state;
    public HealthAlert? LastAlert => _lastAlert;
    /// <summary>UI status tiles ke liye read-only halat.</summary>
    public HealthSignalSnapshot? LastSnapshot => _lastSnapshot;
    public IReadOnlyList<HealthFinding> Findings => _findings;
    public int AlertCount => _alertCount;

    // Shutdown flow is critical-extreme-only; the old serious threshold
    // setting is normalized to "critical" and never widens this.
    private static List<HealthFinding> Extreme(List<HealthFinding> findings) =>
        findings.Where(f => f.ShutdownEligible).ToList();
    private static List<HealthFinding> Notable(List<HealthFinding> findings) =>
        findings.Where(f => HealthSeverities.Rank(f.Severity) >=
                            HealthSeverities.Rank(HealthSeverities.Warning))
                .ToList();
    private TimeSpan AlertInterval =>
        TimeSpan.FromMinutes(Math.Clamp(Settings.HealthAlertIntervalMinutes, 1, 60));
    private TimeSpan FinalCountdown =>
        TimeSpan.FromSeconds(Math.Clamp(Settings.HealthFinalCountdownSeconds, 30, 600));

    private string TopSeverity => _findings.Count == 0
        ? HealthSeverities.Info : _findings[0].Severity;
    private bool Emergency => _findings.Any(f => f.Emergency);

    private void Log(string category, string severity, string detail) =>
        _opt.Security?.Record(category, severity, null, null, detail);

    // ---------------- evaluation ----------------

    public async Task<object> CheckOnceAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var snapshot = await _opt.ReadSignalsAsync(ct).ConfigureAwait(false);
            _lastSnapshot = snapshot;
            _lastCheckAt = Now;
            var findings = HealthEvaluator.Evaluate(snapshot, Settings);
            await ApplyFindingsAsync(findings, ct).ConfigureAwait(false);
            return StatusPayload();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Apply findings (also used directly by tests/boot check).
    /// Extreme danger -> 3-alert shutdown flow. Anything else -> alert +
    /// safe auto-repair/solve, PC stays on, work continues.</summary>
    public async Task ApplyFindingsAsync(
        List<HealthFinding> findings, CancellationToken ct = default)
    {
        var settings = Settings;
        var extreme = Extreme(findings);

        if (_state is "alerting" or "countdown")
        {
            if (extreme.Count == 0)
            {
                // Extreme danger resolved: cancel shutdown, then solve
                // whatever lesser problem remains instead of ignoring it.
                Log("health_resolved", "info",
                    "Bada khatra khatam ho gaya, auto-shutdown cancel kar diya.");
                ResetIncident();
                _findings = findings;
                await SolveProblemsAsync(Notable(findings), ct)
                    .ConfigureAwait(false);
                StateChanged?.Invoke();
                return;
            }
            _findings = findings;
            await TickInnerAsync(ct).ConfigureAwait(false);
            return;
        }
        if (_state is "shutting_down" or "shutdown_done") return;

        _findings = findings;
        if (extreme.Count > 0 && settings.HealthAutoShutdownEnabled)
        {
            var key = IncidentKey(extreme);
            if (InCooldown(key, extreme)) return;
            _incidentId = Guid.NewGuid().ToString();
            _incidentKey = key;
            _state = "alerting";
            _alertCount = 0;
            _nextAlertAt = Now; // alert 1 immediately
            Log("health_critical_detected", "high",
                "PC ko bohat bada khatra hai: " +
                string.Join("; ", extreme.Select(f => f.RomanUrduDetail)) +
                " 3 alerts ke baad jawab na mila to PC band ho jayega.");
            await TickInnerAsync(ct).ConfigureAwait(false);
            return;
        }

        // Not extreme danger (or auto-shutdown disabled): NEVER shut
        // down. Alert + attempt safe repairs automatically.
        await SolveProblemsAsync(Notable(findings), ct).ConfigureAwait(false);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Solve-first path for every non-extreme problem (serious included):
    /// run the pre-approved safe repairs, record approval-gated steps as
    /// pending, then alert once per incident/cooldown with what was
    /// fixed and what needs the user. PC stays on; work continues.
    /// </summary>
    private async Task SolveProblemsAsync(
        List<HealthFinding> notable, CancellationToken ct)
    {
        if (notable.Count == 0) return;
        var key = IncidentKey(notable);
        if (InCooldown(key, notable)) return;
        SetCooldown(key, notable);

        _repairPlan = HealthRepairPlanner.Plan(notable);
        _repairLog.Clear();
        foreach (var item in _repairPlan.Where(i => i.SafeAutoRepair))
            await RunOneRepairAsync(item, ct).ConfigureAwait(false);
        var approval = _repairPlan.Where(i => i.RequiresApproval).ToList();
        var hardware = _repairPlan.Where(i => i.HardwareFault).ToList();
        _opt.StateStore?.Update(d =>
        {
            d.RepairLog = _repairLog.ToList();
            d.PendingRepairApprovals =
                approval.Select(i => i.ActionCode).ToList();
        });
        _lastRepairResult = approval.Count > 0 ? "repair_needs_approval"
            : hardware.Count > 0 ? "hardware_fault"
            : _repairLog.Count > 0 ? "repair_attempted" : "alert_only";

        var extra = new List<string>
        {
            "PC band nahi hoga — yeh bohat bada khatra nahi hai, " +
            "masla solve karne ki koshish ki gayi hai aur kaam chal raha hai.",
        };
        if (_repairLog.Count > 0)
            extra.Add("🔧 Solve ki koshish: " + string.Join("; ", _repairLog));
        if (approval.Count > 0)
            extra.Add("Agla step aap ki approval se hoga: " +
                string.Join("; ", approval.Select(i =>
                    i.RomanUrduTitle + " — " + i.UserActionRomanUrdu)));
        if (hardware.Count > 0)
            extra.Add("Yeh hardware masla hai, agent khud theek nahi kar " +
                "sakta: " + string.Join("; ", hardware.Select(i =>
                    i.RomanUrduTitle + ". Aap ko yeh karna hai: " +
                    i.UserActionRomanUrdu)));
        var alert = BuildAlert(1, notable, alertOnly: true, extraLines: extra);
        await DeliverAlertAsync(alert, ct).ConfigureAwait(false);
        Log("health_problem_solve_attempt", "medium",
            string.Join("; ", notable.Select(f => f.RomanUrduDetail)) +
            " | " + string.Join("; ", _repairLog) +
            (approval.Count > 0
                ? " | Approval pending: " +
                  string.Join(", ", approval.Select(i => i.ActionCode))
                : ""));
    }

    private static string IncidentKey(List<HealthFinding> findings) =>
        string.Join(",", findings.Select(f => f.Code)
                .OrderBy(c => c, DictionaryOrder.Comparer));

    private bool InCooldown(string key, List<HealthFinding> findings)
    {
        if (!_alertCooldownUntil.TryGetValue(key, out var until) || Now >= until)
            return false;
        int rank = findings.Max(f => HealthSeverities.Rank(f.Severity));
        // Escalation breaks cooldown: a worse problem always alerts.
        return rank <= _cooldownSeverityRank.GetValueOrDefault(key, 0);
    }

    private void SetCooldown(string key, List<HealthFinding> findings)
    {
        _alertCooldownUntil[key] = Now + TimeSpan.FromMinutes(30);
        _cooldownSeverityRank[key] =
            findings.Count == 0 ? 0
                : findings.Max(f => HealthSeverities.Rank(f.Severity));
    }

    // ---------------- timing ----------------

    public async Task TickAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { await TickInnerAsync(ct).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private async Task TickInnerAsync(CancellationToken ct)
    {
        // Process every due step (a long sleep/clock jump still sends
        // alerts 2 and 3 in order before the countdown ends).
        for (int guard = 0; guard < 10; guard++)
        {
            if (_state == "alerting" && _nextAlertAt is { } next && Now >= next)
            {
                _alertCount++;
                bool last = _alertCount >= TotalAlerts;
                _countdownEndsAt = last ? Now + FinalCountdown : null;
                _nextAlertAt = last ? null : next + AlertInterval;
                if (last) _state = "countdown";
                var alert = BuildAlert(_alertCount, Extreme(_findings),
                    alertOnly: false);
                await DeliverAlertAsync(alert, ct).ConfigureAwait(false);
                Log("health_alert", "high",
                    $"Health alert {_alertCount}/{TotalAlerts} bheja gaya: " +
                    string.Join("; ", _findings.Select(f => f.RomanUrduDetail)));
                StateChanged?.Invoke();
                continue;
            }
            if (_state == "countdown" && _countdownEndsAt is { } ends && Now >= ends)
            {
                await RunShutdownSequenceAsync(
                    "3 health alerts ke baad koi jawab nahi mila", ct)
                    .ConfigureAwait(false);
            }
            return;
        }
    }

    // ---------------- user response ----------------

    /// <summary>
    /// Any genuine user response cancels auto-shutdown. Voice alone can
    /// never cancel (or trigger) a security shutdown — voice may only
    /// request status. Chat ack needs a login session; local app
    /// buttons always count (physical presence).
    /// </summary>
    public async Task<HealthResponseResult> RespondAsync(
        string response, CommandOrigin origin, bool verifiedSession,
        bool local = false, CancellationToken ct = default)
    {
        var normalized = (response ?? "").Trim().ToLowerInvariant()
            .Replace('-', '_').Replace(' ', '_');
        bool shutdownNow = normalized is "shutdown_now" or "abhi_band_karo" or
                           "band_karo" or "shutdown";
        bool cancel = normalized is "watching" or "mein_dekh_raha_hoon" or
                      "dekh_raha_hoon" or "dont_shutdown" or "band_mat_karo" or
                      "cancel" or "ack" or "acknowledged";
        if (!shutdownNow && !cancel)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Response samajh nahi aya. Options: Mein dekh raha hoon / " +
                "Band mat karo / Abhi band karo.");
        if (origin == CommandOrigin.Voice && !local)
            throw new AgentException(ErrorCodes.VoiceRefused,
                OriginGate.VoiceRefusalMessage("voice_security:health.alertAck") +
                " Voice se sirf health status pooch sakte hain; shutdown " +
                "cancel/confirm chat (login session) ya PC par app se hoga.");
        if (origin == CommandOrigin.Chat && !local && !verifiedSession)
            throw new AgentException(ErrorCodes.LoginRequired,
                "Health alert ka jawab chat se dene ke liye app mein " +
                "Gmail+password se login chahiye (password chat mein kabhi nahi).");

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_state is not ("alerting" or "countdown"))
                return new HealthResponseResult(false, false, false,
                    "Is waqt koi health shutdown pending nahi hai.");
            if (cancel)
            {
                SetCooldown(_incidentKey, _findings);
                Log("health_shutdown_cancelled", "info",
                    $"User ne jawab diya ({normalized}, origin " +
                    $"{CommandOrigins.Name(origin)}); auto-shutdown cancel.");
                ResetIncident();
                StateChanged?.Invoke();
                return new HealthResponseResult(true, true, false,
                    "Shukriya, jawab mil gaya — auto-shutdown cancel kar diya hai. " +
                    "PC ki kharabi phir bhi check kar lein.");
            }
            // "Abhi band karo": user chose shutdown now. Still safe:
            // checkpoint first, evidence, then shutdown.
            await RunShutdownSequenceAsync(
                "User ne khud 'Abhi band karo' kaha", ct, userRequested: true)
                .ConfigureAwait(false);
            return new HealthResponseResult(true, false, true,
                "Theek hai, kaam checkpoint karke PC band kiya ja raha hai. " +
                "PC dobara on karne par kaam wahin se resume hoga.");
        }
        finally { _gate.Release(); }
    }

    private void ResetIncident()
    {
        _state = "normal";
        _incidentId = "";
        _incidentKey = "";
        _alertCount = 0;
        _nextAlertAt = null;
        _countdownEndsAt = null;
        _bootBlocked = false;
        _bootAlertText = "";
    }

    // ---------------- safe shutdown ----------------

    private async Task RunShutdownSequenceAsync(
        string reason, CancellationToken ct, bool userRequested = false)
    {
        if (_state is "shutting_down" or "shutdown_done") return;
        _state = "shutting_down";
        StateChanged?.Invoke();
        var actions = _opt.Actions;
        bool emergency = Emergency && !userRequested;
        var isolated = new List<string>();
        try
        {
            if (emergency && actions.IsolateNetworkAsync is not null)
            {
                try
                {
                    isolated = await actions.IsolateNetworkAsync(ct)
                        .ConfigureAwait(false);
                    Log("health_network_isolated", "high",
                        "Emergency mein network isolate kar diya gaya" +
                        (isolated.Count > 0
                            ? " (adapters: " + string.Join(", ", isolated) + ")."
                            : "."));
                }
                catch (Exception ex)
                {
                    Log("health_isolate_failed", "high",
                        "Network isolate nahi ho saka: " + ex.Message);
                }
            }

            // Non-emergency: a running video edit/pipeline completes and
            // exports first, within a bounded wait (completion rule).
            bool videoCompleted = false;
            if (!emergency && !userRequested &&
                actions.WaitForVideoTasksAsync is not null)
            {
                var wait = TimeSpan.FromMinutes(Math.Clamp(
                    Settings.HealthVideoCompletionWaitMinutes, 0, 240));
                if (wait > TimeSpan.Zero)
                {
                    try
                    {
                        videoCompleted = await actions
                            .WaitForVideoTasksAsync(wait, ct).ConfigureAwait(false);
                    }
                    catch { videoCompleted = false; }
                    Log(videoCompleted
                            ? "health_video_completed_before_shutdown"
                            : "health_video_wait_timeout",
                        "info",
                        videoCompleted
                            ? "Video edit/export shutdown se pehle mukammal ho gaya."
                            : "Video completion ka bounded intezar khatam; " +
                              "kaam checkpoint karke band kiya jayega.");
                }
            }

            // Checkpoint every running task at its exact step.
            var paused = new List<TaskRecord>();
            if (actions.CheckpointRunningTasksAsync is not null)
            {
                try
                {
                    paused = await actions.CheckpointRunningTasksAsync(
                        "health_auto_shutdown").ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log("health_checkpoint_failed", "high",
                        "Shutdown se pehle checkpoint fail: " + ex.Message);
                }
            }

            if (actions.GracefulCloseAppsAsync is not null)
            {
                try
                {
                    int closed = await actions.GracefulCloseAppsAsync(ct)
                        .ConfigureAwait(false);
                    Log("health_graceful_close", "info",
                        $"{closed} app(s) narmi se band karne ki koshish hui.");
                }
                catch { /* best effort */ }
            }

            string? evidencePath = null;
            if (actions.ExportEvidenceAsync is not null)
            {
                try
                {
                    evidencePath = await actions.ExportEvidenceAsync(reason)
                        .ConfigureAwait(false);
                }
                catch { /* evidence must not block a safety shutdown */ }
            }

            // v0.7.6 wake schedule BAND honay se pehle: battery =
            // charger/Wake-on-AC + wake-check, garmi = cooldown ke
            // baad wake. Schedule na lage to saaf BIOS note save.
            var wakePlan = WakePlanner.Plan(_findings, Settings, Now);
            WakeScheduleResult? wake = null;
            if (wakePlan is not null &&
                actions.ScheduleWakeAsync is not null)
            {
                try
                {
                    wake = await actions.ScheduleWakeAsync(
                        wakePlan, ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    wake = new WakeScheduleResult(false, "bios_note",
                        "Wake schedule nahi lag saka: " + ex.Message +
                        " BIOS mein RTC alarm / Wake-on-AC on karein, " +
                        "warna PC khud on karna hoga.");
                }
                Log(wake.Set ? "health_wake_scheduled"
                        : "health_wake_not_set",
                    wake.Set ? "info" : "high",
                    wake.NoteUrdu);
            }

            // Persist boot state BEFORE shutdown: reason + paused tasks +
            // completed reports, so boot can show/resume exactly.
            var completedReports = paused
                .Where(t => t.ReportQueued).Select(t => t.TaskId).ToList();
            _opt.StateStore?.Update(doc =>
            {
                doc.LastShutdownReason = reason;
                doc.LastShutdownSeverity = TopSeverity;
                doc.LastShutdownAtUtc = Now.ToString("o");
                doc.LastShutdownFindingCodes =
                    _findings.Select(f => f.Code).Distinct().ToList();
                doc.PausedTaskIdsAtShutdown =
                    paused.Select(t => t.TaskId).ToList();
                doc.CompletedReportTaskIdsAtShutdown = completedReports;
                doc.IsolatedAdapters = isolated;
                doc.BootHealthCheckedAtUtc = null;
                doc.BootHealthSafe = null;
                doc.BootAlertText = "";
                doc.WakeKind = wakePlan?.Kind ?? "";
                doc.WakeAtUtc = wakePlan?.WakeAtUtc.ToString("o");
                doc.WakeSet = wake?.Set ?? false;
                doc.WakeMode = wake?.Mode ?? "";
                doc.WakeNote = wake?.NoteUrdu ??
                    wakePlan?.NoteUrdu ?? "";
            });
            Log("health_auto_shutdown", "high",
                $"PC auto-shutdown: {reason}. Severity {TopSeverity}. " +
                $"Paused tasks: {paused.Count}." +
                (evidencePath is null ? "" : $" Evidence: {evidencePath}"));
            _state = "shutdown_done";
            StateChanged?.Invoke();

            // Wake timer hibernate se jagata hai: wake set ho aur
            // hibernate available ho to hibernate, warna shutdown
            // (phir sirf BIOS RTC/Wake-on-AC jagayega — note save
            // hai, jhoota dawa nahi).
            var hibernated = false;
            if (wake is { Set: true } &&
                actions.HibernateAsync is not null)
            {
                try
                {
                    hibernated = await actions.HibernateAsync(ct)
                        .ConfigureAwait(false);
                }
                catch { hibernated = false; }
                Log(hibernated ? "health_hibernate_for_wake"
                        : "health_hibernate_unavailable",
                    "info",
                    hibernated
                        ? "Wake schedule ke liye hibernate kiya gaya."
                        : "Hibernate available nahi; shutdown hoga, " +
                          "on honay ke liye BIOS RTC/Wake-on-AC " +
                          "chahiye hoga.");
            }
            if (!hibernated && actions.ShutdownAsync is not null)
                await actions.ShutdownAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log("health_shutdown_failed", "high",
                "Auto-shutdown sequence fail: " + ex.Message);
            _state = "countdown";
            _countdownEndsAt = Now + TimeSpan.FromMinutes(1);
            StateChanged?.Invoke();
            throw;
        }
    }

    // ---------------- boot check + resume gate ----------------

    /// <summary>
    /// Boot/login: health check FIRST, solve problems first. Resume is
    /// blocked ONLY if extreme danger remains after repairs; lesser
    /// problems are repaired/reported and work continues. Safe = restore isolated
    /// network, show shutdown reason + paused tasks + queued reports;
    /// resume then needs a fresh login (dispatcher gate) at the exact step.
    /// </summary>
    public async Task<object> BootCheckAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var snapshot = await _opt.ReadSignalsAsync(ct).ConfigureAwait(false);
            _lastSnapshot = snapshot;
            _lastCheckAt = Now;
            var findings = HealthEvaluator.Evaluate(snapshot, Settings);
            _findings = findings;
            var notable = Notable(findings);
            bool safe = Extreme(findings).Count == 0;
            _bootBlocked = false;

            var doc = _opt.StateStore?.Load() ?? new HealthStateDocument();
            string bootText = "";
            if (notable.Count > 0)
            {
                // Repair stage FIRST: diagnose -> safe auto-repairs ->
                // re-verify. Only remaining extreme danger blocks resume.
                bootText = await RunBootRepairStageAsync(notable, ct)
                    .ConfigureAwait(false);
                findings = _findings;
                safe = !_bootBlocked;
            }
            if (!safe)
            {
                _bootAlertText = bootText;
                Log("health_boot_still_critical", "high", bootText);
                var alert = BuildAlert(1, Extreme(findings),
                    alertOnly: false, boot: true);
                await DeliverAlertAsync(alert, ct).ConfigureAwait(false);
            }
            else
            {
                _bootAlertText = "";
                // Restore exactly the adapters we isolated, nothing else.
                if (doc.IsolatedAdapters.Count > 0 &&
                    _opt.Actions.RestoreNetworkAsync is not null)
                {
                    try
                    {
                        await _opt.Actions.RestoreNetworkAsync(
                            doc.IsolatedAdapters, ct).ConfigureAwait(false);
                        Log("health_network_restored", "info",
                            "Boot par network wapas ON kar diya gaya.");
                    }
                    catch { /* user can re-enable manually; UI says so */ }
                }
                var repairNote = bootText;
                bootText = (repairNote.Length > 0 ? repairNote + " " : "") +
                    (string.IsNullOrWhiteSpace(doc.LastShutdownReason)
                    ? "PC on ho gaya hai aur health theek hai."
                    : $"PC dobara on ho gaya hai aur health ab theek hai. " +
                      $"Pehle PC is wajah se band hua tha: {doc.LastShutdownReason}. " +
                      "Ruka hua kaam app mein fresh login karne par wahin se shuru " +
                      "hoga jahan ruka tha.");
                Log("health_boot_ok", "info", bootText);
            }

            _opt.StateStore?.Update(d =>
            {
                d.BootHealthCheckedAtUtc = Now.ToString("o");
                d.BootHealthSafe = safe;
                d.BootAlertText = _bootAlertText;
                if (safe) d.IsolatedAdapters = new List<string>();
            });
            StateChanged?.Invoke();
            return BootPayload(bootText, safe, findings);
        }
        finally { _gate.Release(); }
    }

    private object BootPayload(string bootText, bool safe,
        List<HealthFinding> findings)
    {
        var doc = _opt.StateStore?.Load() ?? new HealthStateDocument();
        return new
        {
            bootHealthSafe = safe,
            bootBlocked = _bootBlocked,
            bootAlertText = bootText,
            lastShutdownReason = doc.LastShutdownReason,
            lastShutdownSeverity = doc.LastShutdownSeverity,
            lastShutdownAtUtc = doc.LastShutdownAtUtc,
            lastShutdownAtPkt = doc.LastShutdownAtUtc is null ? null
                : PktTime.FormatSafe(doc.LastShutdownAtUtc),
            wakeKind = doc.WakeKind,
            wakeAtUtc = doc.WakeAtUtc,
            wakeSet = doc.WakeSet,
            wakeMode = doc.WakeMode,
            wakeNote = doc.WakeNote,
            pausedTaskIdsAtShutdown = doc.PausedTaskIdsAtShutdown,
            completedReportTaskIdsAtShutdown =
                doc.CompletedReportTaskIdsAtShutdown,
            findings = findings.Select(f => new
            {
                code = f.Code, severity = f.Severity,
                emergency = f.Emergency, detail = f.RomanUrduDetail,
            }).ToList(),
            resumeRule = safe
                ? "App mein Gmail+password se fresh login karein, phir task-resume se kaam " +
                  "exact step se shuru hoga; mukammal steps dobara nahi honge."
                : "Bohat bada khatra theek honay tak resume band hai.",
        };
    }

    /// <summary>
    /// Boot repair stage: diagnose, run pre-approved safe repairs,
    /// re-verify. Returns Roman Urdu boot text; sets _bootBlocked ONLY
    /// when extreme danger remains. Hardware/approval steps are
    /// reported and work continues.
    /// </summary>
    private async Task<string> RunBootRepairStageAsync(
        List<HealthFinding> notable, CancellationToken ct)
    {
        _repairPlan = HealthRepairPlanner.Plan(notable);
        _repairLog.Clear();
        var hardware = _repairPlan.Where(p => p.HardwareFault).ToList();
        var safeRepairs = _repairPlan.Where(p => p.SafeAutoRepair).ToList();
        var approvalRepairs = _repairPlan
            .Where(p => p.RequiresApproval).ToList();
        Log("health_repair_diagnosis", "high",
            "Boot diagnosis: " +
            string.Join("; ", notable.Select(f => f.RomanUrduDetail)) +
            " | Plan: " + string.Join(", ",
                _repairPlan.Select(p => p.ActionCode)));

        foreach (var item in safeRepairs)
            await RunOneRepairAsync(item, ct).ConfigureAwait(false);

        // Re-verify health after repairs — never fake "solved".
        var snapshot = await _opt.ReadSignalsAsync(ct).ConfigureAwait(false);
        _lastSnapshot = snapshot;
        _lastCheckAt = Now;
        _findings = HealthEvaluator.Evaluate(snapshot, Settings);
        var stillNotable = Notable(_findings);
        var stillExtreme = Extreme(_findings);

        _opt.StateStore?.Update(d =>
        {
            d.RepairLog = _repairLog.ToList();
            d.PendingRepairApprovals = stillNotable.Count > 0
                ? approvalRepairs.Select(p => p.ActionCode).ToList()
                : new List<string>();
        });

        if (stillNotable.Count == 0 && hardware.Count == 0)
        {
            _bootBlocked = false;
            _lastRepairResult = "repair_succeeded";
            Log("health_repair_succeeded", "info",
                "Problem solve ho gaya, health dobara check mein theek hai: " +
                string.Join("; ", _repairLog));
            return "🔧 PC ki kharabi pehle solve kar di gayi hai (" +
                   string.Join("; ", _repairLog) +
                   ") aur health dobara check mein theek hai.";
        }

        // Only remaining extreme danger blocks resume / keeps PC in the
        // shutdown rule. Hardware/approval problems: report, work goes on.
        _bootBlocked = stillExtreme.Count > 0;
        if (hardware.Count > 0)
        {
            _lastRepairResult = "hardware_fault";
            var text = "⚠️ PC on ho gaya hai lekin yeh hardware masla hai, " +
                "agent khud theek nahi kar sakta: " +
                string.Join("; ", hardware.Select(h =>
                    h.RomanUrduTitle + ". Aap ko yeh karna hai: " +
                    h.UserActionRomanUrdu)) +
                (_bootBlocked
                    ? " Bohat bada khatra hai, is liye ruka hua kaam " +
                      "mehfooz paused hai."
                    : " PC band nahi hoga aur kaam chal sakta hai; " +
                      "yeh masla jald theek karwayein.");
            Log("health_repair_hardware", "high", text);
            return text;
        }
        if (approvalRepairs.Count > 0)
        {
            _lastRepairResult = "repair_needs_approval";
            var text = "⚠️ Safe repairs ho gaye lekin masla abhi bhi hai: " +
                string.Join("; ", stillNotable.Select(f => f.RomanUrduDetail)) +
                " Agla step: " + string.Join("; ", approvalRepairs.Select(
                    p => p.RomanUrduTitle + " — " + p.UserActionRomanUrdu)) +
                " Approval ke baghair yeh step nahi hoga; PC band nahi " +
                "hoga aur baaki kaam chal sakta hai.";
            Log("health_repair_needs_approval", "high", text);
            return text;
        }
        _lastRepairResult = "repair_failed";
        var failedText = "⚠️ Repair ki koshish hui lekin masla solve nahi " +
            "hua: " + string.Join("; ",
                stillNotable.Select(f => f.RomanUrduDetail)) +
            " Koshish: " + string.Join("; ", _repairLog) +
            (_bootBlocked
                ? " Bohat bada khatra hai, ruka hua kaam mehfooz paused hai."
                : " PC band nahi hoga; kaam chal sakta hai, masla phir " +
                  "check hota rahega.");
        Log("health_repair_failed", "high", failedText);
        return failedText;
    }

    private async Task<bool> RunOneRepairAsync(
        HealthRepairPlanItem item, CancellationToken ct)
    {
        HealthRepairActionResult result;
        try
        {
            if (item.ActionCode == "block_attacker_ip" &&
                _opt.BlockAttackerIpsAsync is not null)
            {
                int blocked = await _opt.BlockAttackerIpsAsync(ct)
                    .ConfigureAwait(false);
                result = new HealthRepairActionResult(blocked > 0,
                    blocked > 0 ? $"{blocked} hamla-awar IP block ho gaye."
                                : "Block karne ke liye koi attacker IP record nahi mila.");
            }
            else if (_opt.RunRepairAsync is not null)
            {
                result = await _opt.RunRepairAsync(item.ActionCode, ct)
                    .ConfigureAwait(false);
            }
            else
            {
                result = new HealthRepairActionResult(false,
                    "Repair runner available nahi hai.");
            }
        }
        catch (Exception ex)
        {
            result = new HealthRepairActionResult(false, ex.Message);
        }
        var line = $"{item.RomanUrduTitle}: " +
                   (result.Success ? "ho gaya" : "nahi hua") +
                   " — " + result.Detail;
        _repairLog.Add(line);
        Log(result.Success ? "health_repair_action" : "health_repair_action_failed",
            result.Success ? "info" : "high", line);
        return result.Success;
    }

    /// <summary>
    /// Approval-gated repair (destructive / driver install): chat needs
    /// FRESH login + explicit approval; voice refused; local app counts.
    /// After running, health is re-verified before resume unblocks.
    /// </summary>
    public async Task<HealthResponseResult> ApprovePendingRepairsAsync(
        CommandOrigin origin, bool freshSession, bool approved,
        bool local = false, CancellationToken ct = default)
    {
        if (origin == CommandOrigin.Voice && !local)
            throw new AgentException(ErrorCodes.VoiceRefused,
                OriginGate.VoiceRefusalMessage("voice_security:health.repairApprove"));
        if (!local && origin == CommandOrigin.Chat && !freshSession)
            throw new AgentException(ErrorCodes.LoginFreshRequired,
                "Destructive repair ke liye app mein Gmail+password se fresh " +
                "login karein (password chat mein kabhi nahi).");
        if (!local && !approved)
            throw new AgentException(ErrorCodes.ApprovalRequired,
                "Destructive repair ke liye user ki wazeh approval chahiye.");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var pending = _repairPlan.Where(p => p.RequiresApproval).ToList();
            if (pending.Count == 0)
                return new HealthResponseResult(false, false, false,
                    "Koi approval-wala repair step pending nahi hai.");
            foreach (var item in pending)
                await RunOneRepairAsync(item, ct).ConfigureAwait(false);
            var snapshot = await _opt.ReadSignalsAsync(ct).ConfigureAwait(false);
            _lastSnapshot = snapshot;
            _findings = HealthEvaluator.Evaluate(snapshot, Settings);
            var stillNotable = Notable(_findings);
            _opt.StateStore?.Update(d =>
            {
                d.RepairLog = _repairLog.ToList();
                d.PendingRepairApprovals = stillNotable.Count > 0
                    ? pending.Select(p => p.ActionCode).ToList()
                    : new List<string>();
            });
            if (stillNotable.Count == 0)
            {
                _bootBlocked = false;
                _bootAlertText = "";
                _lastRepairResult = "repair_succeeded_after_approval";
                Log("health_repair_succeeded", "info",
                    "Approval-wala repair ho gaya, health theek hai. " +
                    "Ab app mein login karke kaam resume ho sakta hai.");
                StateChanged?.Invoke();
                return new HealthResponseResult(true, false, false,
                    "Problem solve ho gaya hai aur health theek hai. " +
                    "Ab app mein fresh login karke kaam wahin se resume karein.");
            }
            _bootBlocked = Extreme(_findings).Count > 0;
            _lastRepairResult = "repair_failed";
            Log("health_repair_failed", "high",
                "Approval-wala repair ke baad bhi masla hai: " +
                string.Join("; ", stillNotable.Select(f => f.RomanUrduDetail)));
            return new HealthResponseResult(true, false, false,
                "Repair ki koshish hui lekin masla abhi bhi hai: " +
                string.Join("; ", stillNotable.Select(f => f.RomanUrduDetail)) +
                (_bootBlocked
                    ? " Bohat bada khatra hai, kaam paused rahega."
                    : " PC band nahi hoga, kaam chal sakta hai."));
        }
        finally { _gate.Release(); }
    }

    /// <summary>True when resume must be blocked: extreme danger remains
    /// at boot, or the extreme-danger shutdown flow is running. Serious
    /// problems alone never block resume (solve + alert, work continues).</summary>
    public bool ResumeBlocked(out string message)
    {
        if (_bootBlocked)
        {
            message = _bootAlertText.Length > 0 ? _bootAlertText :
                "PC ko bohat bada khatra abhi bhi hai; kaam resume nahi " +
                "hoga jab tak khatra theek na ho.";
            return true;
        }
        if (_state is "alerting" or "countdown" or "shutting_down")
        {
            message = "PC par bohat bade khatray ka alert chal raha hai " +
                      $"({_state}); pehle alert ka jawab dein ya kharabi " +
                      "theek karein, phir resume hoga.";
            return true;
        }
        message = "";
        return false;
    }

    // ---------------- alerts + status ----------------

    private HealthAlert BuildAlert(int alertNumber,
        List<HealthFinding> findings, bool alertOnly, bool boot = false,
        List<string>? extraLines = null)
    {
        var now = Now;
        long secondsLeft = 0;
        if (!alertOnly && !boot)
        {
            var remainingAlerts = Math.Max(0, TotalAlerts - alertNumber);
            secondsLeft = (long)(remainingAlerts * AlertInterval +
                                 FinalCountdown).TotalSeconds;
            if (_state == "countdown" && _countdownEndsAt is { } ends)
                secondsLeft = Math.Max(0, (long)(ends - now).TotalSeconds);
        }
        var severity = findings.Count == 0 ? HealthSeverities.Warning
            : HealthSeverities.Name(findings.Max(
                f => HealthSeverities.Rank(f.Severity)));
        var lines = new List<string>
        {
            boot ? "⚠️ PC Agent Health Alert (PC on honay par)"
                 : alertOnly
                     ? "ℹ️ PC Agent Health Khabar — PC band nahi hoga"
                     : $"⚠️ PC Agent Health Alert {alertNumber}/{TotalAlerts}",
            "Masla: " + string.Join("; ",
                findings.Select(f => f.RomanUrduDetail)),
            $"Severity: {severity}",
            $"Waqt: {PktTime.Format(now)}",
        };
        if (extraLines is not null) lines.AddRange(extraLines);
        else if (boot)
            lines.Add("Bohat bada khatra hai — ruka hua kaam abhi resume " +
                      "nahi hoga, pehle khatra theek karein.");
        else if (alertOnly)
            lines.Add(!Settings.HealthAutoShutdownEnabled &&
                      findings.Any(f => f.ShutdownEligible)
                ? "Auto-shutdown settings mein band hai, is liye PC band nahi " +
                  "hoga. Sirf khabar di hai."
                : "PC band nahi hoga — masla solve karne ki koshish ki " +
                  "gayi hai, kaam chal raha hai.");
        else
        {
            lines.Add(alertNumber < TotalAlerts
                ? $"Jawab na mila to kul {TotalAlerts} alerts ke baad PC khud " +
                  $"band ho jayega (takreeban {secondsLeft / 60} minute mein)."
                : $"Yeh aakhri alert hai. Jawab na mila to " +
                  $"{secondsLeft} second mein PC khud band ho jayega. " +
                  "Chal raha kaam pehle checkpoint hoga.");
            lines.Add("Jawab dein: Mein dekh raha hoon / Band mat karo / Abhi band karo");
        }
        return new HealthAlert(
            _incidentId.Length > 0 ? _incidentId : Guid.NewGuid().ToString(),
            alertNumber, TotalAlerts, severity,
            findings.Any(f => f.Emergency), findings,
            string.Join("\n", lines),
            now.ToString("o"), PktTime.Format(now),
            _nextAlertAt?.ToString("o"), _countdownEndsAt?.ToString("o"),
            secondsLeft, ResponseOptions,
            ShutdownFlow: !alertOnly);
    }

    private async Task DeliverAlertAsync(HealthAlert alert, CancellationToken ct)
    {
        _lastAlert = alert;
        try { AlertRaised?.Invoke(alert); } catch { }
        if (_opt.AlertSink is not null)
        {
            try { await _opt.AlertSink.SendAsync(alert, ct).ConfigureAwait(false); }
            catch { /* popup failure must not break the flow */ }
        }
        // Email if configured (owner SMTP). Chat payload rides ping /
        // health.status (structured), so Muse can relay it in chat.
        // Health alert email goes to the login Gmail (legacy OTP email
        // only as a pre-migration fallback).
        var email = !string.IsNullOrWhiteSpace(Settings.LoginEmail)
            ? Settings.LoginEmail : Settings.OtpEmail;
        if (_opt.EmailSender is { IsConfigured: true } &&
            EmailUtil.IsValid(email))
        {
            try
            {
                await _opt.EmailSender.SendHealthAlertAsync(email,
                    $"PC Agent Health Alert {alert.AlertNumber}/{alert.TotalAlerts}",
                    alert.RomanUrduText, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log("health_alert_email_failed", "medium",
                    "Health alert email nahi gaya: " + ex.Message);
            }
        }
    }

    public object StatusPayload()
    {
        var doc = _opt.StateStore?.Load() ?? new HealthStateDocument();
        long? countdownLeft = _state == "countdown" && _countdownEndsAt is { } ends
            ? Math.Max(0, (long)(ends - Now).TotalSeconds) : null;
        return new
        {
            state = _state,
            severity = TopSeverity,
            emergency = Emergency,
            autoShutdownEnabled = Settings.HealthAutoShutdownEnabled,
            shutdownSeverityThreshold =
                Settings.HealthShutdownSeverityThreshold,
            alertIntervalMinutes = Settings.HealthAlertIntervalMinutes,
            finalCountdownSeconds = Settings.HealthFinalCountdownSeconds,
            alertCount = _alertCount,
            totalAlerts = TotalAlerts,
            nextAlertAtUtc = _nextAlertAt?.ToString("o"),
            countdownEndsAtUtc = _countdownEndsAt?.ToString("o"),
            countdownSecondsLeft = countdownLeft,
            findings = _findings.Select(f => new
            {
                code = f.Code, severity = f.Severity,
                emergency = f.Emergency, detail = f.RomanUrduDetail,
            }).ToList(),
            lastCheckAtUtc = _lastCheckAt?.ToString("o"),
            pendingAlert = _state is "alerting" or "countdown"
                ? _lastAlert?.Structured() : null,
            bootBlocked = _bootBlocked,
            bootAlertText = _bootAlertText,
            repairPlan = _repairPlan.Select(p => new
            {
                actionCode = p.ActionCode, findingCode = p.FindingCode,
                title = p.RomanUrduTitle, safeAutoRepair = p.SafeAutoRepair,
                requiresApproval = p.RequiresApproval,
                hardwareFault = p.HardwareFault,
                userAction = p.UserActionRomanUrdu,
            }).ToList(),
            repairLog = _repairLog.ToList(),
            lastRepairResult = _lastRepairResult,
            lastShutdownReason = doc.LastShutdownReason,
            lastShutdownAtUtc = doc.LastShutdownAtUtc,
            wakeKind = doc.WakeKind,
            wakeAtUtc = doc.WakeAtUtc,
            wakeSet = doc.WakeSet,
            wakeMode = doc.WakeMode,
            wakeNote = doc.WakeNote,
            bootHealthSafe = doc.BootHealthSafe,
            responseOptions = ResponseOptions,
            note = "Auto-shutdown sirf bohat bade khatray par hoga (active " +
                   "malware/intrusion, CPU had se zyada garam). Baaki har " +
                   "masla — serious bhi — solve karne ki koshish + alert, " +
                   "PC band nahi hoga aur kaam chalega.",
        };
    }

    /// <summary>Roman Urdu one-block summary for the app window.</summary>
    public string SummaryText()
    {
        var doc = _opt.StateStore?.Load() ?? new HealthStateDocument();
        var lines = new List<string>();
        if (_bootBlocked && _bootAlertText.Length > 0)
            lines.Add(_bootAlertText);
        else if (!string.IsNullOrWhiteSpace(doc.LastShutdownReason) &&
                 doc.BootHealthSafe == true)
            lines.Add($"PC pehle is wajah se band hua tha: {doc.LastShutdownReason}. " +
                      "Health ab theek hai; ruka kaam app mein fresh login karke " +
                      "wahin se resume hoga.");
        lines.Add(_state switch
        {
            "alerting" => $"⚠️ Bohat bada khatra: alert {_alertCount}/{TotalAlerts} " +
                          "ja chuka hai. Jawab dein warna PC khud band ho jayega.",
            "countdown" => "⛔ Aakhri countdown chal raha hai: " +
                           $"{Math.Max(0, (long)((_countdownEndsAt ?? Now) - Now).TotalSeconds)} " +
                           "second mein PC band ho jayega. Cancel karna hai to " +
                           "neeche jawab dein.",
            "shutting_down" => "PC mehfooz tareeqay se band kiya ja raha hai...",
            _ => _findings.Count == 0
                ? "PC health theek hai. Chhota masla sirf alert hoga, PC band nahi hoga."
                : "PC health: " + string.Join("; ",
                    _findings.Select(f => f.RomanUrduDetail)),
        });
        if (_lastAlert is not null && _state is "alerting" or "countdown")
            lines.Add(_lastAlert.RomanUrduText);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Compact summary for status.ping.</summary>
    public object PingSummary()
    {
        long? countdownLeft = _state == "countdown" && _countdownEndsAt is { } ends
            ? Math.Max(0, (long)(ends - Now).TotalSeconds) : null;
        return new
        {
            state = _state,
            severity = TopSeverity,
            alertCount = _alertCount,
            totalAlerts = TotalAlerts,
            countdownSecondsLeft = countdownLeft,
            bootBlocked = _bootBlocked,
            pendingAlertText = _state is "alerting" or "countdown"
                ? _lastAlert?.RomanUrduText : null,
        };
    }
}
