using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// v0.7.5 live health + Editing Mode (user order 2026-12-26):
/// "agent ko pc ki health ka live pata chalta rahy Home par, jasy
/// task manager mein performance waly option hin; editing ky doran
/// pc par zyda load pady to background mein be-fazool chalny wali
/// chezon ko bnd kardy, jab zarort pady on kardy, kam hony ky bad
/// bnd kardy on chezon ko."
///
/// Hifazat ki hadd (kabhi paar nahi):
/// - Sirf user ki mehfooz list walay background updaters/helpers
///   band hotay hain. System process, browser, document/kaam wala
///   khula app, chat/call app, editing app aur PC Agent khud KABHI
///   band nahi hotay — user list mein likh bhi de to nahi.
/// - Jis process ki khuli window/title ho woh user ka kaam hai,
///   woh bhi band nahi hota.
/// - Band ki hui har cheez yaad rehti hai (settings), load normal
///   ho ya editing khatam ho to wapas on hoti hai, aur Home par
///   saaf dikhta hai kya band kiya aur kyun. Har action log hota
///   hai.
/// </summary>
public sealed record LiveHealthSample(
    DateTimeOffset AtUtc,
    double? CpuPercent = null,
    double? RamUsedPercent = null,
    long? RamUsedBytes = null,
    long? RamTotalBytes = null,
    double? DiskFreePercent = null,
    double? GpuPercent = null,
    double? CpuTempC = null,
    bool EditingRunning = false,
    string EditingApp = "")
{
    /// <summary>Sab se zyada load wali cheez (CPU/RAM/GPU).</summary>
    public double PeakLoadPercent =>
        new[] { CpuPercent, RamUsedPercent, GpuPercent }
            .Where(v => v.HasValue).Select(v => v!.Value)
            .DefaultIfEmpty(0).Max();
}

public static class LiveHealth
{
    public const int SampleSeconds = 3;
    public const int HistoryCapacity = 60;

    /// <summary>Load ki halat: normal / dhyan / zyada. Rang UI isi
    /// se badalta hai (hara / peela / laal).</summary>
    public static string LoadLevel(double peakPercent,
        double thresholdPercent) =>
        peakPercent >= thresholdPercent ? "zyada"
        : peakPercent >= thresholdPercent - 20 ? "dhyan"
        : "normal";

    public static string LoadLevelUrdu(string level) => level switch
    {
        "zyada" => "Load zyada hai",
        "dhyan" => "Load barh raha hai",
        _ => "Load normal hai",
    };

    /// <summary>v0.7.6: har metric ki apni halat (ok/warn/bad/
    /// unknown) — rang sirf usi card par lagta hai jis ki halat
    /// kharab ho, poori strip laal nahi hoti. Disk mein khali %
    /// kam hona kharab hai, temperature zyada hona.</summary>
    public static string MetricState(string kind, double? value,
        double thresholdPercent)
    {
        if (value is not { } v) return "unknown";
        return kind switch
        {
            "disk" => v < 10 ? "bad" : v < 20 ? "warn" : "ok",
            "temp" => v >= 90 ? "bad" : v >= 80 ? "warn" : "ok",
            _ => LoadLevel(v, thresholdPercent) switch
            {
                "zyada" => "bad",
                "dhyan" => "warn",
                _ => "ok",
            },
        };
    }

    /// <summary>Sparkline ke points (0..1), purani se nayi tartib.</summary>
    public static List<double> Sparkline(
        IEnumerable<double?> values)
    {
        var list = values.Where(v => v.HasValue)
            .Select(v => Math.Clamp(v!.Value / 100.0, 0, 1)).ToList();
        return list;
    }
}

/// <summary>Live samples ki chhoti history (graph ke liye).</summary>
public sealed class LiveHealthHistory
{
    private readonly List<LiveHealthSample> _samples = new();
    private readonly object _lock = new();

    public void Add(LiveHealthSample sample)
    {
        lock (_lock)
        {
            _samples.Add(sample);
            while (_samples.Count > LiveHealth.HistoryCapacity)
                _samples.RemoveAt(0);
        }
    }

    public LiveHealthSample? Latest
    {
        get { lock (_lock) return _samples.LastOrDefault(); }
    }

    public List<LiveHealthSample> Snapshot()
    {
        lock (_lock) return _samples.ToList();
    }

    /// <summary>Lagaataar kitne aakhri sample threshold se upar
    /// hain (ek jhatka load par kuch band nahi hota).</summary>
    public int ConsecutiveHigh(double thresholdPercent)
    {
        lock (_lock)
        {
            var count = 0;
            for (var i = _samples.Count - 1; i >= 0; i--)
            {
                if (_samples[i].PeakLoadPercent >= thresholdPercent)
                    count++;
                else break;
            }
            return count;
        }
    }
}

/// <summary>Ek chalta process (planner ke liye saaf maloomat).</summary>
public sealed record RunningAppInfo(
    int Pid, string Name, string ExePath, string WindowTitle,
    long WorkingSetBytes);

/// <summary>Editing Mode mein band ki hui cheez (yaad rakhi jati
/// hai taake wapas on ho sakay; app crash ho jaye to bhi).</summary>
public sealed class EditingClosedApp
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("exePath")] public string ExePath { get; set; } = "";
    [JsonPropertyName("closedAtUtc")]
    public string ClosedAtUtc { get; set; } = "";
    [JsonPropertyName("reason")] public string Reason { get; set; } = "";
}

public static class EditingMode
{
    /// <summary>Default mehfooz list: sirf mashhoor background
    /// updaters/helpers. User Settings mein apni list badal sakta
    /// hai, lekin NeverClose wali cheez phir bhi band nahi hogi.</summary>
    public static readonly string[] DefaultSafeApps =
    {
        "AdobeARM", "AdobeGCClient", "GoogleUpdate", "jusched",
        "jucheck", "MicrosoftEdgeUpdate", "OfficeClickToRun",
        "SpotifyWebHelper", "WUDFHostHelper",
    };

    /// <summary>Kabhi band nahi: system, browser, document/kaam,
    /// chat/call, editing, security aur PC Agent khud.</summary>
    public static readonly HashSet<string> NeverClose =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // System
            "system", "registry", "smss", "csrss", "wininit",
            "winlogon", "services", "lsass", "svchost", "dwm",
            "explorer", "fontdrvhost", "sihost", "taskhostw",
            "ctfmon", "conhost", "dllhost", "rundll32", "spoolsv",
            "searchindexer", "searchhost", "startmenuexperiencehost",
            "shellexperiencehost", "textinputhost", "audiodg",
            "wudfhost", "memory compression", "idle",
            // Security
            "msmpeng", "nissrv", "securityhealthservice",
            "securityhealthsystray",
            // Browser (tabs = user ka kaam)
            "chrome", "msedge", "firefox", "brave", "opera",
            "opera_gx", "vivaldi", "arc",
            // Document / kaam walay apps
            "winword", "excel", "powerpnt", "outlook", "onenote",
            "notepad", "wordpad", "code", "devenv", "rider64",
            "idea64", "pycharm64", "acrobat", "acrord32",
            "photoshop", "illustrator", "afterfx", "audition",
            "obs64", "obs32", "streamlabs obs",
            // Chat / call
            "whatsapp", "telegram", "discord", "zoom", "teams",
            "ms-teams", "skype", "slack",
            // Editing apps khud
            "capcut", "adobe premiere pro", "premiere pro",
            "resolve", "filmora", "vexora", "vidora",
            // PC Agent khud
            "pcagent.app", "pc agent", "pcagent",
        };

    public static readonly string[] EditingApps =
    {
        "capcut", "adobe premiere pro", "premiere pro", "resolve",
        "filmora", "vexora", "vidora", "afterfx",
    };

    public static bool IsEditingApp(string? name) =>
        name is not null && EditingApps.Contains(
            name.Trim(), StringComparer.OrdinalIgnoreCase);

    public static string NormalizeName(string? name) =>
        (name ?? "").Trim().Replace(".exe", "",
            StringComparison.OrdinalIgnoreCase).Trim();

    /// <summary>Yeh process band karna mehfooz hai? Sirf tab jab
    /// naam user ki mehfooz list mein ho, NeverClose mein na ho,
    /// aur khuli window (user ka kaam) na ho.</summary>
    public static bool CanClose(RunningAppInfo app,
        IReadOnlyCollection<string> safeApps)
    {
        var name = NormalizeName(app.Name);
        if (name.Length == 0 || app.Pid <= 4) return false;
        if (NeverClose.Contains(name)) return false;
        if (!string.IsNullOrWhiteSpace(app.WindowTitle))
            return false;
        return safeApps.Any(s => string.Equals(
            NormalizeName(s), name,
            StringComparison.OrdinalIgnoreCase));
    }

    public sealed record Plan(
        List<RunningAppInfo> Close,
        bool RestartClosed,
        string ReasonUrdu);

    /// <summary>
    /// Faisla: editing chal rahi ho + load lagaataar threshold se
    /// upar ho to mehfooz background cheezein band karo. Editing
    /// khatam ho jaye ya load normal ho jaye to band ki hui
    /// cheezein wapas on karo. Warna kuch na karo.
    /// </summary>
    public static Plan Decide(
        bool enabled,
        LiveHealthSample? sample,
        int consecutiveHigh,
        double thresholdPercent,
        IReadOnlyList<RunningAppInfo> running,
        IReadOnlyCollection<string> safeApps,
        int alreadyClosedCount)
    {
        if (!enabled || sample is null)
            return new Plan(new(), alreadyClosedCount > 0,
                enabled ? "Live halat abhi nahi mili."
                    : "Editing Mode band hai.");
        if (!sample.EditingRunning)
            return new Plan(new(), alreadyClosedCount > 0,
                "Editing khatam ho gayi.");
        if (sample.PeakLoadPercent < thresholdPercent - 15)
            return new Plan(new(), alreadyClosedCount > 0,
                "Load normal ho gaya hai.");
        if (consecutiveHigh < 2)
            return new Plan(new(), false,
                "Load abhi jhatka hai, intezaar kar raha hoon.");
        var close = running
            .Where(a => CanClose(a, safeApps))
            .GroupBy(a => NormalizeName(a.Name),
                StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(a => a.Name, DictionaryOrder.Comparer)
            .ToList();
        return new Plan(close, false,
            close.Count > 0
                ? $"Editing ke doran load {sample.PeakLoadPercent:0}% " +
                  "ho gaya, is liye be-fazool background cheezein " +
                  "band kar di hain."
                : "Load zyada hai lekin band karne wali mehfooz " +
                  "cheez koi nahi chal rahi.");
    }

    /// <summary>User ki list saaf karo: khali/duplicate hatao,
    /// NeverClose wali entries bhi hatao (woh kabhi band nahi
    /// hongi, list mein rehna gumrah karega), had 50, dictionary
    /// tartib.</summary>
    public static List<string> CleanSafeApps(
        IEnumerable<string>? apps)
    {
        var cleaned = (apps ?? DefaultSafeApps)
            .Select(NormalizeName)
            .Where(n => n.Length > 0 && !NeverClose.Contains(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, DictionaryOrder.Comparer)
            .Take(50)
            .ToList();
        return cleaned;
    }
}
