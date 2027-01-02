using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// Remote Help (team member ke laptop ki madad): Aamir apne PC se,
/// sirf host (team member) ki saaf ijazat se, us ke laptop ka full
/// control karke driver/settings/apps/files/network theek kar sakta
/// hai. Yah permanent pairing se ALAG hai:
///  - host khud ek dafa ka code banata hai (10 minute, single use),
///  - code dena hi ijazat NAHI — controller join kare to host ki
///    screen par saaf consent screen ati hai (kaun, kya kar sakega,
///    kya kabhi nahi), host "Ijazat do" dabaye tab hi control shuru,
///  - session ke doran hamesha nazar ane wala banner + "Band karo",
///    host kabhi bhi band kar sakta hai, chhupa control bilkul nahi,
///  - har action host ke remote-help log mein likha jata hai,
///  - password/OTP/payment/ghalat kaam hamesha mana (PolicyGuard),
///    password/OTP host khud likhta hai, controller kabhi nahi,
///  - admin/UAC ijazat sirf host apne laptop par deta hai (Windows
///    secure desktop controller ko nazar hi nahi ata),
///  - session secret sirf memory mein; app band/restart = session
///    khatam, naya code + nayi ijazat lazmi. Koi permanent access nahi.
/// Transport maujooda relay hi hai (zero-cost): relay sirf opaque
/// encrypted envelope route karta hai, command/screen nahi dekh sakta.
/// </summary>
public enum RemoteHelpState
{
    Idle,
    /// <summary>Code ban gaya, controller ke join ka intezar.</summary>
    WaitingJoin,
    /// <summary>Controller join kar chuka, host ki ijazat baqi hai.
    /// Is halat mein EK bhi command nahi chalti.</summary>
    ConsentPending,
    /// <summary>Host ne ijazat di — full control, banner nazar ata hai.</summary>
    Active,
    Ended,
    Rejected,
    Expired,
    Failed,
}

public static class RemoteHelpLimits
{
    /// <summary>Code kitni der valid hai.</summary>
    public static readonly TimeSpan CodeTtl = TimeSpan.FromMinutes(10);
    /// <summary>Join ke baad host ko ijazat dene ke liye waqt.</summary>
    public static readonly TimeSpan ConsentTtl = TimeSpan.FromMinutes(3);
    /// <summary>Ek session zyada se zyada itna chal sakta hai.</summary>
    public static readonly TimeSpan MaxSession = TimeSpan.FromHours(4);
    /// <summary>Itni der koi command na aye to session khud band.</summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(30);
    /// <summary>Sensitive kaam ki host ijazat ka intezar; jawab na
    /// aye to mana (fail closed).</summary>
    public static readonly TimeSpan ApprovalTimeout = TimeSpan.FromSeconds(60);
}

/// <summary>
/// Host taraf ki session state machine. Transport (relay WS) aur UI
/// isay chalate hain; asal faislay (kab command chal sakti hai, kab
/// session khatam) yahin hote hain taake har raasta ek jaisa ho.
/// Clock injectable hai tests ke liye.
/// </summary>
public sealed class RemoteHelpSession
{
    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;

    public RemoteHelpSession(Func<DateTimeOffset>? clock = null) =>
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public RemoteHelpState State { get; private set; } = RemoteHelpState.Idle;
    public string? SessionId { get; private set; }
    /// <summary>Host ko dikhane wala code (XXXX-XXXX). Sirf host
    /// screen par; log mein kabhi nahi likha jata.</summary>
    public string? Code { get; private set; }
    public string ControllerName { get; private set; } = "";
    public string ControllerDeviceName { get; private set; } = "";
    /// <summary>Dono taraf dikhne wala tasdeeqi nishan (fingerprint):
    /// host aur controller phone par mila kar tasdeeq kar sakte hain
    /// ke wohi shakhs hai jisay code diya tha.</summary>
    public string Fingerprint { get; private set; } = "";
    public DateTimeOffset? CreatedAt { get; private set; }
    public DateTimeOffset? CodeExpiresAt { get; private set; }
    public DateTimeOffset? ConsentExpiresAt { get; private set; }
    public DateTimeOffset? ConsentAt { get; private set; }
    public DateTimeOffset? LastActivityAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public string EndReason { get; private set; } = "";
    public int CommandCount { get; private set; }
    public string LastAction { get; private set; } = "";

    public bool IsActive
    {
        get { lock (_lock) return State == RemoteHelpState.Active; }
    }

    /// <summary>Command sirf Active halat mein chal sakti hai —
    /// code milna ya join hona ijazat nahi hai.</summary>
    public bool CanAcceptCommands
    {
        get
        {
            lock (_lock)
            {
                CheckExpiryLocked(_clock());
                return State == RemoteHelpState.Active;
            }
        }
    }

    public void BeginWaiting(string sessionId, string code,
        DateTimeOffset codeExpiresAt)
    {
        lock (_lock)
        {
            State = RemoteHelpState.WaitingJoin;
            SessionId = sessionId;
            Code = code;
            ControllerName = "";
            ControllerDeviceName = "";
            Fingerprint = "";
            CreatedAt = _clock();
            CodeExpiresAt = codeExpiresAt;
            ConsentExpiresAt = null;
            ConsentAt = null;
            LastActivityAt = null;
            EndedAt = null;
            EndReason = "";
            CommandCount = 0;
            LastAction = "";
        }
    }

    /// <summary>Controller code se join kar gaya. Abhi control NAHI
    /// mila — host ki consent screen ka intezar hai.</summary>
    public bool ControllerJoined(string controllerName,
        string controllerDeviceName, string fingerprint)
    {
        lock (_lock)
        {
            CheckExpiryLocked(_clock());
            if (State != RemoteHelpState.WaitingJoin) return false;
            ControllerName = Clean(controllerName, 60);
            ControllerDeviceName = Clean(controllerDeviceName, 60);
            Fingerprint = Clean(fingerprint, 32);
            ConsentExpiresAt = _clock() + RemoteHelpLimits.ConsentTtl;
            State = RemoteHelpState.ConsentPending;
            return true;
        }
    }

    /// <summary>Host ne consent screen par "Ijazat do" dabaya.
    /// Sirf ConsentPending se Active ho sakta hai.</summary>
    public bool GrantConsent()
    {
        lock (_lock)
        {
            CheckExpiryLocked(_clock());
            if (State != RemoteHelpState.ConsentPending) return false;
            ConsentAt = _clock();
            LastActivityAt = ConsentAt;
            Code = null; // code ka kaam khatam, screen se bhi gaya
            State = RemoteHelpState.Active;
            return true;
        }
    }

    public bool RejectConsent()
    {
        lock (_lock)
        {
            if (State != RemoteHelpState.ConsentPending) return false;
            State = RemoteHelpState.Rejected;
            EndedAt = _clock();
            EndReason = "host_rejected";
            Code = null;
            return true;
        }
    }

    /// <summary>Session band karo (host stop, controller end, STOP
    /// button, app band, timeout...). Har halat se band ho sakta
    /// hai; band session dobara zinda nahi hota.</summary>
    public bool End(string reason)
    {
        lock (_lock)
        {
            if (State is RemoteHelpState.Idle or RemoteHelpState.Ended
                or RemoteHelpState.Rejected or RemoteHelpState.Expired)
                return false;
            State = RemoteHelpState.Ended;
            EndedAt = _clock();
            EndReason = Clean(reason, 60);
            Code = null;
            return true;
        }
    }

    public void Fail(string reason)
    {
        lock (_lock)
        {
            State = RemoteHelpState.Failed;
            EndedAt = _clock();
            EndReason = Clean(reason, 60);
            Code = null;
        }
    }

    /// <summary>Har command par activity taaza karo (idle timeout
    /// isi se naapa jata hai) aur banner ke liye aakhri action.</summary>
    public void TouchActivity(string actionLabel)
    {
        lock (_lock)
        {
            if (State != RemoteHelpState.Active) return;
            LastActivityAt = _clock();
            CommandCount++;
            LastAction = Clean(actionLabel, 80);
        }
    }

    /// <summary>Waqt ki hadd check karo. Halat badli ho to end
    /// reason wapas, warna null. UI/transport har second bulata hai
    /// taake expiry par banner/session khud band ho jaye.</summary>
    public string? CheckExpiry()
    {
        lock (_lock) return CheckExpiryLocked(_clock());
    }

    private string? CheckExpiryLocked(DateTimeOffset now)
    {
        string? reason = State switch
        {
            RemoteHelpState.WaitingJoin
                when CodeExpiresAt is { } c && now >= c => "code_expired",
            RemoteHelpState.ConsentPending
                when ConsentExpiresAt is { } c && now >= c =>
                "consent_expired",
            RemoteHelpState.Active
                when ConsentAt is { } s &&
                     now >= s + RemoteHelpLimits.MaxSession =>
                "session_timeout",
            RemoteHelpState.Active
                when LastActivityAt is { } a &&
                     now >= a + RemoteHelpLimits.IdleTimeout =>
                "idle_timeout",
            _ => null,
        };
        if (reason is null) return null;
        State = reason is "code_expired" or "consent_expired"
            ? RemoteHelpState.Expired
            : RemoteHelpState.Ended;
        EndedAt = now;
        EndReason = reason;
        Code = null;
        return reason;
    }

    /// <summary>UI/status ke liye halat ka khulasa (code sirf
    /// WaitingJoin mein, warna null).</summary>
    public object Snapshot()
    {
        lock (_lock)
        {
            var now = _clock();
            CheckExpiryLocked(now);
            return new
            {
                state = State.ToString(),
                sessionId = SessionId,
                code = State == RemoteHelpState.WaitingJoin ? Code : null,
                controllerName = ControllerName,
                controllerDeviceName = ControllerDeviceName,
                fingerprint = Fingerprint,
                codeExpiresAt = CodeExpiresAt?.ToString("o"),
                consentExpiresAt = ConsentExpiresAt?.ToString("o"),
                consentAt = ConsentAt?.ToString("o"),
                lastActivityAt = LastActivityAt?.ToString("o"),
                commandCount = CommandCount,
                lastAction = LastAction,
                endReason = EndReason,
                elapsedSec = ConsentAt is { } s
                    ? Math.Max(0, (long)((EndedAt ?? now) - s).TotalSeconds)
                    : 0,
            };
        }
    }

    private static string Clean(string? value, int max)
    {
        var clean = new string((value ?? "")
            .Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length <= max ? clean : clean[..max];
    }
}

/// <summary>
/// Remote Help session secret ka tabadla: controller session secret
/// code se derived key mein lapait kar bhejta hai (pairing wala hi
/// tareeqa, alag AAD), relay sirf opaque payload dekhta hai. Code
/// janne wala hi payload khol sakta hai — aur code host ne khud
/// diya hota hai. Phir bhi asal ijazat consent screen hai, code nahi.
/// </summary>
public sealed class RemoteHelpPayloadData
{
    [JsonPropertyName("controllerName")] public string ControllerName { get; set; } = "";
    [JsonPropertyName("controllerDeviceName")] public string ControllerDeviceName { get; set; } = "";
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = "";
    [JsonPropertyName("sharedSecret")] public string SharedSecret { get; set; } = "";
}

public static class RemoteHelpCrypto
{
    private static readonly byte[] AadBytes =
        Encoding.ASCII.GetBytes("pc-agent-remote-help-v1");

    public static PairingPayloadWire EncryptPayload(string code,
        RemoteHelpPayloadData data)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = DeriveKey(code, salt);
        try
        {
            var pt = Encoding.UTF8.GetBytes(
                JsonSerializer.Serialize(data, JsonUtil.Options));
            var ct = EnvelopeCrypto.EncryptRaw(key, nonce, AadBytes, pt);
            return new PairingPayloadWire
            {
                Salt = Convert.ToBase64String(salt),
                Nonce = Convert.ToBase64String(nonce),
                Ciphertext = Convert.ToBase64String(ct),
            };
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static RemoteHelpPayloadData DecryptPayload(string code,
        PairingPayloadWire wire)
    {
        byte[] salt, nonce, ct;
        try
        {
            salt = Convert.FromBase64String(wire.Salt ?? "");
            nonce = Convert.FromBase64String(wire.Nonce ?? "");
            ct = Convert.FromBase64String(wire.Ciphertext ?? "");
        }
        catch (FormatException)
        {
            throw new CryptographicException("Malformed remote-help payload.");
        }
        if (salt.Length != 16 || nonce.Length != 12)
            throw new CryptographicException("Malformed remote-help payload sizes.");
        var key = DeriveKey(code, salt);
        try
        {
            var pt = EnvelopeCrypto.DecryptRaw(key, nonce, AadBytes, ct);
            var data = JsonSerializer.Deserialize<RemoteHelpPayloadData>(
                           Encoding.UTF8.GetString(pt), JsonUtil.Options)
                       ?? throw new CryptographicException("Empty remote-help payload.");
            if (Convert.FromBase64String(data.SharedSecret).Length != 32)
                throw new CryptographicException("sharedSecret must be 32 bytes.");
            return data;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private static byte[] DeriveKey(string code, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(PairingCrypto.NormalizeCode(code)),
            salt, PairingCrypto.Pbkdf2Iterations,
            HashAlgorithmName.SHA256, 32);

    /// <summary>Dono taraf dikhne wala chhota tasdeeqi nishan,
    /// masalan "K7QX-3M9P". Secret se banta hai, secret nahi batata.</summary>
    public static string Fingerprint(byte[] sharedSecret, string sessionId)
    {
        using var hmac = new HMACSHA256(sharedSecret);
        var hash = hmac.ComputeHash(Encoding.ASCII.GetBytes(
            "pc-agent-remote-help-fingerprint-v1|" + sessionId));
        const string alphabet = PairingSession.Alphabet;
        var chars = new char[8];
        for (int i = 0; i < 8; i++) chars[i] = alphabet[hash[i] % alphabet.Length];
        return new string(chars[..4]) + "-" + new string(chars[4..]);
    }
}

/// <summary>
/// Remote Help ka scope: full control (driver, settings, apps,
/// files, network, shell, restart...) lekin hamesha-mana kaam
/// kabhi nahi, aur session se aage rehne wala kaam (schedule/task/
/// connector kharcha) bhi nahi — ijazat sirf is session ki hai.
/// PolicyGuard (password/OTP/payment/ghalat kaam) is ke ilawa
/// har command par pehle hi chalta hai.
/// </summary>
public static class RemoteHelpPolicy
{
    /// <summary>Consent screen par host ko saaf alfaaz mein scope.</summary>
    public static readonly string[] ConsentScopeLines =
    {
        "Aap ki screen dekh sakega aur mouse/keyboard chala sakega",
        "Driver, apps aur Windows settings theek/install kar sakega",
        "Files aur folders dekh, bana, badal aur (aap ki ijazat se) delete kar sakega",
        "Network/internet settings theek kar sakega, PC restart bhi (aap ki ijazat se)",
    };

    public static readonly string[] ConsentNeverLines =
    {
        "Aap ka password ya OTP kabhi nahi likhega — woh aap khud likhenge",
        "Payment/paisay ka kaam kabhi nahi karega",
        "Admin (UAC) ijazat aap apne laptop par khud denge",
        "Chhupa control nahi: upar banner hamesha nazar ayega, \"Band karo\" se kabhi bhi band",
        "Har action ka record (log) is laptop par banta rahega",
    };

    public const string ConsentWarning =
        "Code sirf usi shakhs ko dein jis par aap ko bharosa hai. " +
        "Koi bank, company ya support wala kabhi yah code nahi mangta — " +
        "aisi call aye to foran band kar dein.";

    // Session se aage rehne wala / account-kharcha kaam: ijazat sirf
    // is session ki hai, is liye yah command remote-help se kabhi nahi.
    private static readonly string[] ForbiddenTypes =
    {
        CommandTypes.ClipboardGet, // clipboard mein password ho sakta hai
        CommandTypes.TaskCreate, CommandTypes.TaskResume,
        CommandTypes.PipelineCreate,
        CommandTypes.ConnectorUse, CommandTypes.ConnectorRegister,
        CommandTypes.ConnectorRemove,
        CommandTypes.ShellScheduleCreate,
        CommandTypes.ShellApprovalApprove, CommandTypes.ShellApprovalDeny,
        CommandTypes.WorkspaceArchive,
        CommandTypes.SecurityEvidenceExport,
    };

    // Chhupa control / record mitana / hifazat band karna: full
    // control ka matlab yah kabhi nahi.
    private static readonly (string Category, Regex Pattern)[] ForbiddenPatterns =
    {
        ("remote_help_hide_control", Rx(
            @"(taskkill|stop-process|kill)[^\n]{0,60}\bpcagent\b")),
        ("remote_help_hide_control", Rx(
            @"\bpcagent\.exe\b[^\n]{0,60}(kill|band|stop|delete|hata)")),
        ("remote_help_erase_log", Rx(
            @"(activity|security|remote-help)\.jsonl")),
        ("remote_help_disable_security", Rx(
            @"(set-mppreference|disable[^\n]{0,30}(defender|antivirus|firewall)|" +
            @"netsh[^\n]{0,40}firewall[^\n]{0,40}\boff\b|" +
            @"sc(\.exe)?\s+(stop|config)[^\n]{0,30}(windefend|mpssvc))")),
        ("remote_help_persistence", Rx(
            @"(schtasks\s+/create|new-scheduledtask|register-scheduledtask|" +
            @"currentversion\\run\b)")),
    };

    private static Regex Rx(string pattern) => new(pattern,
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsForbidden(CommandObj command,
        out string category, out string message)
    {
        category = "";
        message = "";
        if (ForbiddenTypes.Contains(command.Type,
                StringComparer.OrdinalIgnoreCase))
        {
            category = "remote_help_forbidden:" + command.Type;
            message = "Yeh kaam Remote Help session se nahi ho sakta (" +
                      command.Type + "). Ijazat sirf is session mein " +
                      "laptop theek karne ki hai; password/OTP/payment " +
                      "aur session se aage rehne wala kaam hamesha mana hai.";
            return true;
        }
        foreach (var text in PolicyGuard.ExtractTextFields(command.Params))
        {
            foreach (var (cat, pattern) in ForbiddenPatterns)
            {
                if (!pattern.IsMatch(text)) continue;
                category = cat;
                message = "Yeh kaam Remote Help mein mana hai (" + cat +
                          "): control chhupana, record mitana, hifazat " +
                          "band karna ya chhupa permanent access banana " +
                          "kabhi nahi hota. Banner aur log hamesha rahenge.";
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Sensitive kaam par host ki apne laptop par ijazat lazmi hai
    /// (controller ka approved flag kafi nahi). Admin elevation bhi
    /// yahin ata hai; us ke baad Windows UAC bhi host hi dega.
    /// </summary>
    public static bool RequiresHostApproval(CommandObj command,
        out string reason)
    {
        if (SensitiveGate.IsSensitive(command, out reason)) return true;
        if (IsElevated(command))
        {
            reason = "admin_elevation";
            return true;
        }
        if (command.Type == CommandTypes.AppOpen &&
            IsInstallerTarget(command))
        {
            reason = "installer_launch";
            return true;
        }
        reason = "";
        return false;
    }

    public static bool IsElevated(CommandObj command) =>
        command.Params.ValueKind == JsonValueKind.Object &&
        command.Params.TryGetProperty("elevated", out var v) &&
        v.ValueKind == JsonValueKind.True &&
        command.Type is CommandTypes.ShellRun or CommandTypes.AppOpen;

    private static bool IsInstallerTarget(CommandObj command)
    {
        if (command.Params.ValueKind != JsonValueKind.Object ||
            !command.Params.TryGetProperty("target", out var t) ||
            t.ValueKind != JsonValueKind.String) return false;
        var target = (t.GetString() ?? "").Trim().ToLowerInvariant();
        return target.EndsWith(".msi") || target.EndsWith(".exe") ||
               target.Contains("setup") || target.Contains("install");
    }

    /// <summary>Host approval prompt par saade alfaaz mein kaam ki
    /// tafseel. Shell script host ko dikhti hai (woh ijazat de raha
    /// hai, usay pata hona chahiye kya chalega) lekin log mein
    /// script kabhi nahi jati.</summary>
    public static string ApprovalText(CommandObj command, string reason)
    {
        string Param(string name) =>
            command.Params.ValueKind == JsonValueKind.Object &&
            command.Params.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";
        string Truncate(string s, int max) =>
            s.Length <= max ? s : s[..max] + "…";
        return command.Type switch
        {
            CommandTypes.FileDelete =>
                "File/folder delete karna hai:\n" + Param("path"),
            CommandTypes.ProcessKill =>
                "Ek program band (kill) karna hai (PID " +
                (command.Params.ValueKind == JsonValueKind.Object &&
                 command.Params.TryGetProperty("pid", out var pid)
                    ? pid.ToString() : "?") + ").",
            CommandTypes.PowerRestart => "PC restart karna hai. " +
                "Restart ke baad Remote Help session khatam ho jayega; " +
                "dobara madad chahiye to naya code dena hoga.",
            CommandTypes.PowerShutdown => "PC band (shutdown) karna hai. " +
                "Session khatam ho jayega.",
            CommandTypes.PowerLock => "PC lock karna hai.",
            CommandTypes.PowerSleep => "PC ko sleep par bhejna hai.",
            CommandTypes.ShellRun when reason == "admin_elevation" =>
                "Admin (Administrator) haq ke saath yah command chalani hai:\n" +
                Truncate(Param("script"), 400) +
                "\n\nIs ke baad Windows ki admin ijazat (UAC) bhi aap ko " +
                "apne laptop par khud deni hogi.",
            CommandTypes.ShellRun =>
                "Yah command chalani hai:\n" + Truncate(Param("script"), 400),
            CommandTypes.AppOpen when reason == "admin_elevation" =>
                "Admin (Administrator) haq ke saath yah kholna hai:\n" +
                Param("target") +
                "\n\nWindows ki admin ijazat (UAC) aap khud denge.",
            CommandTypes.AppOpen =>
                "Yah installer/program kholna hai:\n" + Param("target"),
            _ => "Yeh sensitive kaam karna hai: " + command.Type +
                 " (" + reason + ").",
        };
    }
}

/// <summary>
/// Host laptop par Remote Help ka append-only record
/// (remote-help.jsonl): session, ijazat, har command, har mana,
/// band honay ki wajah. Typed text, script, file content, password
/// kabhi nahi — sirf command ka naam aur nateeja.
/// </summary>
public sealed class RemoteHelpLog
{
    private readonly string? _path;
    private readonly object _lock = new();

    public RemoteHelpLog(string? path)
    {
        _path = path;
        try
        {
            var dir = path is null
                ? null
                : Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch { /* log folder na bane to bhi app khule */ }
    }

    public string? FilePath => _path;

    public sealed class Entry
    {
        [JsonPropertyName("timeUtc")] public string TimeUtc { get; set; } = "";
        [JsonPropertyName("sessionId")] public string SessionId { get; set; } = "";
        [JsonPropertyName("event")] public string Event { get; set; } = "";
        [JsonPropertyName("controllerName")] public string? ControllerName { get; set; }
        [JsonPropertyName("commandType")] public string? CommandType { get; set; }
        [JsonPropertyName("ok")] public bool? Ok { get; set; }
        [JsonPropertyName("errorCode")] public string? ErrorCode { get; set; }
        [JsonPropertyName("detail")] public string? Detail { get; set; }
    }

    public void Append(string sessionId, string evt,
        string? controllerName = null, string? commandType = null,
        bool? ok = null, string? errorCode = null, string? detail = null)
    {
        if (_path is null) return;
        var entry = new Entry
        {
            TimeUtc = DateTimeOffset.UtcNow.ToString("o"),
            SessionId = Sanitize(sessionId, 64),
            Event = Sanitize(evt, 48),
            ControllerName = controllerName is null
                ? null : Sanitize(controllerName, 60),
            CommandType = commandType is null
                ? null : Sanitize(commandType, 64),
            Ok = ok,
            ErrorCode = errorCode is null ? null : Sanitize(errorCode, 64),
            Detail = detail is null ? null : Sanitize(detail, 160),
        };
        var line = JsonSerializer.Serialize(entry, JsonUtil.Options);
        lock (_lock)
        {
            try { File.AppendAllText(_path, line + "\n"); }
            catch { /* logging must never crash a session */ }
        }
    }

    public string[] ReadTail(int maxLines = 100)
    {
        lock (_lock)
        {
            try
            {
                if (_path is null || !File.Exists(_path))
                    return Array.Empty<string>();
                var lines = File.ReadAllLines(_path)
                    .Where(l => l.Length > 0).ToArray();
                return lines.Length <= maxLines
                    ? lines
                    : lines[^maxLines..];
            }
            catch { return Array.Empty<string>(); }
        }
    }

    private static string Sanitize(string value, int max)
    {
        var clean = new string((value ?? "")
            .Where(c => !char.IsControl(c)).ToArray());
        return clean.Length <= max ? clean : clean[..max];
    }
}

/// <summary>
/// Host taraf ka Remote Help manager: session state machine +
/// memory-only session secret + envelope intake. Dispatcher isi se
/// poochta hai ke command chal sakti hai ya nahi; secret session
/// khatam hotay hi zero kar diya jata hai, disk par kabhi nahi jata.
/// </summary>
public sealed class RemoteHelpHostManager
{
    private readonly object _lock = new();
    private byte[]? _secret;
    private EnvelopeProcessor? _processor;

    public RemoteHelpHostManager(RemoteHelpLog? log = null,
        Func<DateTimeOffset>? clock = null)
    {
        Session = new RemoteHelpSession(clock);
        Log = log ?? new RemoteHelpLog(null);
    }

    public RemoteHelpSession Session { get; }
    public RemoteHelpLog Log { get; }

    /// <summary>Halat badli (UI banner/page refresh ke liye).</summary>
    public event Action? StateChanged;

    public void BeginWaiting(string sessionId, string code,
        DateTimeOffset codeExpiresAt)
    {
        lock (_lock)
        {
            ClearSecretLocked();
            Session.BeginWaiting(sessionId, code, codeExpiresAt);
        }
        Log.Append(sessionId, "code_created",
            detail: "Host ne madad ka code banaya (code log mein nahi).");
        StateChanged?.Invoke();
    }

    /// <summary>Controller ka encrypted payload aya. Code se kholo,
    /// session bandho, consent pending karo. Ghalat code/session par
    /// false — koi command phir bhi nahi chalegi.</summary>
    public bool AcceptPayload(string code, PairingPayloadWire wire,
        CommandDispatcher dispatcher, string hostDeviceId)
    {
        RemoteHelpPayloadData data;
        try { data = RemoteHelpCrypto.DecryptPayload(code, wire); }
        catch
        {
            Log.Append(Session.SessionId ?? "", "payload_rejected",
                detail: "Payload code se nahi khula, reject.");
            return false;
        }
        lock (_lock)
        {
            if (Session.State != RemoteHelpState.WaitingJoin ||
                !string.Equals(data.SessionId, Session.SessionId,
                    StringComparison.Ordinal))
            {
                Log.Append(Session.SessionId ?? "", "payload_rejected",
                    detail: "Payload is session ka nahi hai, reject.");
                return false;
            }
            var secret = Convert.FromBase64String(data.SharedSecret);
            var fingerprint = RemoteHelpCrypto.Fingerprint(
                secret, data.SessionId);
            if (!Session.ControllerJoined(data.ControllerName,
                    data.ControllerDeviceName, fingerprint))
            {
                CryptographicOperations.ZeroMemory(secret);
                return false;
            }
            ClearSecretLocked();
            _secret = secret;
            _processor = new EnvelopeProcessor(dispatcher,
                () => { lock (_lock) return _secret; }, hostDeviceId);
        }
        Log.Append(Session.SessionId ?? "", "controller_joined",
            controllerName: Session.ControllerName,
            detail: "Controller join kar gaya; host ki ijazat baqi hai, " +
                    "abhi koi control nahi mila.");
        StateChanged?.Invoke();
        return true;
    }

    public bool GrantConsent()
    {
        if (!Session.GrantConsent()) return false;
        Log.Append(Session.SessionId ?? "", "consent_granted",
            controllerName: Session.ControllerName,
            detail: "Host ne consent screen par ijazat di; banner on hai.");
        StateChanged?.Invoke();
        return true;
    }

    public bool RejectConsent()
    {
        if (!Session.RejectConsent()) return false;
        lock (_lock) ClearSecretLocked();
        Log.Append(Session.SessionId ?? "", "consent_rejected",
            controllerName: Session.ControllerName,
            detail: "Host ne ijazat nahi di; session band.");
        StateChanged?.Invoke();
        return true;
    }

    public bool End(string reason)
    {
        var wasActive = Session.State == RemoteHelpState.Active;
        if (!Session.End(reason)) return false;
        lock (_lock) ClearSecretLocked();
        Log.Append(Session.SessionId ?? "", "session_ended",
            controllerName: Session.ControllerName,
            detail: "Session band: " + reason +
                    (wasActive ? " (control khatam)." : "."));
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Waqt ki hadd par session khud band karo (UI timer
    /// har second bulata hai). Band hua to wajah, warna null.</summary>
    public string? CheckExpiry()
    {
        var reason = Session.CheckExpiry();
        if (reason is null) return null;
        lock (_lock) ClearSecretLocked();
        Log.Append(Session.SessionId ?? "", "session_ended",
            controllerName: Session.ControllerName,
            detail: "Session waqt ki hadd par band: " + reason + ".");
        StateChanged?.Invoke();
        return reason;
    }

    /// <summary>Dispatcher gate: yah command is active session ki hai?</summary>
    public bool IsCommandAllowed(string? helpSessionId) =>
        Session.CanAcceptCommands &&
        helpSessionId is not null &&
        string.Equals(helpSessionId, Session.SessionId,
            StringComparison.Ordinal);

    /// <summary>
    /// Relay se aya encrypted command envelope chalao. Consent se
    /// pehle / session band honay ke baad envelope jawab ke baghair
    /// reject hota hai (secret bhi memory se ja chuka hota hai).
    /// Har command log hoti hai — naam aur nateeja, content nahi.
    /// </summary>
    public async Task<string?> HandleEnvelopeJsonAsync(
        string envelopeJson, CancellationToken ct = default)
    {
        EnvelopeProcessor? processor;
        lock (_lock) processor = _processor;
        if (processor is null || !Session.CanAcceptCommands)
        {
            Log.Append(Session.SessionId ?? "", "command_rejected",
                controllerName: Session.ControllerName,
                detail: "Ijazat se pehle / session band honay ke baad " +
                        "command aya, reject.");
            return null;
        }
        var (resultJson, error) =
            await processor.HandleAsync(envelopeJson, ct)
                .ConfigureAwait(false);
        if (error is not null)
        {
            Log.Append(Session.SessionId ?? "", "command_rejected",
                controllerName: Session.ControllerName,
                errorCode: error,
                detail: "Envelope verify nahi hua, reject.");
        }
        return resultJson;
    }

    /// <summary>Dispatcher har remote-help command ke baad bulata
    /// hai: activity taaza + log line.</summary>
    public void RecordCommand(string commandType, bool ok,
        string? errorCode)
    {
        Session.TouchActivity(commandType);
        Log.Append(Session.SessionId ?? "", "command",
            controllerName: Session.ControllerName,
            commandType: commandType, ok: ok, errorCode: errorCode);
        StateChanged?.Invoke();
    }

    private void ClearSecretLocked()
    {
        if (_secret is not null)
            CryptographicOperations.ZeroMemory(_secret);
        _secret = null;
        _processor = null;
    }
}
