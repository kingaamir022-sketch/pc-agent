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
    /// <summary>"ask" (default) or "normal". Neither skips sensitive approval.</summary>
    [JsonPropertyName("permissionMode")] public string PermissionMode { get; set; } = "ask";
    [JsonPropertyName("relayUrl")] public string RelayUrl { get; set; } = "";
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

    public string NormalizedPermissionMode =>
        string.Equals(PermissionMode, "normal", StringComparison.OrdinalIgnoreCase) ? "normal" : "ask";

    public void Normalize()
    {
        PermissionMode = NormalizedPermissionMode;
        RelayUrl = (RelayUrl ?? "").Trim().TrimEnd('/');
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
        catch { /* corrupt settings -> defaults, never crash on startup */ }
        return new AgentSettings();
    }

    public void Save(string path)
    {
        Normalize();
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonUtil.Options));
        File.Move(tmp, path, overwrite: true);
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
