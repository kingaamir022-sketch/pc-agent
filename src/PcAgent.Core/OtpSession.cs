using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// Command origin (user rule 2026-12-24):
/// - chat: normal + sensitive work, but only inside an email-OTP verified
///   session (OTP entered ONLY in this app, never in chat).
/// - voice: normal work only. Security/sensitive work is refused on voice
///   even with the approval flag (a voice can be imitated).
/// - local: generated inside this app's own UI (physical access). A remote
///   envelope claiming "local" is always rejected.
/// Origin travels inside the encrypted command AND in the envelope MAC/AAD,
/// so neither the relay nor the device side can flip chat&lt;-&gt;voice
/// without breaking authentication.
/// </summary>
public enum CommandOrigin { Chat, Voice, Local }

public static class CommandOrigins
{
    public const string Chat = "chat";
    public const string Voice = "voice";
    public const string Local = "local";

    /// <summary>Only exact "chat"/"local" are trusted; anything else (incl.
    /// missing, from an old controller) is treated as voice = most
    /// restrictive for security/sensitive work.</summary>
    public static CommandOrigin Parse(string? origin) =>
        string.Equals(origin, Chat, StringComparison.OrdinalIgnoreCase)
            ? CommandOrigin.Chat
            : string.Equals(origin, Local, StringComparison.OrdinalIgnoreCase)
                ? CommandOrigin.Local
                : CommandOrigin.Voice;

    public static string Name(CommandOrigin origin) => origin switch
    {
        CommandOrigin.Chat => Chat,
        CommandOrigin.Local => Local,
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
        { "settings.", "pairing.", "session.", "otp.", "health.settings", "shell.memorySet", "shell.proactiveConfigure" };

    private static readonly string[] OtpParamKeys =
        { "otp", "otpCode", "verificationCode", "otpEmail", "emailOtp" };

    /// <summary>Secret material must never arrive in command params/chat:
    /// API keys go through secure entry on the PC, passwords stay in the
    /// user's own browser profile.</summary>
    private static readonly string[] SecretParamKeys =
        { "password", "apiKey", "api_key", "secret", "token", "accessToken",
          "refreshToken", "privateKey", "credential", "credentials" };

    /// <summary>
    /// Commands that may only ever happen locally in the app UI: pairing,
    /// settings (incl. the OTP email address) and OTP verification itself.
    /// Also rejects OTP material arriving inside remote command params —
    /// an OTP must never travel through chat/controller text.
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
                          "(pairing/settings/OTP email/OTP verify remote command se nahi hota). " +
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
                        message = "OTP code chat/command mein kabhi nahi bhejna. " +
                                  "Code sirf PC par app ki OTP screen mein likhein. " +
                                  "Never send an OTP in chat or in a command; enter it only in the app.";
                        return ErrorCodes.OtpInChat;
                    }
                }
                foreach (var key in SecretParamKeys)
                {
                    if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase))
                    {
                        message = "Password/API key chat/command mein kabhi nahi bhejna. " +
                                  "API key sirf PC par secure entry se dalegi, password " +
                                  "aap ke apne browser profile mein rahega. Registry mein " +
                                  "sirf label/platform/masked account save hota hai. " +
                                  "Never send passwords or API keys in chat or commands.";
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
    /// command and pairing/settings/session changes are refused on voice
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
        // Connector changes/use (credits, external accounts) and workspace
        // archive are settings/spending work: chat + OTP only, never voice.
        if (type.StartsWith("connector.", StringComparison.OrdinalIgnoreCase))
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
        "email OTP app mein verify karein. (Voice commands cannot do security/" +
        "sensitive work; use chat + email OTP verification in the app.)";
}

/// <summary>Email helpers: validation + masking (full address never logged).</summary>
public static class EmailUtil
{
    private static readonly Regex EmailRx = new(
        @"^[^@\s]{1,64}@[^@\s]+\.[^@\s]{2,}$", RegexOptions.Compiled);

    public static bool IsValid(string? email) =>
        !string.IsNullOrWhiteSpace(email) && email.Length <= 254 &&
        EmailRx.IsMatch(email.Trim());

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
/// Email sending behind a provider interface. Implementations: SMTP in the
/// Windows app (owner SMTP, password DPAPI-protected, direct mode) and an
/// HTTPS email API in the relay (secrets in relay env). Fail closed when
/// unconfigured: no email configured = no OTP session, no chat work.
/// </summary>
public interface IEmailSender
{
    bool IsConfigured { get; }
    Task SendOtpAsync(string toEmail, string code, CancellationToken ct = default);
}

/// <summary>Shared OTP email text (Roman Urdu + English). Code appears only
/// in the email itself — never in logs, chat, or API responses.</summary>
public static class OtpEmailText
{
    public const string Subject = "PC Agent OTP code";
    public static string Body(string code) =>
        "Assalam-o-Alaikum,\n\n" +
        "Aap ka PC Agent OTP code hai: " + code + "\n\n" +
        "Yeh code sirf PC par PC Agent app ki OTP screen mein likhein. " +
        "Chat mein kabhi na likhein, kisi ko na dein. Code 5 minute mein expire ho jayega.\n\n" +
        "Your PC Agent OTP code is: " + code + "\n" +
        "Enter it only in the PC Agent app on your PC. Never type it in chat. " +
        "It expires in 5 minutes. If you did not request this, ignore this email " +
        "and check who has access to your chat account.\n";
}

/// <summary>Time-boxed verified session state held by the agent.</summary>
public sealed class OtpSessionState
{
    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;

    public OtpSessionState(Func<DateTimeOffset>? clock = null) =>
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public string? SessionId { get; private set; }
    public DateTimeOffset? VerifiedAt { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public DateTimeOffset? FreshUntil { get; private set; }
    public string MaskedEmail { get; private set; } = "";

    public bool IsVerified(DateTimeOffset? now = null)
    {
        lock (_lock)
            return ExpiresAt is not null && (now ?? _clock()) < ExpiresAt.Value;
    }

    /// <summary>Sensitive actions need a freshly verified session.</summary>
    public bool IsFresh(DateTimeOffset? now = null)
    {
        lock (_lock)
            return FreshUntil is not null && (now ?? _clock()) < FreshUntil.Value &&
                   IsVerified(now);
    }

    public void MarkVerified(string sessionId, DateTimeOffset verifiedAt,
        DateTimeOffset expiresAt, DateTimeOffset freshUntil, string maskedEmail)
    {
        lock (_lock)
        {
            SessionId = sessionId;
            VerifiedAt = verifiedAt;
            ExpiresAt = expiresAt;
            FreshUntil = freshUntil;
            MaskedEmail = maskedEmail ?? "";
        }
    }

    public void Revoke()
    {
        lock (_lock)
        {
            SessionId = null;
            VerifiedAt = null;
            ExpiresAt = null;
            FreshUntil = null;
        }
    }

    public object Snapshot()
    {
        lock (_lock)
        {
            var now = _clock();
            return new
            {
                verified = IsVerified(now),
                fresh = IsFresh(now),
                maskedEmail = MaskedEmail,
                verifiedAt = VerifiedAt?.ToString("o"),
                expiresAt = ExpiresAt?.ToString("o"),
                freshUntil = FreshUntil?.ToString("o"),
                remainingSec = ExpiresAt is null
                    ? 0
                    : Math.Max(0, (long)(ExpiresAt.Value - now).TotalSeconds),
            };
        }
    }
}

public sealed record OtpIssueResult(bool Ok, string? ErrorCode, string Message,
    string MaskedEmail, DateTimeOffset? ExpiresAt);
public sealed record OtpVerifyResult(bool Ok, string? ErrorCode, string Message);

/// <summary>
/// OTP issue/verify logic (direct/local mode; the relay implements the same
/// rules in JS). 6-digit code, only a salted SHA-256 hash is stored, 5-min
/// expiry, max 5 attempts, single-use, resend rate-limited (60 s apart,
/// max 5/hour). Every event is logged WITHOUT the code. Verification is
/// only ever called from the app UI — there is no remote verify path.
/// </summary>
public sealed class OtpService
{
    public static readonly TimeSpan CodeTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SessionTtl = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan FreshTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan ResendMinInterval = TimeSpan.FromSeconds(60);
    public const int MaxAttempts = 5;
    public const int MaxIssuesPerHour = 5;

    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string> _codeGenerator;
    private readonly IEmailSender _sender;
    private readonly Func<string> _configuredEmail;
    private readonly Action<string, string>? _logEvent; // (event, detail) never the code

    private string? _saltB64;
    private string? _hashB64;
    private DateTimeOffset _challengeExpiresAt;
    private int _attempts;
    private readonly List<DateTimeOffset> _issueHistory = new();

    public OtpSessionState Session { get; }

    public OtpService(IEmailSender sender, Func<string> configuredEmail,
        OtpSessionState? session = null, Func<DateTimeOffset>? clock = null,
        Func<string>? codeGenerator = null,
        Action<string, string>? logEvent = null)
    {
        _sender = sender;
        _configuredEmail = configuredEmail;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Session = session ?? new OtpSessionState(_clock);
        _codeGenerator = codeGenerator ?? (() =>
            RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6"));
        _logEvent = logEvent;
    }

    private void Log(string evt, string detail)
    {
        try { _logEvent?.Invoke(evt, detail); } catch { /* never crash on log */ }
    }

    private static byte[] HashCode(string saltB64, string code)
    {
        var salt = Convert.FromBase64String(saltB64);
        var data = Encoding.UTF8.GetBytes("pc-agent-otp-v1|")
            .Concat(salt)
            .Concat(Encoding.UTF8.GetBytes("|" + code.Trim()))
            .ToArray();
        return SHA256.HashData(data);
    }

    public async Task<OtpIssueResult> IssueAsync(CancellationToken ct = default)
    {
        var email = EmailUtil.Normalize(_configuredEmail());
        if (!EmailUtil.IsValid(email))
        {
            Log("otp_issue_failed", "OTP email app settings mein set nahi hai.");
            return new OtpIssueResult(false, "otp_email_not_configured",
                "OTP email app settings mein set nahi hai. PC par app mein apni email likh kar save karein. " +
                "(No OTP email configured in the app; chat work stays blocked.)", "", null);
        }
        if (!_sender.IsConfigured)
        {
            Log("otp_issue_failed", "Email bhejne wala system set nahi hai (fail closed).");
            return new OtpIssueResult(false, "email_not_configured",
                "Email bhejne wala system set nahi hai, is liye OTP nahi bheja gaya. " +
                "(Email sending is not configured; failing closed.)",
                EmailUtil.Mask(email), null);
        }

        string code;
        lock (_lock)
        {
            var now = _clock();
            _issueHistory.RemoveAll(t => now - t >= TimeSpan.FromHours(1));
            if (_issueHistory.Count > 0 &&
                now - _issueHistory[^1] < ResendMinInterval)
            {
                Log("otp_resend_limited", "Bohat jaldi dobara OTP manga gaya.");
                return new OtpIssueResult(false, "otp_resend_limited",
                    "Thodi dair ruk kar dobara OTP mangein (1 minute). " +
                    "(Please wait a minute before requesting another OTP.)",
                    EmailUtil.Mask(email), null);
            }
            if (_issueHistory.Count >= MaxIssuesPerHour)
            {
                Log("otp_resend_limited", "Ek ghante mein OTP ki had poori ho gayi.");
                return new OtpIssueResult(false, "otp_resend_limited",
                    "Ek ghante mein bohat zyada OTP mange gaye. Baad mein try karein. " +
                    "(Too many OTP requests this hour.)",
                    EmailUtil.Mask(email), null);
            }
            code = _codeGenerator();
            _saltB64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
            _hashB64 = Convert.ToBase64String(HashCode(_saltB64, code));
            _challengeExpiresAt = now + CodeTtl;
            _attempts = 0;
            _issueHistory.Add(now);
        }

        try
        {
            await _sender.SendOtpAsync(email, code, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            lock (_lock) { _saltB64 = null; _hashB64 = null; }
            Log("otp_issue_failed", "OTP email bhejna fail ho gaya.");
            return new OtpIssueResult(false, "email_send_failed",
                "OTP email nahi bheji ja saki. Email settings check karein. " +
                "(Could not send the OTP email.)", EmailUtil.Mask(email), null);
        }

        Log("otp_issued", "OTP email par bhej diya gaya: " + EmailUtil.Mask(email));
        return new OtpIssueResult(true, null,
            "OTP aap ki email (" + EmailUtil.Mask(email) + ") par bhej diya hai. " +
            "Code PC par app ki OTP screen mein likhein — chat mein kabhi nahi.",
            EmailUtil.Mask(email), _challengeExpiresAt);
    }

    /// <summary>Local app UI only. Never expose this over any transport.</summary>
    public OtpVerifyResult VerifyLocal(string? enteredCode)
    {
        var code = (enteredCode ?? "").Trim();
        lock (_lock)
        {
            var now = _clock();
            if (_hashB64 is null || _saltB64 is null)
            {
                Log("otp_verify_failed", "Koi OTP challenge active nahi tha.");
                return new OtpVerifyResult(false, "otp_not_issued",
                    "Pehle OTP mangein, phir code yahan likhein.");
            }
            if (now >= _challengeExpiresAt)
            {
                _saltB64 = null; _hashB64 = null;
                Log("otp_expired", "OTP expire ho gaya tha.");
                return new OtpVerifyResult(false, "otp_expired",
                    "OTP expire ho gaya hai. Naya OTP mangein.");
            }
            if (_attempts >= MaxAttempts)
            {
                _saltB64 = null; _hashB64 = null;
                Log("otp_burned", "Zyada ghalat koshishon par OTP band kar diya gaya.");
                return new OtpVerifyResult(false, "otp_burned",
                    "Bohat zyada ghalat koshishen ho gayi. Naya OTP mangein.");
            }
            var expected = Convert.FromBase64String(_hashB64);
            var actual = HashCode(_saltB64, code);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            {
                _attempts++;
                bool burned = _attempts >= MaxAttempts;
                if (burned) { _saltB64 = null; _hashB64 = null; }
                Log(burned ? "otp_burned" : "otp_verify_failed",
                    burned
                        ? "Zyada ghalat koshishon par OTP band kar diya gaya."
                        : "Ghalat OTP likha gaya (app mein).");
                return new OtpVerifyResult(false,
                    burned ? "otp_burned" : "otp_wrong",
                    burned
                        ? "Bohat zyada ghalat koshishen ho gayi. Naya OTP mangein."
                        : "Code ghalat hai. Email wala code dobara check karke likhein.");
            }
            // Single-use: challenge dies the moment it verifies.
            _saltB64 = null; _hashB64 = null; _attempts = 0;
            Session.MarkVerified(
                Guid.NewGuid().ToString(), now, now + SessionTtl,
                now + FreshTtl, EmailUtil.Mask(_configuredEmail()));
            Log("otp_verified", "OTP verify ho gaya; chat session khul gaya (30 minute).");
            return new OtpVerifyResult(true, null,
                "OTP theek hai ✔ Chat session 30 minute ke liye khul gaya hai.");
        }
    }

    public void RevokeSession(string reason)
    {
        Session.Revoke();
        lock (_lock) { _saltB64 = null; _hashB64 = null; }
        Log("otp_session_revoked", reason);
    }
}
