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
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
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
    }

    public void Append(string commandId, string type, bool ok, string? errorCode,
        long durationMs, string? category = null, string? origin = null)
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
                var lines = File.ReadAllLines(_path);
                return lines.Length <= maxLines ? lines : lines[^maxLines..];
            }
            catch { return Array.Empty<string>(); }
        }
    }
}
