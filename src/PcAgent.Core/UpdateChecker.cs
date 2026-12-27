using System.Text.Json;

namespace PcAgent.Core;

/// <summary>Minimal semver compare (major.minor.patch[-prerelease]).</summary>
public static class SemVer
{
    public static bool TryParse(string? text, out (int Major, int Minor, int Patch, string Pre) version)
    {
        version = (0, 0, 0, "");
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s[1..];
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        string pre = "";
        int dash = s.IndexOf('-');
        if (dash >= 0) { pre = s[(dash + 1)..]; s = s[..dash]; }
        var parts = s.Split('.');
        if (parts.Length is < 1 or > 3) return false;
        var nums = new int[3];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], out nums[i]) || nums[i] < 0) return false;
        version = (nums[0], nums[1], nums[2], pre);
        return true;
    }

    /// <summary>Negative if a &lt; b, 0 if equal, positive if a &gt; b. Unparseable = older.</summary>
    public static int Compare(string? a, string? b)
    {
        bool okA = TryParse(a, out var va);
        bool okB = TryParse(b, out var vb);
        if (!okA && !okB) return 0;
        if (!okA) return -1;
        if (!okB) return 1;
        int c = va.Major.CompareTo(vb.Major);
        if (c != 0) return c;
        c = va.Minor.CompareTo(vb.Minor);
        if (c != 0) return c;
        c = va.Patch.CompareTo(vb.Patch);
        if (c != 0) return c;
        // A release outranks its prereleases; prereleases compare lexically (good enough here).
        if (va.Pre == vb.Pre) return 0;
        if (va.Pre == "") return 1;
        if (vb.Pre == "") return -1;
        return string.Compare(va.Pre, vb.Pre, StringComparison.OrdinalIgnoreCase);
    }
}

public enum UpdateState { Unknown, UpToDate, UpdateAvailable, CheckFailed }

public sealed record UpdateCheckResult(
    UpdateState State,
    string CurrentVersion,
    string? LatestVersion,
    string? InstallerUrl,
    string? InstallerName,
    string Message,
    DateTimeOffset CheckedAt,
    bool FromCache,
    // v0.9.8: release asset ka size + SHA-256 (API digest),
    // download verify ke liye. Fallback par maloom nahi.
    long? InstallerSize = null,
    string? InstallerSha256 = null);

/// <summary>
/// GitHub Releases update check. Truthful states: a failed/offline/404 check
/// is CheckFailed, never silently "up to date". Fresh check on demand;
/// cached results are only reused within the TTL and are labelled FromCache.
/// </summary>
public sealed class UpdateChecker
{
    public const string Repo = "kingaamir022-sketch/pc-agent";
    public static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);

    // v0.10.6: ek nakam check par rukna nahi. API, phir release-page
    // fallback, phir thodi dair baad khud dobara — kul 3 koshishen.
    // Screenshot wala "Parameter is not valid" jaisa English andar ka
    // error user ko kabhi nahi dikhega; wajah Roman Urdu mein hogi.
    public const int MaxAttempts = 3;
    public static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromSeconds(1.2), TimeSpan.FromSeconds(3)];

    // GitHub API bina User-Agent ke 403 deta hai, aur bina token ke
    // rate-limit (403/429) bhi aam hai — dono par sahi headers lazmi
    // hain, phir bhi rukay to release page wala fallback chalta hai.
    public static string UserAgentValue => "PcAgent/" +
        new string(AppVersion.Current
            .Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
            .ToArray());
    public const string ApiAccept = "application/vnd.github+json";
    public const string ApiVersion = "2022-11-28";
    public const string DownloadAccept = "application/octet-stream";

    /// <summary>Returns (HTTP status, body). Status 0 = network failure.</summary>
    private readonly Func<CancellationToken, Task<(int Status, string Body)>> _fetch;
    /// <summary>Fallback: (status, Location header). Status 0 = network fail.</summary>
    private readonly Func<CancellationToken, Task<(int Status, string Location)>> _fallback;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UpdateCheckResult? _cache;

    public UpdateChecker(
        Func<CancellationToken, Task<(int, string)>>? fetch = null,
        Func<DateTimeOffset>? clock = null,
        Func<CancellationToken, Task<(int, string)>>? fallback = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _fetch = fetch ?? DefaultFetchAsync;
        _fallback = fallback ?? DefaultFallbackAsync;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _delay = delay ?? Task.Delay;
    }

    private static HttpClient NewHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentValue);
        http.DefaultRequestHeaders.Accept.ParseAdd(ApiAccept);
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", ApiVersion);
        return http;
    }

    private static async Task<(int, string)> DefaultFetchAsync(CancellationToken ct)
    {
        try
        {
            using var http = NewHttp();
            using var resp = await http.GetAsync(
                $"https://api.github.com/repos/{Repo}/releases/latest", ct).ConfigureAwait(false);
            var bytes = await resp.Content
                .ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (bytes.Length > 2 * 1024 * 1024)
                return (0, "");
            return ((int)resp.StatusCode,
                System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (0, ""); // offline / DNS / timeout — handled truthfully by caller
        }
    }

    /// <summary>
    /// API ruk jaye (403/429 rate-limit) to github.com ka release page:
    /// /releases/latest seedha /releases/tag/vX.Y.Z par redirect karta
    /// hai — wahan se version parh kar installer ka pata ban jata hai.
    /// API quota is par nahi lagta.
    /// </summary>
    private static async Task<(int, string)> DefaultFallbackAsync(CancellationToken ct)
    {
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgentValue);
            http.DefaultRequestHeaders.Accept.ParseAdd("text/html");
            using var resp = await http.GetAsync(
                $"https://github.com/{Repo}/releases/latest", ct).ConfigureAwait(false);
            return ((int)resp.StatusCode,
                resp.Headers.Location?.ToString() ?? "");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (0, "");
        }
    }

    /// <summary>Release page ke redirect se version, warna null.</summary>
    public static string? VersionFromReleaseLocation(string? location)
    {
        if (string.IsNullOrWhiteSpace(location)) return null;
        const string marker = "/releases/tag/";
        int at = location.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var tag = location[(at + marker.Length)..]
            .Split('/', '?', '#')[0];
        try { tag = Uri.UnescapeDataString(tag); }
        catch { return null; }
        tag = tag.Trim().TrimStart('v', 'V');
        return SemVer.TryParse(tag, out _) ? tag : null;
    }

    public static string InstallerUrlFor(string version) =>
        $"https://github.com/{Repo}/releases/download/v{version}/PC-Agent-{version}-Setup.exe";

    private async Task<UpdateCheckResult?> FallbackAsync(
        string current, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            var (_, location) = await _fallback(ct).ConfigureAwait(false);
            var latest = VersionFromReleaseLocation(location);
            if (latest is null) return null;
            return SemVer.Compare(latest, current) > 0
                ? new UpdateCheckResult(UpdateState.UpdateAvailable, current, latest,
                    InstallerUrlFor(latest), $"PC-Agent-{latest}-Setup.exe",
                    $"Naya version {latest} available hai.", now, false)
                : new UpdateCheckResult(UpdateState.UpToDate, current, latest,
                    InstallerUrlFor(latest), $"PC-Agent-{latest}-Setup.exe",
                    "Aap ke paas sab se naya version hai.", now, false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch { return null; }
    }

    /// <summary>Andar ka English exception user ko nahi dikhana.
    /// Wajah hamesha saaf Roman Urdu mein, asal exception message
    /// (masalan "Parameter is not valid") kabhi shamil nahi.</summary>
    public static string RomanUrduFailure(Exception? ex = null) => ex switch
    {
        HttpRequestException =>
            "Internet ya GitHub se rabta nahi ho saka, is liye " +
            "update check nahi ho saka.",
        TaskCanceledException or TimeoutException =>
            "GitHub ne waqt par jawab nahi diya, is liye update " +
            "check nahi ho saka.",
        JsonException =>
            "GitHub ka jawab samajh nahi aya, is liye update " +
            "check nahi ho saka.",
        _ =>
            "App ke andar update check mein masla aya, is liye " +
            "check mukammal nahi ho saka.",
    };

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion,
        bool forceFresh = false, CancellationToken ct = default)
    {
        // Ek waqt mein ek hi check: khamosh auto-check aur button
        // wala check takra kar cache/UI kharab na karein.
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await CheckCoreAsync(currentVersion, forceFresh, ct)
                .ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task<UpdateCheckResult> CheckCoreAsync(
        string currentVersion, bool forceFresh, CancellationToken ct)
    {
        var now = _clock();
        if (!SemVer.TryParse(currentVersion, out _))
            return Failed(currentVersion, now,
                "App ka mojooda version samajh nahi aya, is liye " +
                "update check nahi ho saka.");
        if (!forceFresh && _cache is not null && now - _cache.CheckedAt < CacheTtl)
            return _cache with { FromCache = true };

        UpdateCheckResult? result = null;
        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            bool retryable = true;
            try
            {
                var (status, body) = await _fetch(ct)
                    .ConfigureAwait(false);
                if (status == 200)
                {
                    result = ParseRelease(currentVersion, body, _clock());
                    if (result.State != UpdateState.CheckFailed)
                        break;
                    // Jawab kharab/installer ghayab: doosra rasta.
                    result = await FallbackAsync(
                        currentVersion, _clock(), ct)
                        .ConfigureAwait(false) ?? result;
                    if (result.State != UpdateState.CheckFailed)
                        break;
                }
                else if (status == 404)
                {
                    // Release page se bhi tasdeeq; 404 dobara
                    // koshish se nahi badlega, is liye retry nahi.
                    result = await FallbackAsync(
                        currentVersion, _clock(), ct)
                        .ConfigureAwait(false)
                        ?? Failed(currentVersion, _clock(),
                            "Abhi koi naya update publish nahi hua. " +
                            "Doosre raste se bhi check kar liya hai.");
                    retryable = false;
                    break;
                }
                else
                {
                    // 0 offline/timeout, 403/429 rate-limit, 5xx ya
                    // koi aur HTTP masla: pehle release-page fallback.
                    var fallback = await FallbackAsync(
                        currentVersion, _clock(), ct)
                        .ConfigureAwait(false);
                    if (fallback is not null)
                    {
                        result = fallback;
                        break;
                    }
                    result = Failed(currentVersion, _clock(), status switch
                    {
                        403 or 429 =>
                            "GitHub ne abhi update check rok diya hai " +
                            "(rate-limit), is liye check nahi ho saka.",
                        0 =>
                            "Internet nahi mila ya GitHub ne jawab " +
                            "nahi diya, is liye update check nahi " +
                            "ho saka.",
                        >= 500 =>
                            "GitHub ki taraf se masla aya, is liye " +
                            "update check nahi ho saka.",
                        _ =>
                            "GitHub se update ki maloomat nahi mili, " +
                            "is liye check nahi ho saka.",
                    });
                }
            }
            catch (OperationCanceledException)
                when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Timeout wala OperationCanceledException bhi yahan:
                // woh user ki cancel nahi, dobara koshish hogi.
                var fallback = await FallbackAsync(
                    currentVersion, _clock(), ct)
                    .ConfigureAwait(false);
                if (fallback is not null)
                {
                    result = fallback;
                    break;
                }
                result = Failed(currentVersion, _clock(),
                    RomanUrduFailure(ex));
            }

            if (!retryable || attempt == MaxAttempts) break;
            await _delay(RetryDelays[attempt - 1], ct)
                .ConfigureAwait(false);
        }

        result ??= Failed(currentVersion, _clock(),
            RomanUrduFailure());
        if (result.State == UpdateState.CheckFailed)
        {
            if (!result.Message.Contains("Doosre raste"))
                result = result with
                {
                    Message = result.Message +
                    $" App ne khud {MaxAttempts} dafa koshish ki hai; " +
                        "thodi dair baad khud dobara koshish karegi, " +
                        "aap chahein to Update Check dobara dabaa sakte hain.",
                };
            // A failed check must not overwrite a good cache with
            // "up to date", but the failure is reported truthfully.
            if (_cache is not null)
                result = result with
                {
                    LatestVersion = _cache.LatestVersion,
                };
        }
        else
        {
            _cache = result;
        }
        return result;
    }

    private static string? Str(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private UpdateCheckResult Failed(string current, DateTimeOffset now, string message) =>
        new(UpdateState.CheckFailed, current, null, null, null, message, now, false);

    private UpdateCheckResult ParseRelease(string current, string body, DateTimeOffset now)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var tag = Str(root, "tag_name");
            if (string.IsNullOrWhiteSpace(tag) || !SemVer.TryParse(tag, out _))
                return Failed(current, now, "Release ka version samajh nahi aya.");
            string? installerUrl = null, installerName = null;
            long? installerSize = null;
            string? installerSha256 = null;
            if (root.TryGetProperty("assets", out var assets) &&
                assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = Str(asset, "name");
                    var url = Str(asset, "browser_download_url");
                    if (name is null || url is null) continue;
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        // Prefer a Setup/installer asset over a portable exe.
                        if (installerUrl is null ||
                            name.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("install", StringComparison.OrdinalIgnoreCase))
                        {
                            installerUrl = url; installerName = name;
                            installerSize =
                                asset.TryGetProperty("size", out var sz) &&
                                sz.ValueKind == JsonValueKind.Number &&
                                sz.TryGetInt64(out var size) && size > 0
                                    ? size : null;
                            var digest = Str(asset, "digest");
                            if (digest is not null &&
                                digest.StartsWith("sha256:",
                                    StringComparison.OrdinalIgnoreCase))
                                digest = digest[7..];
                            installerSha256 =
                                digest is { Length: 64 } &&
                                digest.All(c => Uri.IsHexDigit(c))
                                    ? digest.ToLowerInvariant()
                                    : null;
                        }
                    }
                }
            }
            var latest = tag.Trim().TrimStart('v', 'V');
            if (SemVer.Compare(latest, current) > 0 &&
                    installerUrl is null)
                return Failed(current, now,
                    "Naya version " + latest + " hai magar us ka " +
                    "installer file nahi mila; thodi dair baad " +
                    "dobara check karein.");
            return SemVer.Compare(latest, current) > 0
                ? new UpdateCheckResult(UpdateState.UpdateAvailable, current, latest,
                    installerUrl, installerName,
                    $"Naya version {latest} available hai.", now, false,
                    installerSize, installerSha256)
                : new UpdateCheckResult(UpdateState.UpToDate, current, latest,
                    installerUrl, installerName,
                    "Aap ke paas sab se naya version hai.", now, false,
                    installerSize, installerSha256);
        }
        catch (Exception ex)
        {
            return Failed(current, now, RomanUrduFailure(
                ex is JsonException ? ex : new JsonException()));
        }
    }
}
