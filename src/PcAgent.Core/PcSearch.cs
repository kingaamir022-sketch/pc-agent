namespace PcAgent.Core;

/// <summary>
/// v0.11.0 foran search (Aamir: "jo kuch kha jata hy forn
/// search krky dy dty ho, yah bi tumhari trha forn forn kam
/// kary"). Apps/files/settings/processes/windows/screen
/// elements sab parallel dhoondho, pehla natija jaldi, kul
/// gintee saath, har hisse ka waqt naapa hua. Local index cache
/// (apps/settings/files) taake dobara search pal bhar mein ho.
/// </summary>
public sealed record SearchHit(
    string Kind,        // app|file|setting|process|window|element
    string Name,
    string Detail,
    string? Path,
    int Score);

public static class SearchRank
{
    public static int Score(string name, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return 0;
        if (string.Equals(name, query,
                StringComparison.OrdinalIgnoreCase)) return 100;
        if (name.StartsWith(query,
                StringComparison.OrdinalIgnoreCase)) return 80;
        // Har lafz query se shuru ho (masalan "pc agent").
        var words = name.Split(new[] { ' ', '-', '_', '.' },
            StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(query,
                StringComparison.OrdinalIgnoreCase))) return 60;
        if (name.Contains(query,
                StringComparison.OrdinalIgnoreCase)) return 40;
        // Query ke saaray lafz naam mein hon.
        var qWords = query.Split(' ',
            StringSplitOptions.RemoveEmptyEntries);
        if (qWords.Length > 1 && qWords.All(qw =>
                name.Contains(qw,
                    StringComparison.OrdinalIgnoreCase)))
            return 30;
        return -1;
    }

    public static List<SearchHit> Rank(
        IEnumerable<SearchHit> hits, int max) =>
        hits.Where(h => h.Score >= 0)
            .OrderByDescending(h => h.Score)
            .ThenBy(h => h.Name.Length)
            .ThenBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();
}

/// <summary>Windows Settings ke aam pages — naam se dhoond kar
/// ms-settings: link se kholo, menu mein bhatakna khatm.</summary>
public static class SettingsCatalog
{
    public static readonly IReadOnlyList<(string Name, string Uri)>
        Pages = new[]
        {
            ("Display", "ms-settings:display"),
            ("Sound", "ms-settings:sound"),
            ("Notifications", "ms-settings:notifications"),
            ("Bluetooth", "ms-settings:bluetooth"),
            ("Wi-Fi", "ms-settings:network-wifi"),
            ("Network", "ms-settings:network"),
            ("Apps", "ms-settings:appsfeatures"),
            ("Default apps", "ms-settings:defaultapps"),
            ("Startup apps", "ms-settings:startupapps"),
            ("Storage", "ms-settings:storagesense"),
            ("Power & battery", "ms-settings:powersleep"),
            ("Windows Update", "ms-settings:windowsupdate"),
            ("Privacy", "ms-settings:privacy"),
            ("Accounts", "ms-settings:yourinfo"),
            ("Sign-in options", "ms-settings:signinoptions"),
            ("Personalization", "ms-settings:personalization"),
            ("Background", "ms-settings:personalization-background"),
            ("Themes", "ms-settings:themes"),
            ("Taskbar", "ms-settings:taskbar"),
            ("Date & time", "ms-settings:dateandtime"),
            ("Language", "ms-settings:regionlanguage"),
            ("Keyboard", "ms-settings:typing"),
            ("Mouse", "ms-settings:mousetouchpad"),
            ("Printers", "ms-settings:printers"),
            ("About", "ms-settings:about"),
            ("Recovery", "ms-settings:recovery"),
            ("Security", "ms-settings:windowsdefender"),
            ("Firewall", "ms-settings:windowsdefender-firewall"),
            ("Accessibility", "ms-settings:easeofaccess"),
            ("Clipboard", "ms-settings:clipboard"),
            ("Multitasking", "ms-settings:multitasking"),
            ("Night light", "ms-settings:nightlight"),
            ("HDR", "ms-settings:display-advanced"),
            ("Proxy", "ms-settings:network-proxy"),
            ("VPN", "ms-settings:network-vpn"),
            ("Airplane mode", "ms-settings:network-airplanemode"),
            ("Mobile hotspot", "ms-settings:network-mobilehotspot"),
            ("Camera privacy", "ms-settings:privacy-webcam"),
            ("Microphone privacy", "ms-settings:privacy-microphone"),
            ("Location privacy", "ms-settings:privacy-location"),
        };

    public static List<SearchHit> Search(string query) =>
        Pages.Select(pg => new SearchHit("setting", pg.Name,
                pg.Uri, pg.Uri, SearchRank.Score(pg.Name, query)))
            .Where(h => h.Score >= 0)
            .ToList();
}

/// <summary>Chhota TTL cache: apps/files index bar bar disk se
/// na parho. Waqt guzray to khud taza.</summary>
public sealed class TtlCache<T>
{
    private readonly object _lock = new();
    private readonly TimeSpan _ttl;
    private readonly Func<DateTimeOffset> _clock;
    private T? _value;
    private DateTimeOffset _at;

    public TtlCache(TimeSpan ttl,
        Func<DateTimeOffset>? clock = null)
    {
        _ttl = ttl;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public bool TryGet(out T? value)
    {
        lock (_lock)
        {
            if (_value is not null &&
                _clock() - _at < _ttl)
            {
                value = _value;
                return true;
            }
            value = default;
            return false;
        }
    }

    public void Set(T value)
    {
        lock (_lock)
        {
            _value = value;
            _at = _clock();
        }
    }

    public void Invalidate()
    {
        lock (_lock) _value = default;
    }
}
