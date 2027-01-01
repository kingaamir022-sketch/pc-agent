using System.Text.Json;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>Ek launch ka faisla: aam halat ya safe mode.</summary>
public sealed record StartupLaunchDecision(bool SafeMode, string Reason);

/// <summary>Safe mode mein kya band rahega. Sirf Home khulta hai;
/// bhaari prebuild/care/health/security band rehte hain, magar
/// update check safe mode mein bhi chalta hai (v0.14.2): banner
/// ka one-tap update hi safe mode se nikalne ka rasta hai, woh
/// band ho to naya version kabhi nazar hi nahi ata tha.</summary>
public sealed record StartupSafeModePolicy(
    bool PrebuildPages,
    bool RunCare,
    bool RunHealth,
    bool RefreshSecurity,
    bool CheckUpdate)
{
    public static StartupSafeModePolicy For(bool safeMode) => safeMode
        ? new(false, false, false, false, true)
        : new(true, true, true, true, true);
}

/// <summary>
/// Startup crash guard (v0.5.2, user: double-click par icon aata hai
/// phir kuch second baad hat jata hai — app khulti hi nahi).
///
/// Kaam:
/// - Har crash/error startup.log + crash.log mein likho (khamoshi se
///   band kabhi nahi).
/// - Pichli launch crash hui ho, ya window nazar aane se pehle band
///   ho gayi ho, to agli launch safe mode mein ho: sirf Home,
///   prebuild/care/health band.
/// - Background kaam TryRun se chalao: ek hisse ka exception poori
///   app ko na giraye.
///
/// State file chhoti JSON hai; parhna/likhna fail ho to bhi app
/// khulni chahiye, is liye har file kaam guarded hai.
/// </summary>
public sealed class StartupGuard
{
    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;

    public string DataDir { get; }
    public string StartupLogPath => Path.Combine(DataDir, "startup.log");
    public string CrashLogPath => Path.Combine(DataDir, "crash.log");
    public string StatePath => Path.Combine(DataDir, "startup-state.json");

    public StartupGuard(string dataDir,
        Func<DateTimeOffset>? clock = null)
    {
        DataDir = dataDir;
        _clock = clock ?? (() => DateTimeOffset.Now);
        try { Directory.CreateDirectory(DataDir); } catch { }
    }

    private sealed class State
    {
        public bool Running { get; set; }
        public bool WindowShown { get; set; }
        public bool CrashPending { get; set; }
        public string LastPhase { get; set; } = "";
        public string UpdatedAt { get; set; } = "";
        // v0.11.1 auto-restart hadd: window nazar anay ke baad
        // terminating crash par app khud safe mode mein dobara
        // khulti hai (dialog par user ka intezar nahi), magar
        // crash loop na bane is liye gintee + waqt mehfooz hai.
        public int AutoRestartCount { get; set; }
        public string AutoRestartWindowStart { get; set; } = "";
    }

    /// <summary>Auto-restart ki hadd: itne waqt mein itni dafa.</summary>
    public const int MaxAutoRestarts = 3;
    public static readonly TimeSpan AutoRestartWindow =
        TimeSpan.FromMinutes(10);

    /// <summary>
    /// Crash par khud restart ka faisla + nishan. Window nazar
    /// aa chuki ho tab hi auto-restart (startup crash par dialog
    /// hi sahi hai, warna loop). Hadd ke andar ho to count
    /// barha kar true; hadd paar ho to false (dialog ayega).
    /// </summary>
    public bool TryClaimAutoRestart(bool windowShown)
    {
        if (!windowShown) return false;
        lock (_lock)
        {
            var state = LoadState();
            var now = _clock();
            var windowStart = DateTimeOffset.TryParse(
                state.AutoRestartWindowStart, out var parsed)
                ? parsed : DateTimeOffset.MinValue;
            if (now - windowStart > AutoRestartWindow)
            {
                state.AutoRestartCount = 0;
                state.AutoRestartWindowStart =
                    now.ToString("o");
            }
            if (state.AutoRestartCount >= MaxAutoRestarts)
            {
                SaveState(state);
                return false;
            }
            state.AutoRestartCount++;
            SaveState(state);
            AppendLine(StartupLogPath,
                $"{Stamp()} auto_restart claim " +
                $"{state.AutoRestartCount}/{MaxAutoRestarts}");
            return true;
        }
    }

    /// <summary>Launch ke bilkul shuru mein bulao. Pichli halat dekh
    /// kar safe mode ka faisla, phir is launch ka nishan lag jata hai
    /// (window nazar aane tak WindowShown=false rehta hai).</summary>
    public StartupLaunchDecision BeginLaunch(bool forceSafeMode = false)
    {
        lock (_lock)
        {
            var previous = LoadState();
            var safe = forceSafeMode || previous.CrashPending ||
                (previous.Running && !previous.WindowShown);
            var reason = forceSafeMode
                ? "safe mode khaas tor par manga gaya"
                : previous.CrashPending
                    ? "pichli dafa crash hua tha"
                    : previous.Running && !previous.WindowShown
                        ? "pichli dafa window nazar aane se pehle band ho gayi thi"
                        : "aam launch";
            SaveState(new State
            {
                Running = true,
                WindowShown = false,
                // CrashPending yahin consume ho jata hai: safe launch
                // saaf chal jaye to agli launch aam hogi. Is launch
                // mein phir crash ho to RecordCrash dobara laga dega.
                CrashPending = false,
                // Auto-restart gintee launch par reset NAHI hoti,
                // warna har crash-restart hadd nayi kar dega aur
                // crash loop kabhi rukega nahi.
                AutoRestartCount = previous.AutoRestartCount,
                AutoRestartWindowStart =
                    previous.AutoRestartWindowStart,
                LastPhase = "starting",
                UpdatedAt = Stamp(),
            });
            AppendLine(StartupLogPath,
                $"{Stamp()} startup begin safeMode={safe} ({reason})");
            return new StartupLaunchDecision(safe, reason);
        }
    }

    /// <summary>Har startup step startup.log mein likho (v0.5.3):
    /// aakhri step hi crash ki jagah batata hai. Step naam chhota
    /// saaf rakho (host_settings, host_identity, form_build...).</summary>
    public void Step(string name)
    {
        lock (_lock)
        {
            var state = LoadState();
            state.LastPhase = name;
            state.UpdatedAt = Stamp();
            SaveState(state);
            AppendLine(StartupLogPath, $"{Stamp()} step {name}");
        }
    }

    /// <summary>Aakhri record shuda step/phase (crash ki jagah).</summary>
    public string LastStep
    {
        get { lock (_lock) return LoadState().LastPhase; }
    }

    /// <summary>Kharab file ko delete kiye baghair .bak mein hata do
    /// (v0.5.3): data mehfooz, app default se khul jati hai. Wapas
    /// .bak ka path, ya null agar file thi hi nahi / hata na saki.</summary>
    public static string? QuarantineFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var dest = path + ".bak-" + stamp;
            for (var i = 2; File.Exists(dest); i++)
                dest = path + ".bak-" + stamp + "-" + i;
            File.Move(path, dest);
            return dest;
        }
        catch { return null; }
    }

    /// <summary>Crash dialog ke liye ek line asal wajah (v0.5.3):
    /// kis step par, kya error. Secret kabhi nahi — email, lamba
    /// token/hex/base64 aur user folder ka path hata diya jata hai.</summary>
    public static string CrashDetailLine(Exception exception,
        string phase)
    {
        var message = exception.Message ?? "";
        message = Regex.Replace(message,
            @"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+", "[email]");
        message = Regex.Replace(message,
            @"[A-Za-z]:\\Users\\[^\\\s]+", "[user]");
        message = Regex.Replace(message,
            @"[A-Za-z0-9+/=_-]{24,}", "[chhupaya]");
        message = new string(message
            .Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (message.Length > 160) message = message[..160] + "…";
        return $"Wajah: step={phase} " +
            $"{exception.GetType().Name}: {message}";
    }

    /// <summary>Asli window nazar aa gayi: ab process tray mein rahe
    /// ya PC band ho jaye, agli launch safe mode nahi hogi.</summary>
    public void MarkWindowShown()
    {
        lock (_lock)
        {
            var state = LoadState();
            state.Running = true;
            state.WindowShown = true;
            state.LastPhase = "window_shown";
            state.UpdatedAt = Stamp();
            SaveState(state);
            AppendLine(StartupLogPath,
                $"{Stamp()} startup window_shown");
        }
    }

    /// <summary>Saaf exit. Record shuda crash ka nishan jaan boojh kar
    /// nahi mitaya jata: crash ke baad app chalti rahi aur user ne
    /// saaf band bhi kar diya, tab bhi agli launch safe mode mein ho
    /// taake wahi crash dobara na ho.</summary>
    public void MarkCleanExit()
    {
        lock (_lock)
        {
            var state = LoadState();
            state.Running = false;
            state.WindowShown = false;
            state.LastPhase = "clean_exit";
            state.UpdatedAt = Stamp();
            SaveState(state);
            AppendLine(StartupLogPath,
                $"{Stamp()} startup clean_exit");
        }
    }

    /// <summary>Asal crash: dono logs mein tafseel + agli launch ke
    /// liye safe-mode nishan.</summary>
    public void RecordCrash(Exception exception, string phase)
    {
        lock (_lock)
        {
            var state = LoadState();
            state.CrashPending = true;
            state.LastPhase = phase;
            state.UpdatedAt = Stamp();
            SaveState(state);
            var text = Format(exception, phase);
            AppendLine(CrashLogPath, text);
            AppendLine(StartupLogPath, text);
        }
    }

    /// <summary>Ghair-crash error (ek page/kaam fail, app chalti
    /// rahi): log lazmi, safe-mode nishan sirf jab manga jaye.</summary>
    public void RecordError(Exception exception, string phase,
        bool safeModeNextLaunch = false)
    {
        lock (_lock)
        {
            if (safeModeNextLaunch)
            {
                var state = LoadState();
                state.CrashPending = true;
                state.LastPhase = phase;
                state.UpdatedAt = Stamp();
                SaveState(state);
            }
            var text = Format(exception, phase);
            AppendLine(CrashLogPath, text);
            AppendLine(StartupLogPath, text);
        }
    }

    /// <summary>Background/startup kaam mehfooz chalao: exception
    /// app ko na giraye, log ho jaye, onError ko khabar mil jaye.</summary>
    public bool TryRun(Action action, string phase,
        Action<Exception, string>? onError = null,
        bool safeModeNextLaunch = false)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            RecordError(ex, phase, safeModeNextLaunch);
            try { onError?.Invoke(ex, phase); } catch { }
            return false;
        }
    }

    /// <summary>User ko dikhane wala saaf Roman Urdu paigham. Asal
    /// technical tafseel crash.log mein hoti hai, screen par sirf
    /// samajh aane wali baat.</summary>
    public static string RomanUrduCrashMessage(string phase,
        bool appStillRunning, string? detailLine = null)
    {
        var where = phase switch
        {
            "startup" or "host" or "form" or "load" =>
                "App khulte waqt ek masla aa gaya hai.",
            "prebuild" =>
                "Ek page tayyar karte waqt masla aa gaya hai.",
            "window_watchdog" =>
                "App ki window nazar nahi aa rahi thi.",
            _ => "PC Agent mein ek masla aa gaya hai.",
        };
        return where + "\n\n" +
            (appStillRunning
                ? "App band nahi hui. \"Dobara koshish\" dabayen to " +
                  "window saamne aa jayegi. Agar masla phir aaye to " +
                  "app band karke dobara kholein — agli dafa safe " +
                  "mode mein sirf Home khulega."
                : "\"Dobara kholo\" dabayen to app safe mode mein " +
                  "dobara khulegi (sirf Home, bhaari cheezein band).") +
            (string.IsNullOrWhiteSpace(detailLine)
                ? "" : "\n\n" + detailLine) +
            "\n\nTafseel crash.log mein save ho gayi hai.";
    }

    private string Stamp() =>
        _clock().ToString("yyyy-MM-dd HH:mm:ss");

    private string Format(Exception exception, string phase) =>
        $"{Stamp()} error phase={phase} " +
        $"{exception.GetType().FullName}: {exception.Message}" +
        Environment.NewLine + (exception.StackTrace ?? "(no stack)");

    private State LoadState()
    {
        try
        {
            if (!File.Exists(StatePath)) return new State();
            return JsonSerializer.Deserialize<State>(
                File.ReadAllText(StatePath)) ?? new State();
        }
        catch
        {
            // Kharab state file startup na rokay: aam launch samjho.
            return new State();
        }
    }

    private void SaveState(State state)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var temp = StatePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state));
            File.Move(temp, StatePath, overwrite: true);
        }
        catch { /* state na likha jaye to bhi app khule */ }
    }

    private static void AppendLine(string path, string line)
    {
        try
        {
            Directory.CreateDirectory(
                Path.GetDirectoryName(path) ?? ".");
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch { /* log fail ho to app phir bhi khule */ }
    }
}
