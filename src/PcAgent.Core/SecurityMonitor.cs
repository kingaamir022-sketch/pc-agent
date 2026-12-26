using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// Defensive security monitoring (v1 additional scope). Records incidents,
/// alerts the user, preserves evidence, blocks IPs locally with approval.
/// Explicitly NO hack-back/retaliation: that is illegal; exact identity
/// behind an IP can only be obtained by police/court through the ISP.
/// </summary>
public sealed class SecurityEvent
{
    [JsonPropertyName("timeUtc")] public string TimeUtc { get; set; } = "";
    [JsonPropertyName("timePkt")] public string TimePkt { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("severity")] public string Severity { get; set; } = "info"; // info|medium|high
    [JsonPropertyName("sourceIp")] public string? SourceIp { get; set; }
    [JsonPropertyName("accountOrDevice")] public string? AccountOrDevice { get; set; }
    /// <summary>Short detail. Never secrets/passwords/codes.</summary>
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
}

public static class PktTime
{
    // PKT is UTC+5 year-round (no DST), so a fixed offset is exact.
    public static DateTimeOffset ToPkt(DateTimeOffset utc) =>
        utc.ToOffset(TimeSpan.FromHours(5));
    public static string Format(DateTimeOffset utc) =>
        ToPkt(utc).ToString("yyyy-MM-dd HH:mm:ss") + " PKT";
    /// <summary>Kharab date string par crash nahi (audit).</summary>
    public static string FormatSafe(string? utc) =>
        DateTimeOffset.TryParse(utc, out var parsed)
            ? Format(parsed) : "maloom nahi";
}

/// <summary>Append-only JSONL security log (separate from activity log).</summary>
public sealed class SecurityLog
{
    private readonly string? _path;
    private readonly object _lock = new();
    private readonly List<SecurityEvent> _recent = new();

    public SecurityLog(string? path)
    {
        _path = path;
        if (path is not null)
        {
            try
            {
                var dir = Path.GetDirectoryName(
                    Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
            }
            catch { /* log folder na bane to bhi app khule */ }
            LoadRecent();
        }
    }

    public string? FilePath => _path;

    private static string[] ReadTailLines(string path, int max)
    {
        using var fs = new FileStream(path, FileMode.Open,
            FileAccess.Read, FileShare.ReadWrite);
        var want = (long)max * 4096;
        var start = Math.Max(0, fs.Length - want);
        fs.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(fs);
        var lines = reader.ReadToEnd().Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .Where(l => l.Length > 0).ToArray();
        if (start > 0 && lines.Length > 0) lines = lines[1..];
        return lines.Length <= max ? lines : lines[^max..];
    }

    private void LoadRecent()
    {
        try
        {
            if (_path is null || !File.Exists(_path)) return;
            foreach (var line in File.ReadAllLines(_path).TakeLast(200))
            {
                try
                {
                    var ev = JsonSerializer.Deserialize<SecurityEvent>(line, JsonUtil.Options);
                    if (ev is not null) _recent.Add(ev);
                }
                catch { /* skip corrupt line */ }
            }
        }
        catch { }
    }

    public void Append(SecurityEvent ev)
    {
        lock (_lock)
        {
            _recent.Add(ev);
            if (_recent.Count > 500) _recent.RemoveRange(0, _recent.Count - 500);
            if (_path is not null)
            {
                try
                {
                    File.AppendAllText(_path,
                        JsonSerializer.Serialize(ev, JsonUtil.Options) + "\n");
                }
                catch { /* logging must never crash the agent */ }
            }
        }
    }

    public List<SecurityEvent> ReadRecent(int limit = 50)
    {
        lock (_lock)
            return _recent.TakeLast(Math.Clamp(limit, 1, 500)).Reverse().ToList();
    }
}

public sealed class SecurityMonitor
{
    private readonly SecurityLog _log;
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>Raised for every recorded event (app shows balloon on high).</summary>
    public event Action<SecurityEvent>? EventRecorded;

    public SecurityMonitor(SecurityLog log, Func<DateTimeOffset>? clock = null)
    {
        _log = log;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public SecurityLog Log => _log;

    public SecurityEvent Record(string category, string severity, string? sourceIp,
        string? accountOrDevice, string detail)
    {
        var now = _clock();
        var ev = new SecurityEvent
        {
            TimeUtc = now.ToUniversalTime().ToString("o"),
            TimePkt = PktTime.Format(now),
            Category = Sanitize(category),
            Severity = severity is "high" or "medium" ? severity : "info",
            SourceIp = string.IsNullOrWhiteSpace(sourceIp) ? null : Sanitize(sourceIp),
            AccountOrDevice = string.IsNullOrWhiteSpace(accountOrDevice)
                ? null : Sanitize(accountOrDevice),
            Detail = Sanitize(detail, 500),
        };
        _log.Append(ev);
        try { EventRecorded?.Invoke(ev); } catch { }
        return ev;
    }

    public SecurityEvent FailedPairing(string? sourceIp, string detail) =>
        Record("failed_pairing", "medium", sourceIp, null, detail);

    public SecurityEvent UnknownDevice(string? sourceIp, string? presentedDeviceId) =>
        Record("unknown_device", "high", sourceIp, presentedDeviceId,
            "Unknown device ne connect/command ki koshish ki; reject kar diya.");

    public SecurityEvent AuthFailure(string? sourceIp, string detail) =>
        Record("auth_failure", "high", sourceIp, null, detail);

    public SecurityEvent SuspiciousProcess(string processInfo, string reason) =>
        Record("suspicious_process_heuristic", "medium", null, processInfo,
            "Heuristic (pakka saboot nahi): " + reason);

    public List<SecurityEvent> Recent(int limit = 50) => _log.ReadRecent(limit);

    private static string Sanitize(string value, int max = 200)
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray());
        return clean.Length <= max ? clean : clean[..max];
    }

    /// <summary>
    /// Heuristic only (labelled as such everywhere): a process running from a
    /// temp/AppData folder holding outbound connections to uncommon ports.
    /// Many legit updaters do this too — it is a prompt to look, not proof.
    /// </summary>
    public static bool EvaluateProcessHeuristic(string? processPath,
        IEnumerable<int> outboundRemotePorts, out string reason)
    {
        reason = "";
        if (string.IsNullOrWhiteSpace(processPath)) return false;
        var lower = processPath.Replace('/', '\\').ToLowerInvariant();
        bool fromTemp = lower.Contains("\\temp\\") || lower.Contains("\\appdata\\") ||
                        lower.Contains("\\downloads\\");
        if (!fromTemp) return false;
        var commonPorts = new HashSet<int> { 80, 443, 53, 123, 993, 995, 465, 587, 5228, 8080, 8443 };
        var rare = outboundRemotePorts.Where(p => p > 0 && !commonPorts.Contains(p)).ToList();
        if (rare.Count == 0) return false;
        reason = $"Process temp/AppData se chal raha hai aur uncommon port(s) " +
                 $"{string.Join(",", rare.Take(5))} par outbound connection hai.";
        return true;
    }
}

/// <summary>Roman Urdu alert text + structured payload for controller/chat delivery.</summary>
public static class SecurityAlertBuilder
{
    public sealed record AlertPayload(string RomanUrduText, object Structured);

    public static AlertPayload Build(SecurityEvent ev)
    {
        string what = ev.Category switch
        {
            "failed_pairing" => "Kisi ne ghalat pairing code se connect karne ki koshish ki",
            "unknown_device" => "Ek unknown device ne aap ke PC Agent ko command bhejne ki koshish ki",
            "auth_failure" => "Ghalat/naqabil-e-bharosa command reject hua (auth fail)",
            "suspicious_process_heuristic" => "Ek mashkook process nazar aya (heuristic, pakka saboot nahi)",
            "ip_blocked" => "Ek IP address block kar diya gaya",
            _ => "Security event record hua: " + ev.Category,
        };
        string agentDid = ev.Category switch
        {
            "ip_blocked" => "Agent ne woh IP Windows Firewall mein block kar di.",
            "suspicious_process_heuristic" =>
                "Agent ne sirf record kiya hai, khud se kuch band nahi kiya.",
            _ => "Agent ne koshish reject kar di, koi command nahi chala, aur saboot log mein save kar liya.",
        };
        var sb = new StringBuilder();
        sb.AppendLine("⚠️ PC Agent Security Alert");
        sb.AppendLine($"Kya hua: {what}.");
        sb.AppendLine($"Kab: {ev.TimePkt} (UTC {ev.TimeUtc})");
        if (ev.SourceIp is not null) sb.AppendLine($"Source IP: {ev.SourceIp}");
        if (ev.AccountOrDevice is not null)
            sb.AppendLine($"Account/Device jo pesh hua: {ev.AccountOrDevice}");
        sb.AppendLine($"Agent ne kya kiya: {agentDid}");
        sb.AppendLine("Aap kya karein: Agar yeh aap nahi thay to foran STOP dabayein, " +
                      "evidence export karein, aur FIA Cyber Crime Wing / mutaliqa platform par report karein. " +
                      "IP ke peeche asal shakhs ka naam/pata sirf police/court ISP se le sakti hai — " +
                      "khud hack-back karna ghair-qanooni hai.");
        var structured = new
        {
            category = ev.Category,
            severity = ev.Severity,
            timeUtc = ev.TimeUtc,
            timePkt = ev.TimePkt,
            sourceIp = ev.SourceIp,
            accountOrDevice = ev.AccountOrDevice,
            detail = ev.Detail,
            agentAction = agentDid,
            recommendedAction =
                "STOP dabayein, evidence export karein, FIA Cyber Crime Wing / platform par report karein.",
        };
        return new AlertPayload(sb.ToString().TrimEnd(), structured);
    }
}

/// <summary>Recovery checklist shown after an incident (data only).</summary>
public static class RecoveryChecklist
{
    public static readonly IReadOnlyList<string> Items = new[]
    {
        "1. Internet band / Wi-Fi disconnect karein (isolate network) agar hamla jaari lagay.",
        "2. PC Agent mein STOP dabayein taake koi remote command na chal sakay.",
        "3. Windows Defender se Full Scan chalain (Windows Security > Virus & threat protection).",
        "4. Kisi saaf (clean) device se ahem passwords badlein — is PC se nahi.",
        "5. Facebook/Gmail waghera ke tamam sessions revoke karein (Log out of all devices) aur 2FA on karein.",
        "6. Startup apps aur recently installed apps check karein, mashkook cheez uninstall karein.",
        "7. Evidence export karke FIA Cyber Crime Wing / platform ko report karein.",
        "8. Zaroorat paray to saaf backup se restore karein.",
    };
}

public sealed record IpLookupResult(
    string Ip, bool LookupOk, string? City, string? Region, string? Country,
    string? Isp, bool Approximate, string Note);

/// <summary>
/// Approximate IP geolocation/ISP from a public no-key endpoint (ipapi.co).
/// Labelled approximate + VPN/proxy-aware; graceful offline failure.
/// Exact identity behind an IP needs police/court via the ISP.
/// </summary>
public sealed class IpLookupClient
{
    public const string NoteText =
        "Yeh maloomat takhmini (approximate) hain — VPN/proxy ho to ghalat ho sakti hain. " +
        "IP ke peeche asal naam/pata sirf police/court ISP se le sakti hai.";

    private readonly Func<string, CancellationToken, Task<(int Status, string Body)>> _fetch;

    public IpLookupClient(Func<string, CancellationToken, Task<(int, string)>>? fetch = null) =>
        _fetch = fetch ?? DefaultFetchAsync;

    private static async Task<(int, string)> DefaultFetchAsync(string ip, CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PcAgent/" + AppVersion.Current);
            using var resp = await http.GetAsync($"https://ipapi.co/{ip}/json/", ct)
                .ConfigureAwait(false);
            return ((int)resp.StatusCode,
                await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch { return (0, ""); }
    }

    public static bool IsPrivateOrLocal(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length == 4)
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 192 && b[1] == 168) || b[0] == 169 && b[1] == 254;
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal;
    }

    public async Task<IpLookupResult> LookupAsync(string ipText, CancellationToken ct = default)
    {
        if (!IPAddress.TryParse((ipText ?? "").Trim(), out var ip))
            throw new AgentException(ErrorCodes.InvalidCommand, "Valid IP address nahi hai: " + ipText);
        var ipString = ip.ToString();
        if (IsPrivateOrLocal(ip))
            return new IpLookupResult(ipString, false, null, null, null, null, true,
                "Yeh local/private IP hai (ghar/office network), internet par iski location nahi milti. " + NoteText);
        try
        {
            var (status, body) = await _fetch(ipString, ct).ConfigureAwait(false);
            if (status != 200)
                return new IpLookupResult(ipString, false, null, null, null, null, true,
                    $"IP lookup nahi ho saka (HTTP {status}); internet check karein. " + NoteText);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string? Get(string name) =>
                root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString() : null;
            if (root.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.True)
                return new IpLookupResult(ipString, false, null, null, null, null, true,
                    "IP lookup service ne jawab nahi diya. " + NoteText);
            return new IpLookupResult(ipString, true,
                Get("city"), Get("region"), Get("country_name"), Get("org"), true, NoteText);
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return new IpLookupResult(ipString, false, null, null, null, null, true,
                "IP lookup fail ho gaya (offline?). " + NoteText);
        }
    }
}

public sealed record EvidenceExportResult(string ZipPath, string Sha256, long SizeBytes);

/// <summary>
/// One-tap evidence zip for FIA Cyber Crime Wing / platform abuse reports:
/// security log, activity log excerpt, report.txt (timeline/IPs/hashes,
/// complainant placeholders), hashes.txt, optional screenshot.
/// Contains NO secrets (settings/secret files are never included).
/// </summary>
public static class EvidenceExporter
{
    public static EvidenceExportResult Export(
        string? securityLogPath, string? activityLogPath, string destZipPath,
        byte[]? screenshotPng = null, string deviceName = "")
    {
        var staging = Path.Combine(Path.GetTempPath(),
            "pcagent-evidence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var included = new List<string>();
            var events = new List<SecurityEvent>();

            if (securityLogPath is not null && File.Exists(securityLogPath))
            {
                var dest = Path.Combine(staging, "security-log.jsonl");
                File.Copy(securityLogPath, dest);
                included.Add("security-log.jsonl");
                foreach (var line in File.ReadAllLines(dest))
                {
                    try
                    {
                        var ev = JsonSerializer.Deserialize<SecurityEvent>(line, JsonUtil.Options);
                        if (ev is not null) events.Add(ev);
                    }
                    catch { }
                }
            }
            if (activityLogPath is not null && File.Exists(activityLogPath))
            {
                var lines = File.ReadAllLines(activityLogPath).TakeLast(500);
                File.WriteAllLines(Path.Combine(staging, "activity-log-excerpt.jsonl"), lines);
                included.Add("activity-log-excerpt.jsonl");
            }
            if (screenshotPng is { Length: > 0 })
            {
                File.WriteAllBytes(Path.Combine(staging, "screenshot.png"), screenshotPng);
                included.Add("screenshot.png");
            }

            // hashes.txt over everything except itself and report (report embeds hashes too)
            var hashLines = new List<string>();
            foreach (var name in included)
            {
                var hash = Sha256Hex(File.ReadAllBytes(Path.Combine(staging, name)));
                hashLines.Add($"{hash}  {name}");
            }
            File.WriteAllLines(Path.Combine(staging, "hashes.txt"), hashLines);

            var report = BuildReport(events, hashLines, deviceName);
            File.WriteAllText(Path.Combine(staging, "report.txt"), report, Encoding.UTF8);
            included.Add("hashes.txt");
            included.Add("report.txt");

            var destDir = Path.GetDirectoryName(Path.GetFullPath(destZipPath));
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
            if (File.Exists(destZipPath)) File.Delete(destZipPath);
            ZipFile.CreateFromDirectory(staging, destZipPath, CompressionLevel.Optimal, false);
            var zipBytes = File.ReadAllBytes(destZipPath);
            return new EvidenceExportResult(destZipPath, Sha256Hex(zipBytes), zipBytes.Length);
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    public static string Sha256Hex(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string BuildReport(List<SecurityEvent> events,
        List<string> hashLines, string deviceName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("PC AGENT — SECURITY INCIDENT REPORT");
        sb.AppendLine("FIA Cyber Crime Wing / platform abuse report ke liye");
        sb.AppendLine(new string('=', 60));
        sb.AppendLine();
        sb.AppendLine("COMPLAINANT (shikayat karne wala) — khud bharein:");
        sb.AppendLine("  Naam: ______________________________");
        sb.AppendLine("  CNIC: ______________________________");
        sb.AppendLine("  Mobile: ____________________________");
        sb.AppendLine("  Email: _____________________________");
        sb.AppendLine("  Pata: ______________________________");
        sb.AppendLine();
        sb.AppendLine($"Device: {deviceName}");
        sb.AppendLine($"Report banayi gayi: {PktTime.Format(DateTimeOffset.UtcNow)} " +
                      $"(UTC {DateTimeOffset.UtcNow:o})");
        sb.AppendLine($"Kul security events: {events.Count}");
        sb.AppendLine();
        sb.AppendLine("INCIDENT SUMMARY:");
        sb.AppendLine("  Mere PC par lage PC Agent ne neeche diye gaye waqiat record kiye.");
        sb.AppendLine("  Har koshish agent ne reject ki; koi ghair-majaz command nahi chala.");
        sb.AppendLine("  IP address ke peeche asal shakhs ki shanakht sirf police/court");
        sb.AppendLine("  ISP se qanooni amal ke zariye le sakti hai.");
        sb.AppendLine();
        sb.AppendLine("TIMELINE (PKT + UTC, source IP, category):");
        foreach (var ev in events)
        {
            sb.AppendLine($"  {ev.TimePkt} | UTC {ev.TimeUtc} | {ev.Category} " +
                          $"[{ev.Severity}] | IP: {ev.SourceIp ?? "-"} | " +
                          $"Account/Device: {ev.AccountOrDevice ?? "-"} | {ev.Detail}");
        }
        sb.AppendLine();
        sb.AppendLine("SOURCE IPs:");
        foreach (var ip in events.Where(e => e.SourceIp is not null)
                     .Select(e => e.SourceIp!).Distinct())
            sb.AppendLine("  " + ip);
        sb.AppendLine();
        sb.AppendLine("SHA-256 HASHES (saboot files ki):");
        foreach (var line in hashLines) sb.AppendLine("  " + line);
        sb.AppendLine();
        sb.AppendLine("Note: Is export mein koi password/secret shamil nahi hai.");
        return sb.ToString();
    }
}

/// <summary>
/// Security alerts ka saaf Roman Urdu khulasa UI ke liye (v0.5.1:
/// raw English technical text aur duplicate rows khatam). Ek jaisay
/// alerts (category + IP) jama ho kar count ke saath aate hain; raw
/// detail sirf evidence/raw log mein rehti hai.
/// </summary>
public static class SecurityAlertSummary
{
    public static string CategoryWords(string category) => category switch
    {
        "failed_pairing" => "Ghalat pairing code ki koshish roki gayi",
        "unknown_device" => "Anjaan device ne jurne ki koshish ki, reject kar diya",
        "auth_failure" => "Ghalat pehchan wala command roka gaya",
        "suspicious_process_heuristic" =>
            "Ek mashkook app nazar aayi (pakka saboot nahi)",
        "ip_blocked" => "Hamla-awar ka IP block kar diya gaya",
        "login_local_only" => "Bahir se login ki koshish roki gayi",
        "paired" => "Muse is PC se jur gaya",
        "unpaired" => "Pairing khatam kar di gayi",
        "permission_changed" => "Ijazat badli gayi",
        "transport_error" => "Rabtay mein rukawat aayi",
        "schedule_due" => "Schedule wala kaam waqt par aaya",
        "proactive_checkin" => "Check-in report bheji gayi",
        _ when category.StartsWith("health_") => "PC health ka record bana",
        _ when category.StartsWith("care_") => "PC ke khyal ka record bana",
        _ when category.Contains("fail") || category.Contains("error") =>
            "Ek kaam nahi ho saka, record bana liya gaya",
        _ => "Ek security record bana liya gaya",
    };

    public static string SeverityWords(string severity) => severity switch
    {
        "high" => "khatra",
        "medium" => "dhyan dein",
        _ => "maloomat",
    };

    /// <summary>Duplicate jama karke saaf lines, naya sab se upar.</summary>
    public static List<string> Lines(IEnumerable<SecurityEvent> events)
    {
        var order = new List<string>();
        var groups = new Dictionary<string,
            (SecurityEvent Latest, int Count)>();
        foreach (var ev in events)
        {
            var key = ev.Category + "|" + (ev.SourceIp ?? "");
            if (groups.TryGetValue(key, out var g))
                groups[key] = (g.Latest, g.Count + 1);
            else
            {
                groups[key] = (ev, 1);
                order.Add(key);
            }
        }
        // Waqt ki tartib (naya pehle); ek hi waqt walay alerts
        // dictionary tartib mein (v0.6.1).
        order.Sort((x, y) =>
        {
            var c = string.Compare(groups[y].Latest.TimeUtc,
                groups[x].Latest.TimeUtc, StringComparison.Ordinal);
            return c != 0 ? c : DictionaryOrder.Compare(
                CategoryWords(groups[x].Latest.Category),
                CategoryWords(groups[y].Latest.Category));
        });
        return order.Select(key =>
        {
            var (ev, count) = groups[key];
            var line = $"{ev.TimePkt} — {CategoryWords(ev.Category)}" +
                $" ({SeverityWords(ev.Severity)})" +
                (ev.SourceIp is null ? "" : $" — IP {ev.SourceIp}");
            return count > 1 ? line + $"  (×{count})" : line;
        }).ToList();
    }
}
