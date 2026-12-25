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
    bool FromCache);

/// <summary>
/// GitHub Releases update check. Truthful states: a failed/offline/404 check
/// is CheckFailed, never silently "up to date". Fresh check on demand;
/// cached results are only reused within the TTL and are labelled FromCache.
/// </summary>
public sealed class UpdateChecker
{
    public const string Repo = "kingaamir022-sketch/pc-agent";
    public static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);

    /// <summary>Returns (HTTP status, body). Status 0 = network failure.</summary>
    private readonly Func<CancellationToken, Task<(int Status, string Body)>> _fetch;
    private readonly Func<DateTimeOffset> _clock;
    private UpdateCheckResult? _cache;

    public UpdateChecker(
        Func<CancellationToken, Task<(int, string)>>? fetch = null,
        Func<DateTimeOffset>? clock = null)
    {
        _fetch = fetch ?? DefaultFetchAsync;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    private static async Task<(int, string)> DefaultFetchAsync(CancellationToken ct)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PcAgent/" + AppVersion.Current);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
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
            result = status switch
            {
                200 => ParseRelease(currentVersion, body, now),
                404 => Failed(currentVersion, now,
                    "Abhi koi release publish nahi hui (GitHub 404). No release published yet."),
                0 => Failed(currentVersion, now,
                    "Internet nahi mila, update check nahi ho saka. Offline — could not check."),
                _ => Failed(currentVersion, now,
                    $"Update check fail hua (GitHub HTTP {status})."),
            };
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
                    $"Naya version {latest} available hai.", now, false)
                : new UpdateCheckResult(UpdateState.UpToDate, current, latest,
                    installerUrl, installerName,
                    "Aap ke paas sab se naya version hai.", now, false);
        }
        catch (Exception ex) when (ex is JsonException
            or InvalidOperationException)
        {
            return Failed(current, now, "GitHub jawab samajh nahi aya (bad JSON).");
        }
    }
}
