namespace PcAgent.Core;

// DTOs returned by the OS layer; serialized camelCase into result.data.

public sealed record ScreenSize(int Width, int Height);
/// <summary>v0.11.0: screenshot ke saath physical size + scale +
/// origin lazmi, taake image point ko physical point mein scale
/// se badla jaye, andazay se kabhi nahi (150% offset ki jad).
/// RegionWidth/RegionHeight: asal capture region ka physical
/// size (resize se pehle) — region screenshot resized ho to
/// image point ka hisaab isi se hoga, poori screen se nahi.
/// Width/Height image (resized) ke dims hain.</summary>
public sealed record ScreenshotResult(string Format, int Width, int Height, string ImageBase64,
    int PhysicalWidth = 0, int PhysicalHeight = 0, double Scale = 1.0,
    int OriginX = 0, int OriginY = 0,
    int RegionWidth = 0, int RegionHeight = 0);

/// <summary>Screenshot encoding. Default is a scaled JPEG: a full-screen
/// PNG was ~794 KB live and the large relay result flapped the socket.
/// Full=true (or format=png) is opt-in for when detail matters.</summary>
public sealed record ScreenshotOptions(string Format = "jpeg", int Quality = 70, bool Full = false)
{
    public const int DefaultMaxWidth = 1280;
    /// <summary>v0.6.4 fast screenshot: chhoti tasveer, tez reply
    /// (GUI check ke liye kaafi; detail chahiye to full/maxWidth).</summary>
    public const int FastMaxWidth = 960;
    public const int FastQuality = 55;
    public string NormalizedFormat =>
        string.Equals(Format, "png", StringComparison.OrdinalIgnoreCase) ? "png" : "jpeg";
    public int NormalizedQuality => Math.Clamp(Quality, 30, 95);
}
public sealed record WindowInfo(long Handle, string Title, string ProcessName, int Pid);
public sealed record ProcessInfo(int Pid, string Name, long WorkingSetBytes);
public sealed record ShellResult(int ExitCode, string Stdout, string Stderr, bool Truncated);
public sealed record FileEntry(string Name, string Path, bool IsDir, long SizeBytes, string ModifiedUtc);
public sealed record FileReadResult(string ContentBase64, long SizeBytes, bool Truncated);
public sealed record DiskInfo(string Name, long TotalBytes, long FreeBytes);
public sealed record SystemInfoResult(string Os, string MachineName, double CpuPercent,
    long RamTotalBytes, long RamFreeBytes, List<DiskInfo> Disks, long UptimeSec);
public sealed record StartupEntry(string Name, string Command, string Location);
public sealed record ServiceEntry(string Name, string DisplayName, string Status, string StartType);
public sealed record EventEntry(string TimeUtc, string Level, string Source, string Message);
public sealed record SecurityStatusSnapshot(bool? FirewallEnabled, bool? DefenderEnabled,
    bool? DefenderRealTimeProtection, string Detail);

/// <summary>
/// Everything that touches the real OS. PcAgent.App implements this for
/// Windows; tests use a fake. File/shell helpers in Core are cross-platform
/// and shared by both.
/// </summary>
public interface IOsLayer
{
    ScreenSize GetScreenSize();
    Task<ScreenshotResult> ScreenshotAsync(int? x, int? y, int? width, int? height, int? maxWidth, ScreenshotOptions? options, CancellationToken ct);
    Task MouseMoveAsync(int x, int y, CancellationToken ct);
    Task MouseClickAsync(int? x, int? y, string button, int count, CancellationToken ct);
    Task MouseDragAsync(int fromX, int fromY, int toX, int toY, int durationMs, CancellationToken ct);
    Task MouseScrollAsync(int? x, int? y, int deltaY, int deltaX, CancellationToken ct);
    Task KeyboardTypeAsync(string text, CancellationToken ct);
    Task KeyboardKeyAsync(string key, CancellationToken ct);
    Task KeyboardHotkeyAsync(IReadOnlyList<string> keys, CancellationToken ct);
    Task<string> ClipboardGetAsync(CancellationToken ct);
    Task ClipboardSetAsync(string text, CancellationToken ct);
    /// <returns>The resolved path/shortcut that was launched.</returns>
    Task<string> AppOpenAsync(string target, string? args, CancellationToken ct);
    Task<List<WindowInfo>> WindowListAsync(CancellationToken ct);
    Task WindowFocusAsync(long? handle, string? titleContains, CancellationToken ct);
    Task<List<ProcessInfo>> ProcessListAsync(CancellationToken ct);
    Task ProcessKillAsync(int pid, CancellationToken ct);
    Task<ShellResult> ShellRunAsync(string shell, string script, string? cwd, int timeoutMs, CancellationToken ct);
    /// <summary>Admin (elevated) shell: Windows UAC prompt host ke
    /// laptop par ayega aur host khud ijazat dega — controller UAC
    /// screen dekh bhi nahi sakta, click to door ki baat. Host mana
    /// kare to saaf error. Default: is platform par available nahi.</summary>
    Task<ShellResult> ShellRunElevatedAsync(string shell, string script,
        string? cwd, int timeoutMs, CancellationToken ct) =>
        throw new AgentException(ErrorCodes.OsError,
            "Admin shell is platform par available nahi hai.");
    /// <summary>Admin haq se app/installer kholo (UAC host dega).</summary>
    Task<string> AppOpenElevatedAsync(string target, string? args,
        CancellationToken ct) =>
        throw new AgentException(ErrorCodes.OsError,
            "Admin app open is platform par available nahi hai.");
    Task<List<FileEntry>> FileListAsync(string path, CancellationToken ct);
    Task<FileReadResult> FileReadAsync(string path, int maxBytes, CancellationToken ct);
    Task FileWriteAsync(string path, byte[] content, bool overwrite, CancellationToken ct);
    Task FileCopyAsync(string from, string to, bool overwrite, CancellationToken ct);
    Task FileMoveAsync(string from, string to, bool overwrite, CancellationToken ct);
    Task FileMkdirAsync(string path, CancellationToken ct);
    Task FileDeleteAsync(string path, bool recursive, CancellationToken ct);
    Task FileZipAsync(IReadOnlyList<string> sources, string zipPath, CancellationToken ct);
    Task FileUnzipAsync(string zipPath, string destDir, CancellationToken ct);
    Task<List<FileEntry>> FileSearchAsync(string root, string nameContains, int maxResults, CancellationToken ct);
    Task<SystemInfoResult> SystemInfoAsync(CancellationToken ct);
    Task<List<StartupEntry>> SystemStartupAsync(CancellationToken ct);
    Task<List<ServiceEntry>> SystemServicesAsync(CancellationToken ct);
    Task<List<EventEntry>> SystemEventsAsync(int count, CancellationToken ct);
    /// <param name="action">lock | sleep | restart | shutdown</param>
    Task PowerAsync(string action, CancellationToken ct);
    Task<SecurityStatusSnapshot> SecurityStatusAsync(CancellationToken ct);
    /// <summary>Local firewall block (netsh). May fail without admin — report honestly.</summary>
    Task BlockIpAsync(string ip, CancellationToken ct);
    /// <summary>Health sensor snapshot (temp/load/RAM/disk SMART/battery/
    /// protection/malware/events). Unknown sensors stay null.</summary>
    Task<HealthSignalSnapshot> HealthSignalsAsync(CancellationToken ct);
    /// <summary>Emergency network isolation. Returns adapter names
    /// disabled (so boot restores exactly those). Best effort/admin.</summary>
    Task<List<string>> IsolateNetworkAsync(CancellationToken ct);
    Task RestoreNetworkAsync(IReadOnlyList<string> adapters, CancellationToken ct);
    /// <summary>Best-effort graceful app close before shutdown (never
    /// force-kill). Returns how many apps were asked to close.</summary>
    Task<int> GracefulCloseAppsAsync(CancellationToken ct);
    /// <summary>One documented health-repair action by code (fixed OS
    /// scripts only; see HealthRepairPlanner safe/approval lists).</summary>
    Task<HealthRepairActionResult> RunHealthRepairAsync(
        string actionCode, CancellationToken ct);
    /// <summary>Care guardian signals (health + update/drivers/startup/
    /// internet/safai). deep=true par bhaari checks bhi. Na mile to
    /// field null = "maloom nahi", andaza kabhi nahi.</summary>
    Task<CareSnapshot> CareSignalsAsync(bool deep, CancellationToken ct);
    /// <summary>Documents/Desktop size report (sirf report).</summary>
    Task<List<(string Name, string Path, long? Bytes)>> CareFolderReportAsync(
        CancellationToken ct);
    /// <summary>User ke chune hue folders ki incremental backup copy
    /// (nayi/badli files; destination se kuch delete nahi hota).</summary>
    Task<(bool Ok, string Detail, int Files, long Bytes)> RunCareBackupAsync(
        CareBackupConfig config, CancellationToken ct);
    /// <summary>v0.7.5 live health sample (Task Manager Performance
    /// jaisa): CPU/RAM/disk free/GPU/temperature jo mile, editing
    /// app chal raha hai ya nahi. Na mile to field null.</summary>
    Task<LiveHealthSample> LiveHealthAsync(CancellationToken ct);
    /// <summary>Chalte processes naam/path/window title ke saath
    /// (Editing Mode planner ke liye).</summary>
    Task<List<RunningAppInfo>> RunningAppsAsync(CancellationToken ct);
    /// <summary>Ek mehfooz background process band karo (planner
    /// pehle hi check kar chuka hota hai).</summary>
    Task CloseAppAsync(int pid, CancellationToken ct);
    /// <summary>Band ki hui cheez wapas on karo (exe path se).</summary>
    Task StartAppAsync(string exePath, CancellationToken ct);
    /// <summary>v0.7.6 wake schedule: Windows wake timer lagao
    /// (hibernate/sleep se jagata hai). Full shutdown se BIOS
    /// RTC/Wake-on-AC chahiye — na lage to saaf note.</summary>
    Task<WakeScheduleResult> ScheduleWakeAsync(
        WakePlan plan, CancellationToken ct);
    /// <summary>Hibernate karo (wake timer ke liye). False =
    /// available nahi, phir shutdown hoga.</summary>
    Task<bool> HibernateAsync(CancellationToken ct);

    // ---- v0.11.0 element-first operator (UI Automation) ----
    // Default: purani/fake layer par saaf mana; Windows layer
    // asal UIA deti hai. Element naam se kaam, coordinate aakhri
    // fallback.
    Task<UiDigest> UiDigestAsync(int maxElements, CancellationToken ct) =>
        throw new AgentException(ErrorCodes.OsError,
            "UI element digest is layer par available nahi.");
    Task<UiActionResult> UiActAsync(UiActionRequest request,
        CancellationToken ct) =>
        throw new AgentException(ErrorCodes.OsError,
            "UI element action is layer par available nahi.");
    Task<UiElementInfo?> UiFocusedAsync(CancellationToken ct) =>
        Task.FromResult<UiElementInfo?>(null);
    Task<UiElementInfo?> UiAtPointAsync(int x, int y,
        CancellationToken ct) =>
        Task.FromResult<UiElementInfo?>(null);
    Task<UiDisplayInfo> UiDisplayAsync(CancellationToken ct) =>
        Task.FromResult(new UiDisplayInfo(
            GetScreenSize().Width, GetScreenSize().Height, 1.0, 0, 0));

    /// <summary>v0.11.0 foran search ke local sources (apps
    /// index cache, files). Default khali; Windows layer asal
    /// Start Menu + user folders index deti hai.</summary>
    Task<List<SearchHit>> SearchLocalAsync(string query,
        IReadOnlySet<string> kinds, CancellationToken ct) =>
        Task.FromResult(new List<SearchHit>());

    /// <summary>v0.13.0 asal GPU pehchan (naam/VRAM/driver).
    /// Default khali = GPU Unknown, CPU normal. Windows layer
    /// registry display class se asal device deti hai.</summary>
    Task<List<GpuDevice>> GpuDevicesAsync(CancellationToken ct) =>
        Task.FromResult(new List<GpuDevice>());

    /// <summary>Windows per-app Graphics preference parho
    /// (cpu/gpu/auto). Na mile to auto.</summary>
    Task<string> GetGraphicsPreferenceAsync(string exePath,
        CancellationToken ct) =>
        Task.FromResult(GpuCompute.ModeAuto);

    /// <summary>Windows per-app Graphics preference lagao.
    /// Sirf user ijazat par bulaya jata hai. False = na laga,
    /// wajah detail mein, crash nahi.</summary>
    Task<(bool Ok, string Detail)> SetGraphicsPreferenceAsync(
        string exePath, string mode, CancellationToken ct) =>
        Task.FromResult((false,
            "Is layer par Graphics preference available nahi."));

    /// <summary>CapCut exe ka asal rasta (mile to), warna null.
    /// Andaza rasta kabhi nahi.</summary>
    Task<string?> ResolveAppExeAsync(string target,
        CancellationToken ct) =>
        Task.FromResult<string?>(null);
}
