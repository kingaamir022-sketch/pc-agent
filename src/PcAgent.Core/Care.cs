using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// "Har cheez ka khyal" guardian (user rule 2026-12-24: "yah meri har
/// ek chiz ka khyal rakhy chahy kuch bi"). Care dashboard har cheez ki
/// halat ek jagah dikhata hai, waqt par khud check karta hai, masla
/// mile to pehle khud safe tareeqay se solve karta hai, approval wala
/// kaam approval queue mein dalta hai, aham folders ki backup halat
/// rakhta hai, aur roz subah "PC ka khyal" report deta hai.
///
/// Rules barqarar: login/STOP rules waisay hi (STOP par auto care band,
/// sirf halat dikhti hai), shutdown sirf extreme danger (health
/// monitor ka kaam, care kabhi shutdown nahi karta), mana-kaam policy
/// waisi hi. Koi jhoota dawa nahi: jo sensor/data na mile wahan tile
/// par saaf "maloom nahi" likha aata hai aur score mein shamil nahi
/// hota.
/// </summary>
public static class CareStatus
{
    public const string Theek = "theek";       // sab theek
    public const string Dhyan = "dhyan";       // dhyan dein (warning)
    public const string Masla = "masla";       // masla hai (serious)
    public const string MaloomNahi = "maloom_nahi"; // data nahi mila
}

/// <summary>Health sensors ke ilawa care signals. Har field nullable:
/// na mile to "maloom nahi", kabhi andaza nahi.</summary>
public sealed record CareExtraSignals(
    int? WindowsUpdatePending = null,
    bool? WindowsUpdateRestartRequired = null,
    int? DriverProblemCount = null,
    int? DriverOldCount = null,
    int? StartupEntryCount = null,
    bool? InternetOnline = null,
    long? TempBytes = null,
    long? RecycleBinBytes = null,
    double? DefenderScanAgeDays = null,
    double? UptimeDays = null,
    string Detail = "");

public sealed record CareSnapshot(
    HealthSignalSnapshot Health,
    CareExtraSignals Extra,
    string CheckedAtUtc,
    bool Deep);

/// <summary>Dashboard ki ek tile: har cheez ki halat saade alfaaz mein.</summary>
public sealed record CareTile(
    string Id, string Label, string Icon, string Status,
    string Value, string Detail, string UserAction = "")
{
    public object Structured() => new
    {
        id = Id, label = Label, icon = Icon, status = Status,
        value = Value, detail = Detail, userAction = UserAction,
    };
}

/// <summary>Backup config — sirf user app mein chunta hai. Jab tak
/// Enabled na ho, agent khud se koi copy shuru nahi karti; sirf
/// Documents/Desktop ka size/report dikhta hai.</summary>
public sealed class CareBackupConfig
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("folders")] public List<string> Folders { get; set; } = new();
    [JsonPropertyName("destination")] public string Destination { get; set; } = "";
    /// <summary>"rozana" (daily) ya "hafta" (weekly).</summary>
    [JsonPropertyName("schedule")] public string Schedule { get; set; } = "rozana";
    [JsonPropertyName("lastRunUtc")] public string? LastRunUtc { get; set; }
    [JsonPropertyName("lastResult")] public string LastResult { get; set; } = "";
}

public sealed record CareLogEntry(string TimeUtc, string Text);

/// <summary>Persisted care state (DPAPI-protected on Windows).</summary>
public sealed class CareStateDocument
{
    [JsonPropertyName("lastLightCheckUtc")] public string? LastLightCheckUtc { get; set; }
    [JsonPropertyName("lastDeepCheckUtc")] public string? LastDeepCheckUtc { get; set; }
    [JsonPropertyName("lastScore")] public int? LastScore { get; set; }
    [JsonPropertyName("lastTiles")] public List<CareTile> LastTiles { get; set; } = new();
    [JsonPropertyName("solvedLog")] public List<CareLogEntry> SolvedLog { get; set; } = new();
    [JsonPropertyName("alertLog")] public List<CareLogEntry> AlertLog { get; set; } = new();
    /// <summary>Approval dedupe: key -> last created UTC (24h cooldown).</summary>
    [JsonPropertyName("approvalKeys")] public Dictionary<string, string> ApprovalKeys { get; set; } = new();
    [JsonPropertyName("backup")] public CareBackupConfig Backup { get; set; } = new();
    [JsonPropertyName("dailyReportPktDate")] public string DailyReportPktDate { get; set; } = "";
    [JsonPropertyName("dailyReportText")] public string DailyReportText { get; set; } = "";
    /// <summary>App saaf band hui thi? null = pehli dafa. false par
    /// agli start par crash ki peshkash (resume) dikhti hai.</summary>
    [JsonPropertyName("previousExitClean")] public bool? PreviousExitClean { get; set; }
    [JsonPropertyName("crashOfferPending")] public bool CrashOfferPending { get; set; }
}

/// <summary>Pure tile/score evaluation — sensors se tiles, koi I/O nahi.</summary>
public static class CareEvaluator
{
    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        double v = bytes;
        string[] units = { "KB", "MB", "GB", "TB" };
        int i = -1;
        do { v /= 1024; i++; } while (v >= 1024 && i < units.Length - 1);
        return $"{v:0.#} {units[i]}";
    }

    private static CareTile Unknown(string id, string label, string icon,
        string detail) =>
        new(id, label, icon, CareStatus.MaloomNahi, "Maloom nahi", detail);

    /// <summary>Health + extra signals se dashboard tiles. Backup aur
    /// kaam (tasks) wali tiles manager alag se jorta hai.</summary>
    public static List<CareTile> Tiles(CareSnapshot snap, AgentSettings settings)
    {
        var h = snap.Health;
        var x = snap.Extra;
        var tiles = new List<CareTile>();

        // 1. Temperature / health
        if (h.CpuTempC is { } temp)
            tiles.Add(new("temperature", "Temperature", "health",
                temp >= settings.HealthCpuTempSeriousC ? CareStatus.Masla
                : temp >= settings.HealthCpuTempWarningC ? CareStatus.Dhyan
                : CareStatus.Theek,
                $"{temp:0}°C",
                temp >= settings.HealthCpuTempWarningC
                    ? "CPU garam chal raha hai."
                    : "CPU ka temperature theek hai.",
                temp >= settings.HealthCpuTempSeriousC
                    ? "Fan/heatsink ki dhool saaf karein, hawa ka rasta khula rakhein."
                    : ""));
        else
            tiles.Add(Unknown("temperature", "Temperature", "health",
                "Is PC par temperature sensor nahi mila, is liye andaza nahi lagaya."));

        // 2. Disk jagah + SMART
        if (h.DiskSmartFailurePredicted == true)
            tiles.Add(new("disk", "Disk", "folder", CareStatus.Masla,
                "Kharab honay wali hai",
                "Disk SMART failure prediction de rahi hai.",
                "Aham data ka backup foran karein, disk badalna parega."));
        else if (h.DiskFreePercent is { } freePct)
            tiles.Add(new("disk", "Disk", "folder",
                freePct <= settings.HealthDiskFreeCriticalPercent ? CareStatus.Masla
                : freePct <= 10 ? CareStatus.Dhyan : CareStatus.Theek,
                $"{freePct:0.#}% jagah khali" +
                    (h.DiskFreeBytes is { } fb ? $" ({FormatBytes(fb)})" : ""),
                h.DiskSmartFailurePredicted == false
                    ? "Disk sehat (SMART) theek hai."
                    : "Disk sehat (SMART) maloom nahi.",
                freePct <= 10 ? "Bari purani files hataein ya backup le kar jagah khali karein." : ""));
        else
            tiles.Add(Unknown("disk", "Disk", "folder",
                "Disk ki maloomat nahi mil sakin."));

        // 3. RAM / CPU
        if (h.RamUsedPercent is { } ram || h.CpuLoadPercent is { } cpu0)
        {
            var ramV = h.RamUsedPercent;
            var cpuV = h.CpuLoadPercent;
            var status =
                (ramV >= 98 || cpuV >= 98) ? CareStatus.Masla
                : (ramV >= 90 || cpuV >= 90) ? CareStatus.Dhyan
                : CareStatus.Theek;
            tiles.Add(new("ram_cpu", "RAM / CPU", "target", status,
                $"RAM {(ramV is { } r ? $"{r:0}%" : "maloom nahi")} · " +
                $"CPU {(cpuV is { } c ? $"{c:0}%" : "maloom nahi")}",
                status == CareStatus.Theek
                    ? "Bojh aam hai."
                    : "Bojh zyada hai, PC sust ho sakta hai.",
                status == CareStatus.Theek ? ""
                    : "Jo apps istemal nahi ho rahin woh band kar dein."));
        }
        else
            tiles.Add(Unknown("ram_cpu", "RAM / CPU", "target",
                "RAM/CPU ka bojh maloom nahi ho saka."));

        // 4. Battery
        if (h.BatteryPercent is { } batt)
            tiles.Add(new("battery", "Battery", "power",
                h.BatteryCritical == true ||
                batt <= settings.HealthBatteryCriticalPercent
                    ? CareStatus.Masla
                    : batt <= 15 ? CareStatus.Dhyan : CareStatus.Theek,
                $"{batt:0}%",
                batt <= 15 ? "Battery kam hai." : "Battery theek hai.",
                batt <= 15 ? "Charger laga dein." : ""));
        else
            tiles.Add(Unknown("battery", "Battery", "power",
                "Battery nahi mili (desktop PC ho sakta hai) — maloom nahi."));

        // 5. Defender / Firewall
        bool? prot = h.DefenderEnabled is null && h.FirewallEnabled is null &&
                     h.DefenderRealTimeProtection is null
            ? null
            : h.DefenderEnabled != false && h.FirewallEnabled != false &&
              h.DefenderRealTimeProtection != false;
        if (prot is null)
            tiles.Add(Unknown("protection", "Defender / Firewall", "security",
                "Hifazat ki halat maloom nahi ho saki."));
        else if (prot == false)
            tiles.Add(new("protection", "Defender / Firewall", "security",
                CareStatus.Masla, "Band hai",
                "Defender ya Firewall band hai, PC ghair-mehfooz hai.",
                "Agent khud ON karne ki koshish karegi; na ho to Windows Security se ON karein."));
        else
            tiles.Add(new("protection", "Defender / Firewall", "security",
                x.DefenderScanAgeDays is { } age && age > 14
                    ? CareStatus.Dhyan : CareStatus.Theek,
                "ON hai",
                x.DefenderScanAgeDays is { } a
                    ? $"Aakhri scan {a:0} din pehle hua tha."
                    : "Defender aur Firewall dono ON hain.",
                x.DefenderScanAgeDays is { } a2 && a2 > 14
                    ? "Defender ka full scan chala lein." : ""));

        // 6. Windows Update
        if (x.WindowsUpdateRestartRequired == true)
            tiles.Add(new("windows_update", "Windows Update", "refresh",
                CareStatus.Dhyan, "Restart baqi hai",
                "Update lag chuka hai, PC restart mang raha hai.",
                "Kaam save karke PC restart kar dein."));
        else if (x.WindowsUpdatePending is { } pending)
            tiles.Add(new("windows_update", "Windows Update", "refresh",
                pending > 0 ? CareStatus.Dhyan : CareStatus.Theek,
                pending > 0 ? $"{pending} update baqi" : "Sab update hain",
                pending > 0
                    ? "Windows ke update lagane baqi hain."
                    : "Windows up to date hai.",
                pending > 0
                    ? "Approval dein to agent update lagane ki koshish karegi, warna Settings > Windows Update se lagayein."
                    : ""));
        else
            tiles.Add(Unknown("windows_update", "Windows Update", "refresh",
                "Windows Update ki halat maloom nahi ho saki (gehra check roz hota hai)."));

        // 7. Drivers
        if (x.DriverProblemCount is { } drvProb)
            tiles.Add(new("drivers", "Drivers", "plug",
                drvProb > 0 ? CareStatus.Masla
                : x.DriverOldCount is { } old && old > 0 ? CareStatus.Dhyan
                : CareStatus.Theek,
                drvProb > 0 ? $"{drvProb} driver mein masla"
                : x.DriverOldCount is { } o && o > 0 ? $"{o} purane driver"
                : "Sab theek",
                drvProb > 0
                    ? "Kuch devices ke driver kharab/missing hain."
                    : "Driveron mein koi masla nahi mila.",
                drvProb > 0
                    ? "Approval dein to agent driver update ki koshish karegi."
                    : ""));
        else
            tiles.Add(Unknown("drivers", "Drivers", "plug",
                "Driveron ki halat maloom nahi ho saki (gehra check roz hota hai)."));

        // 8. Startup bojh
        if (x.StartupEntryCount is { } startup)
            tiles.Add(new("startup", "Startup bojh", "power",
                startup > 25 ? CareStatus.Masla
                : startup > 15 ? CareStatus.Dhyan : CareStatus.Theek,
                $"{startup} programs",
                startup > 15
                    ? "PC on hote hi bohat programs khul jate hain, PC sust hota hai."
                    : "Startup bojh aam hai.",
                startup > 15
                    ? "Jo programs roz nahi chahiyein unhein startup se hata dein (Task Manager > Startup)."
                    : ""));
        else
            tiles.Add(Unknown("startup", "Startup bojh", "power",
                "Startup programs ki tadaad maloom nahi ho saki."));

        // 9. Internet
        if (x.InternetOnline is { } online)
            tiles.Add(new("internet", "Internet", "wifi",
                online ? CareStatus.Theek : CareStatus.Masla,
                online ? "Chal raha hai" : "Band hai",
                online ? "Internet se rabta hai." : "Internet nahi mil raha.",
                online ? "" : "Wi-Fi/router check karein, cable lagi hai ya nahi dekhein."));
        else
            tiles.Add(Unknown("internet", "Internet", "wifi",
                "Internet ki halat maloom nahi ho saki."));

        // 10. Crashes / blue screen
        if (h.BsodPatternCountRecent >= 2)
            tiles.Add(new("crashes", "Crashes", "alert", CareStatus.Masla,
                $"{h.BsodPatternCountRecent} blue screen (24 ghante)",
                "PC bar bar crash ho raha hai. Agent khud solve ki koshish karti rahegi, PC band nahi hoga.",
                "Driver update ki approval dein; masla rahe to RAM/disk check karwana hoga."));
        else if (h.CriticalEventCountRecent >= 5)
            tiles.Add(new("crashes", "Crashes", "alert", CareStatus.Dhyan,
                $"{h.CriticalEventCountRecent} critical errors (24 ghante)",
                "Windows mein critical errors aa rahe hain.",
                ""));
        else
            tiles.Add(new("crashes", "Crashes", "alert", CareStatus.Theek,
                "Koi crash nahi",
                "Pichle 24 ghante mein blue screen/crash nahi mila."));

        // 11. Disk safai (temp/recycle)
        if (x.TempBytes is { } tempB || x.RecycleBinBytes is { } recB)
        {
            var total = (x.TempBytes ?? 0) + (x.RecycleBinBytes ?? 0);
            tiles.Add(new("cleanup", "Disk safai", "trash",
                total > 5L * 1024 * 1024 * 1024 ? CareStatus.Dhyan
                : CareStatus.Theek,
                $"{FormatBytes(total)} kachra",
                $"Temp {FormatBytes(x.TempBytes ?? 0)} · " +
                $"Recycle Bin {FormatBytes(x.RecycleBinBytes ?? 0)}.",
                total > 5L * 1024 * 1024 * 1024
                    ? "Temp agent khud saaf kar degi; Recycle Bin khali karna ho to approval dein."
                    : ""));
        }
        else
            tiles.Add(Unknown("cleanup", "Disk safai", "trash",
                "Temp/Recycle Bin ka size maloom nahi ho saka (gehra check roz hota hai)."));

        return tiles;
    }

    /// <summary>Kul halat score 0..100. Sirf maloom tiles ginti hain;
    /// sab maloom-na-hon to null (jhoota score nahi).</summary>
    public static int? Score(IReadOnlyList<CareTile> tiles)
    {
        var known = tiles.Where(t => t.Status != CareStatus.MaloomNahi).ToList();
        if (known.Count == 0) return null;
        var score = 100;
        foreach (var t in known)
            score -= t.Status switch
            {
                CareStatus.Masla => 18,
                CareStatus.Dhyan => 6,
                _ => 0,
            };
        return Math.Clamp(score, 0, 100);
    }

    public static string ScoreWords(int? score) => score switch
    {
        null => "Halat maloom nahi (data nahi mila)",
        >= 90 => "Bohat achi halat",
        >= 75 => "Achi halat",
        >= 55 => "Theek thaak, kuch dhyan chahiye",
        >= 35 => "Maslay hain, dhyan dein",
        _ => "Halat kharab hai, foran dhyan dein",
    };
}

public sealed class CareManagerOptions
{
    public required Func<AgentSettings> Settings { get; init; }
    /// <summary>Signals parhna (App: Windows; tests: fake). deep=true
    /// par Windows Update/drivers/safai jaisi bhaari cheezein bhi.</summary>
    public required Func<bool, CancellationToken, Task<CareSnapshot>>
        ReadSignalsAsync { get; init; }
    public ProtectedJsonStore<CareStateDocument>? Store { get; init; }
    public Func<DateTimeOffset>? Clock { get; init; }
    /// <summary>Safe repair runner (health repair list wala hi).</summary>
    public Func<string, CancellationToken, Task<HealthRepairActionResult>>?
        RunRepairAsync { get; init; }
    /// <summary>Approval queue mein dalna; true = naya bana.</summary>
    public Func<string, string, bool>? CreateApproval { get; init; }
    /// <summary>STOP halat: auto care band, sirf halat dikhti hai.</summary>
    public Func<bool>? IsStopped { get; init; }
    /// <summary>Ruke hue kaam ki tadaad (checkpoint/resume tile).</summary>
    public Func<int>? PausedTaskCount { get; init; }
    /// <summary>Default folders (Documents/Desktop) ka size report —
    /// sirf report, copy kabhi khud shuru nahi hoti.</summary>
    public Func<CancellationToken, Task<List<(string Name, string Path, long? Bytes)>>>?
        FolderReportAsync { get; init; }
    /// <summary>Backup copy runner (App implement karta hai).</summary>
    public Func<CareBackupConfig, CancellationToken,
        Task<(bool Ok, string Detail, int Files, long Bytes)>>?
        RunBackupAsync { get; init; }
    public Action<string, string>? LogEvent { get; init; }
}

public sealed record CareCheckResult(
    int? Score, List<CareTile> Tiles, List<string> Solved,
    List<string> ApprovalsCreated, List<string> Alerts, bool Deep,
    bool SkippedStopped);

/// <summary>
/// Care guardian: periodic check (halka har ghante, gehra roz),
/// safe solve khud, approval wala kaam queue mein, backup schedule,
/// roz subah report. STOP par auto kaam band. Shutdown kabhi nahi —
/// woh sirf health monitor extreme-danger rule se hota hai.
/// </summary>
public sealed class CareManager
{
    public static readonly TimeSpan LightInterval = TimeSpan.FromHours(1);
    public static readonly TimeSpan DeepInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan ApprovalCooldown = TimeSpan.FromHours(24);

    private readonly CareManagerOptions _opt;
    private readonly Func<DateTimeOffset> _clock;
    private readonly ProtectedJsonStore<CareStateDocument> _store;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public CareManager(CareManagerOptions options)
    {
        _opt = options;
        _clock = options.Clock ?? (() => DateTimeOffset.UtcNow);
        _store = options.Store ?? new ProtectedJsonStore<CareStateDocument>(
            Path.Combine(Path.GetTempPath(),
                "PcAgentCare-" + Guid.NewGuid().ToString("N") + ".json"));
    }

    private DateTimeOffset Now => _clock();
    private string NowUtc => Now.ToString("o");
    private bool Stopped => _opt.IsStopped?.Invoke() == true;

    public CareStateDocument State => _store.Load();

    // ---------------- startup / crash peshkash ----------------

    /// <summary>App start par: pichli dafa saaf band hui thi ya crash?
    /// Crash ho to peshkash pending; phir running nishan lag jata hai.</summary>
    public bool NoteStartup()
    {
        var crash = false;
        _store.Update(doc =>
        {
            crash = doc.PreviousExitClean == false;
            if (crash) doc.CrashOfferPending = true;
            doc.PreviousExitClean = false; // ab chal rahi hai
        });
        if (crash)
            _opt.LogEvent?.Invoke("care_app_crash_detected",
                "App pichli dafa saaf band nahi hui thi (crash/bijli). " +
                "Ruka kaam checkpoint se resume ho sakta hai.");
        return crash;
    }

    public void MarkCleanExit() =>
        _store.Update(doc => doc.PreviousExitClean = true);

    public void DismissCrashOffer() =>
        _store.Update(doc => doc.CrashOfferPending = false);

    // ---------------- tiles / status ----------------

    private CareTile BackupTile(CareStateDocument doc)
    {
        var b = doc.Backup;
        if (!b.Enabled)
            return new CareTile("backup", "Backup", "save",
                CareStatus.Dhyan, "Set nahi hai",
                "Aham folders ki backup abhi set nahi hai. Agent khud " +
                "se copy shuru nahi karegi — pehle aap folder chunein.",
                "Khyal page par backup ke folder aur jagah chunein.");
        if (b.LastRunUtc is null)
            return new CareTile("backup", "Backup", "save",
                CareStatus.Dhyan, "Pehli backup baqi hai",
                $"{b.Folders.Count} folder, schedule: {b.Schedule}.",
                "");
        var last = DateTimeOffset.TryParse(b.LastRunUtc, out var at)
            ? at : (DateTimeOffset?)null;
        var ageDays = last is null ? 999 : (Now - last.Value).TotalDays;
        var limit = b.Schedule == "hafta" ? 8 : 2;
        return new CareTile("backup", "Backup", "save",
            ageDays > limit ? CareStatus.Masla : CareStatus.Theek,
            last is null ? "Maloom nahi"
                : $"Aakhri backup {PktTime.Format(last.Value)}",
            string.IsNullOrWhiteSpace(b.LastResult)
                ? $"{b.Folders.Count} folder ki backup."
                : b.LastResult,
            ageDays > limit
                ? "Backup purani ho gayi hai — PC on rakhein ya abhi backup chalayein."
                : "");
    }

    private CareTile WorkTile(CareStateDocument doc)
    {
        var paused = _opt.PausedTaskCount?.Invoke() ?? 0;
        if (doc.CrashOfferPending)
            return new CareTile("kaam", "Kaam ki hifazat", "kaam",
                CareStatus.Dhyan, "App crash hui thi",
                paused > 0
                    ? $"{paused} kaam checkpoint par ruka hai, wahin se " +
                      "resume ho sakta hai (fresh login ke baad)."
                    : "Koi kaam nahi ruka; sab checkpoint mehfooz hai.",
                "Kaam page se resume karein, ya peshkash band kar dein.");
        return new CareTile("kaam", "Kaam ki hifazat", "kaam",
            paused > 0 ? CareStatus.Dhyan : CareStatus.Theek,
            paused > 0 ? $"{paused} kaam ruka hai" : "Sab mehfooz hai",
            paused > 0
                ? "Ruka kaam checkpoint se wahin se shuru hoga jahan ruka tha."
                : "Chal raha kaam checkpoint hota rehta hai; crash ke baad wahin se resume hoga.",
            paused > 0 ? "Fresh login karke kaam resume karein." : "");
    }

    private List<CareTile> AllTiles(CareStateDocument doc,
        List<CareTile> signalTiles)
    {
        var tiles = new List<CareTile>(signalTiles)
        {
            BackupTile(doc),
            WorkTile(doc),
        };
        // Har tile label dictionary tartib mein (v0.6.1).
        return DictionaryOrder.Sorted(tiles, t => t.Label);
    }

    /// <summary>Dashboard status (aakhri check ki tiles + backup +
    /// report). Naya check nahi chalata — woh CheckAsync/Tick ka kaam.</summary>
    public object Status()
    {
        var doc = _store.Load();
        var tiles = AllTiles(doc, doc.LastTiles);
        var score = CareEvaluator.Score(tiles);
        var b = doc.Backup;
        return new
        {
            score,
            scoreWords = CareEvaluator.ScoreWords(score),
            tiles = tiles.Select(t => t.Structured()).ToList(),
            stopped = Stopped,
            lastLightCheckUtc = doc.LastLightCheckUtc,
            lastDeepCheckUtc = doc.LastDeepCheckUtc,
            nextLightCheckUtc = NextDue(doc.LastLightCheckUtc, LightInterval),
            nextDeepCheckUtc = NextDue(doc.LastDeepCheckUtc, DeepInterval),
            solvedRecent = doc.SolvedLog.TakeLast(10)
                .Select(e => new { timeUtc = e.TimeUtc, text = e.Text }).ToList(),
            alertsRecent = doc.AlertLog.TakeLast(10)
                .Select(e => new { timeUtc = e.TimeUtc, text = e.Text }).ToList(),
            dailyReport = new
            {
                pktDate = doc.DailyReportPktDate,
                text = doc.DailyReportText,
            },
            backup = new
            {
                enabled = b.Enabled,
                folders = DictionaryOrder.Sorted(b.Folders),
                destination = b.Destination,
                schedule = b.Schedule,
                lastRunUtc = b.LastRunUtc,
                lastResult = b.LastResult,
            },
            crashOfferPending = doc.CrashOfferPending,
            note = Stopped
                ? "STOP mode hai: auto khyal-check band hai, sirf halat " +
                  "dikhti hai. Dobara ON karne par khyal phir shuru hoga."
                : "Har ghante halka check, roz gehra check. Masla mile " +
                  "to pehle khud safe solve, approval wala kaam queue mein.",
        };
    }

    private string? NextDue(string? lastUtc, TimeSpan interval) =>
        DateTimeOffset.TryParse(lastUtc, out var last)
            ? (last + interval).ToString("o") : null;

    private bool Due(string? lastUtc, TimeSpan interval) =>
        !DateTimeOffset.TryParse(lastUtc, out var last) ||
        Now - last >= interval;

    // ---------------- check + solve ----------------

    /// <summary>Ek care check: signals -> tiles -> safe solve khud ->
    /// approval queue -> alert log. STOP par auto check skip (manual
    /// local check phir bhi halat dikha sakta hai, solve nahi).</summary>
    public async Task<CareCheckResult> CheckAsync(bool deep,
        bool manual = false, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await CheckInnerAsync(deep, manual, ct)
                .ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<CareCheckResult> CheckInnerAsync(bool deep,
        bool manual, CancellationToken ct)
    {
        var doc = _store.Load();
        if (Stopped && !manual)
            return new CareCheckResult(doc.LastScore,
                AllTiles(doc, doc.LastTiles),
                new(), new(), new(), deep, SkippedStopped: true);

        var snap = await _opt.ReadSignalsAsync(deep, ct).ConfigureAwait(false);
        var signalTiles = CareEvaluator.Tiles(snap, _opt.Settings());
        var solved = new List<string>();
        var approvals = new List<string>();
        var alerts = new List<string>();

        if (!Stopped)
        {
            // Health findings par maujooda safe-repair planner hi
            // istemal hota hai (ek hi safe list, do jagah nahi).
            var findings = HealthEvaluator.Evaluate(snap.Health,
                _opt.Settings());
            foreach (var item in HealthRepairPlanner.Plan(findings))
            {
                if (item.SafeAutoRepair && _opt.RunRepairAsync is not null)
                {
                    try
                    {
                        var r = await _opt.RunRepairAsync(item.ActionCode, ct)
                            .ConfigureAwait(false);
                        if (r.Success)
                            solved.Add(item.RomanUrduTitle +
                                (string.IsNullOrWhiteSpace(r.Detail)
                                    ? "" : " — " + r.Detail));
                    }
                    catch { /* repair fail: alert mein aayega, jhooti kamyabi nahi */ }
                }
                else if (item.RequiresApproval)
                    QueueApproval(item.ActionCode, item.RomanUrduTitle,
                        item.UserActionRomanUrdu, approvals);
            }

            // Care-specific: temp bohat zyada ho to safe safai khud;
            // Recycle Bin / update / driver approval se.
            var x = snap.Extra;
            if (x.TempBytes is { } tempB && tempB > 2L * 1024 * 1024 * 1024 &&
                _opt.RunRepairAsync is not null &&
                !solved.Any(s => s.Contains("Temp", StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    var r = await _opt.RunRepairAsync("clear_temp_cache", ct)
                        .ConfigureAwait(false);
                    if (r.Success)
                        solved.Add("Temp/cache saaf kiya (" +
                            CareEvaluator.FormatBytes(tempB) + " kachra tha).");
                }
                catch { }
            }
            if (x.RecycleBinBytes is { } recB &&
                recB > 5L * 1024 * 1024 * 1024)
                QueueApproval("free_disk_user_files",
                    "Recycle Bin khali karna",
                    $"Recycle Bin mein {CareEvaluator.FormatBytes(recB)} " +
                    "hai. Khali karna aap ki files delete karega, is liye " +
                    "approval lazmi hai.", approvals);
            if (x.WindowsUpdatePending is { } pending && pending > 0)
                QueueApproval("windows_update_install",
                    "Windows Update lagana",
                    $"{pending} Windows update baqi hain. Lagane par PC " +
                    "restart mang sakta hai, is liye approval lazmi hai.",
                    approvals);
            if (x.DriverProblemCount is { } drv && drv > 0)
                QueueApproval("driver_install",
                    "Driver install/update karna",
                    $"{drv} driver mein masla hai. Driver install ke " +
                    "liye fresh login + approval lazmi hai.", approvals);
        }

        var tiles = AllTiles(_store.Load(), signalTiles);
        var score = CareEvaluator.Score(tiles);
        foreach (var tile in tiles.Where(t =>
                     t.Status is CareStatus.Masla or CareStatus.Dhyan))
            alerts.Add($"{tile.Label}: {tile.Value}." +
                (string.IsNullOrWhiteSpace(tile.UserAction)
                    ? "" : " " + tile.UserAction));

        _store.Update(d =>
        {
            d.LastTiles = signalTiles;
            d.LastScore = score;
            if (deep) d.LastDeepCheckUtc = NowUtc;
            d.LastLightCheckUtc = NowUtc;
            foreach (var s in solved)
                d.SolvedLog.Add(new CareLogEntry(NowUtc, s));
            d.SolvedLog = d.SolvedLog.TakeLast(100).ToList();
            foreach (var a in alerts)
                if (!d.AlertLog.TakeLast(20).Any(e => e.Text == a))
                    d.AlertLog.Add(new CareLogEntry(NowUtc, a));
            d.AlertLog = d.AlertLog.TakeLast(100).ToList();
        });
        if (solved.Count > 0)
            _opt.LogEvent?.Invoke("care_solved",
                "Care check ne khud solve kiya: " + string.Join("; ", solved));
        return new CareCheckResult(score, tiles, solved, approvals,
            alerts, deep, SkippedStopped: false);
    }

    private void QueueApproval(string key, string title, string detail,
        List<string> created)
    {
        var doc = _store.Load();
        if (doc.ApprovalKeys.TryGetValue(key, out var lastUtc) &&
            DateTimeOffset.TryParse(lastUtc, out var last) &&
            Now - last < ApprovalCooldown)
            return; // pehle se queue mein hai, bar bar nahi
        var ok = _opt.CreateApproval?.Invoke(title, detail) ?? false;
        if (!ok) return;
        _store.Update(d => d.ApprovalKeys[key] = NowUtc);
        created.Add(title);
        _opt.LogEvent?.Invoke("care_approval_queued",
            "Approval queue mein dala: " + title);
    }

    // ---------------- backup ----------------

    /// <summary>Backup config sirf local app UI se (user khud folder
    /// chunta hai). Destination source ke andar nahi ho sakti.</summary>
    public (bool Ok, string Message) ConfigureBackupLocal(
        IReadOnlyList<string> folders, string destination, string schedule)
    {
        var clean = DictionaryOrder.Sorted(folders
            .Select(f => (f ?? "").Trim())
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase));
        var dest = (destination ?? "").Trim();
        if (clean.Count == 0)
            return (false, "Backup ke liye kam az kam ek folder chunein.");
        if (dest.Length == 0)
            return (false, "Backup kahan rakhna hai, woh jagah chunein " +
                           "(doosri drive behtar hai).");
        foreach (var f in clean)
        {
            var src = Path.GetFullPath(f).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var dst = Path.GetFullPath(dest).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (dst.Equals(src, StringComparison.OrdinalIgnoreCase) ||
                dst.StartsWith(src + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) ||
                src.StartsWith(dst + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                return (false,
                    "Backup ki jagah usi folder ke andar nahi ho sakti " +
                    "jis ka backup hai — doosri drive/folder chunein.");
        }
        var sched = schedule == "hafta" ? "hafta" : "rozana";
        _store.Update(d =>
        {
            d.Backup.Enabled = true;
            d.Backup.Folders = clean;
            d.Backup.Destination = dest;
            d.Backup.Schedule = sched;
        });
        _opt.LogEvent?.Invoke("care_backup_configured",
            $"Backup set: {clean.Count} folder, schedule {sched}.");
        return (true, $"Backup set ho gaya: {clean.Count} folder, " +
                      $"{sched} backup hoga. Pehli backup jald chalegi.");
    }

    public void DisableBackupLocal() =>
        _store.Update(d =>
        {
            d.Backup ??= new CareBackupConfig();
            d.Backup.Enabled = false;
        });

    private bool BackupDue(CareBackupConfig b)
    {
        if (!b.Enabled || b.Folders.Count == 0 ||
            string.IsNullOrWhiteSpace(b.Destination))
            return false;
        if (!DateTimeOffset.TryParse(b.LastRunUtc, out var last))
            return true;
        return Now - last >= (b.Schedule == "hafta"
            ? TimeSpan.FromDays(7) : TimeSpan.FromHours(24));
    }

    /// <summary>Backup chalao (schedule par khud, ya manual). Sirf
    /// user ke chune hue folders; STOP par nahi chalti.</summary>
    public async Task<(bool Ok, string Message)> RunBackupAsync(
        CancellationToken ct = default)
    {
        var doc = _store.Load();
        if (Stopped)
            return (false, "STOP mode hai, backup nahi chalegi. " +
                           "Dobara ON karein.");
        if (!doc.Backup.Enabled)
            return (false, "Backup set nahi hai. Pehle Khyal page par " +
                           "folder chunein — agent khud se copy shuru " +
                           "nahi karti.");
        if (_opt.RunBackupAsync is null)
            return (false, "Backup runner available nahi hai.");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var (ok, detail, files, bytes) = await _opt.RunBackupAsync(
                _store.Load().Backup, ct).ConfigureAwait(false);
            var text = ok
                ? $"Backup ho gaya: {files} files, " +
                  $"{CareEvaluator.FormatBytes(bytes)}. {detail}".Trim()
                : "Backup nahi ho saka: " + detail;
            _store.Update(d =>
            {
                d.Backup ??= new CareBackupConfig();
                d.SolvedLog ??= new();
                // Fail par poora hafta intezar nahi: LastRun sirf
                // kamyabi par, fail par jald dobara try hoga.
                if (ok) d.Backup.LastRunUtc = NowUtc;
                d.Backup.LastResult = text;
                if (ok) d.SolvedLog.Add(new CareLogEntry(NowUtc, text));
                d.SolvedLog = d.SolvedLog.TakeLast(100).ToList();
            });
            _opt.LogEvent?.Invoke(ok ? "care_backup_done" : "care_backup_failed",
                text);
            return (ok, text);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Documents/Desktop size report (sirf report).</summary>
    public async Task<object> FolderReportAsync(CancellationToken ct = default)
    {
        if (_opt.FolderReportAsync is null)
            return new { folders = Array.Empty<object>(),
                note = "Folder report available nahi hai." };
        var rows = await _opt.FolderReportAsync(ct).ConfigureAwait(false);
        return new
        {
            folders = DictionaryOrder.Sorted(rows, r => r.Name)
                .Select(r => new
            {
                name = r.Name, path = r.Path, bytes = r.Bytes,
                size = r.Bytes is { } b
                    ? CareEvaluator.FormatBytes(b) : "maloom nahi",
            }).ToList(),
            note = "Yeh sirf size report hai. Backup tab shuru hoga jab " +
                   "aap Khyal page par folder aur jagah chunein ge.",
        };
    }

    // ---------------- rozana report + periodic tick ----------------

    /// <summary>Roz subah (06:00 PKT ke baad pehli dafa) report.
    /// PKT = UTC+5 (Pakistan, DST nahi).</summary>
    public bool DailyReportDue()
    {
        var pkt = Now.ToOffset(TimeSpan.FromHours(5));
        if (pkt.Hour < 6) return false;
        return _store.Load().DailyReportPktDate !=
               pkt.ToString("yyyy-MM-dd");
    }

    public string BuildDailyReport()
    {
        var doc = _store.Load();
        var tiles = AllTiles(doc, doc.LastTiles);
        var score = CareEvaluator.Score(tiles);
        var theek = tiles.Where(t => t.Status == CareStatus.Theek)
            .Select(t => t.Label).ToList();
        var dhyan = tiles.Where(t =>
                t.Status is CareStatus.Masla or CareStatus.Dhyan).ToList();
        var unknown = tiles.Where(t => t.Status == CareStatus.MaloomNahi)
            .Select(t => t.Label).ToList();
        var pkt = Now.ToOffset(TimeSpan.FromHours(5));
        var lines = new List<string>
        {
            $"PC ka khyal — {pkt:yyyy-MM-dd} subah report",
            $"Kul halat: {(score is null ? "maloom nahi" : score + "/100")} " +
            $"({CareEvaluator.ScoreWords(score)})",
        };
        if (theek.Count > 0)
            lines.Add("Theek hai: " + string.Join(", ", theek) + ".");
        var solvedToday = doc.SolvedLog
            .Where(e => DateTimeOffset.TryParse(e.TimeUtc, out var at) &&
                        Now - at < TimeSpan.FromHours(24))
            .Select(e => e.Text).ToList();
        lines.Add(solvedToday.Count > 0
            ? "Agent ne khud solve kiya: " + string.Join("; ", solvedToday)
            : "Agent ko khud solve karne wala koi masla nahi mila.");
        if (dhyan.Count > 0)
        {
            lines.Add("Aap ko karna hai:");
            foreach (var t in dhyan)
                lines.Add($"- {t.Label}: {t.Value}." +
                    (string.IsNullOrWhiteSpace(t.UserAction)
                        ? "" : " " + t.UserAction));
        }
        else
            lines.Add("Aap ko kuch karne ki zaroorat nahi, sab theek hai.");
        if (unknown.Count > 0)
            lines.Add("Maloom nahi (data nahi mila, andaza nahi lagaya): " +
                      string.Join(", ", unknown) + ".");
        return string.Join("\n", lines);
    }

    /// <summary>Periodic tick (host loop har minute bulata hai):
    /// halka check har ghante, gehra roz, backup schedule par, roz
    /// subah report. STOP par sab auto band.</summary>
    public async Task TickAsync(CancellationToken ct = default)
    {
        if (Stopped) return;
        var doc = _store.Load();
        var deepDue = Due(doc.LastDeepCheckUtc, DeepInterval);
        if (deepDue || Due(doc.LastLightCheckUtc, LightInterval))
            await CheckAsync(deepDue, manual: false, ct)
                .ConfigureAwait(false);
        if (BackupDue(_store.Load().Backup))
            await RunBackupAsync(ct).ConfigureAwait(false);
        if (DailyReportDue())
        {
            var text = BuildDailyReport();
            var pkt = Now.ToOffset(TimeSpan.FromHours(5));
            _store.Update(d =>
            {
                d.DailyReportPktDate = pkt.ToString("yyyy-MM-dd");
                d.DailyReportText = text;
            });
            _opt.LogEvent?.Invoke("care_daily_report", text);
        }
    }
}
