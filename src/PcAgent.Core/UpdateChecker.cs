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

    // GitHub API bina User-Agent ke 403 deta hai, aur bina token ke
    // rate-limit (403/429) bhi aam hai — dono par sahi headers lazmi
    // hain, phir bhi rukay to release page wala fallback chalta hai.
    public static string UserAgentValue => "PcAgent/" + AppVersion.Current;
    public const string ApiAccept = "application/vnd.github+json";
    public const string ApiVersion = "2022-11-28";
    public const string DownloadAccept = "application/octet-stream";

    /// <summary>Returns (HTTP status, body). Status 0 = network failure.</summary>
    private readonly Func<CancellationToken, Task<(int Status, string Body)>> _fetch;
    /// <summary>Fallback: (status, Location header). Status 0 = network fail.</summary>
    private readonly Func<CancellationToken, Task<(int Status, string Location)>> _fallback;
    private readonly Func<DateTimeOffset> _clock;
    private UpdateCheckResult? _cache;

    public UpdateChecker(
        Func<CancellationToken, Task<(int, string)>>? fetch = null,
        Func<DateTimeOffset>? clock = null,
        Func<CancellationToken, Task<(int, string)>>? fallback = null)
    {
        _fetch = fetch ?? DefaultFetchAsync;
        _fallback = fallback ?? DefaultFallbackAsync;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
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
        tag = Uri.UnescapeDataString(tag).Trim().TrimStart('v', 'V');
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
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion,
        bool forceFresh = false, CancellationToken ct = default)
    {
        var now = _clock();
        if (!forceFresh && _cache is not null && now - _cache.CheckedAt < CacheTtl)
            return _cache with { FromCache = true };

        UpdateCheckResult result;
        try
        {
            var (status, body) = await _fetch(ct).ConfigureAwait(false);
            // 403/429 = GitHub rate-limit (bina token hadd chhoti hai):
            // release page se version parho, woh bhi na chale to saaf
            // batao ke thodi dair baad dobara koshish karein.
            if (status is 403 or 429)
            {
                result = await FallbackAsync(currentVersion, now, ct)
                    .ConfigureAwait(false)
                    ?? Failed(currentVersion, now,
                        "GitHub ne abhi update check rok diya hai " +
                        "(rate-limit). Thodi dair baad dobara " +
                        "koshish karein.");
            }
            else
            {
                result = status switch
                {
                    200 => ParseRelease(currentVersion, body, now),
                    404 => Failed(currentVersion, now,
                        "Abhi koi release publish nahi hui (GitHub 404). No release published yet."),
                    0 => Failed(currentVersion, now,
                        "Internet nahi mila, update check nahi ho saka. Offline — could not check."),
                    _ => await FallbackAsync(currentVersion, now, ct)
                            .ConfigureAwait(false)
                        ?? Failed(currentVersion, now,
                            $"Update check fail hua (GitHub HTTP {status}). " +
                            "Thodi dair baad dobara koshish karein."),
                };
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            result = Failed(currentVersion, now, "Update check fail: " + ex.Message);
        }

        // A failed check must not overwrite a good cache with "up to date",
        // but the failure itself is what we report now (truthful state).
        if (result.State != UpdateState.CheckFailed) _cache = result;
        else if (_cache is not null)
            result = result with { LatestVersion = _cache.LatestVersion };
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
        catch (Exception ex) when (ex is JsonException
            or InvalidOperationException)
        {
            return Failed(current, now, "GitHub jawab samajh nahi aya (bad JSON).");
        }
    }
}
