using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// Append-only JSONL activity log (PROTOCOL.md section 4.5).
/// The entry shape deliberately has NO field that could carry secrets,
/// clipboard content, typed text, screenshot data or file contents —
/// redaction is structural, not a filter that can be bypassed.
/// </summary>
public sealed class ActivityLog
{
    private readonly string _path;
    private readonly object _lock = new();

    public ActivityLog(string path)
    {
        _path = path;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
        }
        catch { /* log folder na bane to bhi app khule */ }
    }

    public string FilePath => _path;

    public sealed class Entry
    {
        [JsonPropertyName("timeUtc")] public string TimeUtc { get; set; } = "";
        [JsonPropertyName("commandId")] public string CommandId { get; set; } = "";
        [JsonPropertyName("type")] public string Type { get; set; } = "";
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("errorCode")] public string? ErrorCode { get; set; }
        [JsonPropertyName("durationMs")] public long DurationMs { get; set; }
        /// <summary>Policy/sensitive category only — never the offending text.</summary>
        [JsonPropertyName("category")] public string? Category { get; set; }
        /// <summary>"chat" | "voice" | "local" — where the command came from.</summary>
        [JsonPropertyName("origin")] public string? Origin { get; set; }
        /// <summary>Asal kaam ka saaf naam (task title / app naam).
        /// Sirf mehfooz label — script, password, file content,
        /// typed text kabhi nahi (v0.5.1 recent-work fix).</summary>
        [JsonPropertyName("label")] public string? Label { get; set; }
    }

    public void Append(string commandId, string type, bool ok, string? errorCode,
        long durationMs, string? category = null, string? origin = null,
        string? label = null)
    {
        var entry = new Entry
        {
            TimeUtc = DateTimeOffset.UtcNow.ToString("o"),
            CommandId = Sanitize(commandId, 64),
            Type = Sanitize(type, 64),
            Ok = ok,
            ErrorCode = errorCode is null ? null : Sanitize(errorCode, 64),
            DurationMs = durationMs,
            Category = category is null ? null : Sanitize(category, 64),
            Origin = origin is null ? null : Sanitize(origin, 16),
            Label = string.IsNullOrWhiteSpace(label)
                ? null : Sanitize(label.Trim(), 80),
        };
        var line = JsonSerializer.Serialize(entry, JsonUtil.Options);
        lock (_lock)
        {
            try { File.AppendAllText(_path, line + "\n"); }
            catch { /* logging must never crash a command */ }
        }
    }

    private static string Sanitize(string value, int max)
    {
        var clean = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray());
        return clean.Length <= max ? clean : clean[..max];
    }

    /// <summary>Last N raw lines for the UI log view.</summary>
    public string[] ReadTail(int maxLines = 200)
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_path)) return Array.Empty<string>();
                // v0.5.1: poori file har refresh par parhna UI ko
                // rokta tha (page switch blank/ghost). Sirf aakhri
                // hissa parho — har line ke liye generous jagah.
                using var fs = new FileStream(_path, FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite);
                var want = (long)Math.Max(1, maxLines) * 1024;
                var start = Math.Max(0, fs.Length - want);
                fs.Seek(start, SeekOrigin.Begin);
                using var reader = new StreamReader(fs);
                var text = reader.ReadToEnd();
                var lines = text.Split('\n')
                    .Select(l => l.TrimEnd('\r'))
                    .Where(l => l.Length > 0).ToArray();
                if (start > 0 && lines.Length > 0)
                    lines = lines[1..]; // pehli adhoori line chhor do
                return lines.Length <= maxLines ? lines : lines[^maxLines..];
            }
            catch { return Array.Empty<string>(); }
        }
    }

    /// <summary>One recent-work row for the Home "recent kaam" list:
    /// plain Roman Urdu words + time + ok. No raw command text/secrets
    /// can appear here (the log entry shape has no such field).</summary>
    public sealed record RecentWorkItem(string TimeUtc, string TimePkt,
        string Type, bool Ok, string PlainText);

    /// <summary>Last N entries, newest first, in plain words.
    /// Corrupt lines are skipped, never crash the UI.</summary>
    public List<RecentWorkItem> RecentWork(int count = 20)
    {
        var items = new List<RecentWorkItem>();
        var tail = ReadTail(Math.Max(1, count) * 2);
        Array.Reverse(tail);
        foreach (var line in tail)
        {
            if (items.Count >= count) break;
            try
            {
                var entry = JsonSerializer.Deserialize<Entry>(
                    line, JsonUtil.Options);
                if (entry is null || string.IsNullOrEmpty(entry.Type))
                    continue;
                var pkt = DateTimeOffset.TryParse(entry.TimeUtc, out var at)
                    ? PktTime.Format(at) : "";
                items.Add(new RecentWorkItem(entry.TimeUtc, pkt, entry.Type,
                    entry.Ok, PlainActivity.Describe(entry.Type, entry.Ok, entry.Label)));
            }
            catch { /* corrupt line: skip */ }
        }
        // Waqt ki tartib (naya pehle); ek hi waqt walay naam
        // dictionary tartib mein (v0.6.1).
        return items
            .OrderByDescending(i => i.TimeUtc, StringComparer.Ordinal)
            .ThenBy(i => i.PlainText, DictionaryOrder.Comparer)
            .ToList();
    }
}
