using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PcAgent.Core;

/// <summary>
/// Durable task checkpoints (user resume rule, 2026-12-24): if the user is
/// unavailable for ~1 hour mid-task, the verified session expires, the task
/// is safely paused at the current step, and after a fresh Gmail
/// login in the app work resumes exactly where it stopped — completed steps are
/// never re-executed.
///
/// Storage: one JSON document per store, written atomically. On Windows the
/// app passes DPAPI protect/unprotect delegates so the file is protected at
/// rest; on other platforms (tests) it is plain JSON. Redaction is applied
/// to every free-text field before it is stored: OTPs, passwords, API keys,
/// tokens, clipboard/typed-secret material and screenshot/base64 blobs are
/// never persisted in a checkpoint.
/// </summary>
public static class CheckpointRedactor
{
    private static readonly Regex[] SecretPatterns =
    {
        new(@"\b(otp|verification code|one[- ]time code|tasdeeqi code)\b[^\n]{0,30}\b\d{6}\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b\d{6}\b[^\n]{0,30}\b(otp|verification code|one[- ]time code)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(password|passwd|pwd|api[-_ ]?key|secret|token|bearer|authorization)\b\s*[:=]\s*\S+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(sk-[A-Za-z0-9_-]{16,}|ghp_[A-Za-z0-9]{20,}|xox[baprs]-[A-Za-z0-9-]{10,})\b",
            RegexOptions.Compiled),
        // Long base64 blobs (screenshots / file contents) never belong here.
        new(@"[A-Za-z0-9+/]{200,}={0,2}", RegexOptions.Compiled),
    };

    public static string Clean(string? value, int maxLength = 2000)
    {
        var text = new string((value ?? "")
            .Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray());
        foreach (var rx in SecretPatterns)
            text = rx.Replace(text, "[redacted]");
        text = text.Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    public static List<string> CleanList(IEnumerable<string>? values, int maxItems = 50) =>
        (values ?? Enumerable.Empty<string>())
            .Select(v => Clean(v, 500))
            .Where(v => v.Length > 0)
            .Take(maxItems)
            .ToList();
}

/// <summary>
/// Generic protected-JSON document store. The app injects DPAPI
/// protect/unprotect; tests use identity. Corrupt/missing file = empty
/// document, never a crash.
/// </summary>
public sealed class ProtectedJsonStore<T> where T : new()
{
    private readonly string _path;
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;
    private readonly object _lock = new();
    private T? _cache;

    public ProtectedJsonStore(string path,
        Func<byte[], byte[]>? protect = null,
        Func<byte[], byte[]>? unprotect = null)
    {
        _path = path;
        _protect = protect ?? (b => b);
        _unprotect = unprotect ?? (b => b);
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
        }
        catch { /* folder na bane to bhi app khule (v0.5.3) */ }
    }

    public string FilePath => _path;
    /// <summary>Kharab file .bak mein gayi ho to us ka path.</summary>
    public string? QuarantinedPath { get; private set; }
    /// <summary>Aakhri load/save error (type+message, secret nahi).</summary>
    public string? LastError { get; private set; }

    public T Load()
    {
        lock (_lock)
        {
            if (_cache is not null) return _cache;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (File.Exists(_path))
                    {
                        if (new FileInfo(_path).Length >
                                64 * 1024 * 1024)
                            throw new InvalidDataException(
                                "state file bohat bari hai");
                        var plain = _unprotect(
                            File.ReadAllBytes(_path));
                        var doc = JsonSerializer.Deserialize<T>(
                            Encoding.UTF8.GetString(plain),
                            JsonUtil.Options);
                        if (doc is not null)
                        {
                            _cache = doc;
                            return doc;
                        }
                    }
                    break;
                }
                catch (IOException ex)
                {
                    // File lock/AV scan = kharab NAHI: dobara try,
                    // quarantine bilkul nahi (audit critical).
                    LastError = ex.GetType().Name + ": " +
                        ex.Message;
                    if (attempt < 2) Thread.Sleep(150);
                }
                catch (Exception ex)
                {
                    // Asal kharab/DPAPI-fail: .bak mehfooz, default.
                    LastError = ex.GetType().Name + ": " +
                        ex.Message;
                    QuarantinedPath =
                        StartupGuard.QuarantineFile(_path);
                    break;
                }
            }
            _cache = new T();
            return _cache;
        }
    }

    /// <summary>Save kabhi throw nahi karta (v0.5.3): DPAPI/disk
    /// fail ho to false, app chalti rahe. Login setup is false ko
    /// dekh kar saaf mana karta hai, jhooti kamyabi nahi.</summary>
    public bool Save(T doc)
    {
        lock (_lock)
        {
            try
            {
                var json = JsonSerializer.Serialize(doc,
                    JsonUtil.Options);
                var tmp = _path + ".tmp";
                File.WriteAllBytes(tmp,
                    _protect(Encoding.UTF8.GetBytes(json)));
                File.Move(tmp, _path, overwrite: true);
                // Cache sirf kamyab save ke baad: fail par memory
                // mein jhooti "save ho gaya" halat nahi.
                _cache = doc;
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }
    }

    /// <summary>Mutate + persist under one lock; returns the document.</summary>
    public T Update(Action<T> mutate)
    {
        lock (_lock)
        {
            var doc = Load();
            // Aadhi mutation save-fail par cache mein na rahe:
            // pehle copy, fail par wapas.
            T? backup = default;
            try
            {
                backup = JsonSerializer.Deserialize<T>(
                    JsonSerializer.Serialize(doc, JsonUtil.Options),
                    JsonUtil.Options);
            }
            catch { }
            mutate(doc);
            // v0.9.3 fast open: tabdeeli hi na hui ho to DPAPI +
            // disk write bilkul nahi. Har launch par shell seed
            // jaisay no-op Update poori file dobara likhte thay —
            // startup ke raaste mein fazool disk kaam tha.
            var unchanged = false;
            try
            {
                unchanged = backup is not null &&
                    JsonSerializer.Serialize(doc, JsonUtil.Options) ==
                    JsonSerializer.Serialize(backup, JsonUtil.Options);
            }
            catch { }
            if (unchanged)
            {
                _cache = doc;
                return _cache;
            }
            if (!Save(doc) && backup is not null)
                _cache = backup;
            return _cache!;
        }
    }
}

public static class TaskStatuses
{
    public const string Active = "active";
    public const string Paused = "paused";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";
    public const string Failed = "failed";
}

public static class StepStatuses
{
    public const string Pending = "pending";
    public const string Current = "current";
    public const string Done = "done";
    public const string Failed = "failed";
    /// <summary>Interrupted mid-execution: outcome unknown, must verify
    /// before any retry — never blindly repeated.</summary>
    public const string Uncertain = "uncertain";
}

public sealed class TaskStep
{
    [JsonPropertyName("index")] public int Index { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("detail")] public string Detail { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = StepStatuses.Pending;
    /// <summary>Command type this step will run, when known (sensitivity check).</summary>
    [JsonPropertyName("commandType")] public string CommandType { get; set; } = "";
    [JsonPropertyName("sensitive")] public bool Sensitive { get; set; }
    /// <summary>External source used (e.g. chatgpt thumbnail, elevenlabs voice).</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    /// <summary>v0.6.8 workflow: is step ka connector maqsad
    /// (title/script/thumbnail/clips/voice/edit/storage/upload...).
    /// Jo cheez jis maqsad ke liye connect ho, kaam wahi se.</summary>
    [JsonPropertyName("connectorPurpose")] public string ConnectorPurpose { get; set; } = "";
    /// <summary>v0.6.8 approval gate: "" = koi gate nahi, warna
    /// title-ok | script-ok | paid-approval | destination-choice.
    /// Gate wala step gateApproved ke baghair complete nahi hota.</summary>
    [JsonPropertyName("approvalGate")] public string ApprovalGate { get; set; } = "";
    [JsonPropertyName("gateApproved")] public bool GateApproved { get; set; }
    [JsonPropertyName("costCredits")] public double CostCredits { get; set; }
    [JsonPropertyName("outputPath")] public string OutputPath { get; set; } = "";
    /// <summary>Policy checklist items verified for this step (script step).</summary>
    [JsonPropertyName("policyChecklist")] public List<string> PolicyChecklist { get; set; } = new();
    [JsonPropertyName("startedAtUtc")] public string? StartedAtUtc { get; set; }
    [JsonPropertyName("finishedAtUtc")] public string? FinishedAtUtc { get; set; }
    [JsonPropertyName("note")] public string Note { get; set; } = "";
}

public sealed class TaskPath
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "source"; // source | output
    [JsonPropertyName("path")] public string Path { get; set; } = "";
}

/// <summary>v0.6.8 workflow approval gates (user tartib): title OK,
/// script OK, paid/credits approval, save destination choice.
/// Gate wala step approval ke baghair complete nahi hota; voice
/// se gate approve nahi hota (dispatcher rokta hai).</summary>
public static class ApprovalGates
{
    public const string TitleOk = "title-ok";
    public const string ScriptOk = "script-ok";
    public const string PaidApproval = "paid-approval";
    public const string DestinationChoice = "destination-choice";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    { TitleOk, ScriptOk, PaidApproval, DestinationChoice };

    public static string Normalize(string? gate)
    {
        var g = (gate ?? "").Trim().ToLowerInvariant();
        return All.Contains(g) ? g : "";
    }

    public static string Label(string? gate) => Normalize(gate) switch
    {
        TitleOk => "Title OK approval (cloud AI title final ho to aage)",
        ScriptOk => "Script OK approval (cloud AI script final ho to aage)",
        PaidApproval => "Paid/credits approval (kharcha pehle dikhao)",
        DestinationChoice => "Save ki jagah select karo (Muse/Drive/PC folder/YouTube/Facebook)",
        _ => "",
    };
}

/// <summary>Video ban jaye to kahan jaye — Aamir select karta hai.</summary>
public static class SaveDestinations
{
    public const string Muse = "muse";
    public const string GoogleDrive = "google-drive";
    public const string PcFolder = "pc-folder";
    public const string YouTube = "youtube";
    public const string Facebook = "facebook";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    { Muse, GoogleDrive, PcFolder, YouTube, Facebook };

    public static string Normalize(string? destination)
    {
        var d = (destination ?? "").Trim().ToLowerInvariant();
        return All.Contains(d) ? d : "";
    }
}

public sealed class TaskRecord
{
    [JsonPropertyName("taskId")] public string TaskId { get; set; } = "";
    [JsonPropertyName("workspaceId")] public string WorkspaceId { get; set; } = "";
    /// <summary>v0.7.2: yeh kaam kis channel ke liye hai — pipeline
    /// sirf isi channel ke connectors use karegi, mismatch rok.</summary>
    [JsonPropertyName("channelId")] public string ChannelId { get; set; } = "";
    [JsonPropertyName("channelName")] public string ChannelName { get; set; } = "";
    /// <summary>v0.7.3 upload tarikh (yyyy-MM-dd): video isi
    /// tarikh upload hogi, tarikh folder bhi yahi naam.
    /// Khali = purana kaam, calendar mein nahi aata.</summary>
    [JsonPropertyName("uploadDate")] public string UploadDate { get; set; } = "";
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("goalSummary")] public string GoalSummary { get; set; } = "";
    [JsonPropertyName("origin")] public string Origin { get; set; } = "chat";
    [JsonPropertyName("status")] public string Status { get; set; } = TaskStatuses.Active;
    [JsonPropertyName("steps")] public List<TaskStep> Steps { get; set; } = new();
    [JsonPropertyName("currentStepIndex")] public int CurrentStepIndex { get; set; }
    [JsonPropertyName("paths")] public List<TaskPath> Paths { get; set; } = new();
    /// <summary>What approval the task is waiting for, if any ("" = none).</summary>
    [JsonPropertyName("pendingApproval")] public string PendingApproval { get; set; } = "";
    [JsonPropertyName("pausedReason")] public string PausedReason { get; set; } = "";
    [JsonPropertyName("lastVerifiedStateSummary")] public string LastVerifiedStateSummary { get; set; } = "";
    [JsonPropertyName("createdAtUtc")] public string CreatedAtUtc { get; set; } = "";
    [JsonPropertyName("updatedAtUtc")] public string UpdatedAtUtc { get; set; } = "";
    [JsonPropertyName("pausedAtUtc")] public string? PausedAtUtc { get; set; }
    [JsonPropertyName("resumedAtUtc")] public string? ResumedAtUtc { get; set; }
    /// <summary>Authorization scope recorded at task start (user correction
    /// 2026-12-24): an already-started, already-approved task runs to
    /// completion inside this scope even if the login session expires.
    /// Expiry blocks only NEW tasks/commands and NEW sensitive approvals.</summary>
    [JsonPropertyName("approvedStepIndexes")] public List<int> ApprovedStepIndexes { get; set; } = new();
    [JsonPropertyName("approvedSensitive")] public bool ApprovedSensitive { get; set; }
    [JsonPropertyName("approvedCostCredits")] public double ApprovedCostCredits { get; set; }
    [JsonPropertyName("spentCostCredits")] public double SpentCostCredits { get; set; }
    [JsonPropertyName("scopeNote")] public string ScopeNote { get; set; } = "";
    /// <summary>Completion report queued for the user's return when the task
    /// finished while the user was away / session expired.</summary>
    [JsonPropertyName("completionReport")] public string CompletionReport { get; set; } = "";
    [JsonPropertyName("reportQueued")] public bool ReportQueued { get; set; }

    /// <summary>True when any remaining step is sensitive/security work —
    /// such a task can never be resumed on voice.</summary>
    [JsonIgnore]
    public bool HasSensitiveRemaining => Steps.Any(s =>
        s.Status is not (StepStatuses.Done or StepStatuses.Failed) &&
        (s.Sensitive ||
         s.CommandType.StartsWith("security.", StringComparison.OrdinalIgnoreCase) ||
         SensitiveGate.IsSensitive(
             CommandObj.Create(string.IsNullOrWhiteSpace(s.CommandType)
                 ? "status.ping" : s.CommandType), out _)));

    public TaskStep? NextStep() => Steps
        .OrderBy(s => s.Index)
        .FirstOrDefault(s => s.Status is StepStatuses.Current
            or StepStatuses.Uncertain or StepStatuses.Pending);
}

public sealed class TaskStoreDocument
{
    [JsonPropertyName("tasks")] public List<TaskRecord> Tasks { get; set; } = new();
}

/// <summary>
/// Checkpoint manager: create/checkpoint/pause/resume/complete/cancel with
/// retention (7 days) and pause-on-session-loss semantics. All mutations
/// persist immediately, so a checkpoint survives app and PC restarts.
/// </summary>
public sealed class TaskCheckpointManager
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    public const int MaxTasks = 100;
    public const int MaxSteps = 100;

    private readonly ProtectedJsonStore<TaskStoreDocument> _store;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string, string>? _logEvent;

    private static double Finite(double value) =>
        double.IsFinite(value) ? Math.Max(0, value) : 0;

    public TaskCheckpointManager(ProtectedJsonStore<TaskStoreDocument> store,
        Func<DateTimeOffset>? clock = null,
        Action<string, string>? logEvent = null)
    {
        _store = store;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _logEvent = logEvent;
    }

    private void Log(string evt, string detail)
    {
        try { _logEvent?.Invoke(evt, detail); } catch { /* never crash on log */ }
    }

    private string NowUtc() => _clock().ToString("o");

    private static void Touch(TaskRecord task, DateTimeOffset now) =>
        task.UpdatedAtUtc = now.ToString("o");

    /// <summary>Drop expired checkpoints (7 days since last update for
    /// paused/completed/cancelled/failed). Active tasks are never pruned
    /// while running; a stale active task is first paused by the caller.</summary>
    public int PruneExpired()
    {
        var now = _clock();
        int removed = 0;
        _store.Update(doc =>
        {
            removed = doc.Tasks.RemoveAll(t =>
                t.Status != TaskStatuses.Active &&
                DateTimeOffset.TryParse(t.UpdatedAtUtc, out var updated) &&
                now - updated > Retention);
        });
        if (removed > 0)
            Log("task_checkpoint_expired",
                $"{removed} purana checkpoint 7 din ke baad hata diya gaya.");
        return removed;
    }

    public TaskRecord Create(string title, string goalSummary, string origin,
        string workspaceId, IReadOnlyList<TaskStep> steps,
        IReadOnlyList<TaskPath>? paths = null,
        bool approvedSensitive = false, double approvedCostCredits = 0,
        string scopeNote = "", string channelId = "",
        string channelName = "", string uploadDate = "")
    {
        PruneExpired();
        var now = _clock();
        var cleanSteps = steps.Take(MaxSteps).Select((s, i) => new TaskStep
        {
            Index = i,
            Title = CheckpointRedactor.Clean(s.Title, 300),
            Detail = CheckpointRedactor.Clean(s.Detail, 1000),
            Status = i == 0 ? StepStatuses.Current : StepStatuses.Pending,
            CommandType = CheckpointRedactor.Clean(s.CommandType, 64),
            Sensitive = s.Sensitive,
            Source = CheckpointRedactor.Clean(s.Source, 64),
            ConnectorPurpose = CheckpointRedactor.Clean(s.ConnectorPurpose, 64),
            ApprovalGate = ApprovalGates.Normalize(s.ApprovalGate),
            GateApproved = s.GateApproved && ApprovalGates.Normalize(s.ApprovalGate).Length > 0,
            CostCredits = Finite(s.CostCredits),
            OutputPath = CheckpointRedactor.Clean(s.OutputPath, 500),
            PolicyChecklist = CheckpointRedactor.CleanList(s.PolicyChecklist, 30),
        }).ToList();
        var task = new TaskRecord
        {
            TaskId = Guid.NewGuid().ToString(),
            WorkspaceId = CheckpointRedactor.Clean(workspaceId, 64),
            ChannelId = CheckpointRedactor.Clean(channelId, 64),
            ChannelName = ChannelRules.CleanName(channelName),
            UploadDate = ChannelSchedule.TryParseDate(uploadDate,
                out var parsedUpload)
                ? ChannelSchedule.DateFolderName(parsedUpload) : "",
            Title = CheckpointRedactor.Clean(title, 300),
            GoalSummary = CheckpointRedactor.Clean(goalSummary, 2000),
            Origin = CommandOrigins.Name(CommandOrigins.Parse(origin)),
            Status = TaskStatuses.Active,
            Steps = cleanSteps,
            CurrentStepIndex = 0,
            Paths = CleanPaths(paths),
            // Scope = every step approved at start. Steps added later or
            // sensitive/cost beyond this need fresh login + approval.
            ApprovedStepIndexes = cleanSteps.Select(s => s.Index).ToList(),
            ApprovedSensitive = approvedSensitive,
            ApprovedCostCredits = Finite(approvedCostCredits),
            ScopeNote = CheckpointRedactor.Clean(scopeNote, 500),
            CreatedAtUtc = now.ToString("o"),
            UpdatedAtUtc = now.ToString("o"),
        };
        _store.Update(doc =>
        {
            doc.Tasks.Add(task);
            // Keep the store bounded: drop oldest finished first.
            while (doc.Tasks.Count > MaxTasks)
            {
                var oldest = doc.Tasks
                    .Where(t => t.Status != TaskStatuses.Active)
                    .OrderBy(t => t.UpdatedAtUtc).FirstOrDefault();
                if (oldest is null) break;
                doc.Tasks.Remove(oldest);
            }
        });
        Log("task_created", "Naya kaam checkpoint ban gaya: " + task.Title);
        return task;
    }

    private static List<TaskPath> CleanPaths(IReadOnlyList<TaskPath>? paths) =>
        (paths ?? Array.Empty<TaskPath>()).Take(50).Select(p => new TaskPath
        {
            Kind = string.Equals(p.Kind, "output", StringComparison.OrdinalIgnoreCase)
                ? "output" : "source",
            Path = CheckpointRedactor.Clean(p.Path, 500),
        }).Where(p => p.Path.Length > 0).ToList();

    public TaskRecord? Get(string taskId)
    {
        PruneExpired();
        return _store.Load().Tasks.FirstOrDefault(t =>
            string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase));
    }

    public List<TaskRecord> List(string? workspaceId = null, string? status = null)
    {
        PruneExpired();
        return _store.Load().Tasks
            .Where(t => workspaceId is null ||
                        string.Equals(t.WorkspaceId, workspaceId,
                            StringComparison.OrdinalIgnoreCase))
            .Where(t => status is null ||
                        string.Equals(t.Status, status, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t.UpdatedAtUtc)
            .ToList();
    }

    public List<TaskRecord> Paused(string? workspaceId = null) =>
        DictionaryOrder.Sorted(
            List(workspaceId, TaskStatuses.Paused), t => t.Title);

    /// <summary>
    /// Record progress. Step actions: begin (marks current + started),
    /// complete (done, recorded BEFORE moving on), fail, uncertain.
    /// Steps complete strictly in order — a later step cannot be completed
    /// while an earlier one is unfinished, so resume can trust the record.
    /// </summary>
    public TaskRecord Checkpoint(string taskId, int? stepIndex, string? stepAction,
        string? detail, string? pendingApproval, string? stateSummary,
        IReadOnlyList<TaskPath>? paths, string? source, double? costCredits,
        string? outputPath, IReadOnlyList<string>? policyChecklist, string? note,
        bool? gateApproved = null)
    {
        TaskRecord? result = null;
        _store.Update(doc =>
        {
            var task = doc.Tasks.FirstOrDefault(t =>
                string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Task checkpoint nahi mila: " + taskId);
            if (task.Status is TaskStatuses.Completed or TaskStatuses.Cancelled)
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "Yeh kaam pehle hi " + task.Status + " hai; checkpoint nahi badal sakta.");
            var now = _clock();
            if (stepIndex is not null && !string.IsNullOrWhiteSpace(stepAction))
                ApplyStepAction(task, stepIndex.Value, stepAction.Trim().ToLowerInvariant(),
                    source, costCredits, outputPath, policyChecklist, note, now,
                    gateApproved);
            if (detail is not null && task.NextStep() is { } current)
                current.Detail = CheckpointRedactor.Clean(detail, 1000);
            if (pendingApproval is not null)
                task.PendingApproval = CheckpointRedactor.Clean(pendingApproval, 500);
            if (stateSummary is not null)
                task.LastVerifiedStateSummary = CheckpointRedactor.Clean(stateSummary, 2000);
            if (paths is not null)
                task.Paths = CleanPaths(paths);
            if (task.Status == TaskStatuses.Paused)
            {
                // Checkpointing a paused task keeps it paused; only an
                // explicit resume (fresh login) reactivates it.
            }
            else task.Status = TaskStatuses.Active;
            Touch(task, now);
            result = task;
        });
        return result!;
    }

    private void ApplyStepAction(TaskRecord task, int stepIndex, string action,
        string? source, double? costCredits, string? outputPath,
        IReadOnlyList<string>? policyChecklist, string? note, DateTimeOffset now,
        bool? gateApproved = null)
    {
        var step = task.Steps.FirstOrDefault(s => s.Index == stepIndex)
            ?? throw new AgentException(ErrorCodes.InvalidCommand,
                "Step index ghalat hai: " + stepIndex);
        switch (action)
        {
            case "begin":
                if (step.Status == StepStatuses.Done)
                    throw new AgentException(ErrorCodes.InvalidCommand,
                        "Yeh step pehle hi done hai; dobara shuru nahi hoga (resume rule).");
                foreach (var s in task.Steps)
                    if (s.Status == StepStatuses.Current && s.Index != stepIndex)
                        s.Status = StepStatuses.Pending;
                step.Status = StepStatuses.Current;
                step.StartedAtUtc = now.ToString("o");
                task.CurrentStepIndex = stepIndex;
                break;
            case "complete":
            {
                var unfinishedEarlier = task.Steps.Any(s =>
                    s.Index < stepIndex &&
                    s.Status is not (StepStatuses.Done or StepStatuses.Failed));
                if (unfinishedEarlier)
                    throw new AgentException(ErrorCodes.InvalidCommand,
                        "Pehla step abhi baqi hai; steps tartib se complete honge.");
                if (step.ApprovalGate.Length > 0 &&
                    gateApproved != true && !step.GateApproved)
                    throw new AgentException(ErrorCodes.ApprovalRequired,
                        "Approval gate baqi hai: " +
                        ApprovalGates.Label(step.ApprovalGate) +
                        ". Pehle approval lein, phir gateApproved=true " +
                        "ke saath step complete karein.");
                ValidateStepCompletion(task, step, source, policyChecklist, outputPath);
                if (gateApproved == true) step.GateApproved = true;
                step.Status = StepStatuses.Done;
                step.FinishedAtUtc = now.ToString("o");
                var next = task.Steps.OrderBy(s => s.Index)
                    .FirstOrDefault(s => s.Status is StepStatuses.Pending
                        or StepStatuses.Uncertain);
                if (next is not null)
                {
                    if (next.Status == StepStatuses.Pending)
                        next.Status = StepStatuses.Current;
                    task.CurrentStepIndex = next.Index;
                    // Agla step gate wala ho to halat mein saaf dikhe.
                    task.PendingApproval = next.ApprovalGate.Length > 0 &&
                                           !next.GateApproved
                        ? ApprovalGates.Label(next.ApprovalGate) : "";
                }
                else
                {
                    task.CurrentStepIndex = stepIndex;
                    task.PendingApproval = "";
                }
                break;
            }
            case "fail":
                step.Status = StepStatuses.Failed;
                step.FinishedAtUtc = now.ToString("o");
                break;
            case "uncertain":
                step.Status = StepStatuses.Uncertain;
                break;
            default:
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "stepAction begin|complete|fail|uncertain mein se ho.");
        }
        if (source is not null) step.Source = CheckpointRedactor.Clean(source, 64);
        if (costCredits is not null) step.CostCredits = Finite(costCredits.Value);
        if (outputPath is not null)
            step.OutputPath = CheckpointRedactor.Clean(outputPath, 500);
        if (policyChecklist is not null)
            step.PolicyChecklist = CheckpointRedactor.CleanList(policyChecklist, 30);
        if (note is not null) step.Note = CheckpointRedactor.Clean(note, 1000);
    }

    /// <summary>Pipeline source rules enforced at completion time.</summary>
    private static void ValidateStepCompletion(TaskRecord task,
        TaskStep step, string? source,
        IReadOnlyList<string>? policyChecklist, string? outputPath)
    {
        var effectiveSource = CheckpointRedactor.Clean(source ?? step.Source, 64)
            .ToLowerInvariant();
        if (step.CommandType == "pipeline.thumbnail" &&
            effectiveSource != "chatgpt")
            throw new AgentException(ErrorCodes.PolicyRefused,
                "Thumbnail sirf ChatGPT se banega (user rule). Is step ka source " +
                "'chatgpt' hona chahiye; doosra source qabool nahi.");
        if (step.CommandType is "pipeline.titleAnalyze" or
                "pipeline.scriptAnalyze" &&
            effectiveSource != "analyze-tools")
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Analyze wala step pehle analyze tools se check hoga " +
                "(source 'analyze-tools'), phir cloud AI ki taraf jayega.");
        if (step.CommandType is "pipeline.titleCloud" or
                "pipeline.script" or "pipeline.prompts" &&
            effectiveSource != "claude")
            throw new AgentException(ErrorCodes.PolicyRefused,
                "Final title/script/prompts cloud AI (Claude) se honge " +
                "(source 'claude'); doosra source qabool nahi.");
        if (step.CommandType == "pipeline.destination" &&
            !SaveDestinations.All.Contains(effectiveSource))
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Save ki jagah Aamir select karega — in mein se ek " +
                "source dein: " + string.Join(", ", SaveDestinations.All) +
                " (Muse ko bhejo / Drive / PC folder / YouTube / Facebook).");
        // Channel folder rule (v0.7.2): clips + Drive/PC save sirf
        // isi channel ke naam wale folder mein; galat folder rok.
        if (task.ChannelName.Length > 0 &&
            step.CommandType is "pipeline.clipsSave" or
                "pipeline.destination" or "pipeline.deliver")
        {
            var destination = task.Steps.FirstOrDefault(x =>
                x.CommandType == "pipeline.destination")?.Source ?? "";
            var folderSave = step.CommandType == "pipeline.clipsSave" ||
                effectiveSource is "google-drive" or "pc-folder" ||
                destination is "google-drive" or "pc-folder";
            if (folderSave)
            {
                var effectivePath = CheckpointRedactor.Clean(
                    outputPath ?? step.OutputPath, 500);
                // v0.7.3 tartib: Channel/tarikh folder lazmi —
                // galat tarikh bhi mix hai, rok.
                if (ChannelSchedule.TryParseDate(task.UploadDate,
                        out var uploadDate))
                {
                    if (!ChannelSchedule.IsPathInChannelDateFolder(
                            effectivePath, task.ChannelName,
                            uploadDate))
                        throw ChannelSchedule.WrongDateFolder(
                            task.ChannelName, uploadDate,
                            effectivePath);
                }
                else if (!ChannelRules.IsPathInChannelFolder(
                        effectivePath, task.ChannelName))
                    throw ChannelRules.WrongFolder(
                        task.ChannelName, effectivePath);
            }
        }
        if (step.CommandType == "pipeline.script" &&
            (policyChecklist is null || policyChecklist.Count == 0) &&
            step.PolicyChecklist.Count == 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Script step complete karne se pehle YouTube policy checklist " +
                "(reused/repetitious content, AI disclosure, copyright, " +
                "advertiser-friendly) workspace mein likhna lazmi hai.");
    }

    /// <summary>
    /// Safe pause: no new work, active task(s) marked paused at the current
    /// step. A step that had begun but not finished becomes 'uncertain'.
    /// </summary>
    public List<TaskRecord> PauseActive(string reason)
    {
        var now = _clock();
        var paused = new List<TaskRecord>();
        _store.Update(doc =>
        {
            foreach (var task in doc.Tasks.Where(t => t.Status == TaskStatuses.Active))
            {
                PauseOne(task, reason, now);
                paused.Add(task);
            }
        });
        foreach (var task in paused)
            Log("task_paused",
                $"Kaam ruk gaya ({reason}): {task.Title} — step {task.CurrentStepIndex + 1}");
        return paused;
    }

    public TaskRecord Pause(string taskId, string reason)
    {
        TaskRecord? result = null;
        _store.Update(doc =>
        {
            var task = doc.Tasks.FirstOrDefault(t =>
                string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Task checkpoint nahi mila: " + taskId);
            if (task.Status == TaskStatuses.Active)
                PauseOne(task, reason, _clock());
            result = task;
        });
        Log("task_paused", $"Kaam ruk gaya ({reason}): {result!.Title}");
        return result;
    }

    private static void PauseOne(TaskRecord task, string reason, DateTimeOffset now)
    {
        foreach (var step in task.Steps)
        {
            // Begun but unfinished = outcome unknown. Verify on resume,
            // never blindly repeat (especially file/shell/power actions).
            if (step.Status == StepStatuses.Current && step.StartedAtUtc is not null)
                step.Status = StepStatuses.Uncertain;
        }
        task.Status = TaskStatuses.Paused;
        task.PausedReason = CheckpointRedactor.Clean(reason, 300);
        task.PausedAtUtc = now.ToString("o");
        var next = task.NextStep();
        if (next is not null) task.CurrentStepIndex = next.Index;
        Touch(task, now);
    }

    /// <summary>Mark resumed (dispatcher has already enforced fresh login /
    /// voice rules). Returns the task so the caller can build the resume
    /// payload with a mandatory state re-check.</summary>
    public TaskRecord MarkResumed(string taskId)
    {
        TaskRecord? result = null;
        _store.Update(doc =>
        {
            var task = doc.Tasks.FirstOrDefault(t =>
                string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Task checkpoint nahi mila: " + taskId);
            if (task.Status is TaskStatuses.Completed or TaskStatuses.Cancelled)
                throw new AgentException(ErrorCodes.InvalidCommand,
                    "Yeh kaam pehle hi " + task.Status + " hai; resume nahi ho sakta.");
            var now = _clock();
            task.Status = TaskStatuses.Active;
            task.ResumedAtUtc = now.ToString("o");
            task.PausedReason = "";
            var next = task.NextStep();
            if (next is not null) task.CurrentStepIndex = next.Index;
            Touch(task, now);
            result = task;
        });
        Log("task_resumed",
            $"Kaam wahin se dobara shuru: {result!.Title} — step {result.CurrentStepIndex + 1}");
        return result;
    }

    public TaskRecord Complete(string taskId, string completionReport = "",
        bool queueReport = false)
    {
        TaskRecord? result = null;
        _store.Update(doc =>
        {
            var task = doc.Tasks.FirstOrDefault(t =>
                string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Task checkpoint nahi mila: " + taskId);
            task.Status = TaskStatuses.Completed;
            task.PendingApproval = "";
            if (!string.IsNullOrWhiteSpace(completionReport))
                task.CompletionReport =
                    CheckpointRedactor.Clean(completionReport, 2000);
            task.ReportQueued = queueReport;
            Touch(task, _clock());
            result = task;
        });
        Log("task_completed", "Kaam mukammal: " + result!.Title);
        return result;
    }

    public TaskRecord Cancel(string taskId)
    {
        TaskRecord? result = null;
        _store.Update(doc =>
        {
            var task = doc.Tasks.FirstOrDefault(t =>
                string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase))
                ?? throw new AgentException(ErrorCodes.NotFound,
                    "Task checkpoint nahi mila: " + taskId);
            task.Status = TaskStatuses.Cancelled;
            task.PendingApproval = "";
            Touch(task, _clock());
            result = task;
        });
        Log("task_cancelled", "Kaam cancel kar diya gaya: " + result!.Title);
        return result;
    }

    /// <summary>Record credit spend against the approved budget.</summary>
    public void RecordSpend(string taskId, double credits)
    {
        if (!double.IsFinite(credits) || credits <= 0) return;
        _store.Update(doc =>
        {
            var task = doc.Tasks.FirstOrDefault(t =>
                string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase));
            if (task is null) return;
            task.SpentCostCredits =
                Finite(task.SpentCostCredits) + credits;
            Touch(task, _clock());
        });
    }

    /// <summary>
    /// Is this command inside the task's already-approved scope? Used when
    /// the login session has expired: in-scope work on a running task
    /// continues to completion; anything outside pauses for fresh login +
    /// approval. Returns null when in scope, else the reason.
    /// </summary>
    public static string? ScopeViolation(TaskRecord task, CommandObj command)
    {
        if (task.Status != TaskStatuses.Active)
            return "task_not_active";
        var stepIndex = command.Params.ValueKind == JsonValueKind.Object &&
                        command.Params.TryGetProperty("stepIndex", out var si) &&
                        si.ValueKind == JsonValueKind.Number && si.TryGetInt32(out var n)
            ? n : (int?)null;
        if (stepIndex is not null &&
            !task.ApprovedStepIndexes.Contains(stepIndex.Value))
            return "step_not_in_approved_scope";
        if (SensitiveGate.IsSensitive(command, out _) && !task.ApprovedSensitive)
            return "sensitive_not_in_approved_scope";
        if (command.Type == CommandTypes.ConnectorUse &&
            command.Params.ValueKind == JsonValueKind.Object &&
            command.Params.TryGetProperty("estimatedCredits", out var ec) &&
            ec.ValueKind == JsonValueKind.Number && ec.TryGetDouble(out var cost) &&
            task.SpentCostCredits + cost > task.ApprovedCostCredits)
            return "cost_beyond_approved_budget";
        return null;
    }

    /// <summary>
    /// Crash / app restart / PC restart / power-loss recovery: any task
    /// still marked active at startup was interrupted. Pause it; a begun
    /// step becomes 'uncertain' (verify on resume, never blindly repeat).
    /// Resume then needs a fresh login per the resume rule.
    /// </summary>
    public List<TaskRecord> RecoverInterrupted()
    {
        var now = _clock();
        var recovered = new List<TaskRecord>();
        _store.Update(doc =>
        {
            foreach (var task in doc.Tasks.Where(
                         t => t.Status == TaskStatuses.Active))
            {
                PauseOne(task, "crash_or_restart", now);
                recovered.Add(task);
            }
        });
        foreach (var task in recovered)
            Log("task_recovered_paused",
                $"Restart ke baad ruka kaam mila: {task.Title} — step " +
                $"{task.CurrentStepIndex + 1} se resume hoga (fresh login lazmi).");
        return recovered;
    }

    /// <summary>Local UI delete of a paused/finished checkpoint.</summary>
    public bool DeleteLocal(string taskId)
    {
        bool removed = false;
        _store.Update(doc =>
            removed = doc.Tasks.RemoveAll(t =>
                string.Equals(t.TaskId, taskId, StringComparison.OrdinalIgnoreCase) &&
                t.Status != TaskStatuses.Active) > 0);
        if (removed) Log("task_checkpoint_deleted", "Checkpoint app se hata diya gaya.");
        return removed;
    }
}
