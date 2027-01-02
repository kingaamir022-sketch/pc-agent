using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// Command origin (user rules 2026-12-24, login update):
/// - chat: normal + sensitive work, but only inside a Gmail+password
///   login session (password entered ONLY in this app, never in chat).
/// - voice: normal work only, and only inside the same login session.
///   Security/sensitive work is refused on voice even with the approval
///   flag (a voice can be imitated).
/// - local: generated inside this app's own UI (physical access). A remote
///   envelope claiming "local" is always rejected. Local quick actions
///   also need the login session (health/status excepted).
/// Origin travels inside the encrypted command AND in the envelope MAC/AAD,
/// so neither the relay nor the device side can flip chat&lt;-&gt;voice
/// without breaking authentication.
/// </summary>
public enum CommandOrigin { Chat, Voice, Local, RemoteHelp }

public static class CommandOrigins
{
    public const string Chat = "chat";
    public const string Voice = "voice";
    public const string Local = "local";
    /// <summary>Remote Help session (host ki consent screen wali
    /// ijazat ke baad hi; dispatcher session bandha check karta hai).</summary>
    public const string RemoteHelp = "remote-help";

    /// <summary>Only exact "chat"/"local"/"remote-help" are trusted;
    /// anything else (incl. missing, from an old controller) is
    /// treated as voice = most restrictive for security/sensitive
    /// work. Remote-help naam likh dena kafi nahi: dispatcher active
    /// consent session + helpSessionId bhi check karta hai.</summary>
    public static CommandOrigin Parse(string? origin) =>
        string.Equals(origin, Chat, StringComparison.OrdinalIgnoreCase)
            ? CommandOrigin.Chat
            : string.Equals(origin, Local, StringComparison.OrdinalIgnoreCase)
                ? CommandOrigin.Local
                : string.Equals(origin, RemoteHelp,
                      StringComparison.OrdinalIgnoreCase)
                    ? CommandOrigin.RemoteHelp
                    : CommandOrigin.Voice;

    public static string Name(CommandOrigin origin) => origin switch
    {
        CommandOrigin.Chat => Chat,
        CommandOrigin.Local => Local,
        CommandOrigin.RemoteHelp => RemoteHelp,
        _ => Voice,
    };
}

/// <summary>
/// Voice gate + local-only guard (defense in depth; controller mirrors it,
/// agent enforces it server-side and never trusts the controller alone).
/// </summary>
public static class OriginGate
{
    private static readonly string[] LocalOnlyPrefixes =
        { "settings.", "pairing.", "session.", "login.", "health.settings", "shell.memorySet", "shell.proactiveConfigure", "care.backupConfigure",
          // Permission center: ijazat badalna sirf app ke Ijazat page
          // se; permission.status (halat dekhna) remote ho sakta hai.
          "permission.set",
          // Connectors: connect/disconnect tasdeeq sirf app se
          // (login user khud browser mein; remote se jhooti halat
          // nahi ban sakti). Catalog/choose/test remote ho sakte hain.
          "connector.connect", "connector.disconnect",
          // Channel add/edit/delete/select bhi sirf app se:
          // channel naam user khud likhta/chunta hai, remote se
          // galat channel nahi ban sakta. channel.list remote.
          "channel.create", "channel.rename", "channel.delete",
          "channel.select",
          // v0.13.0 CPU/GPU pasand + CapCut GPU preference sirf
          // app se (system setting hai, user khud dabaye);
          // gpu.status halat dekhna remote ho sakta hai.
          "gpu.setMode", "gpu.applyCapCut" };

    /// <summary>OTP material must never arrive in command params/chat
    /// either (kept from the OTP era as a secret-material refusal).</summary>
    private static readonly string[] OtpParamKeys =
        { "otp", "otpCode", "verificationCode", "otpEmail", "emailOtp" };

    /// <summary>Secret material must never arrive in command params/chat:
    /// the login password is typed only in this app's login screen, API
    /// keys go through secure entry on the PC, account passwords stay in
    /// the user's own browser profile.</summary>
    private static readonly string[] SecretParamKeys =
        { "password", "apiKey", "api_key", "secret", "token", "accessToken",
          "refreshToken", "privateKey", "credential", "credentials" };

    /// <summary>
    /// Commands that may only ever happen locally in the app UI: pairing,
    /// settings and Gmail login setup/login itself. Also rejects
    /// password/OTP material arriving inside remote command params — a
    /// password must never travel through chat/controller text.
    /// Returns an error code, or null when the command is not local-only.
    /// </summary>
    public static string? LocalOnlyViolation(CommandObj command, out string message)
    {
        message = "";
        var type = command.Type ?? "";
        foreach (var prefix in LocalOnlyPrefixes)
        {
            if (type.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                message = "Yeh kaam sirf PC par app ke andar se ho sakta hai " +
                          "(pairing/settings/Gmail login/ijazat badalna remote command se nahi hota). " +
                          "This is local-only and cannot be done by remote command.";
                return ErrorCodes.LocalOnly;
            }
        }
        if (command.Params.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in command.Params.EnumerateObject())
            {
                foreach (var key in OtpParamKeys)
                {
                    if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase))
                    {
                        message = "Password/OTP chat/command mein kabhi nahi bhejna. " +
                                  "Login sirf PC par app mein Gmail+password se hoga. " +
                                  "Never send a password or OTP in chat or in a command; " +
                                  "log in only in the app.";
                        return ErrorCodes.LocalOnly;
                    }
                }
                foreach (var key in SecretParamKeys)
                {
                    if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase))
                    {
                        message = "Password/API key chat/command mein kabhi nahi bhejna. " +
                                  "Login password sirf PC par app ki login screen mein " +
                                  "likhein, API key sirf PC par secure entry se dalegi. " +
                                  "Registry mein sirf label/platform/masked account save " +
                                  "hota hai. Never send passwords or API keys in chat " +
                                  "or commands.";
                        return ErrorCodes.LocalOnly;
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Voice-origin refusal check. Returns a category, or null when voice
    /// may do this (normal) work. Sensitive-gated actions, every security.*
    /// command and pairing/settings/login changes are refused on voice
    /// even when approved=true. Policy-refused categories are refused for
    /// every origin by PolicyGuard before this runs.
    /// </summary>
    public static string? VoiceRefusalCategory(CommandObj command)
    {
        var type = command.Type ?? "";
        if (type.StartsWith("security.", StringComparison.OrdinalIgnoreCase))
            return "voice_security";
        // Health: voice may ASK status, but can never cancel/confirm a
        // security shutdown or change health settings (voice rule).
        if (type == CommandTypes.HealthAlertAck ||
            type == CommandTypes.HealthRepairApprove)
            return "voice_security:health.alertAck";
        // Care: voice halat pooch sakti hai (care.status/report), lekin
        // backup chalana/configure karna voice par nahi.
        if (type == CommandTypes.CareBackupRun ||
            type == CommandTypes.CareBackupConfigure)
            return "voice_security:care.backup";
        // Permission badalna voice par kabhi nahi (local-only bhi hai).
        if (type == CommandTypes.PermissionSet)
            return "voice_security:permission.set";
        // Connector changes/use (credits, external accounts) and workspace
        // archive are settings/spending work: chat + login only, never voice.
        if (type.StartsWith("connector.", StringComparison.OrdinalIgnoreCase) ||
            type.StartsWith("channel.", StringComparison.OrdinalIgnoreCase) ||
            type.StartsWith("voice.", StringComparison.OrdinalIgnoreCase))
            return "voice_connector";
        if (type is CommandTypes.ShellApprovalApprove or
            CommandTypes.ShellApprovalDeny)
            return "voice_security:shell.approval";
        if (type == CommandTypes.ShellScheduleCreate &&
            command.Params.ValueKind == JsonValueKind.Object &&
            ((command.Params.TryGetProperty("sensitive", out var sens) &&
              sens.ValueKind == JsonValueKind.True) ||
             (command.Params.TryGetProperty("commandType", out var ct) &&
              ct.ValueKind == JsonValueKind.String &&
              (ct.GetString() ?? "").StartsWith("security.",
                  StringComparison.OrdinalIgnoreCase))))
            return "voice_security:shell.scheduleCreate";
        if (type == CommandTypes.WorkspaceArchive ||
            type == CommandTypes.TaskCancel)
            return "voice_settings_pairing";
        foreach (var prefix in LocalOnlyPrefixes)
            if (type.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return "voice_settings_pairing";
        if (SensitiveGate.IsSensitive(command, out var reason))
            return "voice_sensitive:" + reason;
        return null;
    }

    public static string VoiceRefusalMessage(string category) =>
        "Voice command par security/sensitive kaam nahi hota (" + category + "). " +
        "Voice sirf aam kaam ke liye hai. Yeh kaam chat mein likh kar karein aur " +
        "app mein Gmail+password se login karein — password chat mein kabhi nahi. " +
        "(Voice commands cannot do security/sensitive work; use chat + " +
        "Gmail/password login in the app.)";
}

/// <summary>Email helpers: validation + masking (full address never logged).</summary>
public static class EmailUtil
{
    private static readonly Regex EmailRx = new(
        @"^[^@\s]{1,64}@[^@\s]+\.[^@\s]{2,}$", RegexOptions.Compiled);

    public static bool IsValid(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= 254 &&
        EmailRx.IsMatch(email.Trim());

    /// <summary>Login email must be a Gmail address (user rule: Gmail).</summary>
    public static bool IsGmail(string? email) =>
        IsValid(email) &&
        Normalize(email).EndsWith("@gmail.com", StringComparison.Ordinal);

    public static string Normalize(string? email) => (email ?? "").Trim().ToLowerInvariant();

    public static string Mask(string? email)
    {
        var e = Normalize(email);
        int at = e.IndexOf('@');
        if (at <= 0) return "";
        var local = e[..at];
        var shown = local.Length <= 2 ? local[..1] : local[..2];
        return shown + "***" + e[at..];
    }
}

/// <summary>
/// Time-boxed Gmail-login session state held by the agent. A login lasts
/// LoginService.SessionTtl (15h); it counts as "fresh" for the first
/// LoginService.FreshTtl (30 min) after the password was entered —
/// sensitive/resume/repair work needs a fresh login.
/// </summary>
public sealed class LoginSessionState
{
    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;

    public LoginSessionState(Func<DateTimeOffset>? clock = null) =>
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public string? SessionId { get; private set; }
    public DateTimeOffset? LoggedInAt { get; private set; }
    /// <summary>Alias of LoggedInAt (pre-login name, kept for callers).</summary>
    public DateTimeOffset? VerifiedAt => LoggedInAt;
    public DateTimeOffset? ExpiresAt { get; private set; }
    public DateTimeOffset? FreshUntil { get; private set; }
    public string MaskedEmail { get; private set; } = "";

    public bool IsLoggedIn(DateTimeOffset? now = null)
    {
        lock (_lock)
            return ExpiresAt is not null && (now ?? _clock()) < ExpiresAt.Value;
    }

    /// <summary>Alias of IsLoggedIn (pre-login name, kept for callers).</summary>
    public bool IsVerified(DateTimeOffset? now = null) => IsLoggedIn(now);

    /// <summary>Sensitive/resume/repair work needs a fresh login
    /// (password entered within the last 30 minutes).</summary>
    public bool IsFresh(DateTimeOffset? now = null)
    {
        lock (_lock)
            return FreshUntil is not null && (now ?? _clock()) < FreshUntil.Value &&
                   IsLoggedIn(now);
    }

    /// <summary>v0.11.0 sliding renewal: asal kaam (authenticated
    /// command) par normal session now+15h tak barh jata hai,
    /// taake roz login na pare. Fresh (sensitive 30min) kabhi
    /// nahi barhta. Absolute hadd loggedInAt+7 din — us ke baad
    /// password lazmi. Sirf tab barhao jab kam az kam 1 ghanta
    /// faida ho (disk par bar bar likhna nahi).</summary>
    public event Action<DateTimeOffset>? Renewed;
    public bool TouchActivity(DateTimeOffset? now = null)
    {
        DateTimeOffset? newExpiry = null;
        lock (_lock)
        {
            var at = now ?? _clock();
            if (ExpiresAt is null || LoggedInAt is null ||
                at >= ExpiresAt.Value) return false;
            var cap = LoggedInAt.Value + TimeSpan.FromDays(7);
            var candidate = at + LoginService.SessionTtl;
            if (candidate > cap) candidate = cap;
            if (candidate <= ExpiresAt.Value +
                    TimeSpan.FromHours(1)) return false;
            ExpiresAt = candidate;
            newExpiry = candidate;
        }
        try { Renewed?.Invoke(newExpiry.Value); } catch { }
        return true;
    }

    public void MarkLoggedIn(string sessionId, DateTimeOffset loggedInAt,
        DateTimeOffset expiresAt, DateTimeOffset freshUntil, string maskedEmail)
    {
        lock (_lock)
        {
            SessionId = sessionId;
            LoggedInAt = loggedInAt;
            ExpiresAt = expiresAt;
            FreshUntil = freshUntil;
            MaskedEmail = maskedEmail ?? "";
        }
    }

    /// <summary>Alias of MarkLoggedIn (pre-login name, kept for callers).</summary>
    public void MarkVerified(string sessionId, DateTimeOffset verifiedAt,
        DateTimeOffset expiresAt, DateTimeOffset freshUntil, string maskedEmail) =>
        MarkLoggedIn(sessionId, verifiedAt, expiresAt, freshUntil, maskedEmail);

    /// <summary>Session revoke par (STOP/logout) — LoginService
    /// mehfooz session bhi saaf karta hai taake restart par wapas
    /// na aye (v0.10.4).</summary>
    public event Action? Revoked;

    public void Revoke()
    {
        bool had;
        lock (_lock)
        {
            had = SessionId is not null || ExpiresAt is not null;
            SessionId = null;
            LoggedInAt = null;
            ExpiresAt = null;
            FreshUntil = null;
            MaskedEmail = "";
        }
        if (had) { try { Revoked?.Invoke(); } catch { } }
    }

    public object Snapshot()
    {
        lock (_lock)
        {
            var now = _clock();
            return new
            {
                loggedIn = IsLoggedIn(now),
                verified = IsLoggedIn(now),
                fresh = IsFresh(now),
                maskedEmail = MaskedEmail,
                loggedInAt = LoggedInAt?.ToString("o"),
                expiresAt = ExpiresAt?.ToString("o"),
                freshUntil = FreshUntil?.ToString("o"),
                remainingSec = ExpiresAt is null
                    ? 0
                    : Math.Max(0, (long)(ExpiresAt.Value - now).TotalSeconds),
            };
        }
    }
}

/// <summary>
/// Stored login credential: Gmail address + PBKDF2 salt/hash only.
/// The plain password is NEVER stored or logged anywhere. The host app
/// keeps this in a DPAPI-protected ProtectedJsonStore file.
/// </summary>
public sealed class LoginCredentialDocument
{
    [JsonPropertyName("email")] public string Email { get; set; } = "";
    [JsonPropertyName("saltB64")] public string SaltB64 { get; set; } = "";
    [JsonPropertyName("hashB64")] public string HashB64 { get; set; } = "";
    [JsonPropertyName("iterations")] public int Iterations { get; set; }
    [JsonPropertyName("createdAtUtc")] public string CreatedAtUtc { get; set; } = "";
    // v0.10.4: mehfooz session (wahi PC/user, DPAPI login.bin) —
    // update/restart par dobara login nahi mangna. Password/hash
    // nahi, sirf session waqt. Fresh waqt restart par khatam.
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = "";
    [JsonPropertyName("sessionLoggedInAtUtc")] public string SessionLoggedInAtUtc { get; set; } = "";
    [JsonPropertyName("sessionExpiresAtUtc")] public string SessionExpiresAtUtc { get; set; } = "";
    [JsonPropertyName("failedAttempts")] public int FailedAttempts { get; set; }
    [JsonPropertyName("lockoutUntilUtc")] public string LockoutUntilUtc { get; set; } = "";
}

public sealed record LoginResult(bool Ok, string? ErrorCode, string Message);

/// <summary>
/// Gmail+password login (replaces email OTP, user order 2026-12-24).
/// First run: SetupLocal (Gmail address + own password, PBKDF2-SHA256
/// &gt;=210k iterations, 16-byte random salt, only the hash is stored).
/// LoginLocal checks in constant time; 5 wrong tries lock login for
/// 5 minutes. Every method here is LOCAL app-UI only — there is no
/// remote login path, and the password never travels through chat,
/// commands, logs, or storage in plain form.
/// </summary>
public sealed class LoginService
{
    public static readonly TimeSpan SessionTtl = TimeSpan.FromHours(15);
    public static readonly TimeSpan FreshTtl = TimeSpan.FromMinutes(30);
    public const int Pbkdf2Iterations = 210_000;
    public const int SaltBytes = 16;
    public const int HashBytes = 32;
    public const int MinPasswordLength = 8;
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private readonly object _lock = new();
    private readonly ProtectedJsonStore<LoginCredentialDocument> _store;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string, string>? _logEvent; // never the password
    private int _failedAttempts;

    public LoginSessionState Session { get; }
    public DateTimeOffset? LockoutUntil { get; private set; }

    public LoginService(ProtectedJsonStore<LoginCredentialDocument> store,
        LoginSessionState? session = null, Func<DateTimeOffset>? clock = null,
        Action<string, string>? logEvent = null,
        bool emergencyStopped = false)
    {
        _store = store;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Session = session ?? new LoginSessionState(_clock);
        _logEvent = logEvent;
        Session.Revoked += ClearPersistedSession;
        Session.Renewed += PersistRenewedExpiry;
        RestorePersistedState();
        if (emergencyStopped)
        {
            // STOP restart/update ke baad bhi barqarar rehta hai
            // aur STOP dabane par login band ho jata hai — magar
            // mehfooz session restore ho kar login wapas aa jata
            // tha, yani STOP ON + login ON ek saath (relay ko bhi
            // loggedIn jata tha). Halat muwafiq rakho: startup par
            // STOP ho to session revoke + mehfooz session saaf,
            // Dobara ON ke baad password se login lazmi.
            bool had = Session.IsLoggedIn() ||
                Doc().SessionId.Length > 0;
            Session.Revoke();
            ClearPersistedSession();
            if (had)
                Log("login_session_revoked_stop",
                    "STOP mode ON tha, is liye mehfooz login session " +
                    "band kar diya gaya. Dobara ON karke app mein " +
                    "phir login karein.");
        }
    }

    // Session persist nakami khamosh nahi rahegi: pehle Save ka
    // false/exception nigal liya jata tha, user ko lagta tha
    // session mehfooz hai magar restart par login gayab, ya
    // STOP/logout ke baad purana session file mein reh kar
    // restart par wapas aa sakta tha. Ab har nakami log hoti
    // hai aur status (PersistStatusText) mein dikhti hai.
    private readonly HashSet<string> _persistFailed = new();
    private string _lastPersistLogWhat = "";
    private DateTimeOffset _lastPersistLogAt = DateTimeOffset.MinValue;

    /// <summary>Koi login persist (session/renewal/clear/lockout)
    /// nakam hua hai aur abhi tak theek nahi hua.</summary>
    public bool SessionPersistFailed => _persistFailed.Count > 0;

    /// <summary>UI status ke liye saadi line; khali = sab mehfooz.</summary>
    public string PersistStatusText => SessionPersistFailed
        ? "Login halat PC par mehfooz save nahi ho saki — app " +
          "band honay par dobara login lag sakta hai."
        : "";

    public event Action? PersistStatusChanged;

    private bool NotePersist(bool ok, string what, string failDetail)
    {
        bool wasFailed = SessionPersistFailed;
        // Koi bhi kamyab save poora document (session/lockout
        // sab) file mein likh deta hai, is liye purani nakami
        // ki warning bhi khatam.
        if (ok) _persistFailed.Clear();
        else
        {
            _persistFailed.Add(what);
            // Wahi nakami bar bar (Revoked + Logout dono clear
            // karte hain) log spam na bane: 1 minute throttle.
            var now = _clock();
            if (what != _lastPersistLogWhat ||
                now - _lastPersistLogAt >= TimeSpan.FromMinutes(1))
            {
                _lastPersistLogWhat = what;
                _lastPersistLogAt = now;
                Log("login_session_persist_failed", failDetail);
            }
        }
        if (wasFailed != SessionPersistFailed)
        {
            try { PersistStatusChanged?.Invoke(); } catch { }
        }
        return ok;
    }

    private bool _clearingSession;

    /// <summary>v0.10.4 jad fix: session sirf memory mein tha, har
    /// update/restart par login khatam ho jata tha. Ab DPAPI
    /// login.bin mein mehfooz session wapas aata hai agar waqt
    /// baqi ho aur Gmail wahi set wali ho. Fresh (sensitive)
    /// restart par NAHI milta — sensitive kaam par password
    /// dobara lazmi. Lockout bhi restart par barqarar.</summary>
    private void RestorePersistedState()
    {
        try
        {
            var doc = Doc();
            _failedAttempts = Math.Clamp(doc.FailedAttempts, 0,
                MaxFailedAttempts);
            if (DateTimeOffset.TryParse(doc.LockoutUntilUtc,
                    out var lockUntil) && lockUntil > _clock())
                LockoutUntil = lockUntil;
            if (!IsConfigured) return;
            var now = _clock();
            if (string.IsNullOrWhiteSpace(doc.SessionId) ||
                !DateTimeOffset.TryParse(doc.SessionLoggedInAtUtc,
                    out var loggedInAt) ||
                !DateTimeOffset.TryParse(doc.SessionExpiresAtUtc,
                    out var expiresAt))
                return;
            // Waqt ki hifazat: aage ki tareekh / 15 ghante se lamba
            // session kabhi qabool nahi.
            if (loggedInAt > now.AddMinutes(5) ||
                expiresAt <= now ||
                expiresAt > loggedInAt + TimeSpan.FromDays(7) +
                    TimeSpan.FromMinutes(5))
            {
                ClearPersistedSession();
                return;
            }
            // v0.10.8 migration (Aamir order 2026-12-30): purana
            // 8 ghante wala session agar abhi valid hai to expiry
            // loggedInAt+15h tak barha do, taake update ke baad
            // dobara login na karna pare. Expire ho chuka session
            // upar hi clear ho gaya, zinda nahi hota. Persisted
            // expiry bhi update hoti hai.
            var migratedExpiry = loggedInAt + SessionTtl;
            if (expiresAt < migratedExpiry)
            {
                expiresAt = migratedExpiry;
                doc.SessionExpiresAtUtc = expiresAt.ToString("o");
                NotePersist(_store.Save(doc), "renewal",
                    "Login session ki barhi hui expiry mehfooz save " +
                    "nahi ho saki; restart par purani expiry lagegi.");
            }
            Session.MarkLoggedIn(doc.SessionId, loggedInAt, expiresAt,
                now, EmailUtil.Mask(doc.Email)); // fresh = abhi khatam
            Log("login_session_restored",
                "Mehfooz login session wapas aa gaya: " +
                EmailUtil.Mask(doc.Email) +
                " (sensitive kaam par password dobara lagega).");
        }
        catch { /* kharab halat par login dobara, app khule */ }
    }

    private bool PersistSession(string sessionId, DateTimeOffset now)
    {
        var doc = Doc();
        doc.SessionId = sessionId;
        doc.SessionLoggedInAtUtc = now.ToString("o");
        doc.SessionExpiresAtUtc = (now + SessionTtl).ToString("o");
        doc.FailedAttempts = 0;
        doc.LockoutUntilUtc = "";
        return NotePersist(_store.Save(doc), "session",
            "Login ho gaya magar session PC par mehfooz save nahi " +
            "ho saka; app band honay par dobara login lagega.");
    }

    private void PersistRenewedExpiry(DateTimeOffset expiresAt)
    {
        var doc = Doc();
        if (doc.SessionId.Length == 0) return;
        doc.SessionExpiresAtUtc = expiresAt.ToString("o");
        NotePersist(_store.Save(doc), "renewal",
            "Login session ki barhi hui expiry mehfooz save nahi " +
            "ho saki; restart par purani expiry lagegi.");
    }

    private void ClearPersistedSession()
    {
        if (_clearingSession) return;
        _clearingSession = true;
        try
        {
            var doc = Doc();
            // Pehli clear nakam hui ho to cache mein fields khali
            // dikhte hain magar file mein purana session abhi bhi
            // hai — dobara koshish lazmi hai, warna STOP/logout
            // ke baad restart par session wapas aa sakta hai.
            if (doc.SessionId.Length == 0 &&
                doc.SessionExpiresAtUtc.Length == 0 &&
                !_persistFailed.Contains("clear"))
                return;
            doc.SessionId = "";
            doc.SessionLoggedInAtUtc = "";
            doc.SessionExpiresAtUtc = "";
            NotePersist(_store.Save(doc), "clear",
                "Mehfooz login session saaf save nahi ho saka; " +
                "restart par purana session wapas aa sakta hai, " +
                "STOP mode usay phir band kar dega.");
        }
        finally { _clearingSession = false; }
    }

    private void PersistFailures()
    {
        var doc = Doc();
        doc.FailedAttempts = _failedAttempts;
        doc.LockoutUntilUtc = LockoutUntil?.ToString("o") ?? "";
        NotePersist(_store.Save(doc), "lockout",
            "Login ki ghalat koshishon/lockout ki halat mehfooz " +
            "save nahi ho saki; restart par lockout khatam ho " +
            "sakta hai.");
    }

    /// <summary>Set ki hui Gmail (sirf is PC ki app UI ke liye,
    /// taake login box mein wahi Gmail pehle se likhi aye).</summary>
    public string ConfiguredEmail =>
        IsConfigured ? EmailUtil.Normalize(Doc().Email) : "";

    private static LoginResult SaveFailed() => new(false,
        "login_save_failed",
        "Login save nahi ho saka (PC ki hifazati save band hai). " +
        "App dobara khol kar phir try karein. " +
        "(Login could not be saved on this PC.)");

    private void Log(string evt, string detail)
    {
        try { _logEvent?.Invoke(evt, detail); } catch { /* never crash on log */ }
    }

    private LoginCredentialDocument Doc() => _store.Load();

    public bool IsConfigured
    {
        get
        {
            var doc = Doc();
            return EmailUtil.IsGmail(doc.Email) &&
                   !string.IsNullOrEmpty(doc.SaltB64) &&
                   !string.IsNullOrEmpty(doc.HashB64) &&
                   doc.Iterations > 0;
        }
    }

    public string MaskedEmail => EmailUtil.Mask(Doc().Email);

    private static byte[] Derive(string password, byte[] salt,
        int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(
            (password ?? "")[..Math.Min(256,
                (password ?? "").Length)],
            salt, Math.Clamp(iterations, 1, 1_000_000),
            HashAlgorithmName.SHA256, HashBytes);

    /// <summary>Session kholo; wapas: mehfooz save hua ya nahi.
    /// Save nakam ho to login phir bhi chalta hai magar message/
    /// status mein saaf warning aati hai (khamosh jhoot nahi).</summary>
    private bool OpenSession(string email, DateTimeOffset now)
    {
        var id = Guid.NewGuid().ToString();
        Session.MarkLoggedIn(id, now,
            now + SessionTtl, now + FreshTtl, EmailUtil.Mask(email));
        return PersistSession(id, now);
    }

    private static string PersistWarning(bool persisted) => persisted
        ? ""
        : " Magar session PC par mehfooz save nahi ho saka — " +
          "app band honay par dobara login lagega.";

    private LoginResult? LockoutRefusal(DateTimeOffset now)
    {
        if (LockoutUntil is null || now >= LockoutUntil.Value) return null;
        var baqi = LockoutUntil.Value - now;
        return new LoginResult(false, "login_locked_out",
            $"Login band hai — bohat zyada ghalat koshishen ho gayi " +
            $"theen. {(int)baqi.TotalMinutes}:{baqi.Seconds:00} minute " +
            "baad dobara try karein. Sahi password bhi abhi nahi " +
            "chalega.");
    }

    /// <summary>Count a wrong-password try; lock out at the limit.
    /// Returns the refusal to show.</summary>
    private LoginResult RegisterFailure(DateTimeOffset now, string evt,
        string wajah = "Password ghalat hai")
    {
        _failedAttempts++;
        if (_failedAttempts >= MaxFailedAttempts)
        {
            _failedAttempts = 0;
            LockoutUntil = now + LockoutDuration;
            PersistFailures();
            Log("login_locked_out",
                "5 ghalat koshishon par login 5 minute band kar diya gaya.");
            return new LoginResult(false, "login_locked_out",
                "Bohat zyada ghalat koshishen ho gayi. Login 5 minute ke " +
                "liye band hai, phir dobara try karein. " +
                "(Too many wrong tries; login locked for 5 minutes.)");
        }
        PersistFailures();
        Log(evt, "Login nahi hua (app mein): " + wajah);
        var left = MaxFailedAttempts - _failedAttempts;
        return new LoginResult(false, "login_wrong",
            $"{wajah}. Dobara check karke likhein " +
            $"({left} koshishen baqi, phir 5 minute band).");
    }

    private static LoginResult? ValidateNewPassword(string? password,
        string? confirm)
    {
        if (password is not null && password.Length > 256)
            return new LoginResult(false, "password_too_long",
                "Password bohat lamba hai, chhota rakhein.");
        if (password is null || password.Length < MinPasswordLength)
            return new LoginResult(false, "password_too_short",
                $"Password kam az kam {MinPasswordLength} haroof ka rakhein. " +
                $"(Password must be at least {MinPasswordLength} characters.)");
        if (!string.Equals(password, confirm, StringComparison.Ordinal))
            return new LoginResult(false, "password_mismatch",
                "Dono password ek jaisay nahi hain. Dobara likhein. " +
                "(The two passwords do not match.)");
        return null;
    }

    /// <summary>First-time setup, local app UI only. On success the user
    /// is logged in right away (fresh session).</summary>
    public LoginResult SetupLocal(string? email, string? password,
        string? confirm)
    {
        lock (_lock)
        {
            var now = _clock();
            if (IsConfigured)
                return new LoginResult(false, "login_already_configured",
                    "Login pehle se set hai. Apni Gmail aur password se login " +
                    "karein. Password bhool gaye hain to app se login reset " +
                    "karein. (Login is already set up.)");
            var normalized = EmailUtil.Normalize(email);
            if (!EmailUtil.IsGmail(normalized))
                return new LoginResult(false, "gmail_required",
                    "Sirf Gmail address chalega (@gmail.com wala). Apni sahi " +
                    "Gmail likhein. (Only a @gmail.com address is accepted.)");
            if (ValidateNewPassword(password, confirm) is { } invalid)
                return invalid;
            var salt = RandomNumberGenerator.GetBytes(SaltBytes);
            if (!_store.Save(new LoginCredentialDocument
            {
                Email = normalized,
                SaltB64 = Convert.ToBase64String(salt),
                HashB64 = Convert.ToBase64String(
                    Derive(password!, salt, Pbkdf2Iterations)),
                Iterations = Pbkdf2Iterations,
                CreatedAtUtc = now.ToString("o"),
            }))
                return SaveFailed();
            _failedAttempts = 0;
            LockoutUntil = null;
            var persisted = OpenSession(normalized, now);
            Log("login_setup",
                "Gmail login set ho gaya: " + EmailUtil.Mask(normalized));
            return new LoginResult(true, null,
                "Login set ho gaya ✔ Aap login ho gaye hain (15 ghante). " +
                "Password chat mein kabhi na likhein." +
                PersistWarning(persisted));
        }
    }

    /// <summary>Local app UI only. Constant-time password check.</summary>
    public LoginResult LoginLocal(string? email, string? password)
    {
        lock (_lock)
        {
            var now = _clock();
            if (!IsConfigured)
                return new LoginResult(false, "login_not_configured",
                    "Login abhi set nahi hai. Pehle app mein apni Gmail aur " +
                    "password set karein. (Login is not set up yet.)");
            if (LockoutRefusal(now) is { } locked) return locked;
            if (string.IsNullOrWhiteSpace(email))
                return new LoginResult(false, "login_email_empty",
                    "Gmail khali hai. Set ki hui Gmail likhein: " +
                    MaskedEmail);
            if (string.IsNullOrEmpty(password))
                return new LoginResult(false, "login_password_empty",
                    "Password khali hai. Apna password likhein " +
                    "(chat mein kabhi nahi, sirf is app mein).");
            var doc = Doc();
            bool emailOk = string.Equals(EmailUtil.Normalize(email),
                EmailUtil.Normalize(doc.Email), StringComparison.Ordinal);
            byte[] expected, salt;
            try
            {
                expected = Convert.FromBase64String(doc.HashB64);
                salt = Convert.FromBase64String(doc.SaltB64);
            }
            catch (Exception ex) when (ex is FormatException
                or ArgumentNullException)
            {
                return new LoginResult(false, "login_not_configured",
                    "Login data kharab hai, is liye password check nahi " +
                    "ho saka. Neeche login reset karke dobara set karein.");
            }
            // Always derive, even on a wrong email, so timing does not
            // reveal which part was wrong.
            var actual = Derive(password ?? "", salt, doc.Iterations);
            bool passwordOk = expected.Length == actual.Length &&
                CryptographicOperations.FixedTimeEquals(expected, actual);
            if (!emailOk || !passwordOk)
                return RegisterFailure(now, "login_failed", !emailOk
                    ? $"Yeh Gmail set nahi hai. Set ki hui Gmail " +
                      $"{EmailUtil.Mask(doc.Email)} hai, wahi likhein"
                    : "Password ghalat hai");
            _failedAttempts = 0;
            LockoutUntil = null;
            var persisted = OpenSession(doc.Email, now);
            Log("login_ok",
                "Gmail login ho gaya: " + EmailUtil.Mask(doc.Email));
            return new LoginResult(true, null,
                "Login ho gaya ✔ Session 15 ghante ke liye khul gaya hai." +
                PersistWarning(persisted));
        }
    }

    public void Logout(string reason = "")
    {
        Session.Revoke();
        ClearPersistedSession();
        Log("login_logout",
            string.IsNullOrWhiteSpace(reason) ? "Logout ho gaya." : reason);
    }

    /// <summary>Delete the stored credential + revoke the session.
    /// Local app UI only (forgot-password route).</summary>
    public LoginResult ResetLocal()
    {
        lock (_lock)
        {
            if (!_store.Save(new LoginCredentialDocument()))
                return SaveFailed();
            Session.Revoke();
            _failedAttempts = 0;
            LockoutUntil = null;
            Log("login_reset", "Login reset kar diya gaya (app se).");
            return new LoginResult(true, null,
                "Login reset ho gaya. Ab nayi Gmail aur password set karein.");
        }
    }

    /// <summary>Change password, local app UI only. Wrong current
    /// password counts toward the same lockout as login.</summary>
    public LoginResult ChangePasswordLocal(string? currentPassword,
        string? newPassword, string? confirm)
    {
        lock (_lock)
        {
            var now = _clock();
            if (!IsConfigured)
                return new LoginResult(false, "login_not_configured",
                    "Login abhi set nahi hai. Pehle app mein apni Gmail aur " +
                    "password set karein. (Login is not set up yet.)");
            if (LockoutRefusal(now) is { } locked) return locked;
            if (ValidateNewPassword(newPassword, confirm) is { } invalid)
                return invalid;
            var doc = Doc();
            byte[] expected, salt;
            try
            {
                expected = Convert.FromBase64String(doc.HashB64);
                salt = Convert.FromBase64String(doc.SaltB64);
            }
            catch (Exception ex) when (ex is FormatException
                or ArgumentNullException)
            {
                return new LoginResult(false, "login_not_configured",
                    "Login data kharab hai, is liye password check nahi " +
                    "ho saka. Neeche login reset karke dobara set karein.");
            }
            var actual = Derive(currentPassword ?? "", salt, doc.Iterations);
            bool currentOk = expected.Length == actual.Length &&
                CryptographicOperations.FixedTimeEquals(expected, actual);
            if (!currentOk)
                return RegisterFailure(now, "login_password_change_failed");
            var newSalt = RandomNumberGenerator.GetBytes(SaltBytes);
            if (!_store.Save(new LoginCredentialDocument
            {
                Email = doc.Email,
                SaltB64 = Convert.ToBase64String(newSalt),
                HashB64 = Convert.ToBase64String(
                    Derive(newPassword!, newSalt, Pbkdf2Iterations)),
                Iterations = Pbkdf2Iterations,
                CreatedAtUtc = doc.CreatedAtUtc,
            }))
                return SaveFailed();
            _failedAttempts = 0;
            LockoutUntil = null;
            // Password just entered = fresh login session.
            var persisted = OpenSession(doc.Email, now);
            Log("login_password_changed",
                "Password badal diya gaya (app se): " +
                EmailUtil.Mask(doc.Email));
            return new LoginResult(true, null,
                "Password badal gaya ✔ Aap login hain. Naya password chat " +
                "mein kabhi na likhein." + PersistWarning(persisted));
        }
    }
}
