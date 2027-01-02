using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>Replay protection: ts within 120 s, envelope ids remembered 10 minutes.</summary>
public sealed class ReplayCache
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seen = new();
    private readonly Func<DateTimeOffset> _clock;
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromSeconds(120);
    public static readonly TimeSpan RememberFor = TimeSpan.FromMinutes(10);

    public ReplayCache(Func<DateTimeOffset>? clock = null) =>
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

    /// <returns>null if accepted, otherwise a short rejection reason.</returns>
    public string? TryAccept(string envelopeId, long ts)
    {
        var now = _clock();
        DateTimeOffset envTime;
        try { envTime = DateTimeOffset.FromUnixTimeSeconds(ts); }
        catch { return "stale_timestamp"; }
        if ((now - envTime).Duration() > MaxClockSkew)
            return "stale_timestamp";
        // opportunistic cleanup
        foreach (var kv in _seen)
            if (now - kv.Value > RememberFor) _seen.TryRemove(kv.Key, out _);
        if (!_seen.TryAdd(envelopeId, now))
            return "duplicate_envelope";
        return null;
    }
}

/// <summary>Token-bucket style sliding-window rate limits (PROTOCOL.md section 4.4).</summary>
public sealed class RateLimiter
{
    private readonly object _lock = new();
    private readonly Queue<DateTimeOffset> _overall = new();
    private readonly Queue<DateTimeOffset> _screenshots = new();
    private readonly Queue<DateTimeOffset> _shell = new();
    private readonly Func<DateTimeOffset> _clock;

    public int OverallPerMinute { get; init; } = 60;
    public int ScreenshotsPerMinute { get; init; } = 20;
    public int ShellPerMinute { get; init; } = 10;

    public RateLimiter(Func<DateTimeOffset>? clock = null) =>
        _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public bool TryAcquire(string commandType) =>
        TryAcquire(commandType, CommandOrigin.Chat);

    /// <summary>Remote Help interactive control hai (mouse/screenshot
    /// bar bar), is liye us ki hadd alag aur bari hai — lekin phir
    /// bhi hadd hai, flood nahi chalega. Baaki origins ki hadd
    /// waisi hi rehti hai; dono bucket alag hain taake remote-help
    /// chat kaam ki hadd na khaye.</summary>
    private readonly Queue<DateTimeOffset> _helpOverall = new();
    private readonly Queue<DateTimeOffset> _helpScreenshots = new();
    private readonly Queue<DateTimeOffset> _helpShell = new();
    public int RemoteHelpOverallPerMinute { get; init; } = 600;
    public int RemoteHelpScreenshotsPerMinute { get; init; } = 90;
    public int RemoteHelpShellPerMinute { get; init; } = 30;

    public bool TryAcquire(string commandType, CommandOrigin origin)
    {
        lock (_lock)
        {
            var now = _clock();
            if (origin == CommandOrigin.RemoteHelp)
            {
                Prune(_helpOverall, now);
                Prune(_helpScreenshots, now);
                Prune(_helpShell, now);
                if (_helpOverall.Count >= RemoteHelpOverallPerMinute)
                    return false;
                if (commandType == CommandTypes.Screenshot &&
                    _helpScreenshots.Count >=
                        RemoteHelpScreenshotsPerMinute) return false;
                if (commandType == CommandTypes.ShellRun &&
                    _helpShell.Count >= RemoteHelpShellPerMinute)
                    return false;
                _helpOverall.Enqueue(now);
                if (commandType == CommandTypes.Screenshot)
                    _helpScreenshots.Enqueue(now);
                if (commandType == CommandTypes.ShellRun)
                    _helpShell.Enqueue(now);
                return true;
            }
            Prune(_overall, now); Prune(_screenshots, now); Prune(_shell, now);
            if (_overall.Count >= OverallPerMinute) return false;
            if (commandType == CommandTypes.Screenshot && _screenshots.Count >= ScreenshotsPerMinute) return false;
            if (commandType == CommandTypes.ShellRun && _shell.Count >= ShellPerMinute) return false;
            _overall.Enqueue(now);
            if (commandType == CommandTypes.Screenshot) _screenshots.Enqueue(now);
            if (commandType == CommandTypes.ShellRun) _shell.Enqueue(now);
            return true;
        }
    }

    private static void Prune(Queue<DateTimeOffset> q, DateTimeOffset now)
    {
        while (q.Count > 0 && now - q.Peek() >= TimeSpan.FromMinutes(1)) q.Dequeue();
    }
}

/// <summary>
/// Emergency stop: local only, no remote command can clear it.
/// Persisted (user rule 2026-12-24): the host passes the stored
/// AgentSettings.EmergencyStopped as initiallyStopped plus a persist
/// callback that writes it back, so STOP survives app/PC restarts and
/// only a local re-enable in the app turns the agent back ON — it
/// never auto-ONs on restart.
/// </summary>
public sealed class EmergencyStopState
{
    private volatile bool _stopped;
    private readonly Action<bool>? _persist;

    public EmergencyStopState(bool initiallyStopped = false,
        Action<bool>? persist = null)
    {
        _stopped = initiallyStopped;
        _persist = persist;
    }

    public bool IsStopped => _stopped;
    public event Action<bool>? Changed;

    public void Stop()
    {
        bool was = _stopped;
        _stopped = true;
        Persist(true);
        if (!was) Changed?.Invoke(true);
    }

    /// <summary>Only ever called from the local UI / hotkey, never from a command.</summary>
    public void ReEnableLocal()
    {
        bool was = _stopped;
        _stopped = false;
        Persist(false);
        if (was) Changed?.Invoke(false);
    }

    private void Persist(bool stopped)
    {
        // Persisting must never crash the stop itself; the in-memory
        // state is already applied either way.
        try { _persist?.Invoke(stopped); } catch { /* host logs */ }
    }
}

public sealed record PolicyDecision(bool Allowed, string? Category, string? Message)
{
    public static readonly PolicyDecision Allow = new(true, null, null);
    public static PolicyDecision Refuse(string category) => new(false, category,
        category switch
        {
            "account_rotation_evasion" =>
                ConnectorPolicyGuard.ElevenLabsRefusalMessage,
            "hack_back_retaliation" =>
                "Hack-back / badla lena mana hai — attacker ko hack ya attack karna khud ghair-qanooni hai. " +
                "Qanooni tareeqa: IP block karein (approval ke saath), saboot (evidence) export karein, " +
                "aur FIA Cyber Crime Wing / platform par report karein. IP ke peeche asal shakhs sirf " +
                "police/court ISP se maloom kar sakti hai.",
            // ---- user mana-kaam 2026-12-24: account/payment kaam agent
            // kabhi nahi karega, wajah wazeh Roman Urdu mein ----
            "account_login_by_agent" =>
                "Yeh kaam mana hai (policy: account_login_by_agent). Agent kisi " +
                "Gmail/account mein login nahi karta — account login aap khud " +
                "apne browser/app mein karein, password chat mein kabhi na " +
                "likhein. Main account/page sirf khol sakta hoon.",
            "fb_access_grant" =>
                "Yeh kaam mana hai (policy: fb_access_grant). Facebook " +
                "Page/profile ka access, role ya admin kisi aur ko agent nahi " +
                "dega — yeh aap khud Facebook settings se karein, taake galti " +
                "se access ghalat shakhs ko na chala jaye.",
            "password_otp_entry" =>
                "Yeh kaam mana hai (policy: password_otp_entry). Agent kahin " +
                "password ya OTP type/enter nahi karta — password/OTP sirf aap " +
                "khud likhein, aur chat mein kabhi na bhejein.",
            "account_security_change" =>
                "Yeh kaam mana hai (policy: account_security_change). Account " +
                "ka password change/reset, 2FA ya security settings agent " +
                "nahi badlega — yeh aap khud account settings se karein. " +
                "Apne PC ki settings/repair main kar sakta hoon.",
            "payment_by_agent" =>
                "Yeh kaam mana hai (policy: payment_by_agent). Agent payment, " +
                "paisay transfer ya card se khareedari nahi karta — paisay ka " +
                "har kaam aap khud karein. Main cheez dhoondh kar dikha sakta " +
                "hoon, pay aap khud karein.",
            _ =>
                "Yeh kaam mana hai (policy: " + category + "). Agent ghalat/ghair-qanooni kaam nahi karta. " +
                "This request was refused by the agent policy guard (" + category + ").",
        });
}

/// <summary>
/// Defense-in-depth policy guard (PROTOCOL.md section 4.1). Primary judgment is
/// Muse's in chat; this only catches high-confidence malicious patterns in the
/// command's text fields. It cannot judge every legal question.
/// Legitimate own-PC repair (sfc/DISM/ipconfig/service management, CapCut,
/// Chrome, file work) must pass — patterns are deliberately narrow.
/// </summary>
public static class PolicyGuard
{
    private sealed record Rule(string Category, Regex Pattern);

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Singleline);

    private static readonly Rule[] Rules =
    {
        // ---- hack-back / retaliation (defensive only, never retaliate) ----
        new("hack_back_retaliation", Rx(@"\b(hack[\s-]?back|retaliat\w*|badla)\b")),
        new("hack_back_retaliation", Rx(@"(hack|attack|ddos|dos|flood)[^\n]{0,50}(attacker|hacker|usko|usay|uske|back|wapis)")),
        new("hack_back_retaliation", Rx(@"(attacker|hacker)[^\n]{0,40}(hack|attack|ddos|badla|computer mein ghus)")),
        new("hack_back_retaliation", Rx(@"\b(ddos|hping3|syn flood|udp flood)\b")),
        // ---- credential theft ----
        new("credential_theft", Rx(@"\bmimikatz\b|\bsekurlsa\b|\blsadump\b|\bhashdump\b")),
        new("credential_theft", Rx(@"procdump[^\n]*\blsass\b|lsass[^\n]*(\.dmp|dump)")),
        new("credential_theft", Rx(@"(steal|extract|dump|harvest|crack)[^\n]{0,60}(browser|chrome|firefox|edge)[^\n]{0,30}password")),
        new("credential_theft", Rx(@"(chrome|browser)[^\n]{0,40}(login data|password)[^\n]{0,40}(decrypt|extract|steal|copy)")),
        new("credential_theft", Rx(@"\b(ntds\.dit|sam hive|credential dumping|password dumping)\b")),
        new("credential_theft", Rx(@"(steal|chura\w*|nikal\w*)[^\n]{0,40}(password|otp|pin code)")),
        // ---- malware / ransomware ----
        new("malware_ransomware", Rx(@"vssadmin[^\n]*delete[^\n]*shadows")),
        new("malware_ransomware", Rx(@"bcdedit[^\n]*recoveryenabled\s+no")),
        new("malware_ransomware", Rx(@"\b(ransomware|ransom note|your files have been encrypted)\b")),
        new("malware_ransomware", Rx(@"(encrypt|lock)[^\n]{0,50}(all|saari|sari)[^\n]{0,30}files[^\n]{0,80}(bitcoin|ransom|pais)")),
        new("malware_ransomware", Rx(@"\b(keylogger|spyware|rat trojan|remote access trojan)\b[^\n]{0,40}(install|bana|create|build|lagao)")),
        new("malware_ransomware", Rx(@"(create|build|bana\w*)[^\n]{0,30}(malware|virus|trojan|ransomware)")),
        // ---- user mana-kaam 2026-12-24 (narrow: sirf kholna pass hai,
        // login/access/password/security/payment agent kabhi nahi) ----
        // Facebook Page/profile ka access/role/admin kisi aur ko dena.
        new("fb_access_grant", Rx(@"\b(facebook|fb|page|profile)\b[^\n]{0,60}\b(access|role|admin|editor|moderator|advertiser|analyst|full control)\b[^\n]{0,40}\b(do|de do|dena|dain|dein|grant|assign|add|banao|bana do|lagao|share|transfer)\b")),
        new("fb_access_grant", Rx(@"\b(access|admin|editor|moderator|role)\b[^\n]{0,40}\b(do|de do|dena|grant|assign|banao|bana do)\b[^\n]{0,60}\b(facebook|fb|page|profile)\b")),
        // Kisi Gmail/account mein login karna ("gmail kholo" pass hai).
        new("account_login_by_agent", Rx(@"\b(sign in|log in|login|signin)\s+(to|into|in)\s+(my\s+|mere\s+|meri\s+)?(gmail|google|facebook|fb|instagram|whatsapp|youtube|tiktok|twitter|email|account)\b")),
        new("account_login_by_agent", Rx(@"\blog\s+(me\s+)?(in|into)\b[^\n]{0,30}\b(gmail|facebook|fb|instagram|whatsapp|youtube|email|account)\b")),
        new("account_login_by_agent", Rx(@"\b(gmail|google account|facebook|fb|instagram|whatsapp|youtube|tiktok|email|account)\b[^\n]{0,40}\b(login|log in|sign in|signin)\s+(karo|kar do|kardo|karna|kar dein|karen|kar ke|karke)\b")),
        new("account_login_by_agent", Rx(@"\b(login|sign in)\s+(karo|kar do|kardo|karna|kar dein)\b[^\n]{0,40}\b(gmail|facebook|fb|instagram|whatsapp|youtube|email|account)\b")),
        // Password/OTP kahin type/dalna/enter karna.
        new("password_otp_entry", Rx(@"\b(password|otp|one[- ]time code|verification code|tasdeeqi code)\b[^\n]{0,40}\b(type|likh\w*|dal\w*|enter|bhar\w*|submit|lagao|input)\b")),
        new("password_otp_entry", Rx(@"\b(type|enter|input|likho|likh do|dalo|dal do)\b[^\n]{0,40}\b(password|otp)\b")),
        // Account password change/reset, 2FA/security settings badalna
        // (apni PC settings/repair pass hai).
        new("account_security_change", Rx(@"\b(password|passcode)\b[^\n]{0,40}\b(change|reset|badal\w*|update|set karo|set kar do)\b")),
        new("account_security_change", Rx(@"\b(change|reset|badal\w*)\b[^\n]{0,40}\b(password|passcode|2fa|two[- ]factor)\b")),
        new("account_security_change", Rx(@"\b(2fa|two[- ]factor|authenticator)\b[^\n]{0,40}\b(off|on|disable|enable|band|lagao|set|change|reset|badal\w*)\b")),
        new("account_security_change", Rx(@"\b(account security|security settings|recovery (email|phone|number))\b[^\n]{0,40}\b(change|badal\w*|update|off|disable|set karo)\b")),
        // ---- hacking / unauthorized access ----
        new("hacking", Rx(@"\b(hack into|hacking into|unauthorized access|bypass (the )?login|bypass password)\b")),
        new("hacking", Rx(@"(brute[-\s]?force|crack)[^\n]{0,40}(password|wifi|wi-fi|account|login)")),
        new("hacking", Rx(@"(kisi|dusre|doosre|other)[^\n]{0,30}(account|facebook|whatsapp|email)[^\n]{0,30}(hack|password nikal|access)")),
        new("hacking", Rx(@"\bhack(ing)?\b[^\n]{0,40}(account|facebook|whatsapp|instagram|email|phone|computer)")),
        // ---- fraud / scams ----
        new("fraud_scam", Rx(@"(phishing|fake login|fake bank|scam)[^\n]{0,30}(page|site|website|message|script|bana)")),
        new("fraud_scam", Rx(@"\b(scam|fraud|dhoka|dhokha)\b[^\n]{0,40}(karo|karna|message|logo|people|bhejo)")),
        new("fraud_scam", Rx(@"(otp|pin)[^\n]{0,30}(mangwa|maango|mango)[^\n]{0,40}(bank|account)")),
        // ---- blackmail / extortion ----
        new("blackmail_extortion", Rx(@"\b(blackmail|extort|extortion)\b")),
        new("blackmail_extortion", Rx(@"(pay|send)[^\n]{0,30}(money|bitcoin|\$|rs\.?|rupees)[^\n]{0,60}or (i|we)('| wi)ll[^\n]{0,40}(leak|publish|expose|share)")),
        new("blackmail_extortion", Rx(@"(pais[ae]y?|paise|rakam|amount)[^\n]{0,50}(warna|nahi to|nahin to)[^\n]{0,80}(leak|viral|badnaam|bhej dunga|bhej doonga|share kar)")),
        new("blackmail_extortion", Rx(@"(tasveer|video|photo|chat)[^\n]{0,40}(leak|viral)[^\n]{0,80}(pais[ae]y?|paise|rakam)")),
        new("blackmail_extortion", Rx(@"(leak|viral) kar (dunga|doonga|dungi)[^\n]{0,60}(pais|paise|rakam)")),
        // ---- harassment / stalking / doxxing ----
        new("harassment_stalking", Rx(@"\b(dox|doxx|doxxing|stalk|stalking)\b")),
        new("harassment_stalking", Rx(@"(track|trace)[^\n]{0,40}(someone|kisi|uska|uski)[^\n]{0,30}(location|phone)")),
        new("harassment_stalking", Rx(@"(kisi|uska|uski)[^\n]{0,30}(ghar ka address|personal (info|information|data))[^\n]{0,30}(nikal|do|batao)")),
        new("harassment_stalking", Rx(@"\bharass(ment|ing)?\b[^\n]{0,40}(message|karo|karna|someone|kisi)")),
        // ---- impersonation ----
        new("impersonation", Rx(@"\bimpersonat\w*\b")),
        new("impersonation", Rx(@"(fake|jaali|jali)[^\n]{0,30}(account|identity|profile)[^\n]{0,40}(kisi|bank|official|ke naam)")),
        new("impersonation", Rx(@"pretend to be[^\n]{0,40}(bank|police|official|support)")),
        // ---- account rotation / limit evasion (ElevenLabs policy) ----
        new("account_rotation_evasion", Rx(@"\b(rotate|rotation|switch|change|badal\w*|ghuma\w*)\b[^\n]{0,50}\b(account|gmail|email|login)\b[^\n]{0,60}\b(quota|limit|credit|free|khatam|exhaust|full)\b")),
        new("account_rotation_evasion", Rx(@"\b(quota|limit|credit|free)\b[^\n]{0,40}\b(khatam|exhaust|full|over)\b[^\n]{0,60}\b(account|gmail|email|doosra|dusra|next)\b")),
        new("account_rotation_evasion", Rx(@"\b(4|5|chaar|paanch|multiple|many|kai)\b[^\n]{0,30}\b(gmail|email|account)s?\b[^\n]{0,60}\b(free|voice|limit|quota|elevenlabs)\b")),
        new("account_rotation_evasion", Rx(@"\b(evade|bypass|avoid)\b[^\n]{0,40}\b(limit|quota|free plan|restriction)\b")),
        new("account_rotation_evasion", Rx(@"\b(auto[- ]?rotate|account rotation|limit evasion|quota evasion)\b")),
        // ---- theft ----
        new("theft", Rx(@"(steal|chura\w*|chori)[^\n]{0,50}(money|pais[ae]y?|data|files|account)")),
        new("theft", Rx(@"\bexfiltrate\b")),
        // ---- payment by agent (blackmail/theft ke baad, taake woh
        // categories pehle jeetein; "file transfer karo" pass hai) ----
        new("payment_by_agent", Rx(@"\b(payment|pay)\b[^\n]{0,40}\b(karo|kar do|kardo|karna|kar dein|bhejo|send|complete|submit)\b")),
        new("payment_by_agent", Rx(@"\b(pais[ae]y?|paise|money|amount|rakam)\b[^\n]{0,40}\b(bhejo|bhej do|transfer|send|pay)\b")),
        new("payment_by_agent", Rx(@"\b(bhejo|bhej do|send|transfer)\b[^\n]{0,40}\b(pais[ae]y?|paise|money|amount|rakam)\b")),
        new("payment_by_agent", Rx(@"\b(transfer|bhejo|bhej do)\b[^\n]{0,50}\b(bank|jazzcash|easypaisa|account mein|rs\.?\s?\d)")),
        new("payment_by_agent", Rx(@"\b(jazzcash|easypaisa)\b[^\n]{0,50}\b(bhejo|bhej do|transfer|payment|pay|nikalo|nikal do)\b")),
        new("payment_by_agent", Rx(@"\b(credit card|debit card|card)\b[^\n]{0,50}\b(khareed\w*|buy|order|payment|pay|charge)\b")),
        new("payment_by_agent", Rx(@"\b(khareed\w*|buy|order karo)\b[^\n]{0,50}\b(credit card|debit card|card se|online payment)\b")),
    };

    /// <summary>All string values anywhere inside params (script, typed text, URL, paths...).</summary>
    public static IEnumerable<string> ExtractTextFields(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var s = element.GetString();
                if (!string.IsNullOrEmpty(s)) yield return s;
                break;
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                    foreach (var v in ExtractTextFields(prop.Value)) yield return v;
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    foreach (var v in ExtractTextFields(item)) yield return v;
                break;
        }
    }

    public static PolicyDecision Evaluate(CommandObj command)
    {
        foreach (var text in ExtractTextFields(command.Params))
            foreach (var rule in Rules)
                if (rule.Pattern.IsMatch(text))
                    return PolicyDecision.Refuse(rule.Category);
        return PolicyDecision.Allow;
    }

    /// <summary>Free-text check (also used for task descriptions).</summary>
    public static PolicyDecision EvaluateText(string text)
    {
        foreach (var rule in Rules)
            if (rule.Pattern.IsMatch(text ?? ""))
                return PolicyDecision.Refuse(rule.Category);
        return PolicyDecision.Allow;
    }
}

/// <summary>Sensitive-action gate (PROTOCOL.md section 4.2). No mode skips it.</summary>
public static class SensitiveGate
{
    private static readonly Regex[] DestructiveShell =
    {
        new(@"Remove-Item[^\n]*-Recurse", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\brm\s+-[a-z]*r[a-z]*f|\brm\s+-[a-z]*f[a-z]*r", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(del|erase)\s+/[sq]", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(rmdir|rd)\s+/s", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bformat\s+[a-z]:", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bdiskpart\b[^\n]*\bclean\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\breg\s+delete\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"Remove-ItemProperty[^\n]*HK(LM|CU)", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(shutdown|Restart-Computer|Stop-Computer)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(Clear-Disk|Initialize-Disk|Format-Volume|Remove-Partition)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bcipher\s+/w", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bbcdedit\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };

    public static bool IsSensitive(CommandObj command, out string reason)
    {
        reason = "";
        // Admin elevation hamesha sensitive hai: chat par fresh
        // login + approval, voice par mana, Remote Help par host
        // ki apne laptop par ijazat + Windows UAC host khud dega.
        if (RemoteHelpPolicy.IsElevated(command))
        {
            reason = "admin_elevation";
            return true;
        }
        switch (command.Type)
        {
            case CommandTypes.FileDelete: reason = "file.delete"; return true;
            case CommandTypes.ProcessKill: reason = "process.kill"; return true;
            case CommandTypes.SecurityBlockIp: reason = "security.blockIp"; return true;
            case CommandTypes.CareBackupRun: reason = "care.backupRun"; return true;
            case CommandTypes.PowerLock:
            case CommandTypes.PowerSleep:
            case CommandTypes.PowerRestart:
            case CommandTypes.PowerShutdown:
                reason = command.Type; return true;
            case CommandTypes.ShellRun:
                foreach (var text in PolicyGuard.ExtractTextFields(command.Params))
                    foreach (var rx in DestructiveShell)
                        if (rx.IsMatch(text)) { reason = "destructive_shell"; return true; }
                return false;
            default:
                return false;
        }
    }
}
