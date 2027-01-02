using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>Agent settings model. Secrets are NOT stored here (DPAPI files instead).</summary>
public sealed class AgentSettings
{
    /// <summary>Auto-start on boot/login (user boot rule 2026-12-24):
    /// default ON so after an auto-shutdown the agent starts itself,
    /// checks health first, and shows the paused work. User can turn
    /// it off locally in the app.</summary>
    [JsonPropertyName("startWithWindows")] public bool StartWithWindows { get; set; } = true;
    /// <summary>Floating assistant (v0.7.1): Facebook chat-head
    /// jaisa gol button screen par hamesha upar. Default ON (user
    /// ki farmaish); Settings toggle ya right-click menu se
    /// chhupaya ja sakta hai. Jagah (X/Y, physical px) yaad rehti
    /// hai; -1 = abhi set nahi, neeche-dayein kona default hai.
    /// Sirf is PC par app UI se badalta hai, remote se kabhi nahi.</summary>
    [JsonPropertyName("floatingAssistantEnabled")]
    public bool FloatingAssistantEnabled { get; set; } = true;
    [JsonPropertyName("floatingAssistantX")]
    public int FloatingAssistantX { get; set; } = -1;
    [JsonPropertyName("floatingAssistantY")]
    public int FloatingAssistantY { get; set; } = -1;
    /// <summary>v0.10.2 status patti ki jagah (drag se badle to
    /// yaad rahe); -1 = screen upar beech default. Patti hamesha
    /// dikhti hai, band karne ka option nahi (user order).</summary>
    [JsonPropertyName("statusPillX")]
    public int StatusPillX { get; set; } = -1;
    [JsonPropertyName("statusPillY")]
    public int StatusPillY { get; set; } = -1;
    /// <summary>"ask" (default) or "normal". Neither skips sensitive approval.</summary>
    [JsonPropertyName("permissionMode")] public string PermissionMode { get; set; } = "ask";
    /// <summary>v0.13.0 CPU/GPU pasand (Aamir order): "auto"
    /// (default, kaam ki qisam dekh kar — bench naap abhi
    /// hota hi nahi), "gpu" ya "cpu". Sirf app
    /// ke Settings se badalta hai; GPU na ho to CPU normal,
    /// crash kabhi nahi.</summary>
    [JsonPropertyName("computeMode")] public string ComputeMode { get; set; } = "auto";
    /// <summary>GPU/Auto par CapCut ko Windows high-performance
    /// GPU preference dena (user ke GPU chunne par hi lagta
    /// hai). Default ON taake GPU chunty hi CapCut tez ho.</summary>
    [JsonPropertyName("capcutGpuHighPerf")]
    public bool CapCutGpuHighPerf { get; set; } = true;
    /// <summary>Purane bench fields, sirf settings file ki
    /// compatibility ke liye. Bench naap kabhi chalaya hi
    /// nahi gaya, is liye yeh values faislay mein istemal
    /// NAHI hotin — bhari hui value bhi naap ka saboot nahi.</summary>
    [JsonPropertyName("gpuBenchCpuMs")] public double GpuBenchCpuMs { get; set; }
    [JsonPropertyName("gpuBenchGpuMs")] public double GpuBenchGpuMs { get; set; }
    /// <summary>Permission center (v0.5.0): category id -> ON/OFF.
    /// Default sab ON (user ki ijazat 2026-12-24). Sirf app ke Ijazat
    /// page se badalta hai; remote/chat se kabhi nahi. Hamesha-mana
    /// kaam (login/access/password/payment/blackmail) is mein hai hi
    /// nahi — woh PolicyGuard se hamesha mana hai.</summary>
    [JsonPropertyName("permissions")]
    public Dictionary<string, bool> Permissions { get; set; } = new();

    /// <summary>User ki khud add ki hui ijazatein (Ijazat page se).</summary>
    [JsonPropertyName("customPermissions")]
    public List<CustomPermission> CustomPermissions { get; set; } = new();
    /// <summary>User ke khud add kiye hue mana-kaam (Ijazat page se).</summary>
    [JsonPropertyName("customForbidden")]
    public List<CustomForbidden> CustomForbidden { get; set; } = new();

    /// <summary>Category ON hai? Missing = default ON (user ijazat),
    /// unknown category = OFF (fail closed). Custom ijazat apni
    /// Enabled halat se.</summary>
    public bool IsPermissionEnabled(string categoryId)
    {
        if (PermissionCatalog.IsKnown(categoryId))
            return !Permissions.TryGetValue(categoryId, out var on) || on;
        var custom = CustomPermissions.FirstOrDefault(c =>
            c.Id == categoryId);
        return custom?.Enabled ?? false;
    }

    /// <summary>Sirf local app UI se bulaya jata hai.</summary>
    public bool SetPermission(string categoryId, bool enabled)
    {
        if (PermissionCatalog.IsKnown(categoryId))
        {
            Permissions[categoryId] = enabled;
            return true;
        }
        var custom = CustomPermissions.FirstOrDefault(c =>
            c.Id == categoryId);
        if (custom is null) return false;
        custom.Enabled = enabled;
        return true;
    }

    private static string Clean(string? text, int max)
    {
        var value = (text ?? "").Trim();
        return value.Length <= max ? value : value[..max].Trim();
    }

    /// <summary>Nayi custom ijazat add (sirf local app UI). Naam lazmi,
    /// ek jaisa naam dobara nahi, had 50.</summary>
    public CustomPermission? AddCustomPermission(
        string label, string description, bool enabled)
    {
        label = Clean(label, 80);
        if (label.Length == 0 || CustomPermissions.Count >= 50)
            return null;
        if (CustomPermissions.Any(c => string.Equals(
                c.Label, label, StringComparison.OrdinalIgnoreCase)))
            return null;
        var entry = new CustomPermission
        {
            Id = "custom_" + Guid.NewGuid().ToString("N")[..8],
            Label = label,
            Description = Clean(description, 300),
            Enabled = enabled,
        };
        CustomPermissions.Add(entry);
        return entry;
    }

    public bool UpdateCustomPermission(string id, string label,
        string description, bool enabled)
    {
        var entry = CustomPermissions.FirstOrDefault(c => c.Id == id);
        label = Clean(label, 80);
        if (entry is null || label.Length == 0) return false;
        if (CustomPermissions.Any(c => c.Id != id && string.Equals(
                c.Label, label, StringComparison.OrdinalIgnoreCase)))
            return false;
        entry.Label = label;
        entry.Description = Clean(description, 300);
        entry.Enabled = enabled;
        return true;
    }

    public bool RemoveCustomPermission(string id) =>
        CustomPermissions.RemoveAll(c => c.Id == id) > 0;

    /// <summary>Naya custom mana-kaam add (sirf local app UI).</summary>
    public CustomForbidden? AddCustomForbidden(
        string label, string description, string matchText)
    {
        label = Clean(label, 80);
        if (label.Length == 0 || CustomForbidden.Count >= 50)
            return null;
        if (CustomForbidden.Any(f => string.Equals(
                f.Label, label, StringComparison.OrdinalIgnoreCase)))
            return null;
        var entry = new CustomForbidden
        {
            Id = "custom_forbidden_" + Guid.NewGuid().ToString("N")[..8],
            Label = label,
            Description = Clean(description, 300),
            MatchText = Clean(matchText, 200) is { Length: > 0 } m
                ? m : label,
        };
        CustomForbidden.Add(entry);
        return entry;
    }

    public bool UpdateCustomForbidden(string id, string label,
        string description, string matchText)
    {
        var entry = CustomForbidden.FirstOrDefault(f => f.Id == id);
        label = Clean(label, 80);
        if (entry is null || label.Length == 0) return false;
        if (CustomForbidden.Any(f => f.Id != id && string.Equals(
                f.Label, label, StringComparison.OrdinalIgnoreCase)))
            return false;
        entry.Label = label;
        entry.Description = Clean(description, 300);
        entry.MatchText = Clean(matchText, 200) is { Length: > 0 } m
            ? m : label;
        return true;
    }

    public bool RemoveCustomForbidden(string id) =>
        CustomForbidden.RemoveAll(f => f.Id == id) > 0;

    /// <summary>Task text kisi custom mana-kaam se milta hai?</summary>
    public CustomForbidden? MatchCustomForbidden(string? text) =>
        CustomForbidden.FirstOrDefault(f =>
            PermissionCatalog.CustomTextMatches(f.MatchText, text) ||
            PermissionCatalog.CustomTextMatches(f.Label, text));

    /// <summary>Task text kisi custom ijazat se milta hai?</summary>
    public CustomPermission? MatchCustomPermission(string? text) =>
        CustomPermissions.FirstOrDefault(c =>
            PermissionCatalog.CustomTextMatches(c.Label, text));
    /// <summary>Team member ko relay URL likhna na pade:
    /// app mein pehle se bhara hua asal relay. Settings
    /// mein badla ja sakta hai, khali ho to yahi wapas.</summary>
    public const string DefaultRelayUrl =
        "https://pc-agent-relay.kingaamir022-804.workers.dev";
    [JsonPropertyName("relayUrl")] public string RelayUrl { get; set; } =
        DefaultRelayUrl;
    [JsonPropertyName("deviceId")] public string DeviceId { get; set; } = "";
    [JsonPropertyName("deviceName")] public string DeviceName { get; set; } = "";
    [JsonPropertyName("controllerName")] public string ControllerName { get; set; } = "";
    /// <summary>Emergency STOP persisted across restarts (user rule
    /// 2026-12-24): STOP stays ON after app/PC restart until the user
    /// turns it back ON locally in the app — never auto-ON.</summary>
    [JsonPropertyName("emergencyStopped")] public bool EmergencyStopped { get; set; }
    /// <summary>The Gmail address used for app login. Set ONLY locally
    /// in the app UI; no remote command can read or change it. The login
    /// password/hash is NOT here (DPAPI credential file in the app).</summary>
    [JsonPropertyName("loginEmail")] public string LoginEmail { get; set; } = "";
    /// <summary>Legacy OTP-era email, kept only so old settings files
    /// migrate: Normalize moves it into LoginEmail and clears it.</summary>
    [JsonPropertyName("otpEmail")] public string OtpEmail { get; set; } = "";
    /// <summary>Optional owner-SMTP for health-alert email. The SMTP
    /// password is NOT here (DPAPI file in the app).</summary>
    [JsonPropertyName("smtpHost")] public string SmtpHost { get; set; } = "";
    [JsonPropertyName("smtpPort")] public int SmtpPort { get; set; } = 587;
    [JsonPropertyName("smtpFrom")] public string SmtpFrom { get; set; } = "";
    [JsonPropertyName("smtpUsername")] public string SmtpUsername { get; set; } = "";
    [JsonPropertyName("smtpUseSsl")] public bool SmtpUseSsl { get; set; } = true;

    // ---- Health monitor / 3-alert auto-shutdown (local-only settings) ----
    /// <summary>ONLY extreme danger (active malware/intrusion, critical
    /// overheating, equivalent immediate-damage threat) -> 3 alerts ->
    /// countdown -> safe shutdown (user rule 2026-12-24: "auto shut down
    /// jab hi ho jab pc bhut hi bada khatra ho"). Every other problem is
    /// alert + safe auto-repair/solve; the PC stays on.</summary>
    [JsonPropertyName("healthAutoShutdownEnabled")]
    public bool HealthAutoShutdownEnabled { get; set; } = true;
    [JsonPropertyName("healthAlertIntervalMinutes")]
    public int HealthAlertIntervalMinutes { get; set; } = 5;
    [JsonPropertyName("healthFinalCountdownSeconds")]
    public int HealthFinalCountdownSeconds { get; set; } = 120;
    /// <summary>Kept for settings-file compatibility; the shutdown flow
    /// is critical-extreme-only now, so this is always "critical".</summary>
    [JsonPropertyName("healthShutdownSeverityThreshold")]
    public string HealthShutdownSeverityThreshold { get; set; } = "critical";
    [JsonPropertyName("healthCpuTempWarningC")]
    public double HealthCpuTempWarningC { get; set; } = 85;
    [JsonPropertyName("healthCpuTempSeriousC")]
    public double HealthCpuTempSeriousC { get; set; } = 95;
    [JsonPropertyName("healthCpuTempCriticalC")]
    public double HealthCpuTempCriticalC { get; set; } = 100;
    [JsonPropertyName("healthDiskFreeCriticalPercent")]
    public double HealthDiskFreeCriticalPercent { get; set; } = 2;
    [JsonPropertyName("healthBatteryCriticalPercent")]
    public double HealthBatteryCriticalPercent { get; set; } = 5;
    /// <summary>Bounded wait for a running video edit/pipeline to
    /// complete/export before a non-emergency health shutdown.</summary>
    [JsonPropertyName("healthVideoCompletionWaitMinutes")]
    public int HealthVideoCompletionWaitMinutes { get; set; } = 30;
    /// <summary>v0.7.6 wake schedule: battery/garmi ki wajah se
    /// mehfooz band honay se pehle on honay ka schedule lag jaye.
    /// Wake timer hibernate/sleep se jagata hai; full shutdown se
    /// sirf BIOS RTC/Wake-on-AC jagata hai — jahan ijazat na ho
    /// wahan saaf note, jhoota dawa nahi.</summary>
    [JsonPropertyName("healthWakeScheduleEnabled")]
    public bool HealthWakeScheduleEnabled { get; set; } = true;
    /// <summary>Garam honay par band hua to kitne minute baad
    /// thanda samajh kar on honay ka schedule (15..240).</summary>
    [JsonPropertyName("healthHeatCooldownMinutes")]
    public int HealthHeatCooldownMinutes { get; set; } = 30;
    /// <summary>Battery par band hua to kitne minute baad wake
    /// check schedule (charger lag jaye to BIOS Wake-on-AC se
    /// foran on; warna is waqt wake koshish) (10..240).</summary>
    [JsonPropertyName("healthBatteryWakeCheckMinutes")]
    public int HealthBatteryWakeCheckMinutes { get; set; } = 30;

    // ---- v0.7.5 live health + Editing Mode (sirf app se badalta hai) ----
    /// <summary>Editing ke doran load zyada ho to mehfooz background
    /// updaters/helpers band, load normal/editing khatam par wapas
    /// on. Default ON (user order 2026-12-26).</summary>
    [JsonPropertyName("editingModeEnabled")]
    public bool EditingModeEnabled { get; set; } = true;
    /// <summary>Kitne % load par band karna shuru ho (50..98).</summary>
    [JsonPropertyName("editingModeThresholdPercent")]
    public double EditingModeThresholdPercent { get; set; } = 85;
    /// <summary>User ki editable mehfooz list (process naam).
    /// NeverClose wali cheez is mein ho bhi to band nahi hoti.</summary>
    [JsonPropertyName("editingModeSafeApps")]
    public List<string> EditingModeSafeApps { get; set; } =
        EditingMode.DefaultSafeApps.ToList();
    /// <summary>Band ki hui cheezein jo wapas on karni hain —
    /// app band/crash ho jaye to bhi yaad rahe.</summary>
    [JsonPropertyName("editingModeClosedApps")]
    public List<EditingClosedApp> EditingModeClosedApps { get; set; } =
        new();

    public string NormalizedPermissionMode =>
        string.Equals(PermissionMode, "normal", StringComparison.OrdinalIgnoreCase) ? "normal" : "ask";

    public void Normalize()
    {
        PermissionMode = NormalizedPermissionMode;
        ComputeMode = GpuCompute.NormalizeMode(ComputeMode);
        if (!double.IsFinite(GpuBenchCpuMs) || GpuBenchCpuMs < 0)
            GpuBenchCpuMs = 0;
        if (!double.IsFinite(GpuBenchGpuMs) || GpuBenchGpuMs < 0)
            GpuBenchGpuMs = 0;
        // Permission center: sirf maloom categories rakho, missing
        // default ON (user ijazat). Unknown id settings mein ghus
        // jaye to hata do — woh koi ijazat nahi de sakta.
        Permissions ??= new Dictionary<string, bool>();
        var cleaned = new Dictionary<string, bool>();
        foreach (var category in PermissionCatalog.All)
            cleaned[category.Id] =
                !Permissions.TryGetValue(category.Id, out var on) || on;
        Permissions = cleaned;
        // Custom entries saaf rakho: khali naam wali hatao, lambai
        // had mein, id na ho to nayi id, had 50 har list.
        CustomPermissions = (CustomPermissions ?? new())
            .Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Label))
            .Take(50).Select(c => new CustomPermission
            {
                Id = string.IsNullOrWhiteSpace(c.Id)
                    ? "custom_" + Guid.NewGuid().ToString("N")[..8]
                    : c.Id.Trim(),
                Label = Clean(c.Label, 80),
                Description = Clean(c.Description, 300),
                Enabled = c.Enabled,
            }).ToList();
        CustomForbidden = (CustomForbidden ?? new())
            .Where(f => f is not null && !string.IsNullOrWhiteSpace(f.Label))
            .Take(50).Select(f => new CustomForbidden
            {
                Id = string.IsNullOrWhiteSpace(f.Id)
                    ? "custom_forbidden_" +
                      Guid.NewGuid().ToString("N")[..8]
                    : f.Id.Trim(),
                Label = Clean(f.Label, 80),
                Description = Clean(f.Description, 300),
                MatchText = Clean(f.MatchText, 200) is { Length: > 0 } m
                    ? m : Clean(f.Label, 80),
            }).ToList();
        // Floating assistant ki yaad rakhi jagah: -1 = default kona.
        // Kharab/had se bahar value default par wapas (screen ke
        // andar clamp app khulte waqt hota hai).
        if (FloatingAssistantX < -1 || FloatingAssistantX > 100000)
            FloatingAssistantX = -1;
        if (FloatingAssistantY < -1 || FloatingAssistantY > 100000)
            FloatingAssistantY = -1;
        if (StatusPillX < -1 || StatusPillX > 100000)
            StatusPillX = -1;
        if (StatusPillY < -1 || StatusPillY > 100000)
            StatusPillY = -1;
        RelayUrl = (RelayUrl ?? "").Trim().TrimEnd('/');
        if (RelayUrl.Length == 0) RelayUrl = DefaultRelayUrl;
        DeviceName = (DeviceName ?? "").Trim();
        LoginEmail = EmailUtil.Normalize(LoginEmail);
        OtpEmail = EmailUtil.Normalize(OtpEmail);
        // Migrate old OTP-era settings: the OTP email becomes the login
        // email once, then the legacy field is cleared.
        if (string.IsNullOrEmpty(LoginEmail) && EmailUtil.IsValid(OtpEmail))
        {
            LoginEmail = OtpEmail;
            OtpEmail = "";
        }
        SmtpHost = (SmtpHost ?? "").Trim();
        SmtpFrom = EmailUtil.Normalize(SmtpFrom);
        SmtpUsername = (SmtpUsername ?? "").Trim();
        if (SmtpPort is <= 0 or > 65535) SmtpPort = 587;
        HealthAlertIntervalMinutes = Math.Clamp(HealthAlertIntervalMinutes, 1, 60);
        HealthFinalCountdownSeconds = Math.Clamp(HealthFinalCountdownSeconds, 30, 600);
        // Critical-extreme-only rule: a stored "serious" from an older
        // version must never re-enable shutdown for serious problems.
        HealthShutdownSeverityThreshold = "critical";
        if (!double.IsFinite(HealthCpuTempWarningC))
            HealthCpuTempWarningC = 85;
        if (!double.IsFinite(HealthCpuTempSeriousC))
            HealthCpuTempSeriousC = 95;
        if (!double.IsFinite(HealthCpuTempCriticalC))
            HealthCpuTempCriticalC = 100;
        if (!double.IsFinite(HealthDiskFreeCriticalPercent))
            HealthDiskFreeCriticalPercent = 2;
        if (!double.IsFinite(HealthBatteryCriticalPercent))
            HealthBatteryCriticalPercent = 5;
        HealthCpuTempWarningC = Math.Clamp(HealthCpuTempWarningC, 50, 110);
        HealthCpuTempSeriousC = Math.Clamp(
            Math.Max(HealthCpuTempSeriousC, HealthCpuTempWarningC), 55, 115);
        HealthCpuTempCriticalC = Math.Clamp(
            Math.Max(HealthCpuTempCriticalC, HealthCpuTempSeriousC), 60, 120);
        HealthDiskFreeCriticalPercent =
            Math.Clamp(HealthDiskFreeCriticalPercent, 0.5, 20);
        HealthBatteryCriticalPercent =
            Math.Clamp(HealthBatteryCriticalPercent, 1, 30);
        HealthVideoCompletionWaitMinutes =
            Math.Clamp(HealthVideoCompletionWaitMinutes, 0, 240);
        HealthHeatCooldownMinutes =
            Math.Clamp(HealthHeatCooldownMinutes, 15, 240);
        HealthBatteryWakeCheckMinutes =
            Math.Clamp(HealthBatteryWakeCheckMinutes, 10, 240);
        if (!double.IsFinite(EditingModeThresholdPercent))
            EditingModeThresholdPercent = 85;
        EditingModeThresholdPercent =
            Math.Clamp(EditingModeThresholdPercent, 50, 98);
        EditingModeSafeApps =
            EditingMode.CleanSafeApps(EditingModeSafeApps);
        EditingModeClosedApps = (EditingModeClosedApps ?? new())
            .Where(a => a is not null &&
                !string.IsNullOrWhiteSpace(a.Name))
            .Take(50).ToList();
    }

    public static AgentSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AgentSettings>(
                    File.ReadAllText(path), JsonUtil.Options);
                if (s is not null) { s.Normalize(); return s; }
            }
        }
        catch
        {
            // Kharab settings: .bak mein mehfooz karke default se
            // khulo (v0.5.3) — data delete nahi, crash nahi.
            StartupGuard.QuarantineFile(path);
        }
        return new AgentSettings();
    }

    // Ek hi process mein kai thread (UI, relay, health loop) ek
    // saath Save kar sakte hain: lock ke baghair Normalize/serialize
    // takrata tha aur sab ek hi ".tmp" file par likhte thay — ek
    // ki tmp doosra move kar deta, save fail ya aadhi file reh
    // jati thi. Lock saari saves ko tartib deta hai, aur har save
    // ki apni unique tmp file hoti hai (doosre process/instance se
    // bhi takrao nahi).
    private static readonly object SaveLock = new();

    /// <summary>Save kabhi throw nahi karta (v0.5.3): disk/permission
    /// masla app khulne se na rokay. True = save ho gaya.</summary>
    public bool Save(string path)
    {
        lock (SaveLock)
        {
            string? tmp = null;
            try
            {
                Normalize();
                var full = Path.GetFullPath(path);
                var dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                tmp = full + "." +
                    Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tmp,
                    JsonSerializer.Serialize(this, JsonUtil.Options));
                File.Move(tmp, full, overwrite: true);
                tmp = null; // move ho gayi, saaf karne ko kuch nahi
                return true;
            }
            catch
            {
                // Fail par apni tmp file peeche na chhodo.
                if (tmp is not null)
                {
                    try { File.Delete(tmp); } catch { }
                }
                return false;
            }
        }
    }
}

/// <summary>App version, injected from /VERSION via assembly informational version.</summary>
public static class AppVersion
{
    public static string Current
    {
        get
        {
            var attr = typeof(AppVersion).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault();
            var v = attr?.InformationalVersion ?? "0.0.0";
            int plus = v.IndexOf('+');
            return plus >= 0 ? v[..plus] : v;
        }
    }
}
