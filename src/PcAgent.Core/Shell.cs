using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcAgent.Core;

/// <summary>
/// Muse-like shell layer (user rule 2026-12-24): "agent ko banana yani
/// jaisay ab chal raha hai woh bhi is mein add karna" — the PC Agent app
/// should feel like Muse does now: named chats per task, memory of user
/// rules, goals/tracked work, schedules, proactive check-ins, approval
/// cards and progress reports.
///
/// Honest scope: the Muse brain stays in Muse (via the secure
/// relay/controller). This local app is the hands + shell on the PC; it
/// does NOT contain an embedded Muse model and never claims to.
/// </summary>
public sealed class ShellChat
{
    [JsonPropertyName("chatId")] public string ChatId { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("workspaceId")] public string WorkspaceId { get; set; } = "";
    [JsonPropertyName("isMain")] public bool IsMain { get; set; }
    [JsonPropertyName("archived")] public bool Archived { get; set; }
    [JsonPropertyName("createdAtUtc")] public string CreatedAtUtc { get; set; } = "";
    [JsonPropertyName("updatedAtUtc")] public string UpdatedAtUtc { get; set; } = "";
}

public sealed class ShellChatMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("timeUtc")] public string TimeUtc { get; set; } = "";
}

public sealed class ShellMemoryEntry
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("value")] public string Value { get; set; } = "";
    [JsonPropertyName("updatedAtUtc")] public string UpdatedAtUtc { get; set; } = "";
}

public sealed class ShellGoal
{
    [JsonPropertyName("goalId")] public string GoalId { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("state")] public string State { get; set; } = "active";
    [JsonPropertyName("completedCount")] public long CompletedCount { get; set; }
    [JsonPropertyName("totalCount")] public long TotalCount { get; set; }
    [JsonPropertyName("nextStep")] public string NextStep { get; set; } = "";
    [JsonPropertyName("blockedOn")] public string BlockedOn { get; set; } = "";
    [JsonPropertyName("updatedAtUtc")] public string UpdatedAtUtc { get; set; } = "";
}

public sealed class ShellSchedule
{
    [JsonPropertyName("scheduleId")] public string ScheduleId { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    /// <summary>once | daily | weekly | interval (times are PKT).</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "once";
    [JsonPropertyName("timePkt")] public string TimePkt { get; set; } = "09:00";
    [JsonPropertyName("dayOfWeek")] public int DayOfWeek { get; set; }
    [JsonPropertyName("intervalMinutes")] public int IntervalMinutes { get; set; } = 60;
    [JsonPropertyName("nextRunUtc")] public string NextRunUtc { get; set; } = "";
    [JsonPropertyName("commandType")] public string CommandType { get; set; } = "";
    [JsonPropertyName("approvedScope")] public bool ApprovedScope { get; set; }
    [JsonPropertyName("sensitive")] public bool Sensitive { get; set; }
    [JsonPropertyName("cancelled")] public bool Cancelled { get; set; }
    [JsonPropertyName("lastRunUtc")] public string? LastRunUtc { get; set; }
    [JsonPropertyName("missedRuns")] public int MissedRuns { get; set; }
}

public sealed class ShellApproval
{
    [JsonPropertyName("approvalId")] public string ApprovalId { get; set; } = "";
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    [JsonPropertyName("sensitive")] public bool Sensitive { get; set; }
    /// <summary>pending | approved | denied | expired</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("createdAtUtc")] public string CreatedAtUtc { get; set; } = "";
    [JsonPropertyName("expiresAtUtc")] public string ExpiresAtUtc { get; set; } = "";
    [JsonPropertyName("decidedAtUtc")] public string? DecidedAtUtc { get; set; }
}

public sealed class ShellProactiveSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("quietStartPkt")] public string QuietStartPkt { get; set; } = "23:00";
    [JsonPropertyName("quietEndPkt")] public string QuietEndPkt { get; set; } = "07:00";
    [JsonPropertyName("lastSummaryKey")] public string LastSummaryKey { get; set; } = "";
    [JsonPropertyName("lastSentSlot")] public string LastSentSlot { get; set; } = "";
}

public sealed class ShellStoreDocument
{
    [JsonPropertyName("chats")] public List<ShellChat> Chats { get; set; } = new();
    [JsonPropertyName("memory")] public List<ShellMemoryEntry> Memory { get; set; } = new();
    [JsonPropertyName("goals")] public List<ShellGoal> Goals { get; set; } = new();
    [JsonPropertyName("schedules")] public List<ShellSchedule> Schedules { get; set; } = new();
    [JsonPropertyName("approvals")] public List<ShellApproval> Approvals { get; set; } = new();
    [JsonPropertyName("proactive")] public ShellProactiveSettings Proactive { get; set; } = new();
}

/// <summary>
/// Shell state manager. Chat history lives in one file per chat under
/// &lt;root&gt;/chats/&lt;chatId&gt;.jsonl — chats never mix. Memory is
/// redacted and local-edit-only; secrets/passwords are never stored.
/// </summary>
public sealed class ShellManager
{
    private readonly ProtectedJsonStore<ShellStoreDocument> _store;
    private readonly string _rootDir;
    private readonly Func<DateTimeOffset> _clock;

    public ShellManager(ProtectedJsonStore<ShellStoreDocument> store,
        string rootDir, Func<DateTimeOffset>? clock = null)
    {
        _store = store;
        _rootDir = rootDir;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        // Startup kabhi na ruke (v0.5.3): folder/seed/DPAPI-save
        // fail ho to shell khali halat se khul jaye.
        try
        {
            Directory.CreateDirectory(Path.Combine(_rootDir, "chats"));
        }
        catch { }
        try { EnsureMainChatAndSeedMemory(); } catch { }
    }

    private DateTimeOffset Now => _clock();
    private string NowUtc => Now.ToString("o");

    private void EnsureMainChatAndSeedMemory()
    {
        _store.Update(doc =>
        {
            if (!doc.Chats.Any(c => c.IsMain))
            {
                doc.Chats.Add(new ShellChat
                {
                    ChatId = "main",
                    Name = "Main Chat",
                    IsMain = true,
                    CreatedAtUtc = NowUtc,
                    UpdatedAtUtc = NowUtc,
                });
            }
            // Durable user rules (seeded once, editable locally).
            void Seed(string key, string value)
            {
                if (!doc.Memory.Any(m => m.Key == key))
                    doc.Memory.Add(new ShellMemoryEntry
                    {
                        Key = key, Value = value, UpdatedAtUtc = NowUtc,
                    });
            }
            Seed("language", "Roman Urdu (Latin script), Devanagari/Hindi nahi");
            Seed("completion_rule",
                "Shuru kiya gaya approved kaam complete hoga; login expiry " +
                "sirf naya kaam rokegi, chal raha kaam nahi");
            // v0.5.1 stale-text fix: purani seed (serious par shutdown)
            // maujooda rule se badal do — shutdown sirf bohat bade
            // khatray par, baaki har masla solve hoga. User ki apni
            // badli hui value ko haath nahi lagana.
            var healthEntry = doc.Memory.FirstOrDefault(
                m => m.Key == "health_alerts");
            const string oldHealthSeed =
                "Serious kharabi par 3 alerts, jawab na mile to mehfooz " +
                "auto-shutdown; boot par pehle problem solve, phir resume";
            const string newHealthSeed =
                "Masla mile to agent pehle khud solve karegi; PC sirf " +
                "bohat bade khatray par 3 alerts ke baad band hoga; " +
                "boot par pehle problem solve, phir ruka kaam resume";
            if (healthEntry is null)
                Seed("health_alerts", newHealthSeed);
            else if (healthEntry.Value == oldHealthSeed)
            {
                healthEntry.Value = newHealthSeed;
                healthEntry.UpdatedAtUtc = NowUtc;
            }
            Seed("login_rule",
                "Login sirf app mein Gmail+password se hota hai; " +
                "password chat mein kabhi nahi likhna");
            Seed("voice_rule",
                "Voice sirf aam kaam; security/sensitive kaam chat + fresh login se");
        });
    }

    // ---------------- chats (isolated per task/workspace) ----------------

    private string ChatHistoryPath(string chatId) =>
        Path.Combine(_rootDir, "chats",
            string.Concat(chatId.Where(c => char.IsLetterOrDigit(c) || c == '-'))
            + ".jsonl");

    public ShellChat CreateChat(string name, string workspaceId = "")
    {
        var chat = new ShellChat
        {
            ChatId = Guid.NewGuid().ToString(),
            Name = CheckpointRedactor.Clean(name, 120),
            WorkspaceId = CheckpointRedactor.Clean(workspaceId, 64),
            CreatedAtUtc = NowUtc,
            UpdatedAtUtc = NowUtc,
        };
        if (chat.Name.Length == 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Chat ka naam lazmi hai.");
        _store.Update(doc => doc.Chats.Add(chat));
        File.WriteAllText(ChatHistoryPath(chat.ChatId), "");
        return chat;
    }

    public List<ShellChat> ListChats(bool includeArchived = false) =>
        _store.Load().Chats
            .Where(c => includeArchived || !c.Archived)
            .OrderByDescending(c => c.IsMain)
            .ThenBy(c => c.Name, DictionaryOrder.Comparer).ToList();

    private ShellChat RequireChat(string chatId) =>
        _store.Load().Chats.FirstOrDefault(c => c.ChatId == chatId)
        ?? throw new AgentException(ErrorCodes.NotFound,
            "Chat nahi mili: " + chatId);

    public ShellChat RenameChat(string chatId, string name)
    {
        RequireChat(chatId);
        ShellChat? result = null;
        _store.Update(doc =>
        {
            result = doc.Chats.First(c => c.ChatId == chatId);
            result.Name = CheckpointRedactor.Clean(name, 120);
            result.UpdatedAtUtc = NowUtc;
        });
        return result!;
    }

    public ShellChat ArchiveChat(string chatId)
    {
        var chat = RequireChat(chatId);
        if (chat.IsMain)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Main Chat archive nahi hoti.");
        ShellChat? result = null;
        _store.Update(doc =>
        {
            result = doc.Chats.First(c => c.ChatId == chatId);
            result.Archived = true;
            result.UpdatedAtUtc = NowUtc;
        });
        return result!;
    }

    public ShellChatMessage PostChatMessage(string chatId, string role, string text)
    {
        RequireChat(chatId);
        var message = new ShellChatMessage
        {
            Role = role is "assistant" or "system" ? role : "user",
            Text = CheckpointRedactor.Clean(text, 8000),
            TimeUtc = NowUtc,
        };
        File.AppendAllText(ChatHistoryPath(chatId),
            JsonSerializer.Serialize(message, JsonUtil.Options) + "\n");
        _store.Update(doc =>
        {
            var chat = doc.Chats.First(c => c.ChatId == chatId);
            chat.UpdatedAtUtc = NowUtc;
        });
        return message;
    }

    public List<ShellChatMessage> ChatHistory(string chatId, int limit = 100)
    {
        RequireChat(chatId);
        var path = ChatHistoryPath(chatId);
        if (!File.Exists(path)) return new List<ShellChatMessage>();
        return File.ReadLines(path)
            .Select(line =>
            {
                try
                {
                    return JsonSerializer.Deserialize<ShellChatMessage>(
                        line, JsonUtil.Options);
                }
                catch { return null; }
            })
            .Where(m => m is not null).Cast<ShellChatMessage>()
            .TakeLast(Math.Clamp(limit, 1, 1000)).ToList();
    }

    // ---------------- memory / preferences (local-only edit) ----------------

    public List<ShellMemoryEntry> ListMemory() =>
        _store.Load().Memory
            .OrderBy(m => m.Key, DictionaryOrder.Comparer).ToList();

    private static readonly string[] SecretKeyHints =
        { "password", "otp", "secret", "token", "apikey", "api_key",
          "credential", "pin" };

    public ShellMemoryEntry SetMemoryLocal(string key, string value)
    {
        var cleanKey = CheckpointRedactor.Clean(key, 80).ToLowerInvariant()
            .Replace(' ', '_');
        if (cleanKey.Length == 0 ||
            SecretKeyHints.Any(h => cleanKey.Contains(h)))
            throw new AgentException(ErrorCodes.LocalOnly,
                "Memory mein password/secret kabhi save nahi hota.");
        var entry = new ShellMemoryEntry
        {
            Key = cleanKey,
            Value = CheckpointRedactor.Clean(value, 1000),
            UpdatedAtUtc = NowUtc,
        };
        _store.Update(doc =>
        {
            doc.Memory.RemoveAll(m => m.Key == cleanKey);
            doc.Memory.Add(entry);
        });
        return entry;
    }

    // ---------------- goals / tracked work ----------------

    public ShellGoal CreateGoal(string title, long totalCount = 0,
        string nextStep = "")
    {
        var goal = new ShellGoal
        {
            GoalId = Guid.NewGuid().ToString(),
            Title = CheckpointRedactor.Clean(title, 300),
            TotalCount = Math.Max(0, totalCount),
            NextStep = CheckpointRedactor.Clean(nextStep, 500),
            UpdatedAtUtc = NowUtc,
        };
        if (goal.Title.Length == 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Goal ka title lazmi hai.");
        _store.Update(doc => doc.Goals.Add(goal));
        return goal;
    }

    public List<ShellGoal> ListGoals() =>
        _store.Load().Goals
            .OrderBy(g => g.Title, DictionaryOrder.Comparer).ToList();

    public ShellGoal UpdateGoal(string goalId, long? completedCount = null,
        long? totalCount = null, string? nextStep = null,
        string? blockedOn = null, string? state = null)
    {
        ShellGoal? result = null;
        _store.Update(doc =>
        {
            result = doc.Goals.FirstOrDefault(g => g.GoalId == goalId)
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Goal nahi mila: " + goalId);
            if (completedCount is not null)
                result.CompletedCount = Math.Max(0, completedCount.Value);
            if (totalCount is not null)
                result.TotalCount = Math.Max(0, totalCount.Value);
            if (nextStep is not null)
                result.NextStep = CheckpointRedactor.Clean(nextStep, 500);
            if (blockedOn is not null)
                result.BlockedOn = CheckpointRedactor.Clean(blockedOn, 300);
            if (state is not null)
                result.State = state is "active" or "paused" or "done" or "blocked"
                    ? state : result.State;
            result.UpdatedAtUtc = NowUtc;
        });
        return result!;
    }

    // ---------------- schedules (PKT, approved scope only) ----------------

    public ShellSchedule CreateSchedule(string title, string kind,
        string timePkt, int dayOfWeek, int intervalMinutes,
        string commandType, bool approvedScope, bool sensitive)
    {
        if (sensitive && !approvedScope)
            throw new AgentException(ErrorCodes.ApprovalRequired,
                "Sensitive schedule sirf approved scope mein banega.");
        var schedule = new ShellSchedule
        {
            ScheduleId = Guid.NewGuid().ToString(),
            Title = CheckpointRedactor.Clean(title, 300),
            Kind = kind is "once" or "daily" or "weekly" or "interval"
                ? kind : "once",
            TimePkt = NormalizeTime(timePkt),
            DayOfWeek = Math.Clamp(dayOfWeek, 0, 6),
            IntervalMinutes = Math.Clamp(intervalMinutes, 5, 10080),
            CommandType = CheckpointRedactor.Clean(commandType, 64),
            ApprovedScope = approvedScope,
            Sensitive = sensitive,
        };
        schedule.NextRunUtc = ComputeNextRun(schedule, Now).ToString("o");
        _store.Update(doc => doc.Schedules.Add(schedule));
        return schedule;
    }

    private static string NormalizeTime(string timePkt)
    {
        var parts = (timePkt ?? "").Split(':');
        if (parts.Length == 2 &&
            int.TryParse(parts[0], out var h) && h is >= 0 and <= 23 &&
            int.TryParse(parts[1], out var m) && m is >= 0 and <= 59)
            return $"{h:00}:{m:00}";
        return "09:00";
    }

    /// <summary>Next run in UTC for a PKT (UTC+5) wall-clock schedule.</summary>
    public DateTimeOffset ComputeNextRun(ShellSchedule s, DateTimeOffset fromUtc)
    {
        if (s.Kind == "interval")
            return fromUtc.AddMinutes(
                Math.Clamp(s.IntervalMinutes, 1, 60 * 24 * 365));
        var pkt = fromUtc.ToOffset(TimeSpan.FromHours(5));
        var time = NormalizeTime(s.TimePkt ?? "");
        var parts = time.Split(':');
        var candidate = new DateTimeOffset(pkt.Year, pkt.Month, pkt.Day,
            int.Parse(parts[0]), int.Parse(parts[1]), 0, TimeSpan.FromHours(5));
        if (s.Kind == "weekly")
        {
            var day = Math.Clamp(s.DayOfWeek, 0, 6);
            for (var i = 0; i < 8 &&
                     ((int)candidate.DayOfWeek != day ||
                      candidate <= pkt); i++)
                candidate = candidate.AddDays(1);
            return candidate.ToUniversalTime();
        }
        if (candidate <= pkt) candidate = candidate.AddDays(1);
        return candidate.ToUniversalTime();
    }

    public List<ShellSchedule> ListSchedules() =>
        _store.Load().Schedules.Where(s => !s.Cancelled)
            .OrderBy(s => s.NextRunUtc)
            .ThenBy(s => s.Title, DictionaryOrder.Comparer).ToList();

    public ShellSchedule CancelSchedule(string scheduleId)
    {
        ShellSchedule? result = null;
        _store.Update(doc =>
        {
            result = doc.Schedules.FirstOrDefault(s => s.ScheduleId == scheduleId)
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Schedule nahi mila: " + scheduleId);
            result.Cancelled = true;
        });
        return result!;
    }

    /// <summary>
    /// Due schedules + missed-run catch-up: a missed run fires ONCE
    /// (never a burst), then the schedule advances to its next future
    /// slot. One-time schedules missed by &gt;24h are skipped (logged in
    /// MissedRuns) instead of running stale work.
    /// </summary>
    public List<ShellSchedule> TickSchedules(DateTimeOffset? at = null)
    {
        var now = at ?? Now;
        var due = new List<ShellSchedule>();
        _store.Update(doc =>
        {
            foreach (var s in doc.Schedules.Where(s => !s.Cancelled))
            {
                if (!DateTimeOffset.TryParse(s.NextRunUtc, out var next) ||
                    next > now)
                    continue;
                var missedBy = now - next;
                if (s.Kind == "once" && missedBy > TimeSpan.FromHours(24))
                {
                    s.MissedRuns++;
                    s.Cancelled = true;
                    continue;
                }
                if (missedBy > TimeSpan.FromMinutes(5)) s.MissedRuns++;
                due.Add(s);
                s.LastRunUtc = now.ToString("o");
                if (s.Kind == "once") s.Cancelled = true;
                else s.NextRunUtc = ComputeNextRun(s, now).ToString("o");
            }
        });
        return due;
    }

    // ---------------- approvals (cards in app) ----------------

    public ShellApproval CreateApproval(string action, string detail,
        bool sensitive, int expiresMinutes = 30)
    {
        var approval = new ShellApproval
        {
            ApprovalId = Guid.NewGuid().ToString(),
            Action = CheckpointRedactor.Clean(action, 200),
            Detail = CheckpointRedactor.Clean(detail, 1000),
            Sensitive = sensitive,
            CreatedAtUtc = NowUtc,
            ExpiresAtUtc = Now.AddMinutes(
                Math.Clamp(expiresMinutes, 1, 1440)).ToString("o"),
        };
        _store.Update(doc => doc.Approvals.Add(approval));
        return approval;
    }

    public List<ShellApproval> ListApprovals(bool pendingOnly = true)
    {
        SweepExpiredApprovals();
        return _store.Load().Approvals
            .Where(a => !pendingOnly || a.Status == "pending")
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenBy(a => a.Action, DictionaryOrder.Comparer).ToList();
    }

    private void SweepExpiredApprovals()
    {
        _store.Update(doc =>
        {
            foreach (var a in doc.Approvals.Where(a => a.Status == "pending"))
            {
                if (DateTimeOffset.TryParse(a.ExpiresAtUtc, out var exp) &&
                    exp <= Now)
                    a.Status = "expired";
            }
        });
    }

    public ShellApproval DecideApproval(string approvalId, bool approve,
        bool freshSession, bool local)
    {
        SweepExpiredApprovals();
        ShellApproval? result = null;
        _store.Update(doc =>
        {
            result = doc.Approvals.FirstOrDefault(a => a.ApprovalId == approvalId)
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Approval nahi mili: " + approvalId);
            if (result.Status != "pending")
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "Yeh approval pehle hi " + result.Status + " hai.");
            if (approve && result.Sensitive && !local && !freshSession)
                throw new AgentException(ErrorCodes.LoginFreshRequired,
                    "Sensitive approval ke liye app mein Gmail+password se fresh login lazmi hai.");
            result.Status = approve ? "approved" : "denied";
            result.DecidedAtUtc = NowUtc;
        });
        return result!;
    }

    // ---------------- proactive check-ins ----------------

    public ShellProactiveSettings Proactive => _store.Load().Proactive;

    public ShellProactiveSettings ConfigureProactiveLocal(bool enabled,
        string quietStartPkt, string quietEndPkt)
    {
        ShellProactiveSettings? result = null;
        _store.Update(doc =>
        {
            doc.Proactive.Enabled = enabled;
            doc.Proactive.QuietStartPkt = NormalizeTime(quietStartPkt);
            doc.Proactive.QuietEndPkt = NormalizeTime(quietEndPkt);
            result = doc.Proactive;
        });
        return result!;
    }

    private static bool InQuietHours(DateTimeOffset pkt, string start, string end)
    {
        var now = pkt.Hour * 60 + pkt.Minute;
        int Parse(string t)
        {
            var p = NormalizeTime(t).Split(':');
            return int.Parse(p[0]) * 60 + int.Parse(p[1]);
        }
        int s = Parse(start), e = Parse(end);
        return s <= e ? now >= s && now < e : now >= s || now < e;
    }

    /// <summary>
    /// Meaningful-update gate: enabled, not STOP, not quiet hours, in a
    /// morning/afternoon/evening slot, and the summary actually changed
    /// since the last sent check-in (no spam).
    /// </summary>
    public bool ShouldSendProactive(string summaryKey, bool stopped,
        DateTimeOffset? at = null)
    {
        var settings = Proactive;
        if (!settings.Enabled || stopped) return false;
        var pkt = (at ?? Now).ToOffset(TimeSpan.FromHours(5));
        if (InQuietHours(pkt, settings.QuietStartPkt, settings.QuietEndPkt))
            return false;
        string? slot = pkt.Hour switch
        {
            >= 7 and < 10 => "morning",
            >= 13 and < 16 => "afternoon",
            >= 19 and < 22 => "evening",
            _ => null,
        };
        if (slot is null) return false;
        var slotKey = pkt.ToString("yyyy-MM-dd") + ":" + slot;
        if (settings.LastSentSlot == slotKey) return false;
        if (settings.LastSummaryKey == summaryKey) return false;
        _store.Update(doc =>
        {
            doc.Proactive.LastSentSlot = slotKey;
            doc.Proactive.LastSummaryKey = summaryKey;
        });
        return true;
    }

    public string BuildProactiveSummary(string healthSummary,
        int pausedTasks, int queuedReports)
    {
        var goals = ListGoals().Where(g => g.State == "active").ToList();
        var lines = new List<string>
        {
            "Assalam-o-Alaikum Aamir, PC Agent check-in:",
            "Health: " + healthSummary,
            $"Ruka hua kaam: {pausedTasks} | Tayyar reports: {queuedReports}",
        };
        foreach (var g in goals.Take(5))
            lines.Add($"Goal: {g.Title} — {g.CompletedCount}" +
                      (g.TotalCount > 0 ? $"/{g.TotalCount}" : "") +
                      (g.NextStep.Length > 0 ? $" | Agla step: {g.NextStep}" : "") +
                      (g.BlockedOn.Length > 0 ? $" | Ruka hai: {g.BlockedOn}" : ""));
        return string.Join("\n", lines);
    }
}
